using System;
using System.Reflection;
using HarmonyLib;

namespace AgentTouchFix
{
    /// <summary>
    /// v9: files/game/agenttouchfix.tips decides what happens to tooltips under a finger.
    ///
    ///   park     (default) - on the legacy RwHost chain, push the virtual cursor off screen
    ///                        after the last finger leaves. On 0.0.47 semantic touch, cursor
    ///                        movement is disabled because it breaks menu placement and can turn
    ///                        a held pointer into an off-screen drag-box origin.
    ///   suppress           - only the TipRegion suppression (no cursor movement).
    ///   off                - no suppression at all; the TipRegion prefix is installed but returns
    ///                        immediately (pass-through).
    ///
    /// Read once from Bootstrap, before the first Repaint can register a tip.
    /// </summary>
    internal static class TipMode
    {
        internal const int Off = 0;
        internal const int Suppress = 1;
        internal const int Park = 2;

        /// <summary>Same folder as agenttouchfix.log / agenttouchfix.diag / agenttouchfix.snap.</summary>
        internal const string ModePath = "/data/data/com.ports1de.waylith/files/game/agenttouchfix.tips";

        private static int _mode = -1;          // -1 = not read yet

        internal static int Mode
        {
            get { return _mode < 0 ? Park : _mode; }
        }

        internal static string ModeName(int m)
        {
            return m == Off ? "off" : (m == Suppress ? "suppress" : "park");
        }

        private static string Short(string s)
        {
            if (s == null) return "";
            s = s.Trim();
            return s.Length <= 20 ? s : s.Substring(0, 20) + "...";
        }

        internal static void ReadMode()
        {
            string raw = null;
            try
            {
                if (System.IO.File.Exists(ModePath)) raw = System.IO.File.ReadAllText(ModePath);
            }
            catch (Exception e)
            {
                Refl.Warn("tips switch unreadable (" + ModePath + "): " + e.Message);
            }

            string s = raw == null ? "" : raw.Trim().ToLowerInvariant();
            int m = Park;
            if (s.StartsWith("park")) m = Park;
            else if (s.StartsWith("suppress")) m = Suppress;
            else if (s.StartsWith("off")) m = Off;
            else if (s.Length > 0) Refl.Warn("tips switch '" + Short(s) + "' not understood (park/suppress/off) - using park");

            _mode = m;
            Refl.Info("tips mode=" + ModeName(m)
                + (raw == null ? " (no " + ModePath + ", default park)" : " (" + ModePath + " = '" + Short(s) + "')"));
        }
    }

    /// <summary>
    /// v6/v9: the touch pointer ends up parked wherever the last tap landed (the port's
    /// TouchControls.Translate calls Click(), which pushes the cursor position and never moves it
    /// away), so Verse.TooltipHandler's gate `Mouse.IsOver(rect)` stays true and every widget under
    /// that point keeps re-registering its tip.
    ///
    /// v9 replaces the old "cursor has been sitting still for 300 ms" inference with what the touch
    /// layer actually reports:
    ///
    ///   * no touch event for TouchModeMs        -> not a touch, nothing is suppressed (desktop)
    ///   * movement (drag/pan/scroll/tool)       -> remains suppressed; never mistaken for a hold
    ///   * stationary finger held HoldMs+        -> allowed: the user asked for the description
    ///   * released after such a hold            -> allowed for PostAllowMs, so it does not blink
    ///   * SuppressMs after the last up/cancel   -> suppressed
    ///   * afterwards, while the cursor has not moved since the previous sample -> still parked,
    ///     still suppressed (this is a movement test, not a dwell-time threshold)
    ///
    /// A suppressed call returns false from the Harmony prefix and does *nothing* else: no
    /// Event.current.Use(), no GUI state change. Exceptions fail open (tip shown) and go to the log.
    /// </summary>
    internal static class TouchActivity
    {
        // No touch event this recent means "the finger is not the input device right now".
        internal const long TouchModeMs = 2000L;
        // Every tap hides tooltips for at least this long after the finger leaves the screen ...
        internal const long SuppressMs = 2000L;
        // ... and a hold this long explicitly re-enables them ...
        internal const long HoldMs = 500L;
        // ... which then stays enabled this long after the release, so the tip does not blink.
        internal const long PostAllowMs = 800L;

