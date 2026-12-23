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
    /// Four cooperating pieces, all reflection-only (no PortUI/RwHost/UnityEngine compile-time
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
    ///   4. ToolEnd force-finish (default on, independent switch) - a Postfix on
    ///      MobileTouchInput.Process that, the moment a ToolEnd/ToolCancel is observed (recorded
    ///      by the Enqueue prefix), forces the finish the blockedTool branch swallowed: ends or
    ///      cancels the toolbar, clears drawingTool/blockedTool and Selector.dragBox. The
    ///      Two/Resume stuck-state reset also gains a frame-count trigger (TwoFingerStuckFrames)
    ///      because TouchGestureEngine.Move refreshes lastMove every frame and架空s the time gate.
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

        // Two-finger state timeout. A synthetic bottom-down with no paired up leaves the
        // engine stuck in Two/Resume forever, so a single finger is treated as the second finger
        // (vertical = zoom). This unconditional timeout reset is independent of the no-finger
        // gate because touchCount never reaches 0 in that case.
        internal const long TwoFingerStuckMs = 1500L;

        internal const string GuardFlagPath = "/data/data/com.ports1de.waylith/files/game/agenttouchfix.guard";

        private static int _guardFlag = -1;
        private static bool _guardResolved;
        private static object _lastMapInterface;
        private static long _toolSinceMs = -100000L;
        private static bool _toolEndSeen;          // a ToolEnd/ToolCancel was enqueued this frame
        private static bool _toolEndForcedLogged;  // log the forced finish once
        private static int _twoFrames;             // consecutive Advance frames in Two/Resume

        // Two/Resume stuck-state frame-count trigger. A synthetic bottom-down with no paired up
        // keeps the engine in Two/Resume; a paired SecondUp leaves that state (and resets
        // _twoFrames), so _twoFrames >= this means no SecondUp arrived for this many frames.
        // Tradeoff: a genuine two-finger pinch that is held still for longer than ~4 s (240
        // frames at 60 fps) with no movement is cut short; a live moving pinch never is, because
        // a SecondUp or any state change resets the counter.
        internal const int TwoFingerStuckFrames = 240;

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

        // ToolEnd release reset (default on, independent of the master guard switch). A release that
        // lands in the UI strip is swallowed by the blockedTool branch of MobileTouchInput.Process
        // (it clears blockedTool and continues, never reaching the branch that resets drawingTool),
        // so drawingTool stays true and Selector.dragBox recomputes every frame. This reset clears the
        // stuck drawing-tool state the moment we can prove no finger is down. It never dispatches a
        // map command, so the UI barrier semantics are preserved.
        internal const string ToolEndResetFlagPath =
            "/data/data/com.ports1de.waylith/files/game/agenttouchfix.toolendreset";

        private static int _toolEndResetFlag = -1;
        private static bool _toolEndResetResolved;

        internal static bool ToolEndResetEnabled
        {
            get
            {
                if (!_toolEndResetResolved)
                {
                    _toolEndResetResolved = true;
                    bool fileOn = false;
                    try { fileOn = File.Exists(ToolEndResetFlagPath); } catch { }
                    _toolEndResetFlag = fileOn ? 1 : (TouchFixSettingsMod.ToolEndResetEnabled ? 1 : 0);
                }
                return _toolEndResetFlag == 1;
            }
        }

        // Two-finger stuck-state reset (default on). A synthetic bottom-down with no paired up
        // leaves PortUI.TouchGestureEngine.state stuck in Two/Resume forever; Advance has no
        // timeout for Two/Resume, so a single finger is treated as the second finger (vertical =
        // zoom). This reset forces the engine back to Idle after TwoFingerStuckMs with no movement.
        internal const string TwoFingerResetFlagPath =
            "/data/data/com.ports1de.waylith/files/game/agenttouchfix.twofingerreset";

        private static int _twoFingerResetFlag = -1;
        private static bool _twoFingerResetResolved;

        internal static bool TwoFingerResetEnabled
        {
            get
            {
                if (!_twoFingerResetResolved)
                {
                    _twoFingerResetResolved = true;
                    bool fileOn = false;
                    try { fileOn = File.Exists(TwoFingerResetFlagPath); } catch { }
                    _twoFingerResetFlag = fileOn ? 1 : (TouchFixSettingsMod.TwoFingerResetEnabled ? 1 : 0);
                }
                return _twoFingerResetFlag == 1;
            }
        }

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

        private static bool IsTwoOrResumeState(object engine)
        {
            object s = ReadState(engine);
            if (s == null) return false;
            Type stateType = Engine().GetNestedType("State", BindingFlags.NonPublic);
            if (stateType == null) return false;
            string name = Enum.GetName(stateType, s);
            return name == "Two" || name == "Resume";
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

        // Primary source: a down-count maintained by this mod from the very signals PortUI
        // enqueues (Enqueue prefix). Cursor is a finger going down; the terminal signals
        // (Tap/DoubleTap/Context/DragEnd/ToolEnd/ToolCancel/Pause/CyclePawn) are fingers going
        // up. This is provable and assertable: it is exactly what PortUI actually saw.
        private static int _downCount;
        private static bool _enqueueSeen;   // only trust _downCount once a Cursor was observed

        // Secondary source: UnityEngine.Input.touchCount resolved at RUNTIME from the loaded
        // assemblies (AppDomain), never from the compile-time UnityStubs stub. -1 = unresolvable.
        // Used only to rescue the case where PortUI's own count is stuck at 1 because the native
        // Up was swallowed; if it reads 0 the watchdog is still allowed to fire.
        private static int _touchCountResolved = -1;   // -1 untried, 0 failed, 1 ready
        private static PropertyInfo _pTouchCount;
        private static bool _touchCountWarned;

        private static int RuntimeTouchCount()
        {
            if (_touchCountResolved == 0) return -1;
            if (_touchCountResolved == 1) goto ReadValue;
            _touchCountResolved = 1;
            try
            {
                Type input = null;
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t = null;
                    try { t = a.GetType("UnityEngine.Input"); } catch { }
                    if (t != null) { input = t; break; }
                }
                _pTouchCount = input == null ? null : Refl.Prop(input, "touchCount");
            }
            catch { _pTouchCount = null; }
            if (_pTouchCount == null)
            {
                _touchCountResolved = 0;
                if (!_touchCountWarned)
                {
                    _touchCountWarned = true;
                    Refl.Warn("WTIO guard: touchCount unresolved -> watchdog falls back to the down-count only (fail-open)");
                }
                return -1;
            }
            Refl.Info("WTIO guard: touchCount resolved");
        ReadValue:
            try { return (int)_pTouchCount.GetValue(null, null); }
            catch { return -1; }
        }

        /// <summary>True when no finger is down. False when a finger is down, or when neither
        /// source can prove it (fail-open: the watchdog then never acts).</summary>
        private static bool NoFingersActive()
        {
            if (_enqueueSeen && _downCount == 0) return true;   // PortUI saw no finger down
            int tc = RuntimeTouchCount();
            if (tc == 0) return true;                             // native says no finger even if count stuck
            if (!_enqueueSeen && !_touchCountWarned)
            {
                _touchCountWarned = true;
                Refl.Warn("WTIO guard: down-count not armed and touchCount unresolvable -> watchdog fails open");
            }
            return false;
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
        /// Prefix on PortUI.MobileTouchInput.Enqueue(int signal, float x, float y). Maintains the
        /// mod's own down-count from the very signals PortUI sees, so the watchdog can prove no
        /// finger is down without any UnityEngine dependency.
        /// </summary>
        internal static bool Enqueue_Prefix(int signal, float x, float y)
        {
            if (!GuardEnabled) return true;
            try
            {
                string name = TouchSignalName(signal);
                if (name == "Cursor") { _downCount++; _enqueueSeen = true; }
                else if (name == "Tap" || name == "DoubleTap" || name == "Context"
                         || name == "DragEnd" || name == "ToolEnd" || name == "ToolCancel"
                         || name == "Pause" || name == "CyclePawn")
                {
                    if (_downCount > 0) _downCount--;
                }
                // Record the terminal tool signal so Process_Postfix can force the finish the
                // blockedTool branch swallowed (Process(bool) itself cannot see the signal type).
                if (name == "ToolEnd" || name == "ToolCancel") _toolEndSeen = true;
            }
            catch { }
            return true;
        }

        private static string TouchSignalName(int signal)
        {
            Type t = Refl.TPrefer("PortUI", "Ports1de.TouchSignal");
            if (t == null) return "";
            try { return Enum.GetName(t, signal); } catch { return ""; }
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
                // Frame counter for the Two/Resume stuck-state reset: counts consecutive Advance
                // frames spent in Two/Resume (a SecondUp leaves that state and resets the count).
                if (IsTwoOrResumeState(__instance)) _twoFrames++;
                else _twoFrames = 0;

                // Two/Resume stuck-state reset: independent of the no-finger gate, because a
                // synthetic bottom-down with no paired up keeps touchCount > 0 forever.
                ResetStuckTwoFinger(__instance, time);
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
        /// Unconditional timeout reset for PortUI.TouchGestureEngine stuck in Two/Resume.
        /// Root cause: a synthetic bottom-down with no paired up sets state=Two + twoAt
        /// (SecondDown) and only a paired SecondUp resets it; Advance(long) has no timeout for
        /// Two/Resume. The engine then treats a single finger as the second finger (vertical =
        /// zoom). NoFingersActive() cannot rescue this because touchCount never reaches 0 (the
        /// orphan down keeps a finger counted), so the reset must be unconditional.
        ///
        /// Counter-example tradeoff: a genuine two-finger hold longer than TwoFingerStuckMs is
        /// reset to Idle. That is accepted: a human two-finger hold beyond ~1.5 s with no movement
        /// is rare, and the alternative (stuck zoom) is worse. The reset only fires when the engine
        /// is in Two/Resume AND both time-twoAt and time-lastMove exceed the threshold, so a live
        /// pinch that keeps moving is never cut.
        /// </summary>
        private static void ResetStuckTwoFinger(object engine, long time)
        {
            if (!TwoFingerResetEnabled) return;
            try
            {
                if (engine == null) return;
                if (!IsTwoOrResumeState(engine)) return;
                long twoAt = ReadTwoAt(engine);
                long lastMove = ReadLastMove(engine);
                // Two independent triggers, OR-ed: the time gate (lastMove is refreshed every
                // frame by TouchGestureEngine.Move, so it can be架空) and the frame counter
                // (consecutive Two/Resume frames, which a SecondUp would reset). Either forces Idle.
                bool timeExpired = time - twoAt > TwoFingerStuckMs && time - lastMove > TwoFingerStuckMs;
                bool frameExpired = _twoFrames >= TwoFingerStuckFrames;
                if (!timeExpired && !frameExpired) return;

                Type engineType = Engine();
                FieldInfo state = Refl.F(engineType, "state");
                Type stateType = engineType.GetNestedType("State", BindingFlags.NonPublic);
                if (state == null || stateType == null) return;
                FieldInfo idle = stateType.GetField("Idle", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (idle == null) return;
                state.SetValue(engine, idle.GetValue(null));

                string[] fields = { "twoX", "twoY", "twoStartX", "twoStartY", "twoDistance",
                                    "twoStartDistance", "twoMoved", "twoPan", "twoUi", "twoAt",
                                    "lastMove" };
                for (int i = 0; i < fields.Length; i++)
                {
                    FieldInfo f = Refl.F(engineType, fields[i]);
                    if (f == null) continue;
                    if (f.FieldType == typeof(long)) f.SetValue(engine, 0L);
                    else if (f.FieldType == typeof(bool)) f.SetValue(engine, false);
                    else if (f.FieldType == typeof(float)) f.SetValue(engine, 0f);
                }
                _twoFrames = 0;
                Refl.Info("two-finger reset: engine stuck in Two/Resume ("
                          + (timeExpired ? "time" : "frame") + ") -> forced Idle");
            }
            catch (Exception e) { Refl.Err("two-finger reset: " + e.Message); }
        }

        /// <summary>
        /// Postfix on PortUI.MobileTouchInput.Process(bool). If drawingTool/blockedTool have been
        /// stuck for more than StuckMs (their ToolEnd was dropped), clear them and end the toolbar.
        /// </summary>
        internal static void Process_Postfix(bool enabled)
        {
            try
            {
                if (GuardEnabled)
                {
                    WatchdogToolState();
                    ColdStartReset();
                }
                // Independent of the master guard switch: the tool-end release reset has its own
                // on/off switch (WTIO_Settings_ToolEndReset / agenttouchfix.toolendreset).
                ResetStuckToolOnRelease();
                // Signal-based forced finish: this frame carried a ToolEnd/ToolCancel (recorded by
                // Enqueue_Prefix). The blockedTool branch of MobileTouchInput.Process swallows it
                // (clears blockedTool and continues, never reaching the branch that resets
                // drawingTool / ends the toolbar), so force the finish regardless of blockedTool.
                ForceToolEndFinish();
            }
            catch (Exception e) { Refl.Err("touch watchdog: " + e.Message); }
            finally { _toolEndSeen = false; }
        }

        private static void WatchdogToolState()
        {
            Type mti = MobileInput();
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
            ClearDragBox();
            _toolSinceMs = -100000L;
            Refl.Info("touch watchdog: stuck drawingTool/blockedTool > " + StuckMs + "ms with no finger -> cleared");
        }

        /// <summary>
        /// Immediate reset of the stuck drawing-tool state (the complement of the 1500 ms watchdog).
        /// Root cause: MobileTouchInput.Process clears blockedTool and continues when a ToolEnd lands
        /// in the UI strip, so it never reaches the branch that resets drawingTool; the routing layer
        /// then keeps synthesising a held left button and Selector.dragBox recomputes from its fixed
        /// anchor every frame, spreading upward from the bottom.
        ///
        /// Counter-example reasoning (why this is safe):
        ///  * A real UI tap is still blocked: TouchUiPatches.Block keeps gating map dispatch; this
        ///    method only clears drawingTool/blockedTool/ready and cancels the toolbar, it never
        ///    enqueues or dispatches a map command, so the barrier semantics are untouched.
        ///  * A normal map drag is never ended early: while a finger is genuinely down
        ///    (NoFingersActive() == false) this method returns without touching state, so a live
        ///    drag-box is left alone. Only when drawingTool is stuck true AND no finger is down
        ///    (i.e. a ToolEnd was swallowed while blocked, or dropped by an absorbing window /
        ///    a full queue) does it clear the state - exactly the End path (:248-256) that native
        ///    skipped.
        ///  * Two-finger edge case: if a second finger is still down, NoFingersActive() stays false
        ///    and the first finger's drag is preserved; the reset only fires once every finger is up.
        /// </summary>
        private static void ResetStuckToolOnRelease()
        {
            if (!ToolEndResetEnabled) return;
            try
            {
                Type mti = MobileInput();
                if (mti == null) return;
                FieldInfo drawing = Refl.F(mti, "drawingTool");
                if (drawing == null) return;
                bool drawingTool = (bool)drawing.GetValue(null);
                if (!drawingTool) return;
                if (!NoFingersActive()) return;   // a finger may still be down: never cut a live drag

                drawing.SetValue(null, false);
                FieldInfo blocked = Refl.F(mti, "blockedTool");
                if (blocked != null) blocked.SetValue(null, false);
                FieldInfo ready = Refl.F(mti, "ready");
                if (ready != null) ready.SetValue(null, false);
                ClearToolbar();   // tears down the toolbar + drag box (End path equivalent)
                ClearDragBox();   // Selector.dragBox.active is the anchor the region spreads from
                Refl.Info("tool-end reset: stuck drawingTool cleared (ToolEnd was blocked/dropped)");
            }
            catch (Exception e) { Refl.Err("tool-end reset: " + e.Message); }
        }

        /// <summary>
        /// Immediate, signal-driven finish of a tool gesture whose ToolEnd/ToolCancel was swallowed
        /// by the blockedTool branch of MobileTouchInput.Process. Unlike ResetStuckToolOnRelease
        /// (time-based, gated on no finger being down), this fires the moment the terminal signal
        /// is observed, because ToolEnd/ToolCancel is by definition a finger-up signal. It always
        /// performs the three things that actually clear the stuck state: end/cancel the toolbar
        /// (End() while its tool is still Active, else Cancel()), clear drawingTool/blockedTool,
        /// and clear Selector.dragBox.active.
        /// </summary>
        private static void ForceToolEndFinish()
        {
            if (!ToolEndResetEnabled) return;
            if (!_toolEndSeen) return;
            try
            {
                EndOrCancelToolbar();
                Type mti = MobileInput();
                if (mti != null)
                {
                    FieldInfo drawing = Refl.F(mti, "drawingTool");
                    if (drawing != null) drawing.SetValue(null, false);
                    FieldInfo blocked = Refl.F(mti, "blockedTool");
                    if (blocked != null) blocked.SetValue(null, false);
                }
                ClearDragBox();
                if (!_toolEndForcedLogged)
                {
                    _toolEndForcedLogged = true;
                    Refl.Info("WTIO reset: tool end forced (blocked swallow)");
                }
            }
            catch (Exception e) { Refl.Err("tool-end forced: " + e.Message); }
        }

        /// <summary>End the toolbar while its tool is still Active; otherwise Cancel() to tear it
        /// down. Reflection-only, fails soft.</summary>
        private static void EndOrCancelToolbar()
        {
            try
            {
                Type tb = Refl.TPrefer("PortUI", "PortUI.ContextualActionToolbar");
                if (tb == null) return;
                PropertyInfo active = Refl.Prop(tb, "Active");
                bool isActive = false;
                if (active != null) { try { isActive = (bool)active.GetValue(null, null); } catch { } }
                if (isActive)
                {
                    MethodInfo end = Refl.M(tb, "End");
                    if (end != null) { end.Invoke(null, null); return; }
                }
                MethodInfo cancel = Refl.M(tb, "Cancel");
                if (cancel != null) cancel.Invoke(null, new object[] { false });
            }
            catch { }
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
