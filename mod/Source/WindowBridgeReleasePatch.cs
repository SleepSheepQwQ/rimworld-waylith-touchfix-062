using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using Waylith.Windowing;

namespace AgentTouchFix
{
    internal static class WindowBridgeReleasePatch
    {
        internal const string FlagPath = "/data/data/com.ports1de.waylith/files/game/agenttouchfix.windowrelease";
        private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        private const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;
        private const int ButtonCount = 3;
        private delegate bool PointerFilter(in PointerEvent pointer);

        private sealed class BridgeState
        {
            internal readonly PointerId?[] Owners = new PointerId?[ButtonCount];
            internal readonly FieldInfo Position;
            internal readonly PointerFilter IsGamePointer;

            internal BridgeState(object bridge)
            {
                Type type = bridge.GetType();
                Position = type.GetField("_position", Instance);
                IsGamePointer = FindFilter(type).CreateDelegate<PointerFilter>();
            }
        }

        private static readonly ConditionalWeakTable<object, BridgeState> Raised = new();
        private static MethodInfo _queueMouseButton;
        private static bool _resolved;
        private static bool _retryQueued;
        private static bool _enabled = true;
        private static bool _firstHitLogged;
        private static PropertyInfo _touchInProgress;
        private static PropertyInfo _pointerFromFinger;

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
                int scanned;
                List<Type> candidates = new List<Type>(ResolveCandidates(out scanned));

                if (candidates.Count == 0)
                {
                    Refl.Err("windowrelease: no bridge type found (OnButton + IsGamePointer) across "
                        + scanned + " assemblies, " + candidates.Count + " candidate(s)");
                    skipped++;
                    QueueRetryOnce();
                    return;
                }

                MethodInfo queue = ResolveQueueMouseButton();
                if (queue == null)
                {
                    Refl.Err("windowrelease: InputSystem.QueueMouseButton not found");
                    skipped++;
                    return;
                }

