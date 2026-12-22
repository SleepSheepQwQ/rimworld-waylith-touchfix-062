using Verse;
using UnityEngine;

namespace AgentTouchFix
{
    public sealed class TouchFixSettings : ModSettings
    {
        public volatile bool checkboxFixEnabled = true;
        public volatile bool textFixEnabled = false;
        public volatile bool tooltipFixEnabled = true;
        public volatile bool touchUiFixEnabled = true;
        public volatile bool menuPlacementFixEnabled = true;
        public volatile bool gestureFixEnabled = true;
        public volatile bool devFixEnabled = true;
        public volatile bool doubleTapEnabled = true;
        public volatile bool mouseFixEnabled = true;
        public volatile bool lifecycleEnabled = true;
        public volatile bool pickFixEnabled = true;
        public volatile bool guardEnabled = true;
        public volatile bool pinchGuardEnabled = false;
        public volatile bool diagnosticLoggingEnabled = false;
        public override void ExposeData()
        {
            base.ExposeData();
            bool lifecycle = lifecycleEnabled;
            Scribe_Values.Look(ref lifecycle, "lifecycleEnabled", true);
            lifecycleEnabled = lifecycle;
            bool checkboxFixEnabledValue = checkboxFixEnabled;
            Scribe_Values.Look(ref checkboxFixEnabledValue, "checkboxFixEnabled", true);
            checkboxFixEnabled = checkboxFixEnabledValue;
            bool textFixEnabledValue = textFixEnabled;
            Scribe_Values.Look(ref textFixEnabledValue, "textFixEnabled", false);
            textFixEnabled = textFixEnabledValue;
            bool tooltipFixEnabledValue = tooltipFixEnabled;
            Scribe_Values.Look(ref tooltipFixEnabledValue, "tooltipFixEnabled", true);
            tooltipFixEnabled = tooltipFixEnabledValue;
            bool touchUiFixEnabledValue = touchUiFixEnabled;
            Scribe_Values.Look(ref touchUiFixEnabledValue, "touchUiFixEnabled", true);
            touchUiFixEnabled = touchUiFixEnabledValue;

            bool menuPlacementFixEnabledValue = menuPlacementFixEnabled;
            Scribe_Values.Look(ref menuPlacementFixEnabledValue, "menuPlacementFixEnabled", true);
            menuPlacementFixEnabled = menuPlacementFixEnabledValue;

            bool gestureFixEnabledValue = gestureFixEnabled;
            Scribe_Values.Look(ref gestureFixEnabledValue, "gestureFixEnabled", true);
            gestureFixEnabled = gestureFixEnabledValue;
            bool devFixEnabledValue = devFixEnabled;
            Scribe_Values.Look(ref devFixEnabledValue, "devFixEnabled", true);
            devFixEnabled = devFixEnabledValue;
            bool doubleTapEnabledValue = doubleTapEnabled;
            Scribe_Values.Look(ref doubleTapEnabledValue, "doubleTapEnabled", true);
            doubleTapEnabled = doubleTapEnabledValue;
            bool mouseFixEnabledValue = mouseFixEnabled;
            Scribe_Values.Look(ref mouseFixEnabledValue, "mouseFixEnabled", true);
            mouseFixEnabled = mouseFixEnabledValue;
            bool pickFixEnabledValue = pickFixEnabled;
            Scribe_Values.Look(ref pickFixEnabledValue, "pickFixEnabled", true);
            pickFixEnabled = pickFixEnabledValue;
            bool guardEnabledValue = guardEnabled;
            Scribe_Values.Look(ref guardEnabledValue, "guardEnabled", true);
            guardEnabled = guardEnabledValue;
            bool pinchGuardEnabledValue = pinchGuardEnabled;
            Scribe_Values.Look(ref pinchGuardEnabledValue, "pinchGuardEnabled", false);
            pinchGuardEnabled = pinchGuardEnabledValue;
            bool diagnosticLoggingEnabledValue = diagnosticLoggingEnabled;
            Scribe_Values.Look(ref diagnosticLoggingEnabledValue, "diagnosticLoggingEnabled", false);
            diagnosticLoggingEnabled = diagnosticLoggingEnabledValue;
        }
    }
    public sealed class TouchFixSettingsMod : Mod
    {
        private static volatile TouchFixSettings settings;
        internal static bool CheckboxFixEnabled => settings == null || settings.checkboxFixEnabled;
        internal static bool TextFixEnabled => settings != null && settings.textFixEnabled;
        internal static bool TextFixActive;
        internal static bool TooltipFixEnabled => settings == null || settings.tooltipFixEnabled;
        internal static bool TouchUiFixEnabled => settings == null || settings.touchUiFixEnabled;
        internal static bool MenuPlacementFixEnabled => settings == null || settings.menuPlacementFixEnabled;
        internal static bool GestureFixEnabled => settings == null || settings.gestureFixEnabled;
        internal static bool DevFixEnabled => settings == null || settings.devFixEnabled;
        internal static bool DoubleTapEnabled => settings == null || settings.doubleTapEnabled;
        internal static bool LifecycleEnabled => settings == null || settings.lifecycleEnabled;
        internal static bool MouseFixEnabled => settings == null || settings.mouseFixEnabled;
        internal static bool PickFixEnabled => settings == null || settings.pickFixEnabled;
        internal static bool GuardEnabled => settings == null || settings.guardEnabled;
        internal static bool PinchGuardEnabled => settings != null && settings.pinchGuardEnabled;
        internal static bool DiagnosticLoggingEnabled => settings != null && settings.diagnosticLoggingEnabled;
        public TouchFixSettingsMod(ModContentPack content) : base(content) { settings = GetSettings<TouchFixSettings>(); }
        public override string SettingsCategory() => "WTIO_Settings_Category".Translate();
        private bool DrawSwitch(Rect r, string label, bool value, bool available = true)
        {
            float bw = 110f;
            Widgets.Label(new Rect(r.x, r.y, r.width - bw - 8f, r.height), label);
            return Widgets.ButtonText(new Rect(r.xMax - bw, r.y, bw, r.height), available ? (value ? "WTIO_Settings_On".Translate() : "WTIO_Settings_Off".Translate()) : "WTIO_Settings_Unavailable".Translate(), true, true, available);
        }
        public override void DoSettingsWindowContents(Rect inRect)
        {
            float x = inRect.x + 8f, y = inRect.y + 4f, w = inRect.width - 16f;
            float h = 32f;
            if (DrawSwitch(new Rect(x, y, w, h), "WTIO_Settings_Checkbox".Translate(), CheckboxFixEnabled, ToggleFixPatches.Available))
            {
                settings.checkboxFixEnabled = !settings.checkboxFixEnabled;
                ToggleFixPatches.ResetDedup();
                WriteSettings();
            }
            y += h + 3f;
#if WTIO_IME
            if (DrawSwitch(new Rect(x, y, w, h), "WTIO_Settings_IME".Translate(), TextFixEnabled))
            {
                settings.textFixEnabled = !settings.textFixEnabled;
                WriteSettings();
            }
            y += h + 3f;
#endif
            if (DrawSwitch(new Rect(x, y, w, h), "WTIO_Settings_Tooltip".Translate(), TooltipFixEnabled))
            {
                settings.tooltipFixEnabled = !settings.tooltipFixEnabled;
                WriteSettings();
            }
            y += h + 3f;
            if (DrawSwitch(new Rect(x, y, w, h), "WTIO_Settings_TouchUi".Translate(), TouchUiFixEnabled))
            {
                settings.touchUiFixEnabled = !settings.touchUiFixEnabled;
                WriteSettings();
            }
            y += h + 3f;
            if (DrawSwitch(new Rect(x, y, w, h), "WTIO_Settings_MenuPlacement".Translate(), MenuPlacementFixEnabled))
            {
                settings.menuPlacementFixEnabled = !settings.menuPlacementFixEnabled;
                WriteSettings();
            }
            y += h + 3f;

            if (DrawSwitch(new Rect(x, y, w, h), "WTIO_Settings_Gesture".Translate(), GestureFixEnabled, PointerPatches.Available))
            {
                settings.gestureFixEnabled = !settings.gestureFixEnabled;
                WriteSettings();
            }
            y += h + 3f;
            if (DrawSwitch(new Rect(x, y, w, h), "WTIO_Settings_Developer".Translate(), DevFixEnabled))
            {
                settings.devFixEnabled = !settings.devFixEnabled;
                WriteSettings();
            }
            y += h + 3f;
            if (DrawSwitch(new Rect(x, y, w, h), "WTIO_Settings_DoubleTap".Translate(), DoubleTapEnabled))
            {
                settings.doubleTapEnabled = !settings.doubleTapEnabled;
                WriteSettings();
            }
            y += h + 3f;
            if (DrawSwitch(new Rect(x, y, w, h), "WTIO_Settings_MouseRelease".Translate(), MouseFixEnabled, InputReleasePatches.MouseFixAvailable))
            {
                settings.mouseFixEnabled = !settings.mouseFixEnabled;
                WriteSettings();
            }
            y += h + 3f;
            if (DrawSwitch(new Rect(x, y, w, h), "WTIO_Settings_PrecisePick".Translate(), PickFixEnabled))
            {
                settings.pickFixEnabled = !settings.pickFixEnabled;
                WriteSettings();
            }
            y += h + 3f;
            if (DrawSwitch(new Rect(x, y, w, h), "WTIO_Settings_Guard".Translate(), GuardEnabled))
            {
                settings.guardEnabled = !settings.guardEnabled;
                WriteSettings();
            }
            y += h + 3f;
            if (DrawSwitch(new Rect(x, y, w, h), "WTIO_Settings_Pinch".Translate(), PinchGuardEnabled))
            {
                settings.pinchGuardEnabled = !settings.pinchGuardEnabled;
                WriteSettings();
            }
            y += h + 3f;
            if (DrawSwitch(new Rect(x, y, w, h), "WTIO_Settings_Lifecycle".Translate(), LifecycleEnabled, InputReleasePatches.LifecycleAvailable))
            {
                InputReleasePatches.ClearTrackedKeys();
                settings.lifecycleEnabled = !settings.lifecycleEnabled;
                WriteSettings();
            }
            y += h + 3f;
            if (DrawSwitch(new Rect(x, y, w, h), "WTIO_Settings_Logging".Translate(), DiagnosticLoggingEnabled))
            {
                settings.diagnosticLoggingEnabled = !settings.diagnosticLoggingEnabled;
                Refl.OnLoggingSettingChanged();
                WriteSettings();
            }
            y += h + 3f;
            Widgets.Label(new Rect(x, y + 4f, w, 120f), "WTIO_Settings_Footer".Translate());
        }
    }
}
