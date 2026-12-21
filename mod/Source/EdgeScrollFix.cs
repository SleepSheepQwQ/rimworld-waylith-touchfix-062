using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace AgentTouchFix
{
    /// <summary>
    /// Waylith 0.0.62 touch regression fixes:
    ///   1. pickerBounds staleness — stale picker rect persists in ownRegions after gravship
    ///      landing ends, blocking bottom-area touches ("像另一根手指按住").
    ///   2. nativeTarget drops all touches — stale IsTargeting state short-circuits the entire
    ///      touch pipeline ("上下拖变缩放、左右滑变框选").
    ///   3. EdgeScreenScroll forced false — PortUI's TouchEdgeScroll prefix unconditionally sets
    ///      the getter to false in touch mode, making the setting untoggleable.
    /// </summary>
    internal static class EdgeScrollFix
    {
        // -----------------------------------------------------------------------
        // Fix 1: pickerBounds staleness
        // -----------------------------------------------------------------------

        /// <summary>
        /// Prefix on PortUI.LegacyMobileControls.ObservePicker. ObservePicker is called every
        /// frame via the transpiler-inserted call in TileSelectorOnGUI. When PickingDestination
        /// is false (gravship landing ended), clear the stale pickerBounds so Draw() no longer
        /// publishes it as an input-blocking region.
        /// </summary>
        internal static bool ObservePicker_Prefix(Rect panel)
        {
            if (!IsPickingDestination())
            {
                ClearPickerBounds();
            }
            return true;
        }

        private static bool IsPickingDestination()
        {
            try
            {
                Type lmc = Refl.TPrefer("PortUI", "PortUI.LegacyMobileControls");
                if (lmc == null) return false;
                PropertyInfo pi = Refl.Prop(lmc, "PickingDestination");
                if (pi == null) return false;
                return (bool)pi.GetValue(null, null);
            }
            catch { return false; }
        }

        private static void ClearPickerBounds()
        {
            try
            {
                Type lmc = Refl.TPrefer("PortUI", "PortUI.LegacyMobileControls");
                if (lmc == null) return;
                FieldInfo fi = Refl.F(lmc, "pickerBounds");
                if (fi != null)
                {
                    fi.SetValue(null, new Rect());
                }
            }
            catch { }
        }

        // -----------------------------------------------------------------------
        // Fix 2: nativeTarget stale IsTargeting
        // -----------------------------------------------------------------------

        /// <summary>
        /// Postfix on PortUI.MobileTouchInput.Process. After Process returns (even on early
        /// return via nativeTarget), clear nativeTarget if the targeter is no longer actually
        /// targeting. This prevents stale nativeTarget from persisting across frames and
        /// dropping all queued touch commands.
        /// </summary>
        internal static void Process_Postfix()
        {
            try
            {
                Type mti = Refl.TPrefer("PortUI", "PortUI.MobileTouchInput");
                if (mti == null) return;
                FieldInfo fi = Refl.F(mti, "nativeTarget");
                if (fi == null) return;
                bool stale = (bool)fi.GetValue(null);
                if (!stale) return;

                MapInterface mapUI = Find.MapUI;
                Targeter targeter = mapUI != null ? mapUI.targeter : null;
                bool actuallyTargeting = targeter != null && targeter.IsTargeting;
                if (!actuallyTargeting)
                {
                    fi.SetValue(null, false);
                    Refl.Info("nativeTarget cleared (stale targeter state)");
                }
            }
            catch { }
        }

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
                Type mti = Refl.TPrefer("PortUI", "PortUI.MobileTouchInput");
                if (mti == null) return;
                FieldInfo fi = Refl.F(mti, "nativeTarget");
                if (fi == null) return;
                bool stale = (bool)fi.GetValue(null);
                if (!stale) return;

                MapInterface mapUI = Find.MapUI;
                Targeter targeter = mapUI != null ? mapUI.targeter : null;
                if (targeter == null || !targeter.IsTargeting)
                {
                    fi.SetValue(null, false);
                    Refl.Info("nativeTarget cleared in Enqueue (stale targeter state)");
                }
            }
            catch { }
        }

        // -----------------------------------------------------------------------
        // Fix 3: EdgeScreenScroll forced false
        // -----------------------------------------------------------------------

        /// <summary>
        /// Prefix on PortUI.LegacyMobileControls.TouchEdgeScroll. PortUI's TouchEdgeScroll is
        /// itself a Harmony prefix on Prefs.EdgeScreenScroll getter that unconditionally sets
        /// __result = false when touch mode is on. By returning false from this prefix, we
        /// skip PortUI's forced-false, letting the original Prefs.EdgeScreenScroll getter return
        /// the user's stored value. The setting becomes toggleable again.
        /// </summary>
        internal static bool TouchEdgeScroll_Prefix(ref bool __result)
        {
            return false;
        }
    }
}
