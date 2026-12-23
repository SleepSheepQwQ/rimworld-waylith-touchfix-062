using System;
using System.IO;
using System.Reflection;
using HarmonyLib;

namespace AgentTouchFix
{
    /// <summary>
    /// 1.30.7: event-driven Up -> SecondUp hand-off for TouchGestureEngine.
    ///
    /// Root cause (verified against struct.cs:404-438 / :488-498): TouchGestureEngine.Up(float,float,long)
    /// in the Two state jumps straight to Idle and never calls SecondUp, so the Resume/Ignore
    /// hand-off that SecondUp(time, twoX, twoY) is responsible for is lost. We intercept Up while
    /// the engine is in the Two state, read the recorded two-finger point (twoX/twoY) and invoke
    /// SecondUp directly, then skip the original Up so its trailing state=Idle cannot overwrite the
    /// state SecondUp just set.
    ///
    /// Reflection-only (no PortUI/RwHost/UnityEngine compile-time dependency), fail soft.
    /// Switch: agenttouchfix.upsecond (default on; agenttouchfix.upsecond.off disables).
    /// </summary>
    [HarmonyPatch]
    internal static class UpSecondUpPatch
    {
        internal const string FlagPath = "/data/data/com.ports1de.waylith/files/game/agenttouchfix.upsecond";

        private static bool _resolved;
        private static bool _enabled = true;   // default on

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

        /// <summary>Resolve the live TouchGestureEngine type (Ports1de first, then PortUI).</summary>
        internal static MethodInfo TargetMethod()
        {
            Type t = Refl.TPrefer("PortUI", "Ports1de.TouchGestureEngine");
            if (t == null) t = Refl.TPrefer("PortUI", "PortUI.TouchGestureEngine");
            if (t == null) return null;
            return Refl.M(t, "Up");
        }

        static bool Prefix(object __instance, float px, float py, long time)
        {
            if (!Enabled) return true;
            try
            {
                if (__instance == null) return true;
                Type t = __instance.GetType();
                if (!IsTwoState(__instance, t)) return true;

                FieldInfo sx = Refl.F(t, "twoX");
                FieldInfo sy = Refl.F(t, "twoY");
                float rx = px, ry = py;
                if (sx != null && sy != null)
                {
                    rx = (float)sx.GetValue(__instance);
                    ry = (float)sy.GetValue(__instance);
                }

                MethodInfo su = Refl.M(t, "SecondUp");
                if (su == null) return true;
                su.Invoke(__instance, new object[] { time, rx, ry });
                return false;   // skip original Up so its state=Idle cannot clobber SecondUp's Resume/Ignore
            }
            catch (Exception e)
            {
                Refl.Err("upsecond: " + e.Message);
                return true;
            }
        }

        private static bool IsTwoState(object engine, Type t)
        {
            FieldInfo f = Refl.F(t, "state");
            if (f == null) return false;
            object s;
            try { s = f.GetValue(engine); } catch { return false; }
            if (s == null) return false;
            Type stateType = t.GetNestedType("State", BindingFlags.NonPublic);
            if (stateType == null) return false;
            string name = Enum.GetName(stateType, s);
            return name == "Two";
        }
    }

    /// <summary>
    /// 1.30.7: reject a SecondDown that arrives while the engine is still Idle. A second finger
    /// going down before the first finger is tracked is a mismatched down - the only entry point
    /// for a phantom Two state. Rejecting it at the gate prevents the phantom from ever forming,
    /// which the Up->SecondUp hand-off alone cannot repair (an in-progress zoom is already
    /// happening while the fingers are still down).
    ///
    /// Switch: agenttouchfix.seconddownidle (default on; agenttouchfix.seconddownidle.off disables).
    /// </summary>
    [HarmonyPatch]
    internal static class SecondDownIdlePatch
    {
        internal const string FlagPath = "/data/data/com.ports1de.waylith/files/game/agenttouchfix.seconddownidle";

        private static bool _resolved;
        private static bool _enabled = true;   // default on
        private static bool _logged;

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

        /// <summary>Resolve the live TouchGestureEngine type (Ports1de first, then PortUI).</summary>
        internal static MethodInfo TargetMethod()
        {
            Type t = Refl.TPrefer("PortUI", "Ports1de.TouchGestureEngine");
            if (t == null) t = Refl.TPrefer("PortUI", "PortUI.TouchGestureEngine");
            if (t == null) return null;
            return Refl.M(t, "SecondDown");
        }

        static bool Prefix(object __instance)
        {
            if (!Enabled) return true;
            try
            {
                if (__instance == null) return true;
                Type t = __instance.GetType();
                FieldInfo f = Refl.F(t, "state");
                if (f == null) return true;
                object s;
                try { s = f.GetValue(__instance); } catch { return true; }
                if (s == null) return true;
                Type stateType = t.GetNestedType("State", BindingFlags.NonPublic);
                if (stateType == null) return true;
                string name = Enum.GetName(stateType, s);
                if (name == "Idle")
                {
                    if (!_logged)
                    {
                        _logged = true;
                        Refl.Info("second-down while Idle ignored");
                    }
                    return false;   // swallow the mismatched second down
                }
                return true;
            }
            catch (Exception e)
            {
                Refl.Err("seconddownidle: " + e.Message);
                return true;
            }
        }
    }
}
