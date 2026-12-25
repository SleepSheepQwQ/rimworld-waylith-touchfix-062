using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;

namespace AgentTouchFix
{
    /// <summary>
    /// 1.31.2: single-point root fix for the "left click stuck until restart" bug, now aimed at the
    /// correct class: RimWorld's own WindowInputBridge.OnButton(window, in PointerEvent, bool).
    ///
    /// Root cause (verified against the decompiled RimWorld bridge): OnButton guards every RELEASE
    /// behind IsGamePointer(e) (`if (!IsGamePointer) return;`), so once the primary pointer switches
    /// the OLD pointer's release is dropped and UnityEngine.Input.GetMouseButton(0) stays true until
    /// the process restarts (InputRuntime.QueueMouseButton only writes on a real state flip). The
    /// native guard is only meant to filter presses, never releases.
    ///
    /// Fix = one prefix on the bridge's OnButton, symmetric per button (按下谁记账、抬起谁放行，与
    /// IsPrimary 无关):
    ///   - pressed == true  -> native handles the press; record the button in Raised[btn].
    ///   - pressed == false -> if Raised[btn] was recorded, feed the release straight into
    ///     InputSystem.QueueMouseButton((int)e.Button, false, _position) and return false; otherwise
    ///     native handles a game-pointer release normally.
    ///
    /// One line: whoever is pressed is recorded, whoever is released is let through - independent
    /// of IsPrimary / IsGamePointer.
    ///
    /// Reflection-only (no Waylith/UnityEngine compile-time dependency), fail soft. The bridge type is
    /// located at runtime by METHOD SIGNATURE only (never by namespace/type name): a type that has an
    /// instance-or-static OnButton(window, ref PointerEvent, bool) AND an IsGamePointer(ref PointerEvent)
    /// returning bool. All loaded assemblies are scanned; on a hit we log the type full name, the
    /// method signature and the parameter types. Multiple hits prefer the one whose OnButton param[1]
    /// element type name ends in "PointerEvent"; if still ambiguous every candidate is installed.
    /// Switch: agenttouchfix.windowrelease.off (default on).
    /// </summary>
    internal static class WindowBridgeReleasePatch
    {
        internal const string FlagPath = "/data/data/com.ports1de.waylith/files/game/agenttouchfix.windowrelease";

        private sealed class BridgeContext
        {
            public Type Bridge;
            public Type PointerEvent;
            public FieldInfo ButtonField;
            public FieldInfo PositionField;
            public FieldInfo KindField;
            public FieldInfo PrimaryField;
            public Delegate IsGamePointer;
        }

        private static readonly List<BridgeContext> Contexts = new List<BridgeContext>();
        private static MethodInfo _queueMouseButton;   // InputSystem.QueueMouseButton(int,bool,Vector2) - shared
        private static bool _resolved;
        private static bool _retryQueued;
        private static bool _enabled = true;   // default on
        private static readonly bool[] Raised = new bool[3];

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

                // Multiple hits: prefer the one whose OnButton param[1] element type name ends in
                // "PointerEvent". Still ambiguous -> install every candidate.
                List<Type> preferred = new List<Type>();
                for (int i = 0; i < candidates.Count; i++)
                    if (PointerEventSuffix(candidates[i])) preferred.Add(candidates[i]);
                List<Type> chosen = preferred.Count > 0 ? preferred : candidates;

                if (chosen.Count > 1)
                {
                    Refl.Info("windowrelease: multiple bridge candidates, installing all: "
                        + string.Join(", ", FullNames(chosen)));
                }

                int installed = 0;
                for (int i = 0; i < chosen.Count; i++)
                    if (InstallOne(chosen[i], ref ok, ref skipped, ref failed)) installed++;

