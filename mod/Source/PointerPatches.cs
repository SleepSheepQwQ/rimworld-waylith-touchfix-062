using System;
using System.Reflection;

namespace AgentTouchFix
{
    /// <summary>
    /// Legacy RwHost pointer recovery for the "two-finger gesture leaves the remaining finger
    /// inactive" bug. The live legacy engine leaves state=Ignore in SecondUp, and neither Move nor
    /// Up handles it; these patches re-arm the remaining finger and clear stale accumulators.
    ///
    /// Waylith 0.0.47 also ships a Ports1de.TouchGestureEngine in PortUI.dll, but the managed
    /// 0.0.47 contract has no caller for it: semantic signals enter through the public
    /// MobileTouchInput.Enqueue bridge from outside the managed input chain. Patching that
    /// unreferenced copy would be misleading, so it is explicitly left N/A on 0.0.47.
    /// </summary>
    internal static class PointerPatches
    {
        // TouchGestureEngine.State names are resolved from the live enum; numeric values differ
        // between the older RwHost build and Waylith 0.0.47.
        private static int _stateIdle = int.MinValue;
        private static int _statePan = int.MinValue;
        private static int _stateTwo = int.MinValue;
        private static int _stateIgnore = int.MinValue;
        private static bool _statesResolved;
        private static bool _awaitRemainingFinger;

        private static Type _tEngine;
        private static Type _tControls;
        private static Type _tCamera;

        private static FieldInfo _fState, _fTwoMoved, _fTwoPan, _fVx, _fVy, _fInertia;
        private static FieldInfo _fTwoDistance, _fTwoStartDistance, _fLastTap, _fContext, _fX0, _fY0, _fX, _fY;
        private static FieldInfo _fEngineField;   // TouchControls.engine
        private static MethodInfo _mDown, _mSecondDown, _mCameraClear;
        private static bool _resolved;
        private static Type _enginePinned;
        private static bool _enginePinnedDone;

        /// <summary>
        /// Resolve the live gesture engine. Only the older RwHost chain exposes an engine object to
        /// managed code; on 0.0.47 the PortUI copy is an unreferenced carry-over and stays N/A.
        /// </summary>
        private static Type PinEngine()
        {
            if (_enginePinnedDone) return _enginePinned;
            _enginePinnedDone = true;

            Type controls = Refl.TIn("RwHost", "RwHost.TouchControls");
            if (controls != null)
            {
                FieldInfo f = Refl.F(controls, "engine");
                if (f != null && f.FieldType != null && f.FieldType.FullName == "Ports1de.TouchGestureEngine")
                {
                    _enginePinned = f.FieldType;
                    Refl.Info("TouchGestureEngine pinned via TouchControls.engine -> assembly " + f.FieldType.Assembly.GetName().Name);
                    return _enginePinned;
                }
            }

            Type t = Refl.TIn("RwHost", "Ports1de.TouchGestureEngine");
            if (t != null)
            {
                Refl.Info("TouchGestureEngine resolved in legacy assembly RwHost");
                _enginePinned = t;
                return t;
            }

            t = Refl.TIn("PortUI", "Ports1de.TouchGestureEngine");
            if (t != null)
            {
                Refl.Info("TouchGestureEngine patches not installed: PortUI copy has no managed caller in Waylith 0.0.47; pointer recovery N/A");
                _enginePinned = null;
                return null;
            }

            Refl.Info("TouchGestureEngine patches not installed: no live legacy engine; pointer recovery N/A");
            _enginePinned = null;
            return null;
        }

        internal static Type EngineType()
        {
            Resolve();
            return _tEngine;
        }

        internal static Type ControlsType()
        {
            Resolve();
            return _tControls;
        }

        internal static bool LegacyControlsAvailable
        {
            get
            {
                Resolve();
                return _tControls != null;
            }
        }

        internal static bool Available
        {
            get
            {
                Resolve();
                return _tEngine != null && _fState != null;
            }
        }

