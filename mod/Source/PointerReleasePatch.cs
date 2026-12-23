using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;

namespace AgentTouchFix
{
    /// <summary>
    /// 1.30.9: pure-reflection fix for the "left click stuck until restart" bug in the Waylith
    /// input bridge (RunnerFactory / MainWindowHandler).
    ///
    /// Root cause (verified against the decompiled bridge): InputState.buttonDown[] is an edge
    /// state machine written only in InputState.OnMouseButton, and BeginFrame never clears it.
    /// MainWindowHandler.OnPointerReleased -> OnButton guards every release behind
    /// IsGamePointer(e), so once the primary pointer switches the OLD pointer's release is
    /// dropped -> buttonDown[Left] stays true until the process restarts.
    ///
    /// Fix = a pointer-count invariant, no timers, device independent:
    ///   - OnPointerPressed prefix: count a pointer and remember its button.
    ///   - OnPointerReleased postfix: drop the count; release the recorded button; when the count
    ///     reaches 0, force-release Left/Right/Middle through InputState.OnMouseButton so no mouse
    ///     button can be stuck down.
    ///   - OnPointerCanceled postfix: release everything recorded and reset the count.
    /// Invariant: with no pointer down, no mouse button may be down.
    ///
    /// Reflection-only (no Waylith/UnityEngine compile-time dependency), fail soft. Types are found
    /// by method name at runtime (the bridge class name / namespace is not stable across builds).
    /// Switch: agenttouchfix.pointerrelease.off (default on).
    /// </summary>
    internal static class PointerReleasePatch
    {
        internal const string FlagPath = "/data/data/com.ports1de.waylith/files/game/agenttouchfix.pointerrelease";

        private static bool _resolved;
        private static bool _enabled = true;   // default on

        // Resolved runtime handles (null until Install resolves them).
        private static Type _handler;        // MainWindowHandler (OnPointerPressed/Released/Canceled)
        private static Type _inputState;     // InputState (OnMouseButton / MousePosition)
        private static Type _mouseButton;    // MouseButton enum
        private static MethodInfo _onMouseButton;
        private static PropertyInfo _mousePosition;
        private static MethodInfo _toMouseButton;   // WindowingInputMap.ToMouseButton
        private static Type _pointerEvent;   // PointerEvent (the `in` param type)
        private static FieldInfo _idField;   // PointerEvent.Id (nullable) if present
        private static FieldInfo _kindField; // PointerEvent.Kind
        private static FieldInfo _primaryField; // PointerEvent.IsPrimary
        private static FieldInfo _buttonField;  // PointerEvent.Button (Nullable<PointerButton>)

        private static int _active;          // number of recorded pointers currently down
        private static int _pressedButton = -1; // fallback when PointerEvent has no id field
        private static readonly Dictionary<int, int> _byId = new Dictionary<int, int>();
        private static readonly object _lock = new object();
        private static bool _warned;

        internal static bool Enabled
        {
            get
            {
                if (_resolved) return _enabled;
                _resolved = true;
                try { if (File.Exists(FlagPath + ".off")) _enabled = false; } catch { }
                return _enabled;
            }
        }

