using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Host
{
    // Diagnostic, NOT a mod or a requirement that future fixes preserve the bug.
    // Run last in a disposable process. No Harmony installation or live game.
    static class BottomRegionProbe
    {
        const BindingFlags S = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        const BindingFlags I = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static object Blank(Type t) => RuntimeHelpers.GetUninitializedObject(t);

        public static bool Run(string portPath)
        {
            Console.WriteLine("=== Investigate 0.0.62: empty grid, seeded history, manual PortUI hooks ===");
            try
            {
                var port = Assembly.LoadFrom(portPath).GetType("PortUI.LegacyMobileControls", true);
                var game = typeof(Verse.Find).Assembly;
                Type T(string name) => game.GetType(name, true);
                var grid = T("Verse.GizmoGridDrawer");
                var draw = grid.GetMethod("DrawGizmoGrid", S);
                var height = grid.GetField("heightDrawn", S);
                var frame = grid.GetField("heightDrawnFrame", S);
                var recent = grid.GetProperty("HeightDrawnRecently", S);
                var root = Blank(typeof(Verse.Root_Play));
                var ui = Blank(typeof(RimWorld.UIRoot_Play));
                var buttons = Blank(T("RimWorld.MainButtonsRoot"));
                buttons.GetType().GetField("tabs", I).SetValue(buttons, Blank(T("RimWorld.MainTabsRoot")));
                ui.GetType().GetField("mainButtonsRoot", I).SetValue(ui, buttons);
                T("Verse.UIRoot").GetField("windows", I).SetValue(ui, new Verse.WindowStack());
                typeof(Verse.Root).GetField("uiRoot", I).SetValue(root, ui);
                typeof(Verse.Current).GetField("rootInt", S).SetValue(null, root);
                T("Verse.UI").GetField("screenWidth", S).SetValue(null, 1200);
                T("Verse.UI").GetField("screenHeight", S).SetValue(null, 600);
                port.GetField("touch", S).SetValue(null, true);
                Event.current = new Event { type = EventType.Repaint, rawType = EventType.Repaint };
                // DrawGizmoGrid sets the tiny font even when it draws no buttons.
                var lang = T("Verse.LanguageDatabase").GetField("activeLanguage", S);
                var language = Blank(lang.FieldType);
                var info = lang.FieldType.GetField("info", I);
                info.SetValue(language, Blank(info.FieldType));
                lang.SetValue(null, language);
                var architect = T("RimWorld.MainButtonDefOf").GetField("Architect", S);
                if (Verse.Find.MainTabsRoot.OpenTab != null || architect.GetValue(null) != null)
                    throw new InvalidOperationException("Expected an empty tab fixture without loaded defs");
                // Without Def loading null == null would select the Architect branch.
                architect.SetValue(null, Blank(architect.FieldType));
                var empty = Array.CreateInstance(T("Verse.Gizmo"), 0);
                var seen = port.GetField("gizmoSeen", S);
                void Call(string name, params object[] args) => port.GetMethod(name, S).Invoke(null, args);
                void Check(int seed, bool hook, int pass)
                {
                    if (pass == 1)
                    {
                        height.SetValue(null, (float)seed);
                        frame.SetValue(null, Time.frameCount - 10);
                    }
                    seen.SetValue(null, false); // isolate the reset normally made by Prefix
                    draw.Invoke(null, new object[] { empty, 14f, null, null, null, null, false });
                    if (hook) Call("GizmoEnd", 14f);
                    Call("Postfix"); // !ready: publishes without rendering gameplay UI
                    var rects = (Rect[])port.GetMethod("UiRegions", S).Invoke(null, null);
                    bool Hit(float x, float fromBottom) => rects.Any(r => r.Contains(new Vector2(x, 600 - fromBottom)));
                    bool a = Hit(600, 145), b = Hit(600, 185), c = Hit(600, 265), d = Hit(970, 185);
                    float raw = (float)height.GetValue(null), fresh = (float)recent.GetValue(null);
                    Console.WriteLine($"  history={seed} hook={hook} pass={pass} raw={raw} recent={fresh}"
                        + $" seen={seen.GetValue(null)} hits@145/185/265={a}/{b}/{c} right@185={d}");
                    if (raw != seed || fresh != 0 || (bool)seen.GetValue(null) != hook ||
                        a != (hook && seed >= 145) || b != (hook && seed >= 185) || c || d)
                        throw new InvalidOperationException("Unexpected empty-grid geometry");
                }
                Check(0, true, 1);
                Check(153, true, 1);
                Check(242, true, 1);
                Check(242, true, 2);
                Check(242, false, 3);
                Check(153, true, 1);
                Console.WriteLine("  [REPRODUCED] stale height changes published UI membership after an empty draw");
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine("  [INCONCLUSIVE] " + ex);
                return false;
            }
        }
    }
}
