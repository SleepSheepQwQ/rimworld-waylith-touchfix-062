using System;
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
    /// Fix 1 (pickerBounds staleness) and Fix 2 (nativeTarget stale IsTargeting) were removed:
    /// native already resets pickerBounds every repaint frame and recomputes nativeTarget every
    /// frame, so the mod's clearing was redundant.
    /// </summary>
    internal static class EdgeScrollFix
    {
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