        private static void Resolve()
        {
            if (_resolved) return;
            _resolved = true;

            _tEngine = PinEngine();
            _tControls = Refl.TIn("RwHost", "RwHost.TouchControls");
            _tCamera = Refl.TIn("RwHost", "RwHost.TouchCamera");

            if (_tEngine == null) return;

            _fState = Refl.F(_tEngine, "state");
            _fTwoMoved = Refl.F(_tEngine, "twoMoved");
            _fTwoPan = Refl.F(_tEngine, "twoPan");
            _fVx = Refl.F(_tEngine, "vx");
            _fVy = Refl.F(_tEngine, "vy");
            _fInertia = Refl.F(_tEngine, "inertia");
            _fTwoDistance = Refl.F(_tEngine, "twoDistance");
            _fTwoStartDistance = Refl.F(_tEngine, "twoStartDistance");
            _fLastTap = Refl.F(_tEngine, "lastTap");
            _fContext = Refl.F(_tEngine, "context");
            _fX0 = Refl.F(_tEngine, "x0");
            _fY0 = Refl.F(_tEngine, "y0");
            _fX = Refl.F(_tEngine, "x");
            _fY = Refl.F(_tEngine, "y");

            _mDown = Refl.M(_tEngine, "Down");
            _mSecondDown = Refl.M(_tEngine, "SecondDown");

            if (_tControls != null) _fEngineField = Refl.F(_tControls, "engine");
            if (_tCamera != null) _mCameraClear = Refl.M(_tCamera, "Clear");

            ResolveStates();

            if (_fState == null) Refl.Warn("TouchGestureEngine.state not found - state resets are no-ops");
            if (_mDown == null) Refl.Warn("TouchGestureEngine.Down not found - remaining finger cannot be re-armed");
            if (_tCamera != null && _mCameraClear == null)
                Refl.Warn("TouchCamera.Clear not found - camera accumulators not cleared");
        }

        private static void ResolveStates()
        {
            if (_statesResolved) return;
            _statesResolved = true;
            if (_fState == null) return;

            try
            {
                Type enumType = Nullable.GetUnderlyingType(_fState.FieldType) ?? _fState.FieldType;
                if (!enumType.IsEnum)
                {
                    Refl.Warn("TouchGestureEngine.state is not an enum - pointer recovery disabled");
                    return;
                }

                _stateIdle = EnumValue(enumType, "Idle");
                _statePan = EnumValue(enumType, "Pan");
                _stateTwo = EnumValue(enumType, "Two");
                _stateIgnore = EnumValue(enumType, "Ignore");

                if (_stateIdle == int.MinValue || _statePan == int.MinValue || _stateIgnore == int.MinValue)
                    Refl.Warn("TouchGestureEngine.State names incomplete - pointer recovery limited");
                else
                    Refl.Info("TouchGestureEngine states resolved: Idle=" + _stateIdle + " Pan=" + _statePan
                        + " Two=" + _stateTwo + " Ignore=" + _stateIgnore);
            }
            catch (Exception e)
            {
                Refl.Warn("TouchGestureEngine.State resolution failed: " + e.Message);
            }
        }

        private static int EnumValue(Type enumType, string name)
        {
            try { return Convert.ToInt32(Enum.Parse(enumType, name, false)); }
            catch { return int.MinValue; }
        }

        internal static object EngineOf(object controls)
        {
            if (controls == null) return null;
            try { return _fEngineField?.GetValue(controls); }
            catch { return null; }
        }

        /// <summary>
        /// Diagnostic helper: the engine state as "Name/int" (or "?" when the field is missing).
        /// Read only - used by the log lines, never to drive a decision.
        /// </summary>
        internal static string StateStr(object engine)
        {
            try
            {
                Resolve();
                if (_fState == null || engine == null) return "?";
                object v = _fState.GetValue(engine);
                if (v == null) return "null";
                return v + "/" + Convert.ToInt32(v);
            }
            catch { return "?"; }
        }

        private static void SetState(object engine, int value)
        {
            try
            {
                if (_fState == null || engine == null || value == int.MinValue) return;
                _fState.SetValue(engine, Enum.ToObject(_fState.FieldType, value));
            }
            catch { }
        }

        private static void SetBool(FieldInfo f, object engine, bool v)
        {
            if (f == null || engine == null) return;
            try { f.SetValue(engine, v); } catch { }
        }