        // Verdict() results. Suppress is the only one the prefix acts on; the rest are counters.
        internal const int VerdictSuppress = 0;
        internal const int VerdictHold = 1;
        internal const int VerdictMouse = 2;
        internal const int VerdictIdle = 3;

        private static long _lastEventMs = -100000L;
        private static long _lastTapMs = -100000L;
        private static long _downMs = -100000L;
        private static long _releaseMs = -100000L;
        private static bool _down;
        private static bool _releasedAfterHold;
        private static bool _moved;
        private static readonly bool[] _signalObserved = new bool[32];

        private static long Now()
        {
            try { return Environment.TickCount64; }
            catch { return 0L; }
        }

        private static void Begin(long now)
        {
            _down = true;
            _downMs = now;
            _releasedAfterHold = false;
            _moved = false;
        }

        private static void MarkMotion(long now)
        {
            if (!_down) { _down = true; _downMs = now; _releasedAfterHold = false; }
            _moved = true;
            _lastEventMs = now;
        }

        private static void End(long now)
        {
            if (_down) _releasedAfterHold = !_moved && now - _downMs >= HoldMs;
            _down = false;
            _moved = false;
            _releaseMs = now;
            _lastTapMs = now;
        }

        /// <summary>
        /// Legacy RwHost chain: fed from RwHost.TouchControls.OnTouch and
        /// RwHost.ClassicTouchControls.OnTouch with an Android MotionEvent.
        /// </summary>
        internal static void Note(object motionEvent)
        {
            if (motionEvent == null) return;
            try
            {
                int action = Motion.ActionMasked(motionEvent);
                long now = Now();
                _lastEventMs = now;
                if (action == 0) Begin(now);
                else if (action == 1 || action == 3) End(now);
                else if (action == 2 || action == 5 || action == 6)
                {
                    MarkMotion(now);
                    if (action == 6) _lastTapMs = now;   // a finger left; another is still down
                }
            }
            catch { }
        }

        /// <summary>
        /// 0.0.47: PortUI.MobileTouchInput.Enqueue receives a Ports1de.TouchSignal, not an Android
        /// action code. TouchSignals resolves names to the live enum values; down/up timing is
        /// inferred only from signals whose semantics are unambiguous.
        /// </summary>
        internal static void NoteSignal(int signal)
        {
            TouchSignalKind kind = TouchSignals.Classify(signal);
            if (kind == TouchSignalKind.Unknown) return;

            int key = (int)kind;
            if ((uint)key < (uint)_signalObserved.Length && !_signalObserved[key])
            {
                _signalObserved[key] = true;
                Refl.Info("TouchSignal observed: " + kind);
            }

            long now = Now();
            _lastEventMs = now;
            switch (kind)
            {
                case TouchSignalKind.Cursor:
                    Begin(now);
                    break;
                case TouchSignalKind.DragBegin:
                case TouchSignalKind.DragMove:
                case TouchSignalKind.Pan:
                case TouchSignalKind.Scroll:
                case TouchSignalKind.ToolBegin:
                case TouchSignalKind.ToolMove:
                    MarkMotion(now);
                    break;
                case TouchSignalKind.Tap:
                case TouchSignalKind.DoubleTap:
                case TouchSignalKind.Context:
                case TouchSignalKind.DragEnd:
                case TouchSignalKind.ToolEnd:
                case TouchSignalKind.ToolCancel:
                case TouchSignalKind.Wheel:
                case TouchSignalKind.Pause:
                case TouchSignalKind.CyclePawn:
                    End(now);
                    break;
                default:
                    break;
            }
        }

        /// <summary>True while a stationary finger has been down for at least HoldMs.</summary>
        internal static bool Holding()
        {
            return _down && !_moved && Now() - _downMs >= HoldMs;
        }

        /// <summary>Decide what to do with the tip that is asking to be registered right now.</summary>
        internal static int Verdict()
        {
            int mode = TipMode.Mode;
            if (mode == TipMode.Off) return VerdictIdle;      // pass-through, nothing installed matters

            long now = Now();

            // Fast path, and the one that matters on desktop: no touch for 2 s.
            if (now - _lastEventMs > TouchModeMs) return VerdictMouse;

            // Finger still down: the description is allowed once the hold is deliberate.
            if (_down) return (!_moved && now - _downMs >= HoldMs) ? VerdictHold : VerdictSuppress;

            // Just released after a deliberate hold: keep it on screen for a moment.
            if (_releasedAfterHold && now - _releaseMs < PostAllowMs) return VerdictHold;

            if (now - _lastTapMs < SuppressMs) return VerdictSuppress;

            // Past the window: the tip comes back as soon as the pointer is not sitting where the
            // touch left it. A real mouse that moves ends the suppression immediately.
            return CursorStill() ? VerdictSuppress : VerdictIdle;
        }

