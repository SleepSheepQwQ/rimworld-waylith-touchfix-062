using System;

namespace AgentTouchFix
{
    /// <summary>
    /// Pure time-window policy for touch-owned context menus. PortUI deliberately keeps
    /// <c>Window.absorbInputAroundWindow</c> false for <c>FloatMenu</c>, so the touch queue needs
    /// an explicit ownership signal while a menu is visible and immediately after it closes.
    /// Extracted from the Harmony layer so CI can test the boundary cases without Unity.
    /// </summary>
    internal sealed class ContextMenuPolicy
    {
        internal const long GraceMs = 150L;

        // Environment.TickCount64 is monotonic; this sentinel is safely far from any real value.
        private const long Never = long.MinValue / 4;

        private long _lastMenuSeenMs = Never;
        private long _lastChoiceMs = Never;

        internal void Reset()
        {
            _lastMenuSeenMs = Never;
            _lastChoiceMs = Never;
        }

        /// <summary>
        /// True while a FloatMenu is open, and briefly after it closes. The short tail closes the
        /// race where a UI click removes the menu in one GUI pass while the matching map
        /// TouchSignal is processed in the next pass.
        /// </summary>
        internal bool OwnsTouch(long now, bool menuOpen)
        {
            if (menuOpen)
            {
                _lastMenuSeenMs = now;
            }

            return menuOpen
                || WithinGrace(now, _lastMenuSeenMs)
                || WithinGrace(now, _lastChoiceMs);
        }

        /// <summary>Record that a real FloatMenu painted this frame.</summary>
        internal void ObserveMenu(long now)
        {
            _lastMenuSeenMs = now;
        }

        /// <summary>
        /// Record that <c>FloatMenu.PreOptionChosen</c> ran. This is the vanilla menu hand-off
        /// point; <c>FloatMenuMap</c> explicitly calls the same base method before its action.
        /// </summary>
        internal void NoteChoice(long now)
        {
            _lastChoiceMs = now;
        }

        private static bool WithinGrace(long now, long mark)
        {
            long delta = now - mark;
            return delta >= 0L && delta <= GraceMs;
        }
    }
}
