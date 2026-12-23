using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace AgentTouchFix
{
    /// <summary>
    /// Waylith 0.0.62 touch regression fix:
    ///   EdgeScreenScroll forced false — PortUI's TouchEdgeScroll prefix unconditionally sets
    ///   the getter to false in touch mode, making the setting untoggleable.
    ///
    /// Fix 1 (pickerBounds staleness) was removed: native resets pickerBounds every repaint frame.
    /// Fix 2 (nativeTarget stale IsTargeting) is kept: nativeTarget is only recomputed in
    /// MobileTouchInput.Process (PortUI.decompiled.cs:14641), but Enqueue is called by the gesture
    /// engine outside Process, so on the frame targeting exits it reads a stale value and drops
    /// Begin/Move/End touches. See docs/CLEANUP-062.md.
    /// </summary>
    internal static class EdgeScrollFix
    {
        // -----------------------------------------------------------------------
        // Fix 2: nativeTarget stale IsTargeting
        // -----------------------------------------------------------------------

        /// <summary>
        /// Prefix on PortUI.MobileTouchInput.Enqueue. Clear stale nativeTarget before the
        /// original method checks it, so touch signals are not dropped on a stale IsTargeting.
        /// </summary>
        internal static bool Enqueue_Prefix(int signal, float x, float y)
        {
            ClearStaleNativeTarget();
            return true;
        }

        private static void ClearStaleNativeTarget()
        {
            try
            {
                FieldInfo fi = GetNativeTargetField();
                if (fi == null) return;
                bool stale = (bool)fi.GetValue(null);
                if (!stale) return;

                if (!IsActuallyTargeting())
                {
                    fi.SetValue(null, false);
                    Refl.Info("nativeTarget cleared in Enqueue (stale targeter state)");
                }
            }
            catch { }
        }

        private static FieldInfo GetNativeTargetField()
        {
            Type mti = Refl.TPrefer("PortUI", "PortUI.MobileTouchInput");
            if (mti == null) return null;
            return Refl.F(mti, "nativeTarget");
        }

        private static bool IsActuallyTargeting()
        {
            try
            {
                object mapUI = Find.MapUI;
                if (mapUI == null) return false;
                FieldInfo targeterField = mapUI.GetType().GetField("targeter",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (targeterField == null) return false;
                object targeter = targeterField.GetValue(mapUI);
                if (targeter == null) return false;
                PropertyInfo isTargeting = targeter.GetType().GetProperty("IsTargeting",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (isTargeting == null) return false;
                return (bool)isTargeting.GetValue(targeter, null);
            }
            catch { return false; }
        }

        // -----------------------------------------------------------------------
        // Fix 3: EdgeScreenScroll forced false
        // -----------------------------------------------------------------------

        /// <summary>
        /// Prefix on PortUI.LegacyMobileControls.TouchEdgeScroll. PortUI's TouchEdgeScroll is
        /// itself a Harmony prefix on Prefs.EdgeScreenScroll getter that unconditionally sets
        /// the ref bool to false when touch mode is on. By returning false from this prefix, we
        /// skip PortUI's forced-false, letting the original Prefs.EdgeScreenScroll getter return
        /// the user's stored value. The setting becomes toggleable again.
        ///
        /// NB: the parameter MUST NOT be named __result. TouchEdgeScroll returns void, so Harmony
        /// treats a prefix parameter literally named __result as the "result" of a value-returning
        /// method and throws "A void operation has no result" at patch time (Harmony 2.x). A plain
        /// ref parameter named `result` binds normally and the prefix still returns bool to skip.
        /// </summary>
        internal static bool TouchEdgeScroll_Prefix(ref bool result)
        {
            return false;
        }
    }
}