        // ---------------------------------------------------------------- cursor movement

        private static bool _mouseResolved;
        private static PropertyInfo _pInputMousePos; // UnityEngine.InputSystem.Mouse.position
        private static MethodInfo _mReadMousePos;    // Vector2Control.ReadValue()
        private static PropertyInfo _pMousePos;      // legacy UnityEngine.Input.mousePosition (Vector2)
        private static PropertyInfo _pFrameCount;    // UnityEngine.Time.frameCount
        private static bool _mouseWarned;

        private static bool _haveSample;
        private static float _lastMx, _lastMy;

        private static int _sampleFrame = int.MinValue;
        private static long _sampleMs = -100000L;
        private static bool _still = true;

        private static void ResolveInput()
        {
            if (_mouseResolved) return;
            _mouseResolved = true;

            try
            {
                Type inputMouse = Refl.T("UnityEngine.InputSystem.Mouse");
                if (inputMouse != null)
                {
                    _pInputMousePos = Refl.Prop(inputMouse, "position");
                    if (_pInputMousePos != null)
                    {
                        MethodInfo read = _pInputMousePos.PropertyType.GetMethod(
                            "ReadValue",
                            BindingFlags.Public | BindingFlags.Instance,
                            null,
                            Type.EmptyTypes,
                            null);
                        if (read != null && read.ReturnType.FullName == "UnityEngine.Vector2")
                            _mReadMousePos = read;
                        else
                            _pInputMousePos = null;
                    }
                }
            }
            catch (Exception e) { Refl.Warn("InputSystem mouse position resolve failed: " + e.Message); }

            if (_pInputMousePos == null)
            {
                Type input = Refl.T("UnityEngine.Input");
                if (input != null) _pMousePos = Refl.Prop(input, "mousePosition");
            }

            Type time = Refl.T("UnityEngine.Time");
            if (time != null) _pFrameCount = Refl.Prop(time, "frameCount");

            if (_pInputMousePos == null && _pMousePos == null)
                Refl.Warn("mouse position API not found - cursor movement test disabled (fixed 2 s window only)");
        }

        private static bool ReadXY(object value, out float x, out float y)
        {
            x = 0f;
            y = 0f;
            if (value == null) return false;
            try
            {
                Type t = value.GetType();
                FieldInfo fx = t.GetField("x", BindingFlags.Public | BindingFlags.Instance);
                FieldInfo fy = t.GetField("y", BindingFlags.Public | BindingFlags.Instance);
                if (fx == null || fy == null) return false;
                x = Convert.ToSingle(fx.GetValue(value));
                y = Convert.ToSingle(fy.GetValue(value));
                return true;
            }
            catch { return false; }
        }

        private static bool ReadCursorPosition(out float x, out float y)
        {
            x = 0f;
            y = 0f;
            if (_pInputMousePos != null)
            {
                try
                {
                    object control = _pInputMousePos.GetValue(null, null);
                    object value = control == null ? null : _mReadMousePos.Invoke(control, null);
                    if (ReadXY(value, out x, out y)) return true;
                }
                catch { }
            }
            if (_pMousePos != null)
            {
                try { return ReadXY(_pMousePos.GetValue(null, null), out x, out y); }
                catch { }
            }
            return false;
        }

        /// <summary>
        /// Has the pointer moved since the previous sample? Cached per frame (or per 50 ms when
        /// Time.frameCount is unavailable): TipRegion is called for dozens of widgets per Repaint.
        /// "Still" is the definition of parked - no dwell threshold is involved.
        /// </summary>
        private static bool CursorStill()
        {
            ResolveInput();
            if (_pInputMousePos == null && _pMousePos == null) return true;

            int frame = int.MinValue;
            try { if (_pFrameCount != null) frame = Convert.ToInt32(_pFrameCount.GetValue(null, null)); }
            catch { }

            long now = Now();
            if (frame != int.MinValue)
            {
                if (frame == _sampleFrame) return _still;
                _sampleFrame = frame;
            }
            else
            {
                if (now - _sampleMs < 50L) return _still;
                _sampleMs = now;
            }

            try
            {
                float mx, my;
                if (!ReadCursorPosition(out mx, out my)) { _still = true; return true; }

                bool first = !_haveSample;
                _haveSample = true;
                _still = first || (Math.Abs(mx - _lastMx) <= 1f && Math.Abs(my - _lastMy) <= 1f);
                _lastMx = mx;
                _lastMy = my;
                return _still;
            }
            catch (Exception e)
            {
                if (!_mouseWarned) { _mouseWarned = true; Refl.Warn("mousePosition read failed: " + e.Message); }
                _still = true;
                return true;
            }
        }

