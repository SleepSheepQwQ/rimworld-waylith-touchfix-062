using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace AgentTouchFix
{
    /// <summary>
    /// Waylith 0.0.62 touch regression fix:
    ///   Fix 2 (nativeTarget stale IsTargeting) is kept: nativeTarget is only recomputed in
    /// MobileTouchInput.Process (PortUI.decompiled.cs:14641), but Enqueue is called by the gesture
    /// engine outside Process, so on the frame targeting exits it reads a stale value and drops
    /// Begin/Move/End touches. See docs/CLEANUP-062.md.
    ///
    /// Fix 1 (pickerBounds staleness) and Fix 3 (EdgeScreenScroll forced false) were removed:
    /// native resets pickerBounds every repaint frame, and PortUI's own Harmony prefix on
    /// Prefs.EdgeScreenScroll (LegacyMobileControls.TouchEdgeScroll, LegacyMobileControls.cs:406-411)
    /// already forces the getter false in touch mode. That native prefix is installed via the
    /// UiInstallStages "controls" stage and is NOT gated by Bootstrap.External, so it stays active
    /// while this mod is loaded; our secondary prefix could never bind (by-name binding on a void
    /// single-ref method) and would only break the native semantics. Deleted — native covers it.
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

    }
}
