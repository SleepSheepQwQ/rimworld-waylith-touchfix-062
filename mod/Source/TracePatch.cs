using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace AgentTouchFix
{
    /// <summary>
    /// 1.30.8 diagnostic trace. Answers "which layer is stuck" in one line instead of guessing.
    /// Reflection-only (no PortUI/RwHost/UnityEngine compile-time dependency), fail-soft: every
    /// member read degrades to "?" instead of throwing. Default on; the file
    /// agenttouchfix.trace.off turns it off. Hangs on the same two targets as the guard
    /// (MobileTouchInput.Process postfix, TouchGestureEngine.Advance postfix) and counts signals
    /// from MobileTouchInput.Enqueue.
    /// </summary>
    internal static class TracePatch
    {
        internal const string TraceOffFlagPath =
            "/data/data/com.ports1de.waylith/files/game/agenttouchfix.trace.off";
        internal const int MaxTraceLines = 400;
        internal const int TraceFallbackFrames = 120;
        internal const int MaxMbDownPerSec = 3;

        private static bool _traceResolved;
        private static bool _traceEnabled = true;
        private static string _lastStateName = "";
        private static string _lastDraw = "";
        private static string _lastDrag = "";
        private static int _traceFrame;
        private static int _traceLineCount;
        private static bool _traceCapped;

        private static readonly Dictionary<string, int> _sigCounts = new Dictionary<string, int>();
        private static long _sigWindowStart = -1000000L;

        private static int _mbEdgeCount;
        private static long _mbEdgeWindowStart = -1000000L;

        private static Type _inputType;
        private static PropertyInfo _pTouchCount;
        private static MethodInfo _mGetMouseButton;
        private static MethodInfo _mGetMouseButtonDown;
        private static PropertyInfo _pMousePosition;
        private static bool _inputResolved;

        internal static bool TraceEnabled
        {
            get
            {
                if (!_traceResolved)
                {
                    _traceResolved = true;
                    bool off = false;
                    try { off = File.Exists(TraceOffFlagPath); } catch { }
                    _traceEnabled = !off;
                }
                return _traceEnabled;
            }
        }

        private static void EnsureInputResolved()
        {
            if (_inputResolved) return;
            _inputResolved = true;
            try
            {
                Type input = Type.GetType("UnityEngine.Input, UnityEngine");
                if (input == null)
                {
                    foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        Type t = null;
                        try { t = a.GetType("UnityEngine.Input"); } catch { }
                        if (t != null) { input = t; break; }
                    }
                }
                _inputType = input;
                if (input != null)
                {
                    _pTouchCount = Refl.Prop(input, "touchCount");
                    _mGetMouseButton = Refl.M(input, "GetMouseButton");
                    _mGetMouseButtonDown = Refl.M(input, "GetMouseButtonDown");
                    _pMousePosition = Refl.Prop(input, "mousePosition");
                }
            }
            catch { }
        }

        private static Type MobileInput() => Refl.TPrefer("PortUI", "PortUI.MobileTouchInput");
        private static Type Engine() => Refl.TPrefer("PortUI", "Ports1de.TouchGestureEngine");

        // ---------------------------------------------------------------- readers

        private static string ReadStateName(object engine)
        {
            if (engine == null) return "?";
            try
            {
                FieldInfo f = Refl.F(Engine(), "state");
                if (f == null) return "?";
                object s = f.GetValue(engine);
                if (s == null) return "?";
                Type stateType = Engine().GetNestedType("State", BindingFlags.NonPublic);
                if (stateType == null) return "?";
                return Enum.GetName(stateType, s) ?? "?";
            }
            catch { return "?"; }
        }

        private static string ReadBoolField(Type type, string name)
        {
            try
            {
                FieldInfo f = Refl.F(type, name);
                if (f == null) return "?";
                return (bool)f.GetValue(null) ? "true" : "false";
            }
            catch { return "?"; }
        }

        private static string ReadDrawBlock()
        {
            Type mti = MobileInput();
            if (mti == null) return "?";
            return ReadBoolField(mti, "drawingTool");
        }

        private static string ReadBlock()
        {
            Type mti = MobileInput();
            if (mti == null) return "?";
            return ReadBoolField(mti, "blockedTool");
        }

        private static string ReadDragActive()
        {
            try
            {
                object selector = Find.Selector;
                if (selector == null) return "?";
                FieldInfo dragBox = Refl.F(selector.GetType(), "dragBox");
                if (dragBox == null) return "?";
                object box = dragBox.GetValue(selector);
                if (box == null) return "?";
                FieldInfo active = Refl.F(box.GetType(), "active");
                if (active == null) return "?";
                return (bool)active.GetValue(box) ? "true" : "false";
            }
            catch { return "?"; }
        }

        private static string ReadDragStart()
        {
            try
            {
                object selector = Find.Selector;
                if (selector == null) return "?";
                FieldInfo dragBox = Refl.F(selector.GetType(), "dragBox");
                if (dragBox == null) return "?";
                object box = dragBox.GetValue(selector);
                if (box == null) return "?";
                FieldInfo start = Refl.F(box.GetType(), "start");
                if (start == null) return "?";
                object sv = start.GetValue(box);
                if (sv == null) return "?";
                float x = ReadFloatMember(sv, "x");
                float y = ReadFloatMember(sv, "y");
                return ((int)x).ToString() + "," + ((int)y).ToString();
            }
            catch { return "?"; }
        }

        private static string ReadToolbarTool()
        {
            try
            {
                Type tb = Refl.TPrefer("PortUI", "PortUI.ContextualActionToolbar");
                if (tb == null) return "?";
                FieldInfo f = Refl.F(tb, "tool");
                if (f == null) return "?";
                object tool = f.GetValue(null);
                return tool == null ? "null" : tool.GetType().Name;
            }
            catch { return "?"; }
        }

        private static string ReadAbsorbWindowName()
        {
            try
            {
                WindowStack stack = Find.WindowStack;
                if (stack == null) return "none";
                string top = null;
                for (int i = stack.Windows.Count - 1; i >= 0; i--)
                {
                    Window window = stack.Windows[i];
                    if (window == null) continue;
                    FieldInfo f = Refl.F(window.GetType(), "absorbInputAroundWindow");
                    if (f == null) continue;
                    if ((bool)f.GetValue(window)) { top = window.GetType().Name; break; }
                }
                return top ?? "none";
            }
            catch { return "?"; }
        }

        private static string ReadTouchCount()
        {
            EnsureInputResolved();
            if (_pTouchCount == null) return "?";
            try { return ((int)_pTouchCount.GetValue(null, null)).ToString(); }
            catch { return "?"; }
        }

        private static string ReadMouseButton(int button)
        {
            EnsureInputResolved();
            if (_mGetMouseButton == null) return "?";
            try { return ((bool)_mGetMouseButton.Invoke(null, new object[] { button })) ? "true" : "false"; }
            catch { return "?"; }
        }

        private static string ReadMouseButtonDown(int button)
        {
            EnsureInputResolved();
            if (_mGetMouseButtonDown == null) return "?";
            try { return ((bool)_mGetMouseButtonDown.Invoke(null, new object[] { button })) ? "true" : "false"; }
            catch { return "?"; }
        }

        private static string ReadMousePosition()
        {
            EnsureInputResolved();
            if (_pMousePosition == null) return "?";
            try
            {
                object v = _pMousePosition.GetValue(null, null);
                if (v == null) return "?";
                float x = ReadFloatMember(v, "x");
                float y = ReadFloatMember(v, "y");
                return ((int)x).ToString() + "," + ((int)y).ToString();
            }
            catch { return "?"; }
        }

        private static float ReadFloatMember(object obj, string name)
        {
            try
            {
                FieldInfo f = Refl.F(obj.GetType(), name);
                if (f != null && f.FieldType == typeof(float)) return (float)f.GetValue(obj);
                PropertyInfo p = Refl.Prop(obj.GetType(), name);
                if (p != null && p.PropertyType == typeof(float)) return (float)p.GetValue(obj, null);
            }
            catch { }
            return 0f;
        }

        private static string ReadInputAssemblyName()
        {
            try { return _inputType == null ? "?" : (_inputType.Assembly.FullName ?? "?"); }
            catch { return "?"; }
        }

        private static string ReadGetMouseButtonHasBody()
        {
            try
            {
                EnsureInputResolved();
                if (_inputType == null) return "?";
                MethodInfo mi = _inputType.GetMethod("GetMouseButton", new[] { typeof(int) });
                bool hasBody = mi != null && mi.GetMethodBody() != null;
                return hasBody ? "yes" : "no";
            }
            catch { return "?"; }
        }

        // ---------------------------------------------------------------- signals + mbEdge

        private static void NoteSignal(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            try
            {
                _sigCounts.TryGetValue(name, out int v);
                _sigCounts[name] = v + 1;
            }
            catch { }
        }

        private static string BuildSig()
        {
            try
            {
                if (_sigCounts.Count == 0) return "-";
                var parts = new List<string>();
                foreach (var kv in _sigCounts)
                {
                    if (kv.Value > 0) parts.Add(kv.Key + "x" + kv.Value);
                }
                if (parts.Count == 0) return "-";
                parts.Sort(StringComparer.Ordinal);
                return string.Join(",", parts.ToArray());
            }
            catch { return "-"; }
        }

        private static void ClearSigCounts()
        {
            try { _sigCounts.Clear(); } catch { }
            _sigWindowStart = Environment.TickCount64;
        }

        // ---------------------------------------------------------------- trace emit

        internal static void TraceFrame(object engine, long time, bool useFallback)
        {
            if (!TraceEnabled) return;
            if (_traceCapped) return;

            string state = ReadStateName(engine);
            string draw = ReadDrawBlock();
            string block = ReadBlock();
            string drag = ReadDragActive();
            string mbDown = ReadMouseButtonDown(0);

            long now = Environment.TickCount64;
            if (now - _mbEdgeWindowStart >= 1000L) { _mbEdgeCount = 0; _mbEdgeWindowStart = now; }
            bool mbDownEdge = mbDown == "true";
            if (mbDownEdge) _mbEdgeCount++;

            bool changed = state != _lastStateName || draw != _lastDraw || drag != _lastDrag;
            bool fallback = useFallback && (_traceFrame % TraceFallbackFrames) == 0;
            bool mbDownForce = mbDownEdge && _mbEdgeCount <= MaxMbDownPerSec;
            if (!changed && !fallback && !mbDownForce) return;

            string line = "WTIO trace: state=" + state
                + " ptr=" + ReadTouchCount()
                + " mb=" + ReadMouseButton(0)
                + " mbDown=" + mbDown
                + " mbEdge=" + _mbEdgeCount.ToString()
                + " mouse=" + ReadMousePosition()
                + " draw=" + draw
                + " block=" + block
                + " drag=" + drag
                + " dragStart=" + ReadDragStart()
                + " tool=" + ReadToolbarTool()
                + " win=" + ReadAbsorbWindowName()
                + " sig=" + BuildSig()
                + " uin=" + ReadInputAssemblyName()
                + " uilm=" + ReadGetMouseButtonHasBody();

            _lastStateName = state;
            _lastDraw = draw;
            _lastDrag = drag;
            ClearSigCounts();

            _traceLineCount++;
            if (_traceLineCount > MaxTraceLines)
            {
                _traceCapped = true;
                Refl.Trace("WTIO trace: capped after " + MaxTraceLines + " lines");
                return;
            }
            Refl.Trace(line);
        }

        // ---------------------------------------------------------------- Harmony entry points

        internal static bool Enqueue_Prefix(int signal, float x, float y)
        {
            try
            {
                Type t = Refl.TPrefer("PortUI", "Ports1de.TouchSignal");
                string name = t == null ? "" : (Enum.GetName(t, signal) ?? "");
                NoteSignal(name);
            }
            catch { }
            return true;
        }

        internal static void Process_Postfix(bool enabled)
        {
            TraceFrame(null, 0L, false);
        }

        internal static void Advance_Postfix(object __instance, long time)
        {
            TraceFrame(__instance, time, true);
            _traceFrame++;
        }
    }
}
