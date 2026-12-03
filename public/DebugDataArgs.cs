namespace GazeFirst
{
    /// <summary>
    /// Debug frame args - one raw frame (left eye, right eye or full frame) from the debug stream
    /// </summary>
    public class DebugDataArgs : FrameArgs
    {
        /// <summary>
        /// True if this frame is the left eye raw frame
        /// </summary>
        public bool isLeftEye;

        /// <summary>
        /// True if this frame is the right eye raw frame
        /// </summary>
        public bool isRightEye;

        /// <summary>
        /// True if this frame is the full frame
        /// </summary>
        public bool isFullFrame;
    }
}