                foreach (Type bridge in candidates)
                {
                    string label = "windowrelease " + bridge.FullName;
                    int before = ok;
                    Bootstrap.Add(label + ".OnButton", () => FindOnButton(bridge),
                        typeof(WindowBridgeReleasePatch).GetMethod(nameof(OnButtonPrefix), Static),
                        null, -1, ref ok, ref skipped, ref failed);
                    if (ok == before) continue;

                    Bootstrap.Add(label + ".OnPointerCanceled", () => FindCancel(bridge), null,
                        typeof(WindowBridgeReleasePatch).GetMethod(nameof(OnPointerCanceledPostfix), Static),
                        -1, ref ok, ref skipped, ref failed);
                }
            }
            catch (Exception error)
            {
                Refl.Err("windowrelease: install failed: " + error.Message);
                failed++;
            }
        }

        internal static void OnButtonPrefix(object __instance, in PointerEvent __1, bool __2)
        {
            if (!Enabled) return;
            try
            {
                PointerButton? button = __1.Button;
                int index = (int)button.GetValueOrDefault();
                if (button.HasValue && (uint)index >= ButtonCount) return;
                if (button == PointerButton.Left
                    && IsTouchInjectedPointer(in __1))
                    TouchSelectionHoldPatch.BridgePrimaryButton(__2);
                if (__2)
                {
                    if (!button.HasValue) return;
                    var state = Raised.GetValue(__instance, static bridge => new BridgeState(bridge));
                    if (state.IsGamePointer(in __1)) state.Owners[index] = __1.Id;
                    return;
                }
                if (!Raised.TryGetValue(__instance, out var active)) return;
                if (button.HasValue)
                    Release(__instance, active, __1.Id, index, active.IsGamePointer(in __1));
                else
                    ReleaseOwned(__instance, active, __1.Id, false);
            }
            catch (Exception error) { Refl.Err("windowrelease: button: " + error.Message); }
        }

        /// <summary>
        /// Android Touch injects its semantic gesture as a GLFW mouse button, so the bridge
        /// reports PointerKind.Mouse for both hardware and finger input.  The port's own
        /// TouchInProgress/PointerFromFinger state is the only safe distinction available here.
        /// </summary>
        private static bool IsTouchInjectedPointer(in PointerEvent pointer)
        {
            if (!pointer.IsPrimary) return false;
            if (pointer.Kind != PointerKind.Mouse) return true;

            ResolveTouchProbe();
            if (_touchInProgress == null) return false;
            try
            {
                if (!(bool)_touchInProgress.GetValue(null)) return false;
                if (_pointerFromFinger != null
                    && !(bool)_pointerFromFinger.GetValue(null))
                    return false;
                return true;
            }
            catch { return false; }
        }

        private static void ResolveTouchProbe()
        {
            if (_touchInProgress != null) return;
            try
            {
                foreach (Assembly asm in GetAssemblies())
                {
                    Type type = asm.GetType("PortMobile.Touch", false)
                        ?? asm.GetType("PortUI.Touch", false);
                    if (type == null) continue;
                    _touchInProgress = type.GetProperty("TouchInProgress",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    _pointerFromFinger = type.GetProperty("PointerFromFinger",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    if (_touchInProgress != null) return;
                }
            }
            catch { }
        }

        internal static void OnPointerCanceledPostfix(object __instance, in PointerEvent __1)
        {
            if (!Enabled) return;
            try
            {
                if (Raised.TryGetValue(__instance, out var state))
                    ReleaseOwned(__instance, state, __1.Id, state.IsGamePointer(in __1));
            }
            catch (Exception error) { Refl.Err("windowrelease: cancel: " + error.Message); }
        }

        private static void ReleaseOwned(object bridge, BridgeState state, PointerId owner, bool nativeLeft)
        {
            for (int index = 0; index < ButtonCount; index++)
                Release(bridge, state, owner, index, nativeLeft && index == (int)PointerButton.Left);
        }

        private static void Release(object bridge, BridgeState state, PointerId owner, int index, bool nativeRelease)
        {
            if (state.Owners[index] != owner) return;
            if (nativeRelease)
            {
                state.Owners[index] = null;
                return;
            }

            object position = state.Position.GetValue(bridge);
            _queueMouseButton.Invoke(null, new object[] { index, false, position });
            state.Owners[index] = null;
            if (!_firstHitLogged)
            {
                _firstHitLogged = true;
                Refl.Info("windowrelease hit: released button=" + index + " pos=" + position);
            }
        }

        internal static MethodInfo ResolveQueueMouseButton()
        {
            if (_queueMouseButton == null)
                _queueMouseButton = FindQueueMouseButton(FindTypeByName("UnityEngine.InputSystem.InputSystem"));
            return _queueMouseButton;
        }

        internal static void ResetMouseButtons()
        {
            Raised.Clear();
            MethodInfo queue = ResolveQueueMouseButton();
            if (queue == null) return;
            object position = Activator.CreateInstance(queue.GetParameters()[2].ParameterType);
            for (int index = 0; index < ButtonCount; index++)
            {
                try { queue.Invoke(null, new object[] { index, false, position }); }
                catch (Exception error) { Refl.Err("windowrelease: reset: " + error.Message); }
            }
        }

        // One-time delayed re-resolve: if the StaticConstructorOnStartup scan ran before Waylith
        // finished loading, Waylith's WindowInputBridge is not in the AppDomain yet and the first
        // scan finds nothing. RimWorld's LongEventHandler.ExecuteWhenFinished runs the action after
        // the current long event (game load) finishes, so the same resolve+install is retried once
        // when the assembly is finally loaded. No ms/frame thresholds; exactly one retry.
        private static void QueueRetryOnce()
        {
            if (_retryQueued) return;
            _retryQueued = true;
            try
            {
                Verse.LongEventHandler.ExecuteWhenFinished(() =>
                {
                    try
                    {
                        int ok = 0, skipped = 0, failed = 0;
                        Install(ref ok, ref skipped, ref failed);
                        if (ok > 0)
                            Refl.Info("windowrelease: retry resolved bridge after delay");
                        else
                            Refl.Err("windowrelease: retry did not install the bridge");
                    }
                    catch (Exception e)
                    {
                        Refl.Err("windowrelease: retry failed: " + e.GetType().Name + ": " + e.Message);
                    }
                });
            }
            catch (Exception e)
            {
                Refl.Err("windowrelease: could not queue retry: " + e.GetType().Name + ": " + e.Message);
            }
        }

        // Resolver used by the host assertion (assert 7): returns every type that matches the
        // bridge signature across all loaded assemblies, plus how many assemblies were scanned.
        // Internal so reflection can invoke it.
        internal static List<Type> ResolveCandidates(out int scannedAssemblies)
        {
            Assembly[] asms = GetAssemblies();
            scannedAssemblies = asms.Length;
            List<Type> candidates = new List<Type>();
            for (int i = 0; i < asms.Length; i++)
            {
                Type[] types = LoadableTypes(asms[i]);
                for (int j = 0; j < types.Length; j++)
                    if (MatchesBridge(types[j])) candidates.Add(types[j]);
            }
            return candidates;
        }

        internal static Type[] FindBridges()
        {
            int scanned;
            List<Type> candidates = ResolveCandidates(out scanned);
            return candidates.ToArray();
        }

        // ---- bridge discovery (signature-only, no namespace/type-name hardcoding) ----

        private static bool MatchesBridge(Type type)
        {
            try
            {
                return type != null && !type.IsAbstract && typeof(WindowHandlerDecorator).IsAssignableFrom(type)
                    && type.GetField("_position", Instance)?.FieldType.FullName == "UnityEngine.Vector2"
                    && FindOnButton(type)?.ReturnType == typeof(void)
                    && FindFilter(type)?.ReturnType == typeof(bool);
            }
            catch { return false; }
        }

        private static MethodInfo FindOnButton(Type type) => type.GetMethod("OnButton", Instance, null,
            new[] { typeof(IWindow), typeof(PointerEvent).MakeByRefType(), typeof(bool) }, null);

        private static MethodInfo FindCancel(Type type) => type.GetMethod("OnPointerCanceled", Instance, null,
            new[] { typeof(IWindow), typeof(PointerEvent).MakeByRefType() }, null);

        private static MethodInfo FindFilter(Type type) => type.GetMethod("IsGamePointer", Static, null,
            new[] { typeof(PointerEvent).MakeByRefType() }, null);

        private static Type[] LoadableTypes(Assembly asm)
        {
            try { return asm.GetTypes(); }
            catch (ReflectionTypeLoadException rtle) { return FilterNulls(rtle.Types); }
            catch { return new Type[0]; }
        }

        private static Type[] FilterNulls(IEnumerable<Type> types)
        {
            List<Type> list = new List<Type>();
            if (types == null) return list.ToArray();
            foreach (Type t in types) if (t != null) list.Add(t);
            return list.ToArray();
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

        private static Assembly[] GetAssemblies()
        {
            try { return AppDomain.CurrentDomain.GetAssemblies(); }
            catch { return new Assembly[0]; }
        }
    }
}
