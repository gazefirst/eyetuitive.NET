using GazeFirst;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;

namespace GazeFirst.functions
{
    /// <summary>
    /// Base class for all classes that are based on a client
    /// </summary>
    public class ClientBased
    {
        /// <summary>
        /// The client
        /// </summary>
        internal Eyetracker.EyetrackerClient _client;

        /// <summary>
        /// Deadline for blocking calls that take no timeout from the caller
        /// </summary>
        internal static readonly TimeSpan DefaultCallTimeout = TimeSpan.FromSeconds(5);

        /// <summary>
        /// Minimum time between two logged subscriber failures of the same event
        /// </summary>
        private static readonly TimeSpan HandlerFailureLogInterval = TimeSpan.FromSeconds(10);
        private readonly object _handlerFailureLock = new object();
        private readonly Dictionary<string, (DateTime lastLogged, int skipped)> _handlerFailures = new Dictionary<string, (DateTime, int)>();

        /// <summary>
        /// ClientBased constructor
        /// </summary>
        /// <param name="client"></param>
        internal ClientBased(Eyetracker.EyetrackerClient client) 
        {
            _client = client;
        }

        /// <summary>
        /// Reconnect to the eye tracker and restart all the stream tasks
        /// </summary>
        internal virtual void Reconnect() { }

        /// <summary>
        /// Update the client
        /// </summary>
        /// <param name="client"></param>
        internal void UpdateClient(Eyetracker.EyetrackerClient client)
        {
            _client = client;
            Reconnect();
        }

        /// <summary>
        /// Log an exception thrown by a subscriber's event handler, at most once per
        /// <see cref="HandlerFailureLogInterval"/> per event, so a per-frame failure cannot flood the log
        /// </summary>
        /// <param name="eventName"></param>
        /// <param name="ex"></param>
        internal void LogHandlerFailure(string eventName, Exception ex)
        {
            int skipped;
            lock (_handlerFailureLock)
            {
                var now = DateTime.UtcNow;
                if (_handlerFailures.TryGetValue(eventName, out var state) && now - state.lastLogged < HandlerFailureLogInterval)
                {
                    _handlerFailures[eventName] = (state.lastLogged, state.skipped + 1);
                    return;
                }
                skipped = state.skipped;
                _handlerFailures[eventName] = (now, 0);
            }
            eyetuitive._logger?.LogError(ex, "{EventName} handler threw an exception ({Skipped} more suppressed since last report)", eventName, skipped);
        }
    }
}
