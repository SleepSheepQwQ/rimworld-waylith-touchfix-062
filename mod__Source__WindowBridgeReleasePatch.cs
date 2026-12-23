using System;
using System.IO;
using System.Reflection;
using HarmonyLib;

namespace AgentTouchFix
{
    /// <summary>
    /// 1.31.1: single-point root fix for the "left click stuck until restart" bug, now aimed at the
    /// correct class: RimWorld's own WindowInputBridge.OnButton(window, in PointerEvent, bool).
    ///
    /// Root cause (verified against the decompiled RimWorld bridge): OnButton guards every RELEASE
    /// behind IsGamePointer(e) (`if (!IsGamePointer) return;`), so once the primary pointer switches
    /// the OLD pointer's release is dropped and UnityEngine.Input.GetMouseButton(0) stays true until
    /// the process restarts (InputRuntime.QueueMouseButton only writes on a real state flip). The
    /// native guard is only meant to filter presses, never releases.
    ///
    /// Fix = one prefix on the bridge's OnButton:
    ///   - pressed == true  -> return true (native handles the press, including the IsGamePointer filter).
    ///   - pressed == false and !IsGamePointer(e) -> do NOT run native; reflectively feed the release
    ///     straight into InputSystem.QueueMouseButton((int)e.Button, false, _position) and return false.
    ///     This is the only branch the native guard would have dropped.
    ///   - otherwise -> return true (native handles a game-pointer release normally).
    ///
    /// One line: a release is never filtered by the primary-pointer guard; presses keep the native
    /// "only forward primary" filtering.
    ///
    /// Reflection-only (no Waylith/UnityEngine compile-time dependency), fail soft. The bridge type is
    /// located at runtime by method signature (OnButton with 3 params, 3rd bool, 2nd byref) inside the
    /// RimWorld assembly - no hardcoded namespace. Switch: agenttouchfix.windowrelease.off (default on).
    /// </summary>
    internal static class WindowBridgeReleasePatch
    {
        internal const string FlagPath = "/data/data/com.ports1de.waylith/files/game/agenttouchfix.windowrelease";

        private static bool _resolved;
        private static bool _enabled = true;   // default on

        // Resolved runtime handles (null until Install resolves them).
        private static Type _bridge;           // RimWorld WindowInputBridge (carries OnButton)
        private static Type _pointerEvent;      // PointerEvent (the `in` param type)
        private static MethodInfo _onButton;    // WindowInputBridge.OnButton(window, in PointerEvent, bool)
        private static FieldInfo _buttonField;  // PointerEvent.Button (Nullable<PointerButton>)
        private static FieldInfo _positionField; // WindowInputBridge._position (UnityEngine.Vector2)
        private static Delegate _isGamePointer; // Func<PointerEvent, bool> -> bridge.IsGamePointer
        private static Type _inputSystem;      // UnityEngine.InputSystem.InputSystem
        private static MethodInfo _queueMouseButton; // InputSystem.QueueMouseButton(int,bool,Vector2)
        private static FieldInfo _kindField;    // PointerEvent.Kind (fallback only)
        private static FieldInfo _primaryField; // PointerEvent.IsPrimary (fallback only)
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
            if (!Enabled) { Refl.Info("windowrelease off"); return; }
            try
            {
                _bridge = FindBridge();
                if (_bridge == null) { WarnOnce("bridge type (OnButton) not found in RimWorld"); skipped++; return; }

                _onButton = Refl.M(_bridge, "OnButton");
                if (_onButton == null) { WarnOnce("OnButton not found"); skipped++; return; }
                ParameterInfo[] pb = _onButton.GetParameters();
                if (pb.Length < 3) { WarnOnce("OnButton signature unexpected"); skipped++; return; }
                if (pb[2].ParameterType != typeof(bool)) { WarnOnce("OnButton 3rd param not bool"); skipped++; return; }
                Type eRef = pb[1].ParameterType;
                _pointerEvent = eRef.IsByRef ? eRef.GetElementType() : eRef;
                if (_pointerEvent == null) { WarnOnce("PointerEvent type unresolved"); skipped++; return; }

                // Reflectively bind the bridge's own private static IsGamePointer(in PointerEvent).
                _isGamePointer = BindIsGamePointer();

                _buttonField = FindField(_pointerEvent, "Button");
                _positionField = FindField(_bridge, "_position");
                _kindField = FindField(_pointerEvent, "Kind");
                _primaryField = FindField(_pointerEvent, "IsPrimary");

                _inputSystem = FindTypeByName("UnityEngine.InputSystem.InputSystem");
                if (_inputSystem == null) { WarnOnce("InputSystem type not found"); skipped++; return; }
                _queueMouseButton = FindQueueMouseButton(_inputSystem);
                if (_queueMouseButton == null) { WarnOnce("QueueMouseButton not found"); skipped++; return; }

                Bootstrap.Add("RimWorld." + _bridge.Name + ".OnButton (windowrelease)",
                    () => Refl.M(_bridge, "OnButton"),
                    Closed("OnButtonPrefix", _pointerEvent), null, -1, ref ok, ref skipped, ref failed);

                Refl.Info("windowrelease resolved bridge=" + _bridge.FullName
                    + " pointerEvent=" + (_pointerEvent != null ? _pointerEvent.FullName : "?")
                    + " inputSystem=" + _inputSystem.FullName);
            }
            catch (Exception e)
            {
                WarnOnce("install failed: " + e.GetType().Name + ": " + e.Message);
                failed++;
            }
        }

        // ---- generic patch method, closed over the live PointerEvent type ----

