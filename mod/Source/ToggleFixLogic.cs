using System;

namespace AgentTouchFix
{
    /// <summary>
    /// Pure decision logic for the toggle snap-back fix, extracted from ToggleFixPatches so it can be
    /// unit-tested in CI without Harmony or a running game. The Harmony prefix feeds real events in
    /// here; the CI test feeds synthetic sequences in.
    ///
    /// One tap on a two-state option is delivered by the host's touch bridge as press + release +
    /// a *second* press (the phantom half). A Verse checkbox / toggle flips on that second press,
    /// snapping the value straight back. A press that follows a release of the same button within
    /// SwallowWindowMs at nearly the same spot is the phantom half and is swallowed; a genuine
    /// second tap is farther apart and still goes through.
    /// </summary>
    internal static class ToggleFixLogic
    {
        public const int SwallowWindowMs = 90;
        public const float SameSpotPx = 24f;

        private static long _lastReleaseTick = long.MinValue;
        private static int _lastReleaseButton = -1;
        private static float _lastReleaseX;
        private static float _lastReleaseY;

        public static void Reset()
        {
            _lastReleaseTick = long.MinValue;
            _lastReleaseButton = -1;
            _lastReleaseX = 0f;
            _lastReleaseY = 0f;
        }

        public static void RecordRelease(int button, float x, float y, long tick)
        {
            _lastReleaseTick = tick;
            _lastReleaseButton = button;
            _lastReleaseX = x;
            _lastReleaseY = y;
        }

        public static bool ShouldSwallowPress(int button, float x, float y, long tick)
        {
            long delta = tick - _lastReleaseTick;
            if (delta >= 0 && delta < SwallowWindowMs && _lastReleaseButton == button)
            {
                float dx = x - _lastReleaseX;
                float dy = y - _lastReleaseY;
                if (dx * dx + dy * dy <= SameSpotPx * SameSpotPx)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