        // ---------------------------------------------------------------- bookkeeping

        private static long _suppressed, _allowedHold, _allowedMouse, _allowedIdle;
        private static long _lastReportMs = -100000L;

        /// <summary>Count one decision and emit the (rate limited) tips line.</summary>
        internal static void Count(int verdict)
        {
            if (!Refl.LoggingEnabled) return;
            switch (verdict)
            {
                case VerdictSuppress: _suppressed++; break;
                case VerdictHold: _allowedHold++; break;
                case VerdictMouse: _allowedMouse++; break;
                default: _allowedIdle++; break;
            }

            long now = Now();
            if (_lastReportMs > 0 && now - _lastReportMs < 10000L) return;   // one line per 10 s at most
            _lastReportMs = now < 0 ? 1 : now;

            Refl.Info("tips mode=" + TipMode.ModeName(TipMode.Mode)
                + " suppressed=" + _suppressed
                + " allowed=hold/real-mouse hold=" + _allowedHold
                + " real-mouse=" + _allowedMouse
                + " idle=" + _allowedIdle
                + (CursorPark.Parks > 0 ? " parked=" + CursorPark.Parks : ""));
        }
    }

    /// <summary>
    /// Legacy RwHost cursor parking. Older hosts leave the virtual cursor on the last touch and
    /// need QueueMouseMove(-1,-1) or Native.glfwAndroidPushCursorPos to clear hover state.
    /// Waylith 0.0.47 uses semantic TouchSignals; TooltipHandler is suppressed directly and this
    /// legacy cursor movement is not used, avoiding bottom-left menus and phantom drag boxes.
    ///
    /// Resolved by reflection so the legacy backend remains soft when RwHost is absent.
    /// </summary>
    internal static class CursorPark
    {
        private static bool _resolved;
        private static MethodInfo _mInputMove; // UnityEngine.InputSystem.InputSystem.QueueMouseMove(Vector2)
        private static Type _tVector2;
        private static FieldInfo _fVectorX, _fVectorY;
        private static MethodInfo _mLegacyPush; // RwHost.Native.glfwAndroidPushCursorPos(...)
        private static Type _tParam0, _tParam1;
        private static string _backend = "unavailable";
        private static bool _warned;

        private static PropertyInfo _pFrameCount;
        private static bool _frameResolved;

        private static int _lastFrame = int.MinValue;
        private static long _parks;
        private static long _lastLogMs = -100000L;

        internal static long Parks { get { return _parks; } }

        private static bool Resolve()
        {
            if (_resolved) return _mInputMove != null || _mLegacyPush != null;
            _resolved = true;

            try
            {
                Type inputSystem = Refl.TPrefer("UnityStubs", "UnityEngine.InputSystem.InputSystem");
                if (inputSystem == null) inputSystem = Refl.T("UnityEngine.InputSystem.InputSystem");
                if (inputSystem != null)
                {
                    MethodInfo move = InputReleasePatches.FindMethod(inputSystem, "QueueMouseMove", 1);
                    if (move != null)
                    {
                        Type parameter = move.GetParameters()[0].ParameterType;
                        if (parameter.FullName == "UnityEngine.Vector2")
                        {
                            _mInputMove = move;
                            _tVector2 = parameter;
                            _fVectorX = parameter.GetField("x", BindingFlags.Public | BindingFlags.Instance);
                            _fVectorY = parameter.GetField("y", BindingFlags.Public | BindingFlags.Instance);
                            _backend = "UnityEngine.InputSystem.InputSystem.QueueMouseMove";
                        }
                    }
                }
            }
            catch (Exception e) { Refl.Warn("InputSystem cursor backend resolve failed: " + e.Message); }

            if (_mInputMove == null)
            {
                try
                {
                    Type native = Refl.TPrefer("RwHost", "RwHost.Native");
                    if (native != null) _mLegacyPush = InputReleasePatches.FindMethod(native, "glfwAndroidPushCursorPos", 2);
                    if (_mLegacyPush != null)
                    {
                        ParameterInfo[] ps = _mLegacyPush.GetParameters();
                        _tParam0 = ps[0].ParameterType;
                        _tParam1 = ps[1].ParameterType;
                        _backend = "legacy RwHost.Native.glfwAndroidPushCursorPos";
                    }
                }
                catch (Exception e) { Refl.Warn("legacy cursor backend resolve failed: " + e.Message); }
            }

            if (_mInputMove != null || _mLegacyPush != null)
                Refl.Info("cursor park backend: " + _backend);
            else
                Refl.Warn("cursor park backend unavailable - tips mode=park falls back to suppression only");
            return _mInputMove != null || _mLegacyPush != null;
        }

