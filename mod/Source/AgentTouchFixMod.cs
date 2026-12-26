using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace AgentTouchFix
{
    /// <summary>Shared reflection helpers. No PortUI / RwHost / UnityEngine compile-time dependency.</summary>
    internal static class Refl
    {
        internal const string P = "[WTIO] ";

        // v1.26.1: normal operation is silent. File diagnostics are opt-in through Mod settings,
        // or forced with agenttouchfix.diag for CI/device investigation. Verse.Log.Warning /
        // Verse.Log.Error open the in-game "there were errors" dialog, so only the one-time
        // bootstrap failure in ErrOnce reaches the game console.
        internal const string LogPath = "/data/data/com.ports1de.waylith/files/game/agenttouchfix.log";
        // Best-effort, shell-readable copy for diagnostics. It follows the same opt-in rule and
        // rotates independently, so enabling logging can never create an unbounded file.
        internal const string ExternalLogPath = "/sdcard/Download/agenttouchfix.log";
        internal const string DiagFlagPath = "/data/data/com.ports1de.waylith/files/game/agenttouchfix.diag";
        // v20: kill switch - if this file exists, the checkbox snap-back fix is NOT registered (isolate crash).
        internal const string ToggleKillPath = "/data/data/com.ports1de.waylith/files/game/agenttouchfix.notoggle";

        // -1 = not read yet, 0 = absent, 1 = present. Read once during Bootstrap.
        private static int _diagFlag = -1;
        private static bool _errLogged;
        private static readonly object _lock = new object();
        private static readonly RollingLogFile PrimaryLog = new RollingLogFile(LogPath);
        private static readonly RollingLogFile MirrorLog = new RollingLogFile(ExternalLogPath);

        /// <summary>
        /// One append-only stream with a 1 MiB rotation cap. FileShare.ReadWrite keeps the active
        /// log readable while the game is running, including through adb/run-as on Android.
        /// </summary>
        private sealed class RollingLogFile
        {
            private const long MaxBytes = 1024L * 1024L;
            private const int CheckEveryWrites = 200;
            private const long CheckEveryMs = 30000L;

            private readonly string _path;
            private FileStream _stream;
            private StreamWriter _writer;
            private int _writes;
            private long _lastCheckMs;

            internal RollingLogFile(string path)
            {
                _path = path;
            }

            private StreamWriter Writer()
            {
                if (_writer != null) return _writer;
                try
                {
                    _stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    _writer = new StreamWriter(_stream);
                    _writer.AutoFlush = false;
                    return _writer;
                }
                catch
                {
                    Close();
                    return null;
                }
            }

            internal void Close()
            {
                try { if (_writer != null) _writer.Flush(); } catch { }
                try { if (_writer != null) _writer.Dispose(); } catch { }
                try { if (_stream != null) _stream.Dispose(); } catch { }
                _writer = null;
                _stream = null;
            }

            private void MaybeRotate()
            {
                long now = Environment.TickCount64;
                bool everyWrites = _writes > 0 && (_writes % CheckEveryWrites) == 0;
                if (!everyWrites && _lastCheckMs != 0L && now - _lastCheckMs < CheckEveryMs) return;
                _lastCheckMs = now == 0L ? 1L : now;

                long len;
                try
                {
                    FileInfo fi = new FileInfo(_path);
                    len = fi.Exists ? fi.Length : 0L;
                }
                catch { return; }
                if (len < MaxBytes) return;

                Close();
                try
                {
                    string bak = _path + ".1";
                    if (File.Exists(bak)) File.Delete(bak);
                    if (File.Exists(_path)) File.Move(_path, bak);
                }
                catch { }
            }

            internal void Write(string line)
            {
                try
                {
                    StreamWriter w = Writer();
                    if (w == null) return;
                    w.WriteLine(line);
                    w.Flush();
                    _writes++;
                    MaybeRotate();
                }
                catch { Close(); }
            }
        }

        /// <summary>
        /// True when agenttouchfix.diag exists. The file is an explicit operator override: it
        /// forces logging on, adds Log.Message mirroring, and is used by CI/device evidence runs.
        /// </summary>
        private static bool DiagFlagOn
        {
            get
            {
                int state = _diagFlag;
                if (state >= 0) return state == 1;
                bool on = false;
                try { on = File.Exists(DiagFlagPath); } catch { }
                _diagFlag = on ? 1 : 0;
                return on;
            }
        }

        /// <summary>
        /// File logging is off by default and follows the persistent Mod settings switch. The
        /// agenttouchfix.diag override keeps headless/device evidence reproducible without
        /// making ordinary gameplay write anything.
        /// </summary>
        internal static bool LoggingEnabled
        {
            get { return DiagFlagOn || TouchFixSettingsMod.DiagnosticLoggingEnabled; }
        }

        /// <summary>Called once from Bootstrap, before any patch is installed.</summary>
        internal static void ReadDiagFlag()
        {
            bool on = false;
            try { on = File.Exists(DiagFlagPath); } catch { }
            _diagFlag = on ? 1 : 0;

            lock (_lock)
            {
                if (!LoggingEnabled) return;
                WriteLineUnlocked("INFO", "diagnostic logging ON (settings="
                    + (TouchFixSettingsMod.DiagnosticLoggingEnabled ? "on" : "off")
                    + ", override=" + (on ? "on" : "off") + ")");
            }
        }

        private static void WriteLineUnlocked(string level, string m)
        {
            string line = DateTime.Now.ToString("HH:mm:ss.fff") + " " + level + " " + m;
            PrimaryLog.Write(line);
            MirrorLog.Write(line);
        }

        private static void Sink(string level, string m)
        {
            lock (_lock)
            {
                if (!LoggingEnabled) return;
                WriteLineUnlocked(level, m);
            }
        }

        /// <summary>Close or reopen the writers immediately when the settings switch changes.</summary>
        internal static void OnLoggingSettingChanged()
        {
            lock (_lock)
            {
                if (!LoggingEnabled)
                {
                    PrimaryLog.Close();
                    MirrorLog.Close();
                    return;
                }

                string reason = TouchFixSettingsMod.DiagnosticLoggingEnabled
                    ? "enabled from Mod settings"
                    : "forced by " + DiagFlagPath;
                WriteLineUnlocked("INFO", "diagnostic logging ON (" + reason + ")");
            }
        }

        /// <summary>File only. Console mirroring only when the diag override is present.</summary>
        internal static void Info(string m)
        {
            if (!LoggingEnabled) return;
            Sink("INFO", m);
            if (DiagFlagOn) { try { Log.Message(P + m); } catch { } }
        }

        /// <summary>File only - Verse.Log.Warning would pop the "warnings" dialog.</summary>
        internal static void Warn(string m)
        {
            if (!LoggingEnabled) return;
            Sink("WARN", m);
        }

        /// <summary>File only - used for every runtime (click / gesture) failure.</summary>
        internal static void Err(string m)
        {
            if (!LoggingEnabled) return;
            Sink("ERROR", m);
        }

        /// <summary>File-only trace sink for the 1.31.0 diagnostic trace. Bypasses the general
        /// logging switch (trace is its own opt-in diagnostic); still rotates and fails soft.</summary>
        internal static void Trace(string m)
        {
            lock (_lock)
            {
                string line = DateTime.Now.ToString("HH:mm:ss.fff") + " TRACE " + m;
                PrimaryLog.Write(line);
                MirrorLog.Write(line);
            }
        }

        /// <summary>
        /// Bootstrap-only: a genuine patch failure still gets exactly one Verse.Log.Error (so the
        /// user knows the mod did not load) and every later call is file only.
        /// </summary>
        internal static void ErrOnce(string m)
        {
            Sink("ERROR", m);
            if (_errLogged) return;
            _errLogged = true;
            try { Log.Error(P + m); } catch { }
        }

        /// <summary>
        /// Resolve a type inside one specific assembly. Some port builds carry duplicate or dead
        /// copies of gesture types, so callers select the live assembly explicitly instead of
        /// relying on an ambiguity-prone global lookup.
        /// </summary>
        internal static Type TIn(string asmName, string typeName)
        {
            try
            {
                Assembly a = Assembly.Load(asmName);
                if (a == null) return null;
                return a.GetType(typeName, false);
            }
            catch { return null; }
        }

        /// <summary>Assembly-qualified lookup first, then the ambiguity-prone global search.</summary>
        internal static Type TPrefer(string asmName, string typeName)
        {
            Type t = TIn(asmName, typeName);
            if (t != null) return t;
            t = T(typeName);
            if (t != null)
            {
                Warn("type not found in " + asmName + ", fell back to " + t.Assembly.GetName().Name + " for " + typeName);
            }
            return t;
        }

        /// <summary>Resolve a type by full name, across all loaded assemblies (falls back to Assembly.Load).</summary>
        internal static Type T(string name)
        {
            try
            {
                Type t = AccessTools.TypeByName(name);
                if (t != null) return t;
            }
            catch { }

            Assembly[] asms;
            try { asms = AppDomain.CurrentDomain.GetAssemblies(); }
            catch { asms = new Assembly[0]; }

            for (int i = 0; i < asms.Length; i++)
            {
                try
                {
                    Type t = asms[i].GetType(name, false);
                    if (t != null) return t;
                }
                catch { }
            }

            string[] guess = { "Assembly-CSharp", "RwHost", "PortUI" };
            for (int i = 0; i < guess.Length; i++)
            {
                try
                {
                    Type t = Assembly.Load(guess[i]).GetType(name, false);
                    if (t != null) return t;
                }
                catch { }
            }
            return null;
        }

        internal static MethodInfo M(Type t, string name)
        {
            if (t == null) return null;
            try
            {
                MethodInfo mi = AccessTools.Method(t, name);
                if (mi != null) return mi;
            }
            catch { }
            try
            {
                MethodInfo[] all = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].Name == name) return all[i];
                }
            }
            catch { }
            return null;
        }

        internal static FieldInfo F(Type t, string name)
        {
            if (t == null) return null;
            try
            {
                FieldInfo fi = AccessTools.Field(t, name);
                if (fi != null) return fi;
            }
            catch { }
            try { return t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static); }
            catch { return null; }
        }

        internal static PropertyInfo Prop(Type t, string name)
        {
            if (t == null) return null;
            try { return t.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static); }
            catch { return null; }
        }

        /// <summary>Build a HarmonyMethod; priority 700 == HarmonyLib.Priority.High.</summary>
        internal static HarmonyMethod At(MethodInfo mi, int priority)
        {
            if (mi == null) return null;
            if (priority < 0) return new HarmonyMethod(mi);
            try { return new HarmonyMethod(mi, priority, null, null, null); }
            catch { return new HarmonyMethod(mi); }
        }
    }

    [StaticConstructorOnStartup]
    internal static class Bootstrap
    {
        internal const string HarmonyId = "sleepsheep.waylith.wtio";
        // Printed in the bootstrap log line (About.xml modVersion). AssemblyVersion is frozen
        // at 1.28.0.0, so reading it would misreport the mod version.
        internal const string ModVersion = "1.33.8";
        internal static readonly HarmonyLib.Harmony H = new HarmonyLib.Harmony(HarmonyId);

        // Failed-patch labels surfaced in the bootstrap summary (in-game dialog names the culprit).
        internal static readonly System.Collections.Generic.List<string> failedLabels =
            new System.Collections.Generic.List<string>();

        static Bootstrap()
        {
            int ok = 0, skipped = 0, failed = 0;

            // v5: decides silence vs. diagnostics exactly once, before anything can log.
            Refl.ReadDiagFlag();

            // v6: the snap aggressiveness switch (always / auto / off), read once, same folder.
            SnapGeometry.ReadMode();

            // v9: the tooltip switch (park / suppress / off), read once, same folder.
            TipMode.ReadMode();

            // v10: the PortUI candidate switch (port / exact), read once, same folder. Independent
            // of the snap switch: snap only governs the developer tool path.
            PickMode.ReadMode();

            // Resolve the semantic 0.0.62 signal names at startup so the log proves the live enum
            // contract before the first touch event arrives.
            TouchSignals.Resolve();
            TouchUiPatches.ResetRuntime();

            Refl.Info("WTIO Unified Touch Fix " + ModVersion + " bootstrapping (harmony " + H.Id + ")");

            Add("RimWorld.Selector.HandleMapClicks", () => Refl.M(Refl.TPrefer("Assembly-CSharp", "RimWorld.Selector"), "HandleMapClicks"),
                MI(typeof(ToolPatches), "HandleMapClicks_Prefix"), null, -1, ref ok, ref skipped, ref failed);

            Add("RimWorld.Selector.HandleMapClicks (touch long-press gate)",
                () => Refl.M(Refl.TPrefer("Assembly-CSharp", "RimWorld.Selector"), "HandleMapClicks"),
                MI(typeof(TouchSelectionHoldPatch), "HandleMapClicks_Prefix"), null,
                -2, ref ok, ref skipped, ref failed);

            Add("RimWorld.MapInterface.MapInterfaceOnGUI_BeforeMainTabs",
                () => Refl.M(typeof(RimWorld.MapInterface), nameof(RimWorld.MapInterface.MapInterfaceOnGUI_BeforeMainTabs)),
                MI(typeof(TouchUiPatches), nameof(TouchUiPatches.BeforeMapGui_Prefix)), null, -1, ref ok, ref skipped, ref failed);

            Add("PortUI.MobileSelectionController.Tap", () => Refl.M(Refl.TPrefer("PortUI", "PortUI.MobileSelectionController"), "Tap"),
                MI(typeof(ToolPatches), "Tap_Prefix"), null, -1, ref ok, ref skipped, ref failed);

            // v10: pick=exact drops PortUI's 28.8 px / 5x5 radius search when the tapped cell itself
            // holds nothing selectable. Prefix only, and only that one branch is replaced - see
            // PickMode. Installed in both modes (in port mode it returns immediately) so the log
            // always shows which mode is live.
            Add("PortUI.MobileSelectionController.Candidates",
                () => Refl.M(Refl.TPrefer("PortUI", "PortUI.MobileSelectionController"), "Candidates"),
                PickPrefix(), null, -1, ref ok, ref skipped, ref failed);

            Add("Verse.UI.MouseCell", () => Refl.M(Refl.TPrefer("Assembly-CSharp", "Verse.UI"), "MouseCell"),
                MI(typeof(ToolPatches), "MouseCell_Prefix"), null, 700, ref ok, ref skipped, ref failed);

            Add("Verse.UI.MouseMapPosition", () => Refl.M(Refl.TPrefer("Assembly-CSharp", "Verse.UI"), "MouseMapPosition"),
                MouseMapPositionPrefix(), null, 700, ref ok, ref skipped, ref failed);

            Add("PortUI.QuickOrderWheel.Open", () => Refl.M(Refl.TPrefer("PortUI", "PortUI.QuickOrderWheel"), "Open"),
                MI(typeof(ToolPatches), "QuickOrderWheel_Prefix"), null, -1, ref ok, ref skipped, ref failed);

            Add("LudeonTK.DebugTool.DebugToolOnGUI", () => Refl.M(Refl.TPrefer("Assembly-CSharp", "LudeonTK.DebugTool"), "DebugToolOnGUI"),
                MI(typeof(ToolPatches), "DebugToolOnGUI_Prefix"), null, -1, ref ok, ref skipped, ref failed);

            // 0.0.62 touch flows through PortUI.MobileTouchInput.Enqueue(int signal, ...). The
            // argument is a Ports1de.TouchSignal resolved by name.
            Add("PortUI.MobileTouchInput.Enqueue", () => Refl.M(Refl.TPrefer("PortUI", "PortUI.MobileTouchInput"), "Enqueue"),
                MI(typeof(TooltipPatches), "Touch_Prefix"), null,
                -1, ref ok, ref skipped, ref failed);

            // Vanilla FloatMenu and MainTabWindow deliberately keep absorbInputAroundWindow=false,
            // so PortUI's queue can otherwise replay a UI tap against the map behind it. Remember
            // painted Window rects and the FloatMenu hand-off, then discard queued map commands
            // in MobileTouchInput.Process before any map action can run.
            Add("Verse.WindowStack.WindowStackOnGUI",
                () => Refl.M(Refl.TPrefer("Assembly-CSharp", "Verse.WindowStack"), "WindowStackOnGUI"),
                MI(typeof(TouchUiPatches), "WindowStackDrawn_Prefix"), null,
                -1, ref ok, ref skipped, ref failed);

            MethodInfo cameraPrefix = MI(typeof(TouchUiPatches), "CameraOnGUI_Prefix");
            Add("Verse.CameraDriver.CameraDriverOnGUI",
                () => Refl.M(Refl.TPrefer("Assembly-CSharp", "Verse.CameraDriver"), "CameraDriverOnGUI"),
                cameraPrefix, null, -1, ref ok, ref skipped, ref failed);
            Add("RimWorld.Planet.WorldCameraDriver.WorldCameraDriverOnGUI",
                () => Refl.M(Refl.TPrefer("Assembly-CSharp", "RimWorld.Planet.WorldCameraDriver"), "WorldCameraDriverOnGUI"),
                cameraPrefix, null, -1, ref ok, ref skipped, ref failed);

            Add("Verse.FloatMenu.SetInitialSizeAndPosition",
                () => Refl.M(Refl.TPrefer("Assembly-CSharp", "Verse.FloatMenu"), "SetInitialSizeAndPosition"),
                MI(typeof(TouchUiPatches), "FloatMenuPlacement_Prefix"), null,
                -1, ref ok, ref skipped, ref failed);

            Add("Verse.FloatMenu.DoWindowContents",
                () => Refl.M(Refl.TPrefer("Assembly-CSharp", "Verse.FloatMenu"), "DoWindowContents"),
                null, MI(typeof(TouchUiPatches), "FloatMenuDrawn_Postfix"),
                -1, ref ok, ref skipped, ref failed);

            Add("Verse.FloatMenu.PreOptionChosen",
                () => Refl.M(Refl.TPrefer("Assembly-CSharp", "Verse.FloatMenu"), "PreOptionChosen"),
                null, MI(typeof(TouchUiPatches), "FloatMenuChosen_Postfix"),
                -1, ref ok, ref skipped, ref failed);

            Add("PortUI.MobileTouchInput.Process",
                () => Refl.M(Refl.TPrefer("PortUI", "PortUI.MobileTouchInput"), "Process"),
                MI(typeof(TouchUiPatches), "MobileTouchProcess_Prefix"),
                MI(typeof(TouchUiPatches), "MobileTouchProcess_Postfix"),
                -1, ref ok, ref skipped, ref failed,
                MI(typeof(TouchUiPatches), "MobileTouchProcess_Transpiler"));

            // Waylith 0.0.62: Fix 1 removed (native resets pickerBounds); Fix 2 (nativeTarget
            // stale IsTargeting) kept; Fix 3 (EdgeScreenScroll forced false) removed — PortUI's own
            // Harmony prefix on Prefs.EdgeScreenScroll (LegacyMobileControls.TouchEdgeScroll) is
            // active via UiInstallStages and not External-gated, so it already forces false; our
            // prefix could never bind. See EdgeScrollFix / docs/CLEANUP-062.md.

            Add("PortUI.MobileTouchInput.Enqueue",
                () => Refl.M(Refl.TPrefer("PortUI", "PortUI.MobileTouchInput"), "Enqueue"),
                MI(typeof(EdgeScrollFix), "Enqueue_Prefix"), null, -1, ref ok, ref skipped, ref failed);

            Add("PortUI.MobileTouchInput.Enqueue (gesture + queue)",
                () => Refl.M(Refl.TPrefer("PortUI", "PortUI.MobileTouchInput"), "Enqueue"),
                MI(typeof(ColdStartGestureGuard), nameof(ColdStartGestureGuard.Enqueue_Prefix)),
                MI(typeof(ColdStartGestureGuard), nameof(ColdStartGestureGuard.Enqueue_Postfix)), -1, ref ok, ref skipped, ref failed);

            Add("PortUI.MobileTouchInput.Enqueue (touch long-press selection)",
                () => Refl.M(Refl.TPrefer("PortUI", "PortUI.MobileTouchInput"), "Enqueue"),
                MI(typeof(TouchSelectionHoldPatch), "Enqueue_Prefix"), null,
                -2, ref ok, ref skipped, ref failed);

            Add("Ports1de.TouchGestureEngine.Move",
                () => Refl.M(Refl.TPrefer("PortUI", "Ports1de.TouchGestureEngine"), "Move"),
                MI(typeof(ColdStartGestureGuard), "Move_Prefix"), null, -1, ref ok, ref skipped, ref failed);

            // 1.31.0: event-driven Up->SecondUp hand-off (UpSecondUpPatch) and the
            // SecondDown-while-Idle gate (SecondDownIdlePatch). Both reflection-only, fail soft.
            Add("Ports1de.TouchGestureEngine.Up (upsecond)",
                () => UpSecondUpPatch.TargetMethod(),
                MI(typeof(UpSecondUpPatch), "Prefix"), null, -1, ref ok, ref skipped, ref failed);

            Add("Ports1de.TouchGestureEngine.Up (touch long-press selection)",
                () => Refl.M(Refl.TPrefer("PortUI", "Ports1de.TouchGestureEngine"), "Up"),
                null, MI(typeof(TouchSelectionHoldPatch), "Up_Postfix"),
                -2, ref ok, ref skipped, ref failed);

            Add("Ports1de.TouchGestureEngine.SecondDown (seconddownidle)",
                () => SecondDownIdlePatch.TargetMethod(),
                MI(typeof(SecondDownIdlePatch), "Prefix"), null, -1, ref ok, ref skipped, ref failed);

            Add("Ports1de.TouchGestureEngine.SecondDown (touch long-press selection)",
                () => Refl.M(Refl.TPrefer("PortUI", "Ports1de.TouchGestureEngine"), "SecondDown"),
                MI(typeof(TouchSelectionHoldPatch), "SecondDown_Prefix"), null,
                -2, ref ok, ref skipped, ref failed);

            Add("Ports1de.TouchGestureEngine.Cancel (touch long-press selection)",
                () => Refl.M(Refl.TPrefer("PortUI", "Ports1de.TouchGestureEngine"), "Cancel"),
                null, MI(typeof(TouchSelectionHoldPatch), "Cancel_Postfix"),
                -2, ref ok, ref skipped, ref failed);

            Add("PortUI.MobileTouchInput.Process",
                () => Refl.M(Refl.TPrefer("PortUI", "PortUI.MobileTouchInput"), "Process"),
                null, MI(typeof(ColdStartGestureGuard), "Process_Postfix"), -1, ref ok, ref skipped, ref failed);

            // 1.31.0: diagnostic trace (TracePatch) - reflection-only, fail-soft, default OFF.
            // agenttouchfix.trace.on enables it (agenttouchfix.trace.off is no longer read).
            // Counts signals from Enqueue, traces per frame.
            Add("PortUI.MobileTouchInput.Enqueue (trace)",
                () => Refl.M(Refl.TPrefer("PortUI", "PortUI.MobileTouchInput"), "Enqueue"),
                MI(typeof(TracePatch), "Enqueue_Prefix"), null, -1, ref ok, ref skipped, ref failed);

            Add("Ports1de.TouchGestureEngine.Advance (trace)",
                () => Refl.M(Refl.TPrefer("PortUI", "Ports1de.TouchGestureEngine"), "Advance"),
                null, MI(typeof(TracePatch), "Advance_Postfix"), -1, ref ok, ref skipped, ref failed);

            Add("PortUI.MobileTouchInput.Process (trace)",
                () => Refl.M(Refl.TPrefer("PortUI", "PortUI.MobileTouchInput"), "Process"),
                null, MI(typeof(TracePatch), "Process_Postfix"), -1, ref ok, ref skipped, ref failed);

            WindowBridgeReleasePatch.Install(ref ok, ref skipped, ref failed);

            // v9: NO AndroidMemoryAndGcGovernor patch of any kind. v7 skipped the second of the two
            // texture releases a pressure event produced and v8 answered TRIM_MEMORY_UI_HIDDEN(20)
            // with Request(1); both touched the texture/memory path and are gone for good. The grey /
            // flickering / scrambled textures were caused by the port itself (quality tier down to
            // Economy, a 32 MiB decoded-texture budget, BC sampling by software decode), so nothing
            // here may call RequestMemoryTrim, PushTexture or any governor method again.

            // Legacy RwHost lifecycle patches are installed only when the old host exists. On
            // legacy host, WindowInputBridge.OnFocusChanged calls InputSystem.ResetAllInput upstream.
            // v7 C: the IME answer is dropped whenever the field's TextEditTarget changed geometry
            // between opening the editor and the callback (Chinese input hits this almost every
            // time). Postfix only: the exact match keeps priority, the relaxed one is same-window,
            // single-shot.
#if WTIO_IME
            TouchFixSettingsMod.TextFixActive = TouchFixSettingsMod.TextFixEnabled;
            if (TouchFixSettingsMod.TextFixActive)
            {
            Add("Ports1de.TextEditMailbox.TryTake",
                () => Refl.M(TextInputPatches.MailboxType(), "TryTake"),
                null, MI(typeof(TextInputPatches), "TryTake_Postfix"), -1, ref ok, ref skipped, ref failed);
            }
#endif


            ToggleFixPatches.Bind();
            bool _toggleKilled = false;
            try { _toggleKilled = File.Exists(Refl.ToggleKillPath); } catch { }
            try { if (System.Environment.GetEnvironmentVariable("AGENTTOUCHFIX_NOTOGGLE") == "1") _toggleKilled = true; } catch { }
            ToggleFixPatches.StartupBlocked = _toggleKilled;
            if (!_toggleKilled)
            {
                Add("Verse.Widgets.ToggleInvisibleDraggable", () => Refl.M(Refl.TPrefer("Assembly-CSharp", "Verse.Widgets"), "ToggleInvisibleDraggable"),
                    TogglePrefix(), null, -1, ref ok, ref skipped, ref failed);
            }


            // v7 B needs no patch of its own: MobileSelectionController.Tap is already patched above
            // and ToolPatches.Tap_Prefix now also takes over a building double tap.

            string summary = "patch summary: ok=" + ok + " skipped=" + skipped + " failed=" + failed;
            if (failedLabels.Count > 0)
            {
                // Name the failing patch(es) so the in-game dialog names the culprit without a log
                // file. ErrOnce still fires only once per process; the per-label detail stays in the
                // file log (Add already writes "patch FAILED <label>: <ex>").
                summary += " [" + string.Join(", ", failedLabels) + "]";
            }
            // v5: silent by default. Only a real patch failure reaches the in-game dialog, and only
            // once per process; everything else lives in agenttouchfix.log.
            if (failed > 0) Refl.ErrOnce(summary);
            else Refl.Info(summary);

            // v6: tooltips are registered from the GUI layer, so they need their own patches. A
            // failure here must never take the tool/pointer fixes down with it.
            try { TooltipPatches.Install(); }
            catch (Exception e) { Refl.Err("tooltip install failed: " + e); }


        }

        /// <summary>
        /// UI.MouseMapPosition returns UnityEngine.Vector3. To keep the mod free of a compile-time
        /// UnityEngine reference (the CI guard rejects a UnityEngine assembly reference) the prefix is
        /// a generic method that is closed over the live return type here: the closed MethodInfo really
        /// takes 'ref UnityEngine.Vector3', which is what Harmony binds against.
        /// </summary>
        private static MethodInfo MouseMapPositionPrefix()
        {
            try
            {
                MethodBase target = Refl.M(Refl.TPrefer("Assembly-CSharp", "Verse.UI"), "MouseMapPosition");
                if (target == null) return null;
                MethodInfo open = typeof(ToolPatches).GetMethod("MouseMapPosition_Prefix",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (open == null || !open.IsGenericMethodDefinition)
                {
                    Refl.Warn("MouseMapPosition prefix method missing or not generic - map position not pinned");
                    return null;
                }
                Type ret = ((MethodInfo)target).ReturnType;
                MethodInfo closed = open.MakeGenericMethod(ret);
                Refl.Info("UI.MouseMapPosition prefix closed over " + ret.FullName);
                return closed;
            }
            catch (Exception e)
            {
                Refl.Warn("UI.MouseMapPosition prefix could not be built: " + e.Message);
                return null;
            }
        }

        /// <summary>
        /// v24: Verse.Widgets.ToggleInvisibleDraggable(Rect, ref bool, bool, bool) is void.
        /// The Rect parameter is UnityEngine.Rect, which this mod refuses to reference at compile
        /// time, so ToggleFixPatches.ToggleInvisibleDraggable_Prefix&lt;T&gt; is closed over the live
        /// parameter type here and really takes '(Rect, ref bool, bool, bool)'.
        /// </summary>
        private static MethodInfo TogglePrefix()
        {
            try
            {
                MethodInfo target = Refl.M(Refl.TPrefer("Assembly-CSharp", "Verse.Widgets"), "ToggleInvisibleDraggable");
                if (target == null) return null;
                ParameterInfo[] ps = target.GetParameters();
                if (ps.Length < 1) return null;
                MethodInfo open = typeof(ToggleFixPatches).GetMethod("ToggleInvisibleDraggable_Prefix",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (open == null || !open.IsGenericMethodDefinition)
                {
                    Refl.Warn("toggle prefix method missing or not generic - snap-back fix not installed");
                    return null;
                }
                return open.MakeGenericMethod(ps[0].ParameterType);
            }
            catch (Exception e)
            {
                Refl.Warn("toggle prefix could not be built: " + e.Message);
                return null;
            }
        }

        /// <summary>
        /// PortUI.MobileSelectionController.Candidates(Vector3) -> List&lt;object&gt;. Same trick as
        /// MouseMapPositionPrefix: the parameter is UnityEngine.Vector3, which this mod refuses to
        /// reference at compile time, so PickMode.Candidates_Prefix&lt;T&gt; is closed over the live
        /// parameter type here and really takes '(UnityEngine.Vector3, ref List&lt;object&gt;)'.
        /// </summary>
        private static MethodInfo PickPrefix()
        {
            try
            {
                MethodBase target = Refl.M(Refl.TPrefer("PortUI", "PortUI.MobileSelectionController"), "Candidates");
                if (target == null) return null;
                ParameterInfo[] ps = target.GetParameters();
                if (ps.Length != 1)
                {
                    Refl.Warn("pick: Candidates has " + ps.Length + " parameters (1 expected) - pick switch not installed");
                    return null;
                }
                MethodInfo open = typeof(PickMode).GetMethod("Candidates_Prefix",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (open == null || !open.IsGenericMethodDefinition)
                {
                    Refl.Warn("pick: Candidates_Prefix missing or not generic - pick switch not installed");
                    return null;
                }
                MethodInfo closed = open.MakeGenericMethod(ps[0].ParameterType);
                Refl.Info("pick: Candidates prefix closed over " + ps[0].ParameterType.FullName);
                return closed;
            }
            catch (Exception e)
            {
                Refl.Warn("pick: Candidates prefix could not be built: " + e.Message);
                return null;
            }
        }
        private static MethodInfo MI(Type t, string name)
        {
            try
            {
                return t.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            }
            catch { return null; }
        }

        internal static void Add(string label, Func<MethodBase> target, MethodInfo prefix, MethodInfo postfix, int priority,
            ref int ok, ref int skipped, ref int failed, MethodInfo transpiler = null)
        {
            try
            {
                MethodBase original = target();
                if (original == null)
                {
                    Refl.Warn("skipped (target not found): " + label);
                    skipped++;
                    return;
                }
                if (prefix == null && postfix == null && transpiler == null)
                {
                    Refl.Warn("skipped (patch methods missing): " + label);
                    skipped++;
                    return;
                }
                H.Patch(original,
                    prefix == null ? null : Refl.At(prefix, priority),
                    postfix == null ? null : Refl.At(postfix, priority),
                    transpiler == null ? null : Refl.At(transpiler, priority));
                Refl.Info("patched " + label + " -> " + original.DeclaringType.Assembly.GetName().Name + "!"
                    + original.DeclaringType.FullName + "." + original.Name);
                ok++;
            }
            catch (Exception e)
            {
                Refl.Err("patch FAILED " + label + ": " + e);
                failedLabels.Add(label);
                failed++;
            }
        }
    }
}