        private static void SetFloat(FieldInfo f, object engine, float v)
        {
            if (f == null || engine == null) return;
            try { f.SetValue(engine, v); } catch { }
        }

        private static void ClearTransientState(object engine)
        {
            if (engine == null) return;
            SetBool(_fTwoMoved, engine, false);
            SetBool(_fTwoPan, engine, false);
            SetBool(_fInertia, engine, false);
            SetFloat(_fVx, engine, 0f);
            SetFloat(_fVy, engine, 0f);
            SetFloat(_fTwoDistance, engine, 1f);
            SetFloat(_fTwoStartDistance, engine, 1f);
        }

        /// <summary>Idle + no inertia + collapsed pinch baseline.</summary>
        private static void ResetEngine(object engine)
        {
            if (engine == null) return;
            ResolveStates();
            SetState(engine, _stateIdle);
            ClearTransientState(engine);
            _awaitRemainingFinger = false;
        }

        private static void ClearCamera()
        {
            try { _mCameraClear?.Invoke(null, null); }
            catch (Exception e) { Refl.Err("TouchCamera.Clear failed: " + e.Message); }
        }

        /// <summary>Hand the gesture over to the finger that is still down, as a pan (never a tap).</summary>
        private static void RearmSingle(object engine, float x, float y, long time)
        {
            if (_mDown == null) return;
            ResolveStates();
            object ctx = null;
            try { ctx = _fContext?.GetValue(engine); } catch { }
            if (ctx == null) return;
            try
            {
                _mDown.Invoke(engine, new object[] { x, y, time, ctx });
            }
            catch (Exception e)
            {
                Refl.Err("engine.Down re-arm failed: " + e.Message);
                return;
            }

            // Down() left us in Pending: a lift without movement would become a stray Tap
            // (a selection right after the pinch). Pan semantics are what the user expects.
            SetState(engine, _statePan);
            SetFloat(_fVx, engine, 0f);
            SetFloat(_fVy, engine, 0f);
            SetFloat(_fX0, engine, x);
            SetFloat(_fY0, engine, y);
            SetFloat(_fX, engine, x);
            SetFloat(_fY, engine, y);
            try { _fLastTap?.SetValue(engine, -10000L); } catch { }
            _awaitRemainingFinger = false;
        }

        /// <summary>Two fingers still down after a third was lifted: re-enter the pinch state.</summary>
        private static void RearmTwo(object engine, float ax, float ay, float bx, float by, long time)
        {
            if (_mSecondDown == null) return;
            try
            {
                _mSecondDown.Invoke(engine, new object[] { ax, ay, bx, by, time, false });
            }
            catch (Exception e)
            {
                Refl.Err("engine.SecondDown re-arm failed: " + e.Message);
            }
        }

        // ===================== Harmony patches =================================

        /// <summary>
        /// ACTION_POINTER_UP / ACTION_CANCEL: drop the dead "Ignore"/"Two" state and stale
        /// camera accumulators *before* the original handler inspects them. Runs ahead of the
        /// letter layer, which swallows ACTION_POINTER_UP entirely.
        /// </summary>
        internal static bool OnTouch_Prefix(object __instance, object[] __args)
        {
            Resolve();
            if (__args == null || __args.Length == 0) return true;
            try
            {
                object e = __args[0];
                // v6: feed the tooltip suppressor (cheap: timestamp writes only) for every event,
                // not just the two we act on below.
                TouchActivity.Note(e);
                if (!TouchFixSettingsMod.GestureFixEnabled) return true;

                int action = Motion.ActionMasked(e);
                if (action != 6 && action != 3) return true;

                object engine = EngineOf(__instance);
                if (engine == null) return true;

                ResetEngine(engine);
                ClearCamera();
                return true;   // let the original handler run (it may still emit the pan wrap-up)
            }
            catch (Exception ex)
            {
                Refl.Err("OnTouch prefix: " + ex.Message);
                return true;
            }
        }