        internal static bool OnButtonPrefix<TEvent>(object __instance, object window, ref TEvent e, bool pressed)
        {
            if (!Enabled) return true;
            try
            {
                if (pressed) return true;   // press: native handles it, including IsGamePointer filtering.
                if (IsGamePointer(e)) return true;   // game-pointer release: native handles it normally.

                // Non-game-pointer release: the native guard would drop it. Feed the release straight
                // into InputSystem.QueueMouseButton so no mouse button can stay stuck down.
                ReleaseButton(__instance, e);
                return false;
            }
            catch (Exception ex) { WarnOnce("release: " + ex.GetType().Name); return true; }
        }

        // ---- reflective helpers ----

        private static bool IsGamePointer(object e)
        {
            if (_isGamePointer != null)
            {
                try
                {
                    object r = _isGamePointer.DynamicInvoke(e);
                    return r is bool b && b;
                }
                catch { /* fall through to field mirror below */ }
            }
            // Mirror WindowInputBridge.IsGamePointer: Kind != 1 -> IsPrimary; else true.
            object kind = _kindField != null ? _kindField.GetValue(e) : null;
            if (kind != null && Convert.ToInt32(kind) != 1)
            {
                object primary = _primaryField != null ? _primaryField.GetValue(e) : null;
                return primary != null && (bool)primary;
            }
            return true;
        }

        private static void ReleaseButton(object __instance, object e)
        {
            if (_queueMouseButton == null || _buttonField == null || _positionField == null) return;
            object btn = _buttonField.GetValue(e);   // Nullable<PointerButton>: null or boxed PointerButton
            if (btn == null) return;                 // Nullable.GetValueOrDefault -> no button to release
            int buttonIndex = Convert.ToInt32(btn);
            object pos = _positionField.GetValue(__instance);   // UnityEngine.Vector2
            _queueMouseButton.Invoke(null, new object[] { buttonIndex, false, pos });
        }

        private static Delegate BindIsGamePointer()
        {
            MethodInfo mi = Refl.M(_bridge, "IsGamePointer");
            if (mi == null || !mi.IsStatic) return null;
            try
            {
                Type delType = typeof(Func<,>).MakeGenericType(_pointerEvent, typeof(bool));
                return mi.CreateDelegate(delType);
            }
            catch { return null; }
        }

        private static MethodInfo Closed(string name, params Type[] typeArgs)
        {
            MethodInfo open = typeof(WindowBridgeReleasePatch).GetMethod(name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (open == null || !open.IsGenericMethodDefinition) return null;
            try { return open.MakeGenericMethod(typeArgs); }
            catch { return null; }
        }

        private static void WarnOnce(string m)
        {
            if (_warned) return;
            _warned = true;
            Refl.Warn("windowrelease: " + m);
        }

        private static Type FindBridge()
        {
            // Locate the type in the RimWorld assembly by OnButton signature:
            // 3 params, 3rd = bool, 2nd = byref (in PointerEvent). No hardcoded namespace.
            Assembly[] asms = GetAssemblies();
            for (int i = 0; i < asms.Length; i++)
            {
                if (!IsRimWorldAssembly(asms[i])) continue;
                Type t = FindOnButton(asms[i]);
                if (t != null) return t;
            }
            // Fallback: any loaded assembly (warns; RimWorld should always be present).
            for (int i = 0; i < asms.Length; i++)
            {
                Type t = FindOnButton(asms[i]);
                if (t != null) return t;
            }
            return null;
        }

        private static Type FindOnButton(Assembly asm)
        {
            Type[] types;
            try { types = asm.GetTypes(); }
            catch { return null; }
            for (int i = 0; i < types.Length; i++)
            {
                if (MatchesOnButton(types[i])) return types[i];
            }
            return null;
        }

        private static bool MatchesOnButton(Type t)
        {
            if (t == null) return false;
            try
            {
                MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                for (int i = 0; i < ms.Length; i++)
                {
                    MethodInfo m = ms[i];
                    if (m.Name != "OnButton") continue;
                    ParameterInfo[] p = m.GetParameters();
                    if (p.Length != 3) continue;
                    if (p[2].ParameterType != typeof(bool)) continue;
                    if (!p[1].ParameterType.IsByRef) continue;
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static bool IsRimWorldAssembly(Assembly a)
        {
            string n = a.GetName().Name;
            return n == "RimWorld" || n.StartsWith("RimWorld", StringComparison.Ordinal);
        }

        private static Type FindTypeByName(string fullName)
        {
            Assembly[] asms = GetAssemblies();
            for (int i = 0; i < asms.Length; i++)
            {
                try { Type t = asms[i].GetType(fullName, false); if (t != null) return t; }
                catch { }
            }
            return null;
        }

        private static MethodInfo FindQueueMouseButton(Type sysType)
        {
            MethodInfo[] ms;
            try { ms = sysType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly); }
            catch { return null; }
            for (int i = 0; i < ms.Length; i++)
            {
                MethodInfo m = ms[i];
                if (m.Name != "QueueMouseButton") continue;
                ParameterInfo[] p = m.GetParameters();
                if (p.Length != 3) continue;
                if (p[0].ParameterType != typeof(int)) continue;
                if (p[1].ParameterType != typeof(bool)) continue;
                if (p[2].ParameterType.FullName != "UnityEngine.Vector2") continue;
                return m;
            }
            return null;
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

        private static Assembly[] GetAssemblies()
        {
            try { return AppDomain.CurrentDomain.GetAssemblies(); }
            catch { return new Assembly[0]; }
        }
    }
}