                if (installed == 0) skipped++;
            }
            catch (Exception e)
            {
                Refl.Err("windowrelease: install failed: " + e.GetType().Name + ": " + e.Message);
                failed++;
            }
        }

        private static bool InstallOne(Type bridge, ref int ok, ref int skipped, ref int failed)
        {
            MethodInfo onButton = Refl.M(bridge, "OnButton");
            if (onButton == null) { Refl.Err("windowrelease: OnButton missing on " + bridge.FullName); skipped++; return false; }
            ParameterInfo[] pb = onButton.GetParameters();
            if (pb.Length < 3) { Refl.Err("windowrelease: OnButton signature unexpected on " + bridge.FullName); skipped++; return false; }
            if (pb[2].ParameterType != typeof(bool)) { Refl.Err("windowrelease: OnButton 3rd param not bool on " + bridge.FullName); skipped++; return false; }
            Type eRef = pb[1].ParameterType;
            Type pointerEvent = eRef.IsByRef ? eRef.GetElementType() : eRef;
            if (pointerEvent == null) { Refl.Err("windowrelease: PointerEvent type unresolved on " + bridge.FullName); skipped++; return false; }

            BridgeContext ctx = new BridgeContext
            {
                Bridge = bridge,
                PointerEvent = pointerEvent,
                ButtonField = FindField(pointerEvent, "Button"),
                PositionField = FindField(bridge, "_position"),
                KindField = FindField(pointerEvent, "Kind"),
                PrimaryField = FindField(pointerEvent, "IsPrimary"),
                IsGamePointer = BindIsGamePointer(bridge, pointerEvent),
            };

            Type inputSystem = FindTypeByName("UnityEngine.InputSystem.InputSystem");
            if (inputSystem == null) { Refl.Err("windowrelease: InputSystem type not found"); skipped++; return false; }
            if (_queueMouseButton == null) _queueMouseButton = FindQueueMouseButton(inputSystem);
            if (_queueMouseButton == null) { Refl.Err("windowrelease: QueueMouseButton not found"); skipped++; return false; }

            Bootstrap.Add("windowrelease " + bridge.FullName + ".OnButton",
                () => Refl.M(bridge, "OnButton"),
                Closed("OnButtonPrefix", pointerEvent), null, -1, ref ok, ref skipped, ref failed);

            Contexts.Add(ctx);

            Refl.Info("windowrelease resolved bridge=" + bridge.FullName
                + " pointerEvent=" + pointerEvent.FullName
                + " onButton=" + DescribeOnButton(onButton)
                + " inputSystem=" + inputSystem.FullName);
            return true;
        }

        // ---- generic patch method, closed over the live PointerEvent type ----

        internal static bool OnButtonPrefix<TEvent>(object __instance, object window, ref TEvent e, bool pressed)
        {
            if (!Enabled) return true;
            try
            {
                BridgeContext ctx = ContextFor(__instance);
                if (ctx == null) return true;
                int btn = -1;   // same extraction as ReleaseButton; -1 when unresolvable
                try
                {
                    if (ctx.ButtonField != null) btn = Convert.ToInt32(ctx.ButtonField.GetValue(e));
                }
                catch { }
                // 按下谁记账、抬起谁放行，与 IsPrimary 无关
                if (pressed)
                {
                    if (IsGamePointer(ctx, e) && btn >= 0 && btn <= 2) Raised[btn] = true;
                    return true;
                }
                if (btn >= 0 && btn <= 2)
                {
                    if (!Raised[btn]) return true;
                    Raised[btn] = false;
                    LogFirstHit(ctx, __instance, e);
                    ReleaseButton(ctx, __instance, e);
                    return false;
                }
                // Button unknown: sweep every recorded button and release whatever is pending.
                bool released = false;
                for (int i = 0; i < 3; i++)
                {
                    if (!Raised[i]) continue;
                    Raised[i] = false;
                    ReleaseButton(ctx, __instance, e);
                    released = true;
                }
                if (!released) return true;
                LogFirstHit(ctx, __instance, e);
                return false;
            }
            catch (Exception ex) { Refl.Err("windowrelease release: " + ex.GetType().Name + ": " + ex.Message); return true; }
        }

        // ---- reflective helpers ----

        private static bool _firstHitLogged;

        // Logs the first real interception exactly once: which button we released and where.
        private static void LogFirstHit(BridgeContext ctx, object __instance, object e)
        {
            if (_firstHitLogged) return;
            _firstHitLogged = true;
            int button = -1;
            string posText = "?";
            try
            {
                if (ctx.ButtonField != null) button = Convert.ToInt32(ctx.ButtonField.GetValue(e));
                object pos = ctx.PositionField != null ? ctx.PositionField.GetValue(__instance) : null;
                if (pos != null)
                {
                    System.Reflection.FieldInfo xf = pos.GetType().GetField("x");
                    System.Reflection.FieldInfo yf = pos.GetType().GetField("y");
                    if (xf != null && yf != null) posText = xf.GetValue(pos) + "," + yf.GetValue(pos);
                    else posText = pos.ToString();
                }
            }
            catch { }
            Refl.Info("windowrelease hit: released button=" + button + " pos=" + posText);
        }

        private static BridgeContext ContextFor(object instance)
        {
            if (instance == null) return null;
            Type t = instance.GetType();
            for (int i = 0; i < Contexts.Count; i++)
                if (Contexts[i].Bridge == t) return Contexts[i];
            return null;
        }

        private static bool IsGamePointer(BridgeContext ctx, object e)
        {
            if (ctx.IsGamePointer != null)
            {
                try
                {
                    object r = ctx.IsGamePointer.DynamicInvoke(e);
                    return r is bool b && b;
                }
                catch { /* fall through to field mirror below */ }
            }
            // Mirror WindowInputBridge.IsGamePointer: Kind != 1 -> IsPrimary; else true.
            object kind = ctx.KindField != null ? ctx.KindField.GetValue(e) : null;
            if (kind != null && Convert.ToInt32(kind) != 1)
            {
                object primary = ctx.PrimaryField != null ? ctx.PrimaryField.GetValue(e) : null;
                return primary != null && (bool)primary;
            }
            return true;
        }

        private static void ReleaseButton(BridgeContext ctx, object __instance, object e)
        {
            if (_queueMouseButton == null || ctx.PositionField == null) return;
            object btn = ctx.ButtonField != null ? ctx.ButtonField.GetValue(e) : null;   // Nullable<PointerButton>: null or boxed PointerButton
            int buttonIndex;
            if (btn == null)
            {
                // Nullable<PointerButton> with no value: no specific button to release, so fall
                // back to releasing the primary (left / 0) button instead of leaving it stuck.
                buttonIndex = 0;
            }
            else
            {
                buttonIndex = Convert.ToInt32(btn);
            }
            object pos = ctx.PositionField.GetValue(__instance);   // UnityEngine.Vector2
            _queueMouseButton.Invoke(null, new object[] { buttonIndex, false, pos });
        }

        private static Delegate BindIsGamePointer(Type bridge, Type pointerEvent)
        {
            MethodInfo mi = Refl.M(bridge, "IsGamePointer");
            if (mi == null || !mi.IsStatic) return null;
            try
            {
                Type delType = typeof(Func<,>).MakeGenericType(pointerEvent, typeof(bool));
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
                        if (ResolveCandidates(out _).Count > 0)
                            Refl.Info("windowrelease: retry resolved bridge after delay");
                        else
                            Refl.Err("windowrelease: retry still found no bridge type");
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

        private static bool MatchesBridge(Type t)
        {
            if (t == null) return false;
            try
            {
                if (!HasOnButton(t)) return false;
                return HasIsGamePointer(t);
            }
            catch { }
            return false;
        }

        private static bool HasOnButton(Type t)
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
            return false;
        }

        private static bool HasIsGamePointer(Type t)
        {
            MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++)
            {
                MethodInfo m = ms[i];
                if (m.Name != "IsGamePointer") continue;
                ParameterInfo[] p = m.GetParameters();
                if (p.Length != 1) continue;
                if (!p[0].ParameterType.IsByRef) continue;
                if (m.ReturnType != typeof(bool)) continue;
                return true;
            }
            return false;
        }

        private static bool PointerEventSuffix(Type t)
        {
            MethodInfo onButton = FindOnButton(t);
            if (onButton == null) return false;
            ParameterInfo[] p = onButton.GetParameters();
            if (p.Length < 2) return false;
            Type eRef = p[1].ParameterType;
            Type elem = eRef.IsByRef ? eRef.GetElementType() : eRef;
            return elem != null && elem.Name.EndsWith("PointerEvent", StringComparison.Ordinal);
        }

        private static MethodInfo FindOnButton(Type t)
        {
            MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++)
                if (ms[i].Name == "OnButton") return ms[i];
            return null;
        }

        private static string DescribeOnButton(MethodInfo m)
        {
            try
            {
                ParameterInfo[] p = m.GetParameters();
                string[] parts = new string[p.Length];
                for (int i = 0; i < p.Length; i++)
                {
                    Type pt = p[i].ParameterType;
                    parts[i] = (pt.IsByRef ? "ref " : "") + (pt.IsByRef ? pt.GetElementType().Name : pt.Name);
                }
                return "OnButton(" + string.Join(", ", parts) + ")";
            }
            catch { return "OnButton(?)"; }
        }

        private static string[] FullNames(List<Type> types)
        {
            string[] names = new string[types.Count];
            for (int i = 0; i < types.Count; i++) names[i] = types[i].FullName;
            return names;
        }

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