        internal static void Install(ref int ok, ref int skipped, ref int failed)
        {
            if (!Enabled) { Refl.Info("pointerrelease off"); return; }
            try
            {
                _handler = FindHandler();
                if (_handler == null) { WarnOnce("handler type not found"); skipped++; return; }

                _inputState = FindType(t => HasMethod(t, "OnMouseButton") && HasProperty(t, "MousePosition"));
                if (_inputState == null) { WarnOnce("InputState not found"); skipped++; return; }
                _onMouseButton = Refl.M(_inputState, "OnMouseButton");
                if (_onMouseButton == null || !_onMouseButton.IsStatic) { WarnOnce("OnMouseButton not found"); skipped++; return; }
                ParameterInfo[] onBtn = _onMouseButton.GetParameters();
                if (onBtn.Length < 3) { WarnOnce("OnMouseButton signature unexpected"); skipped++; return; }
                _mouseButton = onBtn[0].ParameterType;
                _mousePosition = Refl.Prop(_inputState, "MousePosition");

                _toMouseButton = FindMethod("ToMouseButton");
                if (_toMouseButton == null) { WarnOnce("ToMouseButton not found"); skipped++; return; }

                // PointerEvent type = the `in` parameter of OnPointerPressed.
                MethodInfo pressed = Refl.M(_handler, "OnPointerPressed");
                if (pressed == null) { WarnOnce("OnPointerPressed not found"); skipped++; return; }
                ParameterInfo[] pp = pressed.GetParameters();
                if (pp.Length < 2) { WarnOnce("OnPointerPressed signature unexpected"); skipped++; return; }
                Type eRef = pp[1].ParameterType;
                _pointerEvent = eRef.IsByRef ? eRef.GetElementType() : eRef;
                if (_pointerEvent == null) { WarnOnce("PointerEvent type unresolved"); skipped++; return; }

                _buttonField = FindField(_pointerEvent, "Button");
                _kindField = FindField(_pointerEvent, "Kind");
                _primaryField = FindField(_pointerEvent, "IsPrimary");
                _idField = FindField(_pointerEvent, "Id") ?? FindField(_pointerEvent, "PointerId");

                MethodInfo released = Refl.M(_handler, "OnPointerReleased");
                if (released == null) { WarnOnce("OnPointerReleased not found"); skipped++; return; }
                MethodInfo canceled = Refl.M(_handler, "OnPointerCanceled");
                if (canceled == null) { WarnOnce("OnPointerCanceled not found"); skipped++; return; }

                Type windowType = pressed.GetParameters()[0].ParameterType;

                AgentTouchFixMod.Add("Waylith.OnPointerPressed (pointerrelease)",
                    () => Refl.M(_handler, "OnPointerPressed"),
                    Closed("PressedPrefix", windowType, _pointerEvent), null, -1, ref ok, ref skipped, ref failed);
                AgentTouchFixMod.Add("Waylith.OnPointerReleased (pointerrelease)",
                    () => Refl.M(_handler, "OnPointerReleased"),
                    null, Closed("ReleasedPostfix", windowType, _pointerEvent), -1, ref ok, ref skipped, ref failed);
                AgentTouchFixMod.Add("Waylith.OnPointerCanceled (pointerrelease)",
                    () => Refl.M(_handler, "OnPointerCanceled"),
                    null, Closed("CanceledPostfix", windowType, _pointerEvent), -1, ref ok, ref skipped, ref failed);

                Refl.Info("pointerrelease resolved handler=" + _handler.FullName + " input=" + _inputState.FullName
                    + " pointerEvent=" + _pointerEvent.FullName + " idField=" + (_idField != null ? _idField.Name : "none"));
            }
            catch (Exception e)
            {
                WarnOnce("install failed: " + e.GetType().Name + ": " + e.Message);
                failed++;
            }
        }

        // ---- generic patch methods, closed over the live IWindow / PointerEvent types ----

        internal static void PressedPrefix<TWindow, TEvent>(object __instance, object window, ref TEvent e)
        {
            if (!Enabled) return;
            try
            {
                if (!IsGamePointer(e)) return;
                int mb = ReadButton(e);
                if (mb <= 0) return;
                lock (_lock)
                {
                    if (_idField != null)
                    {
                        object idv = _idField.GetValue(e);
                        if (idv == null) return;
                        _byId[Convert.ToInt32(idv)] = mb;
                    }
                    else
                    {
                        _pressedButton = mb;
                    }
                    _active++;
                }
            }
            catch (Exception ex) { WarnOnce("press: " + ex.GetType().Name); }
        }

        internal static void ReleasedPostfix<TWindow, TEvent>(object __instance, object window, ref TEvent e)
        {
            if (!Enabled) return;
            try
            {
                int mb = -1;
                bool found = false;
                lock (_lock)
                {
                    if (_idField != null)
                    {
                        object idv = _idField.GetValue(e);
                        if (idv != null)
                        {
                            int id = Convert.ToInt32(idv);
                            found = _byId.TryGetValue(id, out mb);
                            if (found) _byId.Remove(id);
                        }
                    }
                    else
                    {
                        mb = _pressedButton;
                        found = mb > 0;
                        _pressedButton = -1;
                    }
                    if (found)
                    {
                        if (_active > 0) _active--;
                        if (_active == 0) ReleaseAllThree();
                        ReleaseButton(mb);
                    }
                }
            }
            catch (Exception ex) { WarnOnce("release: " + ex.GetType().Name); }
        }

        internal static void CanceledPostfix<TWindow, TEvent>(object __instance, object window, ref TEvent e)
        {
            if (!Enabled) return;
            try
            {
                lock (_lock)
                {
                    if (_idField != null)
                    {
                        foreach (var kv in _byId) ReleaseButton(kv.Value);
                        _byId.Clear();
                    }
                    if (_pressedButton > 0) ReleaseButton(_pressedButton);
                    _pressedButton = -1;
                    _active = 0;
                    ReleaseAllThree();
                }
            }
            catch (Exception ex) { WarnOnce("cancel: " + ex.GetType().Name); }
        }

