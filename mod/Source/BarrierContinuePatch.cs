using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace AgentTouchFix
{
    /// <summary>
    /// 1.30.7: turn the input barrier's break into a continue in PortUI.MobileTouchInput.Process.
    ///
    /// Root cause: `if (Windows.Any(w => w.absorbInputAroundWindow)) break;` ends the whole
    /// queued-signal loop the moment any window absorbs input, dropping the remaining batch
    /// (including ToolEnd/Up releases). Continue instead keeps draining the queue for the
    /// signals that are not UI-owned, so a release that arrives behind an absorbing window is
    /// not lost.
    ///
    /// Transpiler: find the Enumerable.Any call, the first Brfalse after it (the if) and the
    /// first unconditional Br after that (the break), then retarget the break to the brfalse's
    /// landing point (the loop-continue position). Fail soft: if the pattern is not found the
    /// original instructions are returned unchanged and a warning is logged.
    ///
    /// Switch: agenttouchfix.barriercontinue (default on; agenttouchfix.barriercontinue.off disables).
    /// </summary>
    internal static class BarrierContinuePatch
    {
        internal const string FlagPath = "/data/data/com.ports1de.waylith/files/game/agenttouchfix.barriercontinue";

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

        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            if (!Enabled) return instructions;
            try
            {
                List<CodeInstruction> list = new List<CodeInstruction>(instructions);

                // i = index of the Enumerable.Any call (the barrier predicate).
                int i = -1;
                for (int n = 0; n < list.Count; n++)
                {
                    MethodInfo called = list[n].operand as MethodInfo;
                    if (called != null
                        && called.DeclaringType == typeof(System.Linq.Enumerable)
                        && called.Name == "Any")
                    {
                        i = n;
                        break;
                    }
                }
                if (i < 0)
                {
                    Refl.Warn("barrier break->continue: pattern not found (Enumerable.Any missing)");
                    return instructions;
                }

                // j = first Brfalse/Brfalse_S after the Any call (the if).
                int j = -1;
                for (int n = i + 1; n < list.Count; n++)
                {
                    if (list[n].opcode == OpCodes.Brfalse || list[n].opcode == OpCodes.Brfalse_S)
                    {
                        j = n;
                        break;
                    }
                }
                if (j < 0)
                {
                    Refl.Warn("barrier break->continue: pattern not found (brfalse missing)");
                    return instructions;
                }

                // k = first unconditional Br/Br_S after the brfalse (the break).
                int k = -1;
                for (int n = j + 1; n < list.Count; n++)
                {
                    if (list[n].opcode == OpCodes.Br || list[n].opcode == OpCodes.Br_S)
                    {
                        k = n;
                        break;
                    }
                }
                if (k < 0)
                {
                    Refl.Warn("barrier break->continue: pattern not found (br missing)");
                    return instructions;
                }

                // Retarget the break to the brfalse landing point (= loop-continue position).
                Label continueLabel = list[j].operand as Label;
                if (continueLabel == null)
                {
                    Refl.Warn("barrier break->continue: pattern not found (brfalse target null)");
                    return instructions;
                }
                list[k].operand = continueLabel;

                Refl.Info("barrier break->continue applied");
                return list;
            }
            catch (System.Exception e)
            {
                Refl.Err("barrier break->continue: " + e.Message);
                return instructions;
            }
        }
    }
}
