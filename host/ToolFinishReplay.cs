using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Host
{
    // Run the two packaged hooks. Stand in for the current map and the toolbar's
    // selection, and count calls at the actual 0.0.62 toolbar entry points.
    static class ToolFinishReplay
    {
        const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static RimWorld.MapInterface map;
        static bool active;
        static int ends, cancels;
        static bool deselected;
        static FieldInfo released;

        static bool Map(ref RimWorld.MapInterface __result) { __result = map; return false; }
        static bool Selector(ref RimWorld.Selector __result) { __result = map.selector; return false; }
        static bool Active(ref bool __result) { __result = active; return false; }
        static bool End()
        {
            ends++;
            if (active) released.SetValue(null, true);
            return false;
        }
        static bool Cancel(bool __0)
        {
            cancels++;
            deselected |= __0;
            active = false;
            released.SetValue(null, false);
            return false;
        }

        public static bool Run(string modPath, string portPath)
        {
            Console.WriteLine("=== ASSERT 12 (hard): post-Process toolbar calls ===");
            try
            {
                var mod = Assembly.LoadFrom(modPath);
                var port = Assembly.LoadFrom(portPath);
                var guard = mod.GetType("AgentTouchFix.ColdStartGestureGuard", true);
                var settings = mod.GetType("AgentTouchFix.TouchFixSettingsMod", true).GetField("settings", Static);
                var options = Activator.CreateInstance(settings.FieldType);
                var enqueue = guard.GetMethod("Enqueue_Prefix", Static).CreateDelegate<Func<int, float, float, bool>>();
                var process = guard.GetMethod("Process_Postfix", Static).CreateDelegate<Action<bool>>();
                var signal = port.GetType("Ports1de.TouchSignal", true);
                var input = port.GetType("PortUI.MobileTouchInput", true);
                var toolbar = port.GetType("PortUI.ContextualActionToolbar", true);
                var drawing = input.GetField("drawingTool", Static);
                var blocked = input.GetField("blockedTool", Static);
                var ready = input.GetField("ready", Static);
                var target = input.GetField("nativeTarget", Static);
                released = toolbar.GetField("released", Static);
                var lastMap = guard.GetField("_lastMapInterface", Static);
                var fields = guard.GetFields(Static).Where(f => !f.IsInitOnly && !f.IsLiteral)
                    .Concat(new[] { settings, drawing, blocked, ready, target, released }).ToArray();
                var original = fields.Select(f => f.GetValue(null)).ToArray();
                map = (RimWorld.MapInterface)RuntimeHelpers.GetUninitializedObject(typeof(RimWorld.MapInterface));
                map.selector = (RimWorld.Selector)RuntimeHelpers.GetUninitializedObject(typeof(RimWorld.Selector));
                var box = map.selector.dragBox = new RimWorld.DragBox();
                var harmony = new Harmony("wtio.host.toolbar-replay");

                void Hook(Type type, string name, string prefix, params Type[] args)
                {
                    MethodInfo method = type.GetMethod(name, Static, null, args, null)
                        ?? throw new MissingMethodException(type.FullName, name);
                    harmony.Patch(method, prefix: new HarmonyMethod(typeof(ToolFinishReplay).GetMethod(prefix, Static)));
                }
                void Switch(bool master, bool reset)
                {
                    settings.FieldType.GetField("guardEnabled").SetValue(options, master);
                    settings.FieldType.GetField("toolEndResetEnabled").SetValue(options, reset);
                }
                void Start(bool master, bool reset, bool stuck = true, bool selected = true, bool finished = false)
                {
                    Switch(false, false);
                    Send("Cursor"); // discard the preceding scenario's gesture
                    Switch(master, reset);
                    lastMap.SetValue(null, map);
                    drawing.SetValue(null, stuck);
                    blocked.SetValue(null, false);
                    ready.SetValue(null, true);
                    target.SetValue(null, false);
                    released.SetValue(null, finished);
                    active = selected;
                    box.active = stuck;
                    ends = cancels = 0;
                    deselected = false;
                }
                void Send(params string[] names)
                {
                    foreach (var name in names)
                        if (!enqueue(Convert.ToInt32(Enum.Parse(signal, name)), 10f, 20f))
                            throw new InvalidOperationException("Suppressed " + name);
                }
                bool Calls(int end, int cancel) => ends == end && cancels == cancel && !deselected;
                void Expect(string label, int end, int cancel, bool held = false, bool available = false)
                {
                    process(true);
                    string result = $"{label}: End={ends} Cancel={cancels} drawing={drawing.GetValue(null)}"
                        + $" blocked={blocked.GetValue(null)} ready={ready.GetValue(null)} box={box.active}";
                    if (!Calls(end, cancel) || (bool)drawing.GetValue(null) != held || (bool)blocked.GetValue(null)
                        || (bool)ready.GetValue(null) != available || box.active != held)
                        throw new InvalidOperationException(result);
                    Console.WriteLine("  [PASS] " + result);
                }
                try
                {
                    Hook(typeof(Verse.Find), "get_MapUI", nameof(Map));
                    Hook(typeof(Verse.Find), "get_Selector", nameof(Selector));
                    Hook(toolbar, "get_Active", nameof(Active));
                    Hook(toolbar, "End", nameof(End));
                    Hook(toolbar, "Cancel", nameof(Cancel), typeof(bool));
                    settings.SetValue(null, options);

                    Start(false, true, stuck: false);
                    Send("ToolBegin", "ToolCancel");
                    Expect("active toolbar, swallowed cancel", 0, 1, available: true);
                    Expect("idle frame after cancel", 0, 1, available: true);
                    Start(true, true);
                    Send("ToolBegin", "ToolCancel");
                    Expect("both switches, stuck cancel", 0, 1);
                    Start(true, true);
                    Send("ToolBegin", "ToolEnd");
                    Expect("both switches, stuck end", 1, 0);
                    Expect("idle frame after end", 1, 0);
                    if (Calls(0, 1)) throw new InvalidOperationException("End accepted as cancellation");
                    Console.WriteLine("  [PASS] negative control: substituting ToolEnd for ToolCancel rejected");

                    Start(false, true, stuck: false, finished: true);
                    Send("ToolBegin", "ToolEnd");
                    Expect("already released by PortUI", 0, 0, available: true);
                    Start(false, true, stuck: false, selected: false);
                    Send("ToolBegin", "ToolCancel");
                    Expect("already cancelled by PortUI", 0, 0, available: true);
                    Start(false, true);
                    Send("ToolBegin", "ToolCancel", "ToolEnd");
                    Expect("cancel dominates trailing end", 0, 1);
                    Start(true, true);
                    Send("ToolBegin", "ToolEnd", "ToolBegin");
                    Expect("new tool supersedes old release", 0, 0, true, true);
                    Send("ToolCancel", "Cursor");
                    Expect("new cursor supersedes old cancel", 0, 0, true, true);
                    Send("DragEnd");
                    Expect("non-tool terminal only cleans stuck state", 0, 1);
                    Start(true, false);
                    Send("ToolBegin", "ToolEnd");
                    Expect("guard alone cancels stuck drawing", 0, 1);
                    Start(false, true);
                    Send("ToolBegin", "ToolEnd");
                    Switch(false, false);
                    Expect("disabled before processing", 0, 0, true, true);
                    Switch(true, true);
                    Expect("no stale work on re-enable", 0, 0, true, true);
                    Start(true, true);
                    Send("ToolBegin", "ToolEnd");
                    lastMap.SetValue(null, null);
                    target.SetValue(null, true);
                    Expect("map change takes priority", 0, 1);
                    if ((bool)target.GetValue(null)) throw new InvalidOperationException("nativeTarget not cleared");
                    Expect("same map does not reset twice", 0, 1);
                    return true;
                }
                finally
                {
                    harmony.UnpatchAll(harmony.Id);
                    for (int i = 0; i < fields.Length; i++) fields[i].SetValue(null, original[i]);
                    map = null;
                }
            }
            catch (Exception error)
            {
                Console.WriteLine("  [FAIL] " + error);
                return false;
            }
        }
    }
}