        private static int Frame()
        {
            if (!_frameResolved)
            {
                _frameResolved = true;
                Type t = Refl.T("UnityEngine.Time");
                if (t != null) _pFrameCount = Refl.Prop(t, "frameCount");
            }
            if (_pFrameCount != null)
            {
                try { return (int)_pFrameCount.GetValue(null, null); }
                catch { _pFrameCount = null; }
            }
            return Environment.TickCount / 16;
        }

        private static object Conv(double v, Type t)
        {
            if (t == null || t == typeof(double)) return v;
            try { return Convert.ChangeType(v, t); }
            catch { return v; }
        }

        private static object MakeVector(float x, float y)
        {
            try { return Activator.CreateInstance(_tVector2, new object[] { x, y }); }
            catch { }

            object value = Activator.CreateInstance(_tVector2);
            if (_fVectorX != null) _fVectorX.SetValue(value, x);
            if (_fVectorY != null) _fVectorY.SetValue(value, y);
            return value;
        }

        private static void PushPark()
        {
            if (_mInputMove != null)
            {
                _mInputMove.Invoke(null, new object[] { MakeVector(-1f, -1f) });
                return;
            }
            _mLegacyPush.Invoke(null, new object[] { Conv(-1.0, _tParam0), Conv(-1.0, _tParam1) });
        }

        private static void ParkOnce(string reason)
        {
            if (!TouchFixSettingsMod.TooltipFixEnabled) return;
            if (TipMode.Mode != TipMode.Park) return;

            try
            {
                int frame = Frame();
                if (frame == _lastFrame) return;      // one push per frame at most
                if (!Resolve()) return;
                _lastFrame = frame;

                PushPark();
                if (Refl.LoggingEnabled)
                {
                    _parks++;
                    long now = Environment.TickCount64;
                    if (now - _lastLogMs >= 10000L)
                    {
                        _lastLogMs = now;
                        Refl.Info("tips mode=park parked=" + _parks + " (" + _backend + "; " + reason + ")");
                    }
                }
            }
            catch (Exception e)
            {
                if (!_warned) { _warned = true; Refl.Warn("cursor park failed (falling back to suppression only): " + e.Message); }
            }
        }

        /// <summary>
        /// Legacy RwHost chain: called after the original OnTouch handler pushed the click.
        /// </summary>
        internal static void OnGestureEvent(object motionEvent)
        {
            if (motionEvent == null) return;

            try
            {
                int action = Motion.ActionMasked(motionEvent);
                // ACTION_CANCEL, or ACTION_UP with no other finger left. For ACTION_UP the event's
                // PointerCount still includes the lifting pointer, so "last finger" is <= 1.
                bool lastUp = action == 3 || (action == 1 && Motion.PointerCount(motionEvent) <= 1);
                if (lastUp) ParkOnce("last finger went up");
            }
            catch (Exception e)
            {
                if (!_warned) { _warned = true; Refl.Warn("cursor park failed (falling back to suppression only): " + e.Message); }
            }
        }
    }

    /// <summary>Harmony layer for the touch tooltip suppression.</summary>
    internal static class TooltipPatches
    {
        /// <summary>
        /// Shared prefix for every TooltipHandler.TipRegion / TipRegionByKey overload.
        /// No parameters on purpose: the overloads differ in their signatures (Rect+TipSignal,
        /// Rect+Func&lt;string&gt;+int, Rect+string+NamedArgument...), and a parameterless prefix binds
        /// to all of them. Returns false to skip *only* the registration - Event.current is never
        /// touched, so the surrounding GUI keeps working. With tips=off it is a pass-through.
        /// </summary>
        internal static bool Suppress_Prefix()
        {
            if (!TouchFixSettingsMod.TooltipFixEnabled) return true;
            try
            {
                if (TipMode.Mode == TipMode.Off) return true;
                int verdict = TouchActivity.Verdict();
                TouchActivity.Count(verdict);
                return verdict != TouchActivity.VerdictSuppress;
            }
            catch (Exception e)
            {
                Refl.Err("tooltip prefix: " + e.Message);
                return true;    // fail open: a tooltip is better than a broken UI
            }
        }