        /// <summary>
        /// ACTION_POINTER_UP: give the remaining finger(s) a fresh, working gesture instead of
        /// leaving the engine parked in Idle/Ignore until the next ACTION_DOWN.
        /// </summary>
        internal static void OnTouch_Postfix(object __instance, object[] __args)
        {
            Resolve();
            if (__args == null || __args.Length == 0) return;
            try
            {
                object e = __args[0];

                // v9 park: the original handler has already pushed the click at the tap point; when
                // the last finger is gone, move the virtual cursor off screen so the widget under it
                // stops reporting Mouse.IsOver(rect) (that is what kept the tooltip glued on).
                CursorPark.OnGestureEvent(e);
                if (!TouchFixSettingsMod.GestureFixEnabled) return;

                if (Motion.ActionMasked(e) != 6) return;

                object engine = EngineOf(__instance);
                if (engine == null) return;

                int count = Motion.PointerCount(e);
                int remain = count - 1;
                long time = Motion.EventTime(e);
                int lifted = Motion.ActionIndex(e);

                if (remain == 1)
                {
                    int idx = -1;
                    for (int i = 0; i < count; i++)
                    {
                        if (i != lifted) { idx = i; break; }
                    }
                    if (idx < 0) return;
                    RearmSingle(engine, Motion.GetX(e, idx), Motion.GetY(e, idx), time);
                    Refl.Info("two finger gesture ended: remaining finger re-armed as pan");
                }
                else if (remain == 2)
                {
                    int a = -1, b = -1;
                    for (int i = 0; i < count; i++)
                    {
                        if (i == lifted) continue;
                        if (a < 0) a = i;
                        else if (b < 0) b = i;
                    }
                    if (a < 0 || b < 0) return;
                    RearmTwo(engine, Motion.GetX(e, a), Motion.GetY(e, a), Motion.GetX(e, b), Motion.GetY(e, b), time);
                    Refl.Info("pointer lifted: remaining two fingers re-armed as pinch");
                }
                ClearCamera();
            }
            catch (Exception ex)
            {
                Refl.Err("OnTouch postfix: " + ex.Message);
            }
        }

        /// <summary>A new press always ends any pending two-finger recovery.</summary>
        internal static void Down_Postfix(object __instance)
        {
            _awaitRemainingFinger = false;
        }

        /// <summary>
        /// Legacy live engine: SecondUp leaves state=Ignore while one finger is still down. The next
        /// Move is the first reliable point at which that finger's current position is known; take
        /// the engine over as a pan so the remaining finger keeps working.
        /// </summary>
        internal static void Move_Postfix(object __instance, object[] __args)
        {
            if (!TouchFixSettingsMod.GestureFixEnabled || !_awaitRemainingFinger || __instance == null) return;
            Resolve();

            try
            {
                if (!StateIs(__instance, _stateIgnore)) { _awaitRemainingFinger = false; return; }

                float x = 0f, y = 0f;
                long time = Environment.TickCount64;
                if (__args != null)
                {
                    if (__args.Length > 0) try { x = Convert.ToSingle(__args[0]); } catch { }
                    if (__args.Length > 1) try { y = Convert.ToSingle(__args[1]); } catch { }
                    if (__args.Length > 2) try { time = Convert.ToInt64(__args[2]); } catch { }
                }
                if (x == 0f && y == 0f)
                {
                    try { if (_fX != null) x = (float)_fX.GetValue(__instance); } catch { }
                    try { if (_fY != null) y = (float)_fY.GetValue(__instance); } catch { }
                }

                _awaitRemainingFinger = false;
                RearmSingle(__instance, x, y, time);
                Refl.Info("two-finger gesture: remaining finger re-armed as pan");
            }
            catch (Exception e) { Refl.Err("Move postfix: " + e.Message); }
        }

        /// <summary>
        /// The last finger went up. If the engine was still waiting to re-arm a remaining finger,
        /// drop the stale two-finger baseline without disturbing normal pan inertia.
        /// </summary>
        internal static void Up_Postfix(object __instance)
        {
            if (!_awaitRemainingFinger || __instance == null) return;
            Resolve();
            _awaitRemainingFinger = false;
            ClearTransientState(__instance);
        }

