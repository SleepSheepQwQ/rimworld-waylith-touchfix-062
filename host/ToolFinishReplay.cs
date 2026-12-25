using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace Host
{
    // Keep the real PortUI in the default context. Only the second copy of the
    // packaged mod resolves the toolbar probe; all other game types are shared.
    static class ToolFinishReplay
    {
        const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        public static bool Run(string modPath, string portPath, bool overflow)
        {
            Console.WriteLine(overflow ? "=== ASSERT 13 (hard): PortUI queue overflow ==="
                                       : "=== ASSERT 12 (hard): post-Process toolbar calls ===");
            var context = new AssemblyLoadContext("toolbar-replay", isCollectible: true);
            try
            {
                var port = Assembly.LoadFrom(portPath);
                var probe = context.LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "probe", "PortUI.dll"));
                var mod = context.LoadFromAssemblyPath(modPath);
                var guard = mod.GetType("AgentTouchFix.ColdStartGestureGuard", true);
                var settings = mod.GetType("AgentTouchFix.TouchFixSettingsMod", true).GetField("settings", Static);
                var options = Activator.CreateInstance(settings.FieldType);
                var enqueue = guard.GetMethod("Enqueue_Prefix", Static).CreateDelegate<Func<int, float, float, bool>>();
                var process = guard.GetMethod("Process_Postfix", Static).CreateDelegate<Action<bool>>();
                var signal = port.GetType("Ports1de.TouchSignal", true);
                var input = port.GetType("PortUI.MobileTouchInput", true);
                var real = port.GetType("PortUI.ContextualActionToolbar", true);
                var toolbar = probe.GetType(real.FullName, true);
                if (real.GetProperty("Active", Static)?.PropertyType != typeof(bool)
                    || real.GetField("released", Static)?.FieldType != typeof(bool)
                    || real.GetMethod("End", Static, null, Type.EmptyTypes, null)?.ReturnType != typeof(void)
                    || real.GetMethod("Cancel", Static, null, new[] { typeof(bool) }, null)?.ReturnType != typeof(void))
                    throw new MissingMemberException("PortUI toolbar contract changed");
                var resolve = mod.GetType("AgentTouchFix.Refl", true).GetMethod("TPrefer", Static);
                foreach (var type in new[] { input, signal, toolbar })
                    if (!ReferenceEquals(resolve.Invoke(null, new object[] { "PortUI", type.FullName }), type))
                        throw new InvalidOperationException("Wrong assembly for " + type);
                var drawing = input.GetField("drawingTool", Static);
                var blocked = input.GetField("blockedTool", Static);
                var ready = input.GetField("ready", Static);
                var target = input.GetField("nativeTarget", Static);
                var released = toolbar.GetField("released", Static);
                var active = toolbar.GetProperty("Active", Static);
                var ends = toolbar.GetField("ends", Static);
                var cancels = toolbar.GetField("cancels", Static);
                var deselected = toolbar.GetField("deselected", Static);
                var lastMap = guard.GetField("_lastMapInterface", Static);
                var rootField = typeof(Verse.Current).GetField("rootInt", Static);
                var fields = new[] { rootField, drawing, blocked, ready, target };
                var original = fields.Select(f => f.GetValue(null)).ToArray();
                var root = RuntimeHelpers.GetUninitializedObject(typeof(Verse.Root_Play));
                var ui = RuntimeHelpers.GetUninitializedObject(typeof(RimWorld.UIRoot_Play));
                var map = (RimWorld.MapInterface)RuntimeHelpers.GetUninitializedObject(typeof(RimWorld.MapInterface));
                map.selector = (RimWorld.Selector)RuntimeHelpers.GetUninitializedObject(typeof(RimWorld.Selector));
                var box = map.selector.dragBox = new RimWorld.DragBox();
                const BindingFlags instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                typeof(Verse.Root).GetField("uiRoot", instance).SetValue(root, ui);
                ui.GetType().GetField("mapUI", instance).SetValue(ui, map);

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
                    active.SetValue(null, selected);
                    box.active = stuck;
                    ends.SetValue(null, 0);
                    cancels.SetValue(null, 0);
                    deselected.SetValue(null, false);
                }
                void Send(params string[] names)
                {
                    foreach (var name in names)
                        if (!enqueue(Convert.ToInt32(Enum.Parse(signal, name)), 10f, 20f))
                            throw new InvalidOperationException("Suppressed " + name);
                }
                bool Calls(int end, int cancel) => (int)ends.GetValue(null) == end
                    && (int)cancels.GetValue(null) == cancel && !(bool)deselected.GetValue(null);
                void Expect(string label, int end, int cancel, bool held = false, bool available = false, bool enabled = true)
                {
                    process(enabled);
                    string result = $"{label}: End={ends.GetValue(null)} Cancel={cancels.GetValue(null)} drawing={drawing.GetValue(null)}"
                        + $" blocked={blocked.GetValue(null)} ready={ready.GetValue(null)} box={box.active}";
                    if (!Calls(end, cancel) || (bool)drawing.GetValue(null) != held || (bool)blocked.GetValue(null)
                        || (bool)ready.GetValue(null) != available || box.active != held)
                        throw new InvalidOperationException(result);
                    Console.WriteLine("  [PASS] " + result);
                }
                try
                {
                    rootField.SetValue(null, root);
                    if (!ReferenceEquals(Verse.Find.MapUI, map) || !ReferenceEquals(Verse.Find.Selector.dragBox, box))
                        throw new InvalidOperationException("Wrong map or selector");
                    settings.SetValue(null, options);

                    if (overflow)
                    {
                        var observe = guard.GetMethod("Enqueue_Postfix", Static).CreateDelegate<Action<int, bool>>();
                        using var queue = new MobileQueueReplay(port, enqueue, observe);
                        Start(false, true, stuck: false);
                        queue.Fill(127);
                        queue.Terminal("ToolEnd", 128, "ToolEnd");
                        queue.Discard(); // don't execute the filler taps against an uninitialized map
                        Expect("last free slot, simulated missed release", 1, 0, available: true);

                        Start(false, true, stuck: false, selected: false);
                        queue.Fill(128);
                        queue.Terminal("ToolEnd", 1, "ToolCancel");
                        queue.ProcessCancel(wasBlocked: false);
                        Expect("overflow already cancelled by PortUI", 0, 0, available: true);

                        Start(false, true, stuck: false);
                        queue.Fill(128);
                        queue.Terminal("ToolCancel", 1, "ToolCancel");
                        queue.ProcessCancel(wasBlocked: true);
                        Expect("full queue, explicit cancel skipped by PortUI", 0, 1, available: true);

                        Start(false, true, stuck: false);
                        queue.Fill(128);
                        queue.Terminal("ToolEnd", 1, "ToolCancel");
                        queue.ProcessCancel(wasBlocked: true);
                        Expect("full queue, rewritten cancel skipped by PortUI", 0, 1, available: true);
                        Expect("next frame does not repeat overflow", 0, 1, available: true);

                        Start(false, true, stuck: false);
                        queue.Fill(128);
                        queue.Terminal("ToolEnd", 1, "ToolCancel", observe: false);
                        queue.ProcessCancel(wasBlocked: true);
                        process(true);
                        if (!Calls(1, 0) || Calls(0, 1))
                            throw new InvalidOperationException("Missing observer did not expose the wrong End");
                        Console.WriteLine("  [PASS] negative control: skipping the observer reproduces End=1 Cancel=0");

                        Start(true, true, stuck: false);
                        queue.Fill(128);
                        queue.Terminal("ToolEnd", 1, "ToolCancel");
                        queue.Terminal("ToolEnd", 2, "ToolEnd");
                        queue.ProcessCancel(wasBlocked: true);
                        Expect("both switches, overflow dominates trailing end", 0, 1, available: true);

                        Start(true, true);
                        queue.Fill(128);
                        queue.Terminal("ToolEnd", 1, "ToolCancel");
                        queue.Send("ToolBegin");
                        queue.Discard(); // simulate the subsequent hold, not a live map hit test
                        Expect("new tool supersedes overflow", 0, 0, held: true, available: true);
                        queue.Terminal("ToolEnd", 1, "ToolEnd");
                        queue.Discard();
                        Expect("next tool releases normally", 1, 0);

                        Start(true, false, stuck: false);
                        queue.Fill(128);
                        queue.Terminal("ToolEnd", 1, "ToolCancel");
                        queue.ProcessCancel(wasBlocked: true);
                        Expect("guard alone does not opt into tool reset", 0, 0, available: true);
                        return true;
                    }

                    Start(false, true, stuck: false);
                    Send("ToolBegin", "ToolCancel");
                    Expect("active toolbar, swallowed cancel", 0, 1, available: true);
                    Expect("idle frame after cancel", 0, 1, available: true);
                    Start(false, true, stuck: false);
                    Send("ToolBegin", "ToolEnd"); // deliberately substitute End in the same fixture
                    process(true);
                    if (!Calls(1, 0) || Calls(0, 1))
                        throw new InvalidOperationException("Negative control did not expose a misrouted cancel");
                    Console.WriteLine("  [PASS] negative control: substituting ToolEnd for ToolCancel rejected");
                    Start(true, true);
                    Send("ToolBegin", "ToolCancel");
                    Expect("both switches, stuck cancel", 0, 1);
                    Start(true, true);
                    Send("ToolBegin", "ToolEnd");
                    Expect("both switches, stuck end", 1, 0);
                    Expect("idle frame after end", 1, 0);

                    Start(false, true, stuck: false, finished: true);
                    Send("ToolBegin", "ToolEnd");
                    Expect("already released by PortUI", 0, 0, available: true);
                    Start(false, true, stuck: false, selected: false);
                    Send("ToolBegin", "ToolCancel");
                    Expect("already cancelled by PortUI", 0, 0, available: true);
                    Start(false, true);
                    Send("ToolBegin", "ToolEnd");
                    target.SetValue(null, true);
                    Expect("native targeting prevents forced End", 0, 1);
                    if (!(bool)target.GetValue(null)) throw new InvalidOperationException("nativeTarget lost");
                    Start(false, true);
                    Send("ToolBegin", "ToolEnd");
                    Expect("disabled Process cannot force End", 0, 1, enabled: false);
                    Start(false, true);
                    Send("ToolBegin", "ToolEnd");
                    blocked.SetValue(null, true);
                    Expect("blocked tool cannot force End", 0, 1);
                    Start(true, false);
                    Send("ToolEnd");
                    Expect("guard alone needs a start", 0, 0, true, true);
                    Start(false, true);
                    Send("ToolCancel");
                    Expect("explicit reset recovers a cancel without start", 0, 1);
                    Start(false, true);
                    Send("ToolBegin", "ToolCancel", "ToolEnd");
                    Expect("cancel dominates trailing end", 0, 1);
                    Start(true, true);
                    Send("ToolBegin", "ToolEnd", "ToolBegin");
                    Expect("new tool supersedes old release", 0, 0, true, true);
                    Send("ToolCancel", "Cursor");
                    Expect("new cursor supersedes old cancel", 0, 0, true, true);
                    Send("ToolMove", "Pan", "Wheel");
                    Expect("movement and wheel are not releases", 0, 0, true, true);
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
                    Start(false, false);
                    lastMap.SetValue(null, null);
                    Expect("map observed while guard off", 0, 0, true, true);
                    Switch(true, false);
                    Expect("enabling mid-map is not a cold start", 0, 0, true, true);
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
                    for (int i = 0; i < fields.Length; i++) fields[i].SetValue(null, original[i]);
                }
            }
            catch (Exception error)
            {
                Console.WriteLine("  [FAIL] " + error);
                return false;
            }
            finally { context.Unload(); }
        }
    }
}