        /// <summary>
        /// 0.0.47 touch entry is PortUI.MobileTouchInput.Enqueue(int signal, ...). Read the boxed
        /// signal and translate it by enum name; legacy MotionEvent objects are still accepted.
        /// </summary>
        internal static bool Touch_Prefix(object[] __args)
        {
            try
            {
                if (__args == null || __args.Length == 0) return true;
                object a = __args[0];
                if (a is int)
                {
                    int signal = (int)a;
                    float x = 0f, y = 0f;
                    try
                    {
                        if (__args.Length > 1 && __args[1] != null) x = Convert.ToSingle(__args[1]);
                        if (__args.Length > 2 && __args[2] != null) y = Convert.ToSingle(__args[2]);
                    }
                    catch { }
                    TouchUiPatches.ObserveQueuedTouch(signal, x, y);
                    TouchActivity.NoteSignal(signal);
                }
                else if (a != null) TouchActivity.Note(a);   // legacy MotionEvent path
            }
            catch (Exception e) { Refl.Err("touch stamp prefix: " + e.Message); }
            return true;
        }

        /// <summary>
        /// Legacy RwHost builds park after the final MotionEvent up/cancel. On 0.0.47 the semantic
        /// TouchSignal path relies on TooltipHandler suppression and never moves the virtual cursor
        /// off screen; doing so can turn a held pointer into an off-screen drag-box origin and moves
        /// native FloatMenus into the bottom-left corner.
        /// </summary>
        internal static void Touch_Postfix(object[] __args)
        {
            try
            {
                if (__args == null || __args.Length == 0) return;
                object a = __args[0];
                if (!(a is int)) CursorPark.OnGestureEvent(a);
            }
            catch (Exception e) { Refl.Err("touch park postfix: " + e.Message); }
        }

        /// <summary>
        /// Patch every TipRegion / TipRegionByKey overload on Verse.TooltipHandler. The patches are
        /// installed in every non-off mode; with tips=off the prefix is a pass-through.
        /// </summary>
        internal static void Install()
        {
            Type t = Refl.TPrefer("Assembly-CSharp", "Verse.TooltipHandler");
            if (t == null)
            {
                Refl.Warn("Verse.TooltipHandler not found - tooltips not suppressed");
                return;
            }

            MethodInfo prefix = null;
            try { prefix = typeof(TooltipPatches).GetMethod("Suppress_Prefix", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static); }
            catch { }
            if (prefix == null)
            {
                Refl.Warn("tooltip prefix method missing - tooltips not suppressed");
                return;
            }

            int ok = 0, failed = 0;
            MethodInfo[] all;
            try { all = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static); }
            catch (Exception e) { Refl.Err("tooltip: cannot enumerate TooltipHandler: " + e.Message); return; }

            for (int i = 0; i < all.Length; i++)
            {
                MethodInfo m = all[i];
                if (m == null) continue;
                if (m.Name != "TipRegion" && m.Name != "TipRegionByKey") continue;
                if (m.IsGenericMethodDefinition) continue;
                try
                {
                    Bootstrap.H.Patch(m, Refl.At(prefix, 700), null);
                    ok++;
                }
                catch (Exception e)
                {
                    failed++;
                    Refl.Err("tooltip patch FAILED " + m.Name + "(" + m.GetParameters().Length + " args): " + e.Message);
                }
            }

            Refl.Info("tooltip: patched " + ok + "/" + (ok + failed) + " TipRegion+TipRegionByKey overload(s)"
                + (failed > 0 ? " FAILED=" + failed : "")
                + " - tips mode=" + TipMode.ModeName(TipMode.Mode)
                + (TouchFixSettingsMod.TooltipFixEnabled ? "" : " (disabled)")
                + ", hold >= " + TouchActivity.HoldMs + " ms allows the tip, release keeps it " + TouchActivity.PostAllowMs + " ms");
        }
    }
}
