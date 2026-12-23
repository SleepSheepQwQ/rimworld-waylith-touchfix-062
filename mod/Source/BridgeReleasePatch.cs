using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;

namespace AgentTouchFix
{
    /// <summary>
    /// 1.31.0: single-point root fix for the "left click stuck until restart" bug in the Waylith
    /// input bridge.
    ///
    /// Root cause (verified against the decompiled bridge): MainWindowHandler.OnButton guards every
    /// RELEASE behind IsGamePointer(e) (`if (!IsGamePointer) return;`), so once the primary pointer
    /// switches, the OLD pointer's release is dropped and InputState.buttonDown[Left] stays true until
    /// the process restarts. The native guard is only meant to filter presses, never releases.
    ///
    /// Fix = one prefix on the bridge's OnButton(window, in PointerEvent, bool pressed):
    ///   - pressed == true  -> return true (native handles the press, including the IsGamePointer filter).
    ///   - pressed == false and !IsGamePointer(e) -> do NOT run native; reflectively feed the release
    ///     straight into InputState.OnMouseButton(ToMouseButton(e.Button), false, MousePosition) and
    ///     return false. This is the only branch the native guard would have dropped.
    ///   - otherwise -> return true (native handles a game-pointer release normally).
    ///
    /// One line: a release is never filtered by the primary-pointer guard.
    ///
    /// Reflection-only (no Waylith/UnityEngine compile-time dependency), fail soft. Types are found by
    /// method name at runtime (the bridge class name / namespace is not stable across builds).
    /// Switch: agenttouchfix.bridgerelease.off (default on).
    /// </summary>
    internal static class BridgeReleasePatch
    {
        internal const string FlagPath = "/data/data/com.ports1de.waylith/files/game/agenttouchfix.bridgerelease";

        private static bool _resolved;
        private static bool _enabled = true;   // default on

        // Resolved runtime handles (null until Install resolves them).
        private static Type _bridge;          // the input-bridge type carrying OnButton
        private static Type _inputState;      // InputState (OnMouseButton / MousePosition)
        private static Type _mouseButton;     // MouseButton enum
        private static MethodInfo _onButton;       // Waylith input bridge OnButton(window, in PointerEvent, bool)
        private static MethodInfo _onMouseButton;
        private static PropertyInfo _mousePosition;
        private static MethodInfo _toMouseButton;   // WindowingInputMap.ToMouseButton
        private static Type _pointerEvent;    // PointerEvent (the `in` param type)
        private static FieldInfo _kindField;  // PointerEvent.Kind
        private static FieldInfo _primaryField; // PointerEvent.IsPrimary
        private static FieldInfo _buttonField;  // PointerEvent.Button (Nullable<PointerButton>)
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
            if (!Enabled) { Refl.Info("bridgerelease off"); return; }
            try
            {
                _bridge = FindType(t => HasMethod(t, "OnButton"));
                if (_bridge == null) { WarnOnce("bridge type (OnButton) not found"); skipped++; return; }

                _onButton = Refl.M(_bridge, "OnButton");
                if (_onButton == null) { WarnOnce("OnButton not found"); skipped++; return; }
                ParameterInfo[] pb = _onButton.GetParameters();
                if (pb.Length < 3) { WarnOnce("OnButton signature unexpected"); skipped++; return; }
                Type windowType = pb[0].ParameterType;
                Type eRef = pb[1].ParameterType;
                _pointerEvent = eRef.IsByRef ? eRef.GetElementType() : eRef;
                if (_pointerEvent == null) { WarnOnce("PointerEvent type unresolved"); skipped++; return; }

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

                _kindField = FindField(_pointerEvent, "Kind");
                _primaryField = FindField(_pointerEvent, "IsPrimary");
                _buttonField = FindField(_pointerEvent, "Button");

                Bootstrap.Add("Waylith." + _bridge.Name + ".OnButton (bridgerelease)",
                    () => Refl.M(_bridge, "OnButton"),
                    Closed("OnButtonPrefix", windowType, _pointerEvent), null, -1, ref ok, ref skipped, ref failed);

                Refl.Info("bridgerelease resolved bridge=" + _bridge.FullName + " input=" + _inputState.FullName
                    + " pointerEvent=" + _pointerEvent.FullName);
            }
            catch (Exception e)
            {
                WarnOnce("install failed: " + e.GetType().Name + ": " + e.Message);
                failed++;
            }
        }

        // ---- generic patch method, closed over the live IWindow / PointerEvent types ----

        internal static bool OnButtonPrefix<TWindow, TEvent>(object __instance, object window, ref TEvent e, bool pressed)
        {
            if (!Enabled) return true;
            try
            {
                if (pressed) return true;   // press: native handles it, including IsGamePointer filtering.
                if (IsGamePointer(e)) return true;   // game-pointer release: native handles it normally.

                // Non-game-pointer release: the native guard would drop it. Feed the release straight
                // into InputState.OnMouseButton so no mouse button can stay stuck down.
                ReleaseButton(ReadButton(e));
                return false;
            }
            catch (Exception ex) { WarnOnce("release: " + ex.GetType().Name); return true; }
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

        private static object ReadButton(object e)
        {
            if (_buttonField == null) return null;
            object btn = _buttonField.GetValue(e);   // Nullable<PointerButton>: null or boxed PointerButton
            if (btn == null) return null;
            return _toMouseButton.Invoke(null, new object[] { btn });
        }

        private static void ReleaseButton(object mouseButton)
        {
            if (_onMouseButton == null || _mousePosition == null || mouseButton == null) return;
            object pos = _mousePosition.GetValue(null, null);
            _onMouseButton.Invoke(null, new object[] { mouseButton, false, pos });
        }

        private static MethodInfo Closed(string name, params Type[] typeArgs)
        {
            MethodInfo open = typeof(BridgeReleasePatch).GetMethod(name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (open == null || !open.IsGenericMethodDefinition) return null;
            try { return open.MakeGenericMethod(typeArgs); }
            catch { return null; }
        }

        private static void WarnOnce(string m)
        {
            if (_warned) return;
            _warned = true;
            Refl.Warn("bridgerelease: " + m);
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
