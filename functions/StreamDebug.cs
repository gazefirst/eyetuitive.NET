using GazeFirst;
using eyetuitive.NET.classes;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace GazeFirst.functions
{
    /// <summary>
    /// Stream Debug data
    /// </summary>
    public class StreamDebug : ClientBased
    {
        private event EventHandler<DebugDataArgs> debugDataAvailable;
        private CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly List<EventHandler<DebugDataArgs>> _subscribers = new List<EventHandler<DebugDataArgs>>();
        private Task _streamTask;

        private bool TaskRunning => _streamTask != null && !_streamTask.IsCompleted;

        // Request options (shared by all subscribers, the last StartDebugStream call wins)
        private bool _leftEye = true, _rightEye = true, _fullFrame = false;
        private string _ident = string.Empty;

        /// <summary>
        /// New StreamDebug
        /// </summary>
        /// <param name="client"></param>
        internal StreamDebug(Eyetracker.EyetrackerClient client) : base(client) { }

        /// <summary>
        /// Start debug stream. The options are shared by all subscribers: if they differ from the
        /// running stream, the stream is restarted with the new options
        /// </summary>
        /// <param name="debugDataHandler">Handler called once per received frame (see DebugDataArgs.isLeftEye / isRightEye / isFullFrame)</param>
        /// <param name="ident">Ident string to authorize a request for full debug data</param>
        /// <param name="leftEye">Stream the left eye raw frame</param>
        /// <param name="rightEye">Stream the right eye raw frame</param>
        /// <param name="fullFrame">Stream the full frame</param>
        public void StartDebugStream(EventHandler<DebugDataArgs> debugDataHandler, string ident, bool leftEye = true, bool rightEye = true, bool fullFrame = false)
        {
            debugDataAvailable += debugDataHandler;
            _subscribers.Add(debugDataHandler);

            bool optionsChanged = leftEye != _leftEye || rightEye != _rightEye || fullFrame != _fullFrame || ident != _ident;
            _leftEye = leftEye;
            _rightEye = rightEye;
            _fullFrame = fullFrame;
            _ident = ident;

            if (TaskRunning && optionsChanged)
            {
                // Restart the stream with the new request options
                Reconnect();
            }
            else if (!TaskRunning)
            {
                // Start the task only if this is the first subscriber
                var token = _cts.Token;
                _streamTask = Task.Run(() => StreamAsync(token), token);
            }
        }

        /// <summary>
        /// Stop debug stream
        /// </summary>
        /// <param name="debugDataHandler"></param>
        public void StopDebugStream(EventHandler<DebugDataArgs> debugDataHandler)
        {
            debugDataAvailable -= debugDataHandler;
            _subscribers.Remove(debugDataHandler);

            if (_subscribers.Count == 0)
            {
                // Stop the task if there are no more subscribers
                _cts.Cancel();
                _cts = new CancellationTokenSource(); // Reset the CancellationTokenSource for future use
            }
        }

        /// <summary>
        /// Reconnect to the eye tracker and restart all the stream tasks
        /// </summary>
        internal override void Reconnect()
        {
            _cts.Cancel();
            _cts = new CancellationTokenSource(); // Reset the CancellationTokenSource for future use
            if (_subscribers.Count > 0)
            {
                var token = _cts.Token;
                _streamTask = Task.Run(() => StreamAsync(token), token);
            }
        }

        /// <summary>
        /// Stream debug data
        /// </summary>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        private async Task StreamAsync(CancellationToken cancellationToken)
        {
            TimeSpan backoff = TimeSpan.FromMilliseconds(250);
            const int backoffMaxMs = 5000;
            var request = new DebugDataRequest()
            {
                LeftEye = _leftEye,
                RightEye = _rightEye,
                FullFrame = _fullFrame,
                Ident = _ident,
            };
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    using (var debugStream = _client.SubscribeDebugData(request, cancellationToken: cancellationToken))
                    {
                        while (await debugStream.ResponseStream.MoveNext(cancellationToken))
                        {
                            var data = debugStream.ResponseStream.Current;
                            if (data == null) continue;
                            // Frames that were not requested are not set
                            if (data.LeftEye != null) Publish(data.LeftEye, left: true);
                            if (data.RightEye != null) Publish(data.RightEye, right: true);
                            if (data.FullFrame != null) Publish(data.FullFrame, full: true);
                        }
                    }
                    // Stream finished normally: short delay and resubscribe
                    await Task.Delay(backoff, cancellationToken);
                }
                catch (TaskCanceledException) { break; } // cancelled
                catch (OperationCanceledException) { break; } // cancelled
                catch (InvalidOperationException) // stream already finished / is closed
                {
                    try { await Task.Delay(backoff, cancellationToken); } catch { break; }
                }
                catch (Grpc.Core.RpcException rpcEx)
                {
                    if (rpcEx.StatusCode == Grpc.Core.StatusCode.Cancelled)
                    {
                        eyetuitive._logger?.LogDebug("Debug stream cancelled");
                        break;
                    }
                    if (rpcEx.StatusCode == Grpc.Core.StatusCode.PermissionDenied ||
                        rpcEx.StatusCode == Grpc.Core.StatusCode.Unauthenticated)
                    {
                        // Retrying with the same ident will not help
                        eyetuitive._logger?.LogError(rpcEx, "Debug stream rejected, check the ident string");
                        break;
                    }
                    if (rpcEx.StatusCode == Grpc.Core.StatusCode.Unavailable ||
                        rpcEx.StatusCode == Grpc.Core.StatusCode.Internal ||
                        rpcEx.StatusCode == Grpc.Core.StatusCode.DeadlineExceeded)
                        eyetuitive._logger?.LogWarning("Debug stream unavailable, retrying... {RpcStatus}", Helper.Describe(rpcEx));
                    else
                        eyetuitive._logger?.LogError(rpcEx, "Debug stream error");

                    backoff = TimeSpan.FromMilliseconds(Math.Min(backoff.TotalMilliseconds * 2, backoffMaxMs));
                    try { await Task.Delay(backoff, cancellationToken); } catch { break; }
                }
                catch (Exception e)
                {
                    eyetuitive._logger?.LogError(e, "Debug stream failed, retrying...");
                    backoff = TimeSpan.FromMilliseconds(Math.Min(backoff.TotalMilliseconds * 2, backoffMaxMs));
                    try { await Task.Delay(backoff, cancellationToken); } catch { break; }
                }
            }
        }

        /// <summary>
        /// Convert a raw frame and invoke the event
        /// </summary>
        private void Publish(RawFrame frame, bool left = false, bool right = false, bool full = false)
        {
            var args = new DebugDataArgs()
            {
                channels = frame.Channels,
                height = frame.Height,
                width = frame.Width,
                data = frame.Data.ToByteArray(),
                timestamp = frame.Timestamp,
                isLeftEye = left,
                isRightEye = right,
                isFullFrame = full,
            };
            try { debugDataAvailable?.Invoke(this, args); }
            catch (Exception handlerEx)
            {
                // A subscriber bug must not kill the stream
                LogHandlerFailure("DebugDataAvailable", handlerEx);
            }
        }
    }
}
