namespace AgentTouchFix
{
    /// <summary>
    /// Pure policy for one queued PortUI touch batch. The first absolute point decides whether
    /// the gesture began on UI; later points may be deltas or may cross into a panel while the
    /// finger is dragging and must not reclassify the gesture. It stores only coordinates so the
    /// enqueue callback never touches Unity objects off the main thread. Extracted for CI tests.
    /// </summary>
    internal sealed class UiTouchPolicy
    {
        private bool _seen;
        private float _x;
        private float _y;

        internal void Reset()
        {
            _seen = false;
            _x = 0f;
            _y = 0f;
        }

        /// <summary>Store the first absolute point; later signals in the batch are ignored.</summary>
        internal bool ObservePoint(float x, float y)
        {
            if (_seen) return false;
            _seen = true;
            _x = x;
            _y = y;
            return true;
        }

        /// <summary>Consume the batch coordinates. A fresh batch starts on the next observation.</summary>
        internal bool Consume(out float x, out float y)
        {
            bool seen = _seen;
            x = _x;
            y = _y;
            Reset();
            return seen;
        }
    }
}