        // ---- reflection helpers ----

        private static bool IsGamePointer(object e)
        {
            // Mirror MainWindowHandler.IsGamePointer: Kind != 1 -> IsPrimary; else true.
            object kind = _kindField != null ? _kindField.GetValue(e) : null;
            if (kind != null && Convert.ToInt32(kind) != 1)
            {
                object primary = _primaryField != null ? _primaryField.GetValue(e) : null;
                return primary != null && (bool)primary;
            }
            return true;
        }

        private static int ReadButton(object e)
        {
            if (_buttonField == null) return 0;
            object btn = _buttonField.GetValue(e);   // Nullable<PointerButton>: null or boxed PointerButton
            if (btn == null) return 0;
            object mouse = _toMouseButton.Invoke(null, new object[] { btn });
            if (mouse == null) return 0;
            return Convert.ToInt32(mouse);          // MouseButton.None == 0 -> skip
        }

        private static void ReleaseButton(int mb)
        {
            if (_onMouseButton == null || _mousePosition == null) return;
            object pos = _mousePosition.GetValue(null, null);
            _onMouseButton.Invoke(null, new object[] { Enum.ToObject(_mouseButton, mb), false, pos });
        }

        private static void ReleaseAllThree()
        {
            if (_onMouseButton == null || _mousePosition == null) return;
            object pos = _mousePosition.GetValue(null, null);
            string[] names = Enum.GetNames(_mouseButton);
            foreach (string want in new[] { "Left", "Right", "Middle" })
            {
                bool found = false;
                for (int i = 0; i < names.Length; i++) { if (string.Equals(names[i], want, StringComparison.Ordinal)) { found = true; break; } }
                if (!found) continue;
                _onMouseButton.Invoke(null, new object[] { Enum.Parse(_mouseButton, want), false, pos });
            }
        }

        private static MethodInfo Closed(string name, params Type[] typeArgs)
        {
            MethodInfo open = typeof(PointerReleasePatch).GetMethod(name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (open == null || !open.IsGenericMethodDefinition) return null;
            try { return open.MakeGenericMethod(typeArgs); }
            catch { return null; }
        }

        private static void WarnOnce(string m)
        {
            if (_warned) return;
            _warned = true;
            Refl.Warn("pointerrelease: " + m);
        }

        private static Type FindHandler()
        {
            return FindType(t => HasMethod(t, "OnPointerPressed") && HasMethod(t, "OnPointerReleased") && HasMethod(t, "IsGamePointer"));
        }

        private static MethodInfo FindMethod(string name)
        {
            Type t = FindType(x => HasMethod(x, name));
            return t != null ? Refl.M(t, name) : null;
        }

        private static Type FindType(Func<Type, bool> pred)
        {
            Assembly[] asms;
            try { asms = AppDomain.CurrentDomain.GetAssemblies(); }
            catch { asms = new Assembly[0]; }
            for (int i = 0; i < asms.Length; i++)
            {
                Type[] types;
                try { types = asms[i].GetTypes(); }
                catch { continue; }
                for (int j = 0; j < types.Length; j++)
                {
                    try { if (pred(types[j])) return types[j]; }
                    catch { }
                }
            }
            // Fallback: Waylith assemblies may not be loaded yet; try to load them by simple name.
            foreach (string guess in new[] { "Waylith", "Waylith.Windowing", "Assembly-CSharp", "PortUI" })
            {
                Assembly a;
                try { a = Assembly.Load(guess); }
                catch { continue; }
                Type[] types;
                try { types = a.GetTypes(); }
                catch { continue; }
                for (int j = 0; j < types.Length; j++)
                {
                    try { if (pred(types[j])) return types[j]; }
                    catch { }
                }
            }
            return null;
        }

        private static bool HasMethod(Type t, string name)
        {
            if (t == null) return false;
            try
            {
                MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                for (int i = 0; i < ms.Length; i++) if (ms[i].Name == name) return true;
            }
            catch { }
            return false;
        }

        private static bool HasProperty(Type t, string name)
        {
            if (t == null) return false;
            try { return t.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance) != null; }
            catch { return false; }
        }

        private static FieldInfo FindField(Type t, string name)
        {
            if (t == null) return null;
            try
            {
                FieldInfo[] fs = t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
                for (int i = 0; i < fs.Length; i++)
                    if (string.Equals(fs[i].Name, name, StringComparison.OrdinalIgnoreCase)) return fs[i];
            }
            catch { }
            return null;
        }
    }
}