        /// <summary>Cancel is a hard gesture boundary: return the engine to a clean idle state.</summary>
        internal static void Cancel_Postfix(object __instance)
        {
            if (!TouchFixSettingsMod.GestureFixEnabled || __instance == null) return;
            Resolve();
            ResetEngine(__instance);
        }

        private static int StateNum(object engine)
        {
            try
            {
                if (_fState == null || engine == null) return int.MinValue;
                object v = _fState.GetValue(engine);
                if (v == null) return int.MinValue;
                return Convert.ToInt32(v);
            }
            catch { return int.MinValue; }
        }

        private static bool StateIs(object engine, int value)
        {
            return engine != null && value != int.MinValue && StateNum(engine) == value;
        }

        /// <summary>
        /// Legacy live engine: SecondUp leaves state=Ignore while one finger is still down. Keep
        /// Ignore as the marker and wait for the next Move to re-arm that finger; resetting to Idle
        /// here would strand the remaining finger with no active gesture branch.
        /// </summary>
        internal static void SecondUp_Postfix(object __instance)
        {
            if (!TouchFixSettingsMod.GestureFixEnabled || __instance == null) return;
            Resolve();

            try
            {
                string before = StateStr(__instance);
                if (!StateIs(__instance, _stateTwo) && !StateIs(__instance, _stateIgnore)) return;

                ClearTransientState(__instance);
                SetState(__instance, _stateIgnore);
                _awaitRemainingFinger = true;
                Refl.Info("SecondUp -> state=" + before + " (waiting for remaining finger movement)");
            }
            catch (Exception e) { Refl.Err("SecondUp postfix: " + e.Message); }
        }
    }

    /// <summary>Reflection accessors for Android.Views.MotionEvent (no Mono.Android reference).</summary>
    internal static class Motion
    {
        private static Type _type;
        private static PropertyInfo _pAction, _pActionMasked, _pPointerCount, _pEventTime;
        private static MethodInfo _mGetX, _mGetY;
        private static bool _resolved;

        private static void Resolve(object e)
        {
            if (_resolved || e == null) return;
            _resolved = true;
            _type = e.GetType();
            const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            _pAction = _type.GetProperty("Action", F);
            _pActionMasked = _type.GetProperty("ActionMasked", F);
            _pPointerCount = _type.GetProperty("PointerCount", F);
            _pEventTime = _type.GetProperty("EventTime", F);
            _mGetX = _type.GetMethod("GetX", F, null, new[] { typeof(int) }, null);
            _mGetY = _type.GetMethod("GetY", F, null, new[] { typeof(int) }, null);
            if (_pActionMasked == null) Refl.Warn("MotionEvent.ActionMasked not found (type " + _type.FullName + ")");
            if (_mGetX == null) Refl.Warn("MotionEvent.GetX(int) not found");
        }

        internal static int ActionMasked(object e)
        {
            Resolve(e);
            try
            {
                if (_pActionMasked != null) return Convert.ToInt32(_pActionMasked.GetValue(e, null));
                if (_pAction != null) return Convert.ToInt32(_pAction.GetValue(e, null)) & 0xff;
            }
            catch { }
            return -1;
        }

        internal static int ActionIndex(object e)
        {
            Resolve(e);
            try
            {
                if (_pAction != null) return (Convert.ToInt32(_pAction.GetValue(e, null)) >> 8) & 0xff;
            }
            catch { }
            return -1;
        }

        internal static int PointerCount(object e)
        {
            Resolve(e);
            try
            {
                if (_pPointerCount != null) return Convert.ToInt32(_pPointerCount.GetValue(e, null));
            }
            catch { }
            return 1;
        }

        internal static long EventTime(object e)
        {
            Resolve(e);
            try
            {
                if (_pEventTime != null) return Convert.ToInt64(_pEventTime.GetValue(e, null));
            }
            catch { }
            return 0L;
        }

        internal static float GetX(object e, int index)
        {
            Resolve(e);
            try { return Convert.ToSingle(_mGetX.Invoke(e, new object[] { index })); }
            catch { return 0f; }
        }

        internal static float GetY(object e, int index)
        {
            Resolve(e);
            try { return Convert.ToSingle(_mGetY.Invoke(e, new object[] { index })); }
            catch { return 0f; }
        }
    }
}
