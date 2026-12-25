using System;
using System.Collections;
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
    /// the whole batch, or a full queue replaces a tool terminal with ToolCancel. drawingTool/blockedTool and
    /// ContextualActionToolbar then never reset, the routing layer keeps synthesising a held left
    /// button, and Selector.dragBox never clears (its only normal reset is mouseUp) - so the
    /// selection rectangle recomputes from the fixed anchor every frame and "spreads" with the
    /// pointer.
    ///
    /// Four cooperating pieces:
    ///   1. Watchdog (default on) - after MobileTouchInput.Process, clear stuck tool state
    ///      only when the Enqueue prefix has seen a start followed by a terminal signal.
    ///   2. ColdStartReset (default on) - on the first frame after entering a new MapInterface,
    ///      clear Selector.dragBox, cancel the toolbar and reset tool state (one-shot latch, never
    ///      overwrites the camera position).
    ///   3. PinchGuard (default off, device-verification pending) - Prefix PortUI.TouchGestureEngine.Move:
    ///      only when enabled, block a gesture that would scale with fewer than two fingers
    ///      (twoAt&lt;=0). The managed layer does not currently consume scale for zoom (see
    ///      pinch-evidence.md), so this guard is installed only when the switch is on and is a
    ///      verified no-op on today's build until device confirmation.
    ///   4. Tool-end recovery (default off, independent switch) - distinguish release from
    ///      cancellation and leave a completed native release alone.
    ///
    /// Switch: Mod setting "guard" (default on, merges watchdog+coldstart) and "pinch" (default
    /// off). The file agenttouchfix.guard forces the master guard on.
    /// </summary>
    internal static class ColdStartGestureGuard
    {
        internal const string GuardFlagPath = "/data/data/com.ports1de.waylith/files/game/agenttouchfix.guard";

        // Only the startup files are fixed for this process. The settings can load late
        // and the player can change either switch without restarting.
        private static readonly bool GuardForced = File.Exists(GuardFlagPath);
        private static readonly bool ToolEndResetForced = File.Exists(ToolEndResetFlagPath);
        private static object _lastMapInterface;
        internal static bool GuardEnabled => GuardForced || TouchFixSettingsMod.GuardEnabled;

        internal static bool PinchGuardEnabled => TouchFixSettingsMod.PinchGuardEnabled;

        // Independent of the guard. Neither path dispatches a map command.
        internal const string ToolEndResetFlagPath =
            "/data/data/com.ports1de.waylith/files/game/agenttouchfix.toolendreset";

        internal static bool ToolEndResetEnabled => ToolEndResetForced || TouchFixSettingsMod.ToolEndResetEnabled;

        // ---------------------------------------------------------------- helpers

        internal static Type ResolveEngine()
        {
            Type t = Refl.TPrefer("PortUI", "Ports1de.TouchGestureEngine");
            if (!_engineLogged)
            {
                _engineLogged = true;
                if (t != null) Refl.Info("WTIO guard: engine resolved");
                else Refl.Warn("WTIO guard: engine NOT resolved");
            }
            return t;
        }

        internal static Type ResolveMobileInput()
        {
            Type t = Refl.TPrefer("PortUI", "PortUI.MobileTouchInput");
            if (!_mobileLogged)
            {
                _mobileLogged = true;
                if (t != null) Refl.Info("WTIO guard: mobile input resolved");
                else Refl.Warn("WTIO guard: mobile input NOT resolved");
            }
            return t;
        }

        private static Type Engine() => ResolveEngine();
        private static Type MobileInput() => ResolveMobileInput();
        private static bool _engineLogged;
        private static bool _mobileLogged;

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

        // ---------------------------------------------------------------- finger presence

        // This is a PortUI signal latch, not a physical finger count. 0.0.62's
        // UnityStubs reports touchCount == 0 even during a real hold.
        private enum GestureState { Unknown, Active, Released, Cancelled }
        private static GestureState _gesture;
        private static bool _observedStart;
        private static bool _pendingToolReset;

        private static bool NoFingersActive() => _observedStart &&
            (_gesture == GestureState.Released || _gesture == GestureState.Cancelled);

        private static void ForgetGesture()
        {
            _gesture = GestureState.Unknown;
            _observedStart = _pendingToolReset = false;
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
                Type mti = MobileInput();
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

        /// <summary>
        /// A start supersedes all earlier terminals in the batch. Without a new
        /// start a cancellation cannot be promoted to a release by a trailing End.
        /// </summary>
        internal static bool Enqueue_Prefix(int signal, float x, float y)
        {
            bool reset = ToolEndResetEnabled;
            if (!GuardEnabled && !reset)
            {
                ForgetGesture();
                return true;
            }
            try
            {
                switch (TouchSignals.Classify(signal))
                {
                    case TouchSignalKind.Cursor:
                    case TouchSignalKind.DragBegin:
                    case TouchSignalKind.ToolBegin:
                        _gesture = GestureState.Active;
                        _observedStart = true;
                        _pendingToolReset = false;
                        break;
                    case TouchSignalKind.ToolCancel:
                        _gesture = GestureState.Cancelled;
                        _pendingToolReset = reset;
                        break;
                    case TouchSignalKind.ToolEnd:
                        if (_gesture == GestureState.Cancelled) break;
                        _gesture = GestureState.Released;
                        _pendingToolReset = reset;
                        break;
                    case TouchSignalKind.Tap:
                    case TouchSignalKind.DoubleTap:
                    case TouchSignalKind.Context:
                    case TouchSignalKind.DragEnd:
                    case TouchSignalKind.Pause:
                    case TouchSignalKind.CyclePawn:
                        if (_gesture == GestureState.Active) _gesture = GestureState.Released;
                        break;
                }
            }
            catch { }
            return true;
        }

        // 0.0.62 returns true for BOTH an appended End and an overflow that
        // replaces the entire queue with one Cancel. Observe the result, not
        // a guessed capacity. Only an opt-in End needs this read.
        internal static void Enqueue_Postfix(int signal, bool __result)
        {
            if (!__result || !_pendingToolReset || _gesture != GestureState.Released
                || TouchSignals.Classify(signal) != TouchSignalKind.ToolEnd) return;
            try
            {
                object gate = QueueView.Gate;
                IList queue = QueueView.Commands;
                if (gate == null || queue == null) return;
                object command;
                lock (gate)
                {
                    if (queue.Count != 1) return;
                    command = queue[0];
                }
                // TouchCommand is a readonly struct. Reflect on our copy outside
                // the game's lock; don't re-arm a consumed or superseded signal.
                object kind = QueueView.Kind?.GetValue(command);
                if (kind != null && TouchSignals.Classify(Convert.ToInt32(kind)) == TouchSignalKind.ToolCancel
                    && _pendingToolReset && _gesture == GestureState.Released)
                    _gesture = GestureState.Cancelled;
            }
            catch (Exception error) { Refl.Err("tool queue observation: " + error.Message); }
        }

        // Both fields are static readonly in MobileTouchInput. Resolve them
        // lazily so normal input and guard-only sessions pay no lookup cost.
        private static class QueueView
        {
            private static readonly Type Input = MobileInput();
            internal static readonly object Gate = Refl.F(Input, "gate")?.GetValue(null);
            internal static readonly IList Commands = Refl.F(Input, "queue")?.GetValue(null) as IList;
            internal static readonly PropertyInfo Kind = Refl.Prop(Input?.Assembly.GetType("Ports1de.TouchCommand"), "Kind");
        }

        // Consume a terminal exactly once. Leave an active gesture latched
        // across frames. Map changes outrank any release from the previous map.
        internal static void Process_Postfix(bool enabled)
        {
            try
            {
                bool guard = GuardEnabled;
                bool reset = ToolEndResetEnabled;
                if (!guard && !reset) ForgetGesture();
                GestureState terminal = reset && _pendingToolReset ? _gesture : GestureState.Unknown;
                bool observed = NoFingersActive();
                if (_gesture != GestureState.Active) ForgetGesture();
                if (ColdStartReset(guard)) return;
                if (observed || terminal != GestureState.Unknown)
                    FinishTool(enabled, guard, terminal);
            }
            catch (Exception e) { Refl.Err("touch watchdog: " + e.Message); }
        }

        private static void FinishTool(bool enabled, bool guard, GestureState terminal)
        {
            Type mti = MobileInput();
            if (mti == null) return;
            FieldInfo drawing = Refl.F(mti, "drawingTool");
            FieldInfo blocked = Refl.F(mti, "blockedTool");
            if (drawing == null || blocked == null) return;
            bool drawingTool = (bool)drawing.GetValue(null);
            bool blockedTool = (bool)blocked.GetValue(null);
            if (terminal == GestureState.Unknown && !drawingTool && !(guard && blockedTool)) return;

            FieldInfo ready = Refl.F(mti, "ready");
            bool canEnd = terminal == GestureState.Released && enabled && !blockedTool && ready?.GetValue(null) is true
                && Refl.F(mti, "nativeTarget")?.GetValue(null) is false;
            if (drawingTool || blockedTool)
            {
                drawing.SetValue(null, false);
                blocked.SetValue(null, false);
                ready?.SetValue(null, false);
            }
            ClearDragBox();

            // Native End leaves Active true but sets released. Native Cancel
            // clears Active. Neither needs a second toolbar call from us.
            Type tb = Refl.TPrefer("PortUI", "PortUI.ContextualActionToolbar");
            if (Refl.Prop(tb, "Active")?.GetValue(null) is not true) return;
            if (terminal == GestureState.Released)
            {
                if (Refl.F(tb, "released")?.GetValue(null) is not false) return;
                if (canEnd) Refl.M(tb, "End")?.Invoke(null, null);
                else if (drawingTool || blockedTool) ClearToolbar();
            }
            else ClearToolbar();
        }

        // ---------------------------------------------------------------- 2. cold start reset

        /// <summary>
        /// Detects the first frame after a new MapInterface appears (one-shot latch) and runs the
        /// equivalent of MapInterface.Notify_SwitchedMap's reset: clear Selector.dragBox, cancel
        /// the toolbar and reset tool state. The camera position is deliberately left untouched.
        /// </summary>
        private static bool ColdStartReset(bool enabled)
        {
            object mapUI = Find.MapUI;
            if (mapUI == null)
            {
                _lastMapInterface = null;
                return false;
            }
            if (ReferenceEquals(mapUI, _lastMapInterface)) return false;
            _lastMapInterface = mapUI;
            // Observe map changes even while off: enabling mid-map is not a cold start.
            if (!enabled) return false;

            ForgetGesture();
            CancelGestureEngine();
            ReleaseMouseButtons();
            ClearDragBox();
            ClearToolState();
            Refl.Info("cold start reset: new MapInterface -> drag box + tool state cleared");
            return true;
        }

        /// <summary>Cancels the gesture engine instance (if it can be resolved) so a stuck
        /// engine returns to Idle. Reflection-only, fails soft.</summary>
        private static void CancelGestureEngine()
        {
            try
            {
                Type engineType = Engine();
                if (engineType == null) return;
                object engine = null;
                FieldInfo f = engineType.GetField("Instance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (f != null && engineType.IsAssignableFrom(f.FieldType)) engine = f.GetValue(null);
                if (engine == null)
                {
                    PropertyInfo p = engineType.GetProperty("Instance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    if (p != null) engine = p.GetValue(null, null);
                }
                if (engine == null) return;
                MethodInfo cancel = Refl.M(engineType, "Cancel");
                if (cancel == null) return;
                cancel.Invoke(engine, null);
            }
            catch { }
        }

        private static void ReleaseMouseButtons()
        {
            try { WindowBridgeReleasePatch.ResetMouseButtons(); }
            catch (Exception error) { Refl.Err("cold start mouse reset: " + error.Message); }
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
                if (active == null) return;
                active.SetValue(box, false);
                if (dragBox.FieldType.IsValueType) dragBox.SetValue(selector, box);   // write value types back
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
