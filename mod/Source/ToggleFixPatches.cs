using System;
using System.Collections.Generic;
using System.Reflection;

namespace AgentTouchFix
{
    /// <summary>
    /// v27: checkbox snap-back fix, deduped at ToggleInvisibleDraggable by RECT VALUE.
    ///
    /// Settled by the CI faithful simulation (ci/guibuttonsim, runs the REAL ButtonImpl state
    /// machine + the REAL DispatchInput pass sequence):
    ///   - GUI.Button path (options window: CheckboxLabeled -> ButtonInvisible -> GUI.Button):
    ///     mouseDown pass records+false, mouseUp pass matches+true -> returns true ONCE -> checkOn
    ///     flips ONCE -> NO snap-back. It self-dedups via its down->up state machine.
    ///   - Draggable path (Checkbox -> ToggleInvisibleDraggable -> ButtonInvisibleDraggable):
    ///     reads GetMouseButtonDown/Up edge flags, which BeginFrame clears once per frame, so BOTH
    ///     passes see the click -> returns Pressed twice -> checkOn flips twice -> SNAP-BACK.
    ///
    /// So only the Draggable path needs the fix; the GUI.Button path is already correct. v27 dedups
    /// the Draggable path: a second Pressed for the same rect in the same frame is skipped, so
    /// checkOn flips exactly once. Key = Rect VALUE (Equals), not GetHashCode int (collisions).
    ///
    /// Safety: if Time.frameCount cannot be reflected, dedup is DISABLED (every press passes through)
    /// instead of silently returning frame 0 and permanently suppressing.
    /// </summary>
    internal static class ToggleFixPatches
    {
        private static bool _dedupEnabled;
        internal static bool StartupBlocked { get; set; }
        internal static bool Available => _dedupEnabled && !StartupBlocked;
        internal static void ResetDedup()
        {
            _seenFrame = -1;
            _handledThisFrame.Clear();
        }
        private static int _seenFrame = -1;
        private static readonly List<object> _handledThisFrame = new List<object>();
        private static PropertyInfo _frameCount;   // UnityEngine.Time.frameCount (reflection only)

        internal static void Bind()
        {
            try
            {
                Type t = Refl.T("UnityEngine.Time");
                if (t != null) _frameCount = t.GetProperty("frameCount", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                _dedupEnabled = _frameCount != null;
                if (!_dedupEnabled) Refl.Warn("toggle fix: Time.frameCount not reflected - dedup DISABLED (snap-back may persist)");
            }
            catch { _dedupEnabled = false; }
        }

        private static int CurrentFrame()
        {
            if (!_dedupEnabled) return 0;
            try { return (int)_frameCount.GetValue(null); } catch { return 0; }
        }

        /// <summary>Prefix on Verse.Widgets.ToggleInvisibleDraggable: a second call for the same rect
        /// in the same frame is the snap-back double-toggle; skip it so checkOn flips once.</summary>
        internal static bool ToggleInvisibleDraggable_Prefix<T>(T rect, ref bool checkOn, bool doMouseoverSound, bool paintable)
        {
            if (!_dedupEnabled || !TouchFixSettingsMod.CheckboxFixEnabled) return true;
            int frame = CurrentFrame();
            if (frame != _seenFrame)
            {
                _seenFrame = frame;
                _handledThisFrame.Clear();
            }
            object key = rect;
            for (int i = 0; i < _handledThisFrame.Count; i++)
            {
                if (_handledThisFrame[i].Equals(key)) return false;   // same rect this frame -> skip
            }
            _handledThisFrame.Add(key);
            return true;
        }
    }
}
