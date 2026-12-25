using System;
using System.Collections;
using System.Linq;
using System.Reflection;

namespace Host
{
    // Run the shipped PortUI methods in the default context, without installing
    // Android Harmony. The caller owns the map and simulated active toolbar.
    sealed class MobileQueueReplay : IDisposable
    {
        const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        const string Options = "Ports1de.TouchOptions";
        readonly object oldOptions = AppContext.GetData(Options);
        readonly FieldInfo[] fields;
        readonly object[] original;
        readonly FieldInfo blocked, released;
        readonly Type signal;
        readonly IList queue;
        readonly Array batch, originalBatch;
        readonly Func<int, float, float, bool> prefix, enqueue;
        readonly Action<int, bool> postfix;
        readonly Action<bool> process;

        public MobileQueueReplay(Assembly port, Func<int, float, float, bool> prefix, Action<int, bool> postfix)
        {
            this.prefix = prefix;
            this.postfix = postfix;
            signal = port.GetType("Ports1de.TouchSignal", true);
            var input = port.GetType("PortUI.MobileTouchInput", true);
            enqueue = input.GetMethod("Enqueue", Static).CreateDelegate<Func<int, float, float, bool>>();
            if (!postfix.Method.GetParameters().Select(p => p.Name)
                .SequenceEqual(new[] { enqueue.Method.GetParameters()[0].Name, "__result" }))
                throw new MissingMemberException("Enqueue postfix binding changed");
            process = input.GetMethod("Process", Static).CreateDelegate<Action<bool>>();
            queue = (IList)input.GetField("queue", Static).GetValue(null);
            batch = (Array)input.GetField("batch", Static).GetValue(null);
            originalBatch = (Array)batch.Clone();
            if (queue.Count != 0 || batch.Length != 128)
                throw new InvalidOperationException("Expected empty queue and 128-slot batch");
            var touch = port.GetType("PortUI.LegacyMobileControls", true).GetField("touch", Static);
            var cursor = input.GetField("cursorTouch", Static);
            blocked = input.GetField("blockedTool", Static);
            released = port.GetType("PortUI.ContextualActionToolbar", true).GetField("released", Static);
            fields = new[] { touch, cursor, released };
            original = fields.Select(f => f.GetValue(null)).ToArray();
            touch.SetValue(null, true);
            cursor.SetValue(null, true); // avoid calling Cursor.visible
            AppContext.SetData(Options, 2); // modern input, no onboarding window
        }

        public void Send(string name, bool observe = true)
        {
            int id = Convert.ToInt32(Enum.Parse(signal, name));
            if (!prefix(id, 10, 20)) throw new InvalidOperationException("Suppressed " + name);
            bool accepted = enqueue(id, 10, 20);
            if (observe) postfix(id, accepted);
            if (!accepted)
                throw new InvalidOperationException("Rejected " + name);
        }

        public void Fill(int count)
        {
            if (queue.Count != 0) throw new InvalidOperationException("Stale queue");
            for (int i = 0; i < count; i++) Send("Tap");
            if (queue.Count != count) throw new InvalidOperationException("Wrong fill: " + queue.Count);
        }

        public void Terminal(string name, int count, string kind, bool observe = true)
        {
            int before = queue.Count;
            Send(name, observe);
            object last = queue[queue.Count - 1];
            object actual = last.GetType().GetProperty("Kind").GetValue(last);
            string result = $"PortUI.Enqueue: {before} + {name} -> count={queue.Count} tail={actual}";
            if (queue.Count != count || !Equals(actual, Enum.Parse(signal, kind)))
                throw new InvalidOperationException(result);
            Console.WriteLine("  [PASS] " + result);
        }

        public void ProcessCancel(bool wasBlocked)
        {
            blocked.SetValue(null, wasBlocked);
            // Native Cancel(false) clears this sentinel. A blocked cancel only
            // clears blockedTool. This is NOT the probe's released field.
            released.SetValue(null, true);
            process(true);
            string result = $"PortUI.Process: blocked={wasBlocked} -> count={queue.Count}"
                + $" blocked={blocked.GetValue(null)} releaseSentinel={released.GetValue(null)}";
            if (queue.Count != 0 || (bool)blocked.GetValue(null) || (bool)released.GetValue(null) != wasBlocked)
                throw new InvalidOperationException(result);
            Console.WriteLine("  [PASS] " + result);
        }

        public void Discard() => queue.Clear();

        public void Dispose()
        {
            Discard();
            originalBatch.CopyTo(batch, 0);
            AppContext.SetData(Options, oldOptions);
            for (int i = 0; i < fields.Length; i++) fields[i].SetValue(null, original[i]);
        }
    }
}
