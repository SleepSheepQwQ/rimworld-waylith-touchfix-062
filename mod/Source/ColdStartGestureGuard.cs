using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace AgentTouchFix
{
    /// <summary>
    /// Waylith 0.0.62 cold-start / stuck-gesture guard.
    ///
    /// Root cause (evidence-backed, see docs/DIAGNOSIS-062.md): on 0.0.62 the touch layer can drop
    /// ToolEnd/Up - a release landing in the UI zone is Blocked, a popup breaks the batch and drops
    /// the whole batch, or a full queue silently drops. drawingTool/blockedTool and
    /// ContextualActionToolbar then never reset, the routing layer keeps synthesising a held left
    /// button, and Selector.dragBox never clears (its only normal reset is mouseUp) - so the
    /// selection rectangle recomputes from the fixed anchor every frame and "spreads" with the
    /// pointer.
    ///
    /// Three cooperating pieces, all reflection-only (no PortUI/RwHost/UnityEngine compile-time
    /// dependency), all fail soft:
    ///   1. Watchdog (default on) - both Postfixes only act when no finger is down
    ///      (UnityEngine.Input.touchCount==0, read via reflection; fail-open if unresolvable).
    ///      PortUI.TouchGestureEngine.Advance: if the engine is stuck in a non-Idle state for
    ///      &gt; StuckMs with no finger, call its public Cancel(). Postfix
    ///      PortUI.MobileTouchInput.Process: if drawingTool/blockedTool have been stuck for
    ///      &gt; StuckMs with no finger, clear them and end the toolbar.
    ///   2. ColdStartReset (default on) - on the first frame after entering a new MapInterface,
    ///      clear Selector.dragBox, cancel the toolbar and reset tool state (one-shot latch, never
    ///      overwrites the camera position).
    ///   3. PinchGuard (default off, device-verification pending) - Prefix PortUI.TouchGestureEngine.Move:
    ///      only when enabled, block a gesture that would scale with fewer than two fingers
    ///      (twoAt&lt;=0). The managed layer does not currently consume scale for zoom (see
    ///      pinch-evidence.md), so this guard is installed only when the switch is on and is a
    ///      verified no-op on today's build until device confirmation.
    ///
    /// Switch: Mod setting "guard" (default on, merges watchdog+coldstart) and "pinch" (default
    /// off). The file agenttouchfix.guard forces the master guard on. Turning the master switch
    /// off makes the mod byte-for-byte equivalent to the unguarded behaviour.
    /// </summary>
    internal static class ColdStartGestureGuard
    {
        // Stuck-state window. Must exceed the longest legal still-hold (HoldMs=280) and any
        // legitimately long drag; 1500 ms is a conservative default. A legal drag longer than this
        // may be cut short - that is the documented tradeoff of a stuck-state watchdog.
        internal const long StuckMs = 1500L;

        internal const string GuardFlagPath = "/data/data/com.ports1de.waylith/files/game/agenttouchfix.guard";

        private static int _guardFlag = -1;
        private static bool _guardResolved;
        private static object _lastMapInterface;
        private static long _toolSinceMs = -100000L;

        internal static bool GuardEnabled
        {
            get
            {
                if (!_guardResolved)
                {
                    _guardResolved = true;
                    bool fileOn = false;
                    try { fileOn = File.Exists(GuardFlagPath); } catch { }
                    _guardFlag = fileOn ? 1 : (TouchFixSettingsMod.GuardEnabled ? 1 : 0);
                }
                return _guardFlag == 1;
            }
        }

        internal static bool PinchGuardEnabled => TouchFixSettingsMod.PinchGuardEnabled;

        // ---------------------------------------------------------------- helpers

        private static Type Engine()
        {
            return Refl.TPrefer("PortUI", "PortUI.TouchGestureEngine");
        }

        private static Type MobileTouchInput()
        {
            return Refl.TPrefer("PortUI", "PortUI.MobileTouchInput");
        }

        private static object ReadState(object engine)
        {
            if (engine == null) return null;
            FieldInfo f = Refl.F(Engine(), "state");
            if (f == null) return null;
            try { return f.GetValue(engine); } catch { return null; }
        }

        private static bool IsIdleState(object engine)
        {
            object s = ReadState(engine);
            if (s == null) return true;   // unknown -> assume idle, do not touch
            Type stateType = Engine().GetNestedType("State", BindingFlags.NonPublic);
            if (stateType == null) return false;
            FieldInfo idle = stateType.GetField("Idle", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (idle == null) return false;
            try { return s.Equals(idle.GetValue(null)); } catch { return false; }
        }

        private static long ReadLastMove(object engine)
        {
            if (engine == null) return 0L;
            FieldInfo f = Refl.F(Engine(), "lastMove");
            if (f == null) return 0L;
            try { return (long)f.GetValue(engine); } catch { return 0L; }
        }

        private static long ReadTwoAt(object engine)
        {
            if (engine == null) return 0L;
            FieldInfo f = Refl.F(Engine(), "twoAt");
            if (f == null) return 0L;
            try { return (long)f.GetValue(engine); } catch { return 0L; }
        }

        // ---------------------------------------------------------------- pointer presence

        // PortUI 0.0.62 exposes no pointer-count field (verified against the decompile), so the
        // "is a finger still down?" test reads UnityEngine.Input.touchCount through reflection.
        // -1 means "cannot tell" -> the watchdog fails open and never acts, so a held finger is
        // never mistaken for a stuck state.
        private static int _touchCountResolved;
        private static PropertyInfo _pTouchCount;

        private static int ReadTouchCount()
        {
            if (_touchCountResolved == 0) return -1;
            if (_touchCountResolved == 1) goto ReadValue;
            _touchCountResolved = 1;
            try { _pTouchCount = Refl.Prop(Refl.T("UnityEngine.Input"), "touchCount"); }
            catch { _touchCountResolved = 0; return -1; }
            if (_pTouchCount == null) { _touchCountResolved = 0; return -1; }
        ReadValue:
            try { return (int)_pTouchCount.GetValue(null, null); }
            catch { return -1; }
        }

        /// <summary>True only when no finger is down. False when a finger is down or when the
        /// pointer count cannot be determined (fail-open: the watchdog then never acts).</summary>
        private static bool NoFingersActive()
        {
            int tc = ReadTouchCount();
            if (tc < 0) return false;   // undeterminable -> do not act
            return tc == 0;
        }

        private static void ClearToolbar()
        {
            try
            {
                Type tb = Refl.TPrefer("PortUI", "PortUI.ContextualActionToolbar");
                if (tb == null) return;
                MethodInfo cancel = Refl.M(tb, "Cancel");
                if (cancel != null) cancel.Invoke(null, new object[] { false });
            }
            catch { }
        }

        private static void ClearToolState()
        {
            try
            {
                Type mti = MobileTouchInput();
                if (mti != null)
                {
                    string[] fields = { "drawingTool", "blockedTool", "ready", "nativeTarget" };
                    for (int i = 0; i < fields.Length; i++)
                    {
                        FieldInfo fi = Refl.F(mti, fields[i]);
                        if (fi != null) fi.SetValue(null, false);
                    }
                }
            }
            catch { }
            ClearToolbar();
        }

        // ---------------------------------------------------------------- 1. watchdog

        /// <summary>
        /// Postfix on PortUI.TouchGestureEngine.Advance(long). If the engine is stuck in a
        /// non-Idle state for more than StuckMs with no finger down, cancel it so DragEnd/ToolCancel
        /// are emitted and state returns to Idle.
        /// </summary>
        internal static void Advance_Postfix(object __instance, long time)
        {
            if (!GuardEnabled) return;
            try
            {
                if (__instance == null) return;
                if (IsIdleState(__instance)) return;
                if (!NoFingersActive()) return;   // a finger may still be down: never cancel
                long lastMove = ReadLastMove(__instance);
                if (time - lastMove < StuckMs) return;
                MethodInfo cancel = Refl.M(Engine(), "Cancel");
                if (cancel == null) return;
                cancel.Invoke(__instance, null);
                Refl.Info("gesture watchdog: engine stuck > " + StuckMs + "ms -> Cancel()");
            }
            catch (Exception e) { Refl.Err("gesture watchdog: " + e.Message); }
        }

        /// <summary>
        /// Postfix on PortUI.MobileTouchInput.Process(bool). If drawingTool/blockedTool have been
        /// stuck for more than StuckMs (their ToolEnd was dropped), clear them and end the toolbar.
        /// </summary>
        internal static void Process_Postfix(bool enabled)
        {
            if (!GuardEnabled) return;
            try
            {
                WatchdogToolState();
                ColdStartReset();
            }
            catch (Exception e) { Refl.Err("touch watchdog: " + e.Message); }
        }

        private static void WatchdogToolState()
        {
            Type mti = MobileTouchInput();
            if (mti == null) return;
            FieldInfo drawing = Refl.F(mti, "drawingTool");
            FieldInfo blocked = Refl.F(mti, "blockedTool");
            if (drawing == null || blocked == null) return;
            bool drawingTool = (bool)drawing.GetValue(null);
            bool blockedTool = (bool)blocked.GetValue(null);
            if (!drawingTool && !blockedTool)
            {
                _toolSinceMs = -100000L;
                return;
            }
            long now = Environment.TickCount64;
            if (_toolSinceMs < 0)
            {
                _toolSinceMs = now;
                return;
            }
            if (now - _toolSinceMs <= StuckMs) return;
            if (!NoFingersActive()) return;   // a finger is still down: keep waiting, do not clear

            drawing.SetValue(null, false);
            blocked.SetValue(null, false);
            FieldInfo ready = Refl.F(mti, "ready");
            if (ready != null) ready.SetValue(null, false);
            ClearToolbar();
            _toolSinceMs = -100000L;
            Refl.Info("touch watchdog: stuck drawingTool/blockedTool > " + StuckMs + "ms with no finger -> cleared");
        }

        // ---------------------------------------------------------------- 2. cold start reset

        /// <summary>
        /// Detects the first frame after a new MapInterface appears (one-shot latch) and runs the
        /// equivalent of MapInterface.Notify_SwitchedMap's reset: clear Selector.dragBox, cancel
        /// the toolbar and reset tool state. The camera position is deliberately left untouched.
        /// </summary>
        private static void ColdStartReset()
        {
            object mapUI = Find.MapUI;
            if (mapUI == null)
            {
                _lastMapInterface = null;
                return;
            }
            if (ReferenceEquals(mapUI, _lastMapInterface)) return;
            _lastMapInterface = mapUI;

            ClearDragBox();
            ClearToolState();
            Refl.Info("cold start reset: new MapInterface -> drag box + tool state cleared");
        }

        private static void ClearDragBox()
        {
            try
            {
                object selector = Find.Selector;
                if (selector == null) return;
                FieldInfo dragBox = Refl.F(selector.GetType(), "dragBox");
                if (dragBox == null) return;
                object box = dragBox.GetValue(selector);
                if (box == null) return;
                FieldInfo active = Refl.F(box.GetType(), "active");
                if (active != null) active.SetValue(box, false);
            }
            catch { }
        }

        // ---------------------------------------------------------------- 3. pinch guard

        /// <summary>
        /// Prefix on PortUI.TouchGestureEngine.Move(float,float,long). Only installed-checked when
        /// PinchGuardEnabled. A gesture that would scale with fewer than two fingers (twoAt&lt;=0)
        /// while the engine is in a two-finger state (Two/Resume) is blocked. Single-finger
        /// Pan/Scroll/Drag/Tool are never blocked. Device verification pending: the managed layer
        /// does not currently consume scale for zoom (pinch-evidence.md), so this is a no-op on
        /// today's build until confirmed on hardware.
        /// </summary>
        internal static bool Move_Prefix(object __instance, float px, float py, long time)
        {
            if (!PinchGuardEnabled) return true;
            try
            {
                if (__instance == null) return true;
                if (ReadTwoAt(__instance) > 0) return true;   // two fingers registered
                object state = ReadState(__instance);
                if (state == null) return true;
                Type stateType = Engine().GetNestedType("State", BindingFlags.NonPublic);
                if (stateType == null) return true;
                FieldInfo two = stateType.GetField("Two", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                FieldInfo resume = stateType.GetField("Resume", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (two == null && resume == null) return true;
                object twoVal = two != null ? two.GetValue(null) : null;
                object resumeVal = resume != null ? resume.GetValue(null) : null;
                if ((twoVal != null && state.Equals(twoVal)) || (resumeVal != null && state.Equals(resumeVal)))
                {
                    Refl.Info("pinch guard: single-finger gesture in Two/Resume state blocked");
                    return false;
                }
                return true;
            }
            catch { return true; }
        }
    }
}
