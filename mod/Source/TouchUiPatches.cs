using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace AgentTouchFix
{
    /// <summary>
    /// Restores vanilla UI-before-map input priority for Waylith 0.0.62 without changing any
    /// window's <c>absorbInputAroundWindow</c> behavior. PortUI converts touch gestures into
    /// semantic <c>TouchSignal</c> commands, then routes them to map actions unless a window
    /// explicitly absorbs all input. Vanilla menus and main tabs deliberately keep that flag
    /// false, so a tap on a FloatMenu option, Architect/Animals panel, bottom-bar button or gizmo
    /// can also be replayed against the map behind it.
    ///
    /// Three source-level guards match vanilla behavior:
    ///   1. The first absolute point of a queued touch batch is hit-tested against active Window
    ///      rectangles and PortUI's published UI regions on the Unity main thread.
    ///   2. A visible/recent FloatMenu owns the queued command stream, including a click just
    ///      outside the menu that closes it.
    ///   3. Touch-originated FloatMenus use the latest finger point with vanilla offset/clamping
    ///      and do not auto-close because the virtual cursor is parked or stale.
    ///
    /// When UI or a menu owns the gesture, the existing <c>Enumerable.Any&lt;Window&gt;</c> check in
    /// <c>MobileTouchInput.Process</c> also returns true, so PortUI stops at its native barrier.
    /// Queue draining, menu actions and transitions (including material selection) remain vanilla.
    /// </summary>
    internal static class TouchUiPatches
    {
        private static readonly ContextMenuPolicy MenuPolicy = new ContextMenuPolicy();
        private static readonly UiTouchPolicy BatchPolicy = new UiTouchPolicy();
        private static readonly object BatchLock = new object();

        private static bool _engagedLogged;
        private static bool _blockCurrentBatch;

        private static bool _regionsResolved;
        private static Func<Rect[]> _uiRegions;
        private static Func<bool> _touchMode;
        private static bool _cameraGuardLogged;

        // Window rects painted recently. A vanilla button can close its own window during the
        // same GUI pass in which the finger lifts, before the queued TapSignal is processed on
        // the next repaint. Remembering the last painted bounds closes that timing gap.
        private const int RecentWindowCapacity = 32;
        private const long RecentWindowMs = 200L;
        private static readonly Rect[] RecentWindows = new Rect[RecentWindowCapacity];
        private static readonly long[] RecentWindowAt = new long[RecentWindowCapacity];
        private static int _recentWindowCount;

        // Long enough to browse several nested menu levels without a new signal arriving before
        // the next FloatMenu is opened from a UI click.
        private const long LatestTouchMs = 10000L;
        private const long NoTouch = long.MinValue / 4;
        private static long _latestTouchAt = NoTouch;
        private static float _latestTouchX;
        private static float _latestTouchY;

        internal static void ResetRuntime()
        {
            MenuPolicy.Reset();
            lock (BatchLock) BatchPolicy.Reset();
            _recentWindowCount = 0;
            _blockCurrentBatch = false;
            _latestTouchAt = NoTouch;
        }

        private static long Now()
        {
            try { return Environment.TickCount64; }
            catch { return 0L; }
        }

        internal static bool HasOpenFloatMenu()
        {
            try
            {
                WindowStack stack = Find.WindowStack;
                if (stack == null) return false;
                for (int i = 0; i < stack.Windows.Count; i++)
                {
                    if (stack.Windows[i] is FloatMenu) return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>True while a FloatMenu is open or in its short click hand-off.</summary>
        internal static bool OwnsTouch()
        {
            if (!TouchFixSettingsMod.TouchUiFixEnabled) return false;
            try { return MenuPolicy.OwnsTouch(Now(), HasOpenFloatMenu()); }
            catch { return false; }
        }

        /// <summary>
        /// Harmony prefix on Verse.WindowStack.WindowStackOnGUI. Snapshot every live window before
        /// any of them can close during this GUI pass. This is independent of whether a specific
        /// Window subclass overrides WindowOnGUI and keeps a small allocation-free memory of
        /// rectangles that were interactive a moment ago.
        /// </summary>
        internal static void WindowStackDrawn_Prefix()
        {
            if (!TouchFixSettingsMod.TouchUiFixEnabled) return;
            WindowStack stack;
            try { stack = Find.WindowStack; }
            catch { return; }
            if (stack == null) return;

            long now = Now();
            for (int i = 0; i < stack.Windows.Count; i++)
            {
                Window window = stack.Windows[i];
                if (window != null) RememberWindow(window.windowRect, now);
            }
        }

        private static void RememberWindow(Rect rect, long now)
        {
            if (rect.width <= 0f || rect.height <= 0f) return;

            for (int i = 0; i < _recentWindowCount; i++)
            {
                if (RecentWindows[i] == rect)
                {
                    RecentWindowAt[i] = now;
                    return;
                }
            }

            int slot = _recentWindowCount < RecentWindowCapacity ? _recentWindowCount++ : 0;
            if (slot == 0 && _recentWindowCount == RecentWindowCapacity)
            {
                long oldest = RecentWindowAt[0];
                for (int i = 1; i < _recentWindowCount; i++)
                    if (RecentWindowAt[i] < oldest) { oldest = RecentWindowAt[i]; slot = i; }
            }
            RecentWindows[slot] = rect;
            RecentWindowAt[slot] = now;
        }

        /// <summary>
        /// Called from the MobileTouchInput.Enqueue prefix, which may run off the Unity main
        /// thread. It records only the first absolute point and performs no Unity queries here.
        /// </summary>
        internal static void ObserveQueuedTouch(int signal, float x, float y)
        {
            if (!TouchFixSettingsMod.TouchUiFixEnabled
                && !TouchFixSettingsMod.MenuPlacementFixEnabled)
                return;
            if (!TouchSignals.HasAbsolutePosition(signal)) return;
            if (float.IsNaN(x) || float.IsInfinity(x) || float.IsNaN(y) || float.IsInfinity(y)) return;

            long now = Now();
            lock (BatchLock)
            {
                // Keep the latest finger point for vanilla FloatMenu placement even when this
                // signal is not the first command in the current map batch.
                _latestTouchAt = now;
                _latestTouchX = x;
                _latestTouchY = y;
                BatchPolicy.ObservePoint(x, y);
            }
        }

        internal static void FloatMenuDrawn_Postfix()
        {
            if (!TouchFixSettingsMod.TouchUiFixEnabled) return;
            MenuPolicy.ObserveMenu(Now());
        }

        /// <summary>
        /// Harmony postfix on Verse.FloatMenu.PreOptionChosen. FloatMenuMap overrides the method
        /// but calls this base implementation first, so both map and vanilla nested menus reach it.
        /// </summary>
        internal static void FloatMenuChosen_Postfix()
        {
            if (!TouchFixSettingsMod.TouchUiFixEnabled) return;
            MenuPolicy.NoteChoice(Now());
        }

        /// <summary>
        /// Harmony prefix on Verse.FloatMenu.SetInitialSizeAndPosition. Vanilla reads the virtual
        /// cursor, which Waylith's semantic touch path does not reliably update and which the mod
        /// parks at (-1,-1) after gestures. A touch-originated menu is therefore placed directly
        /// from the latest finger point using the same 4 px shift and screen clamp as vanilla.
        /// </summary>
        internal static bool FloatMenuPlacement_Prefix(FloatMenu __instance)
        {
            if (!TouchFixSettingsMod.MenuPlacementFixEnabled || __instance == null) return true;

            float rawX, rawY;
            if (!TryGetRecentTouch(out rawX, out rawY)) return true;

            Vector2 size = __instance.InitialSize;
            float x, y;
            if (!TouchMenuPlacement.TryCompute(rawX, rawY, Prefs.UIScale, UI.screenWidth, UI.screenHeight,
                size.x, size.y, out x, out y))
                return true;

            __instance.windowRect = new Rect(x, y, size.x, size.y);
            // On touch there is no persistent mouse cursor at the menu. Vanilla's distance fade
            // would otherwise close the menu as soon as the virtual cursor parks or stays stale.
            __instance.vanishIfMouseDistant = false;
            return false;
        }

        private static bool TryGetRecentTouch(out float x, out float y)
        {
            x = 0f;
            y = 0f;
            long now = Now();
            lock (BatchLock)
            {
                long delta = now - _latestTouchAt;
                if (_latestTouchAt == NoTouch || delta < 0L || delta > LatestTouchMs) return false;
                x = _latestTouchX;
                y = _latestTouchY;
                return true;
            }
        }

        /// <summary>
        /// Harmony prefix on PortUI.MobileTouchInput.Process. The UI hit test runs here on the
        /// Unity main thread, after Enqueue has safely captured the raw finger coordinates.
        /// </summary>
        internal static bool MobileTouchProcess_Prefix()
        {
            bool openFloatMenus = HasOpenFloatMenu();
            bool menuOwns = OwnsTouch();

            float x = 0f, y = 0f;
            bool havePoint;
            lock (BatchLock)
            {
                havePoint = BatchPolicy.Consume(out x, out y);
            }
            bool uiOwns = TouchFixSettingsMod.TouchUiFixEnabled && havePoint && IsUiPoint(x, y);

            // Touch outside an open menu is the mobile equivalent of clicking outside it.
            // Cancel through FloatMenu itself, and keep blocking the same gesture so it cannot
            // select or order something on the map behind the closed menu.
            if (openFloatMenus && menuOwns && havePoint && !IsInsideFloatMenu(x, y))
            {
                CancelOpenFloatMenus();
                menuOwns = true;
            }

            _blockCurrentBatch = menuOwns || uiOwns;
            if (_blockCurrentBatch && !_engagedLogged)
            {
                _engagedLogged = true;
                Refl.Info("touch UI owns gesture (menu=" + menuOwns + ", ui=" + uiOwns
                    + "); map dispatch blocked by existing PortUI barrier");
            }
            return true;
        }

        internal static void MobileTouchProcess_Postfix()
        {
            _blockCurrentBatch = false;
        }

        /// <summary>
        /// Replacement for <c>Enumerable.Any&lt;Window&gt;</c> inside MobileTouchInput.Process.
        /// It preserves PortUI's original absorbing-window predicate and adds the touch-UI owner
        /// decision at the existing input barrier, so the queue is drained normally and no private
        /// queue state is mutated by reflection.
        /// </summary>
        internal static bool AnyInputBlockingWindow(IEnumerable<Window> windows, Func<Window, bool> absorbsInput)
        {
            if (windows != null && absorbsInput != null)
            {
                foreach (Window window in windows)
                {
                    if (window != null && absorbsInput(window)) return true;
                }
            }
            return _blockCurrentBatch;
        }

        internal static IEnumerable<CodeInstruction> MobileTouchProcess_Transpiler(
            IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo replacement = typeof(TouchUiPatches).GetMethod(
                "AnyInputBlockingWindow", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (replacement == null)
            {
                Refl.Warn("touch UI barrier replacement method not found; barrier patch skipped");
                return instructions;
            }

            List<CodeInstruction> result = new List<CodeInstruction>();
            bool replaced = false;
            // 0.0.62 has two Enumerable.Any calls in MobileTouchInput.Process:
            //   Find.WindowStack.Windows.Any(w => w.absorbInputAroundWindow)  -> Func<Window,bool>  [barrier to patch]
            //   Find.Selector.SelectedPawns.Any(p => p.Drafted && ...)        -> Func<Pawn,bool>   [must stay untouched]
            // Match the target by the predicate delegate's element type, never by call position.
            Type lastFuncElement = null;
            foreach (CodeInstruction instruction in instructions)
            {
                MethodInfo called = instruction.operand as MethodInfo;
                if (called != null
                    && called.DeclaringType == typeof(System.Linq.Enumerable)
                    && called.Name == "Any"
                    && called.ReturnType == typeof(bool)
                    && called.GetParameters().Length == 2)
                {
                    // The predicate delegate is the last argument pushed before the call.
                    if (lastFuncElement == typeof(Window) && !replaced)
                    {
                        instruction.opcode = OpCodes.Call;
                        instruction.operand = replacement;
                        replaced = true;
                    }
                    // Otherwise leave this Any untouched (degrade gracefully, never throw).
                }
                else if (called != null
                    && called.Name == ".ctor"
                    && called.DeclaringType != null
                    && called.DeclaringType.IsGenericType
                    && called.DeclaringType.GetGenericTypeDefinition() == typeof(Func<,>)
                    && called.DeclaringType.GetGenericArguments().Length == 2
                    && called.DeclaringType.GetGenericArguments()[1] == typeof(bool))
                {
                    lastFuncElement = called.DeclaringType.GetGenericArguments()[0];
                }
                result.Add(instruction);
            }
            if (!replaced)
            {
                Refl.Warn("MobileTouchInput.Process absorbing-window Any not matched; barrier patch skipped (0.0.62 layout changed)");
                return instructions;
            }
            return result;
        }

        private static bool IsUiPoint(float rawX, float rawY)
        {
            try
            {
                Vector2 point;
                if (!TryToUiPoint(rawX, rawY, out point)) return false;

                WindowStack stack = Find.WindowStack;
                if (stack != null)
                {
                    for (int i = stack.Windows.Count - 1; i >= 0; i--)
                    {
                        Window window = stack.Windows[i];
                        if (window != null && window.windowRect.Contains(point)) return true;
                    }
                }

                if (IsInRecentWindow(point, Now())) return true;
                return IsInPortUiRegions(point);
            }
            catch { return false; } // fail open: the normal map path is safer than losing input
        }

        private static bool TryToUiPoint(float rawX, float rawY, out Vector2 point)
        {
            point = default(Vector2);
            float scale = Prefs.UIScale;
            if (scale <= 0f) return false;

            // TouchSignal coordinates use physical pixels from the top-left. Window rects and
            // LegacyMobileControls.UiRegions use logical GUI coordinates from the top-left.
            float x = rawX / scale;
            float y = rawY / scale;
            if (x < 0f || y < 0f || x > UI.screenWidth || y > UI.screenHeight) return false;
            point = new Vector2(x, y);
            return true;
        }

        private static bool IsInsideFloatMenu(float rawX, float rawY)
        {
            try
            {
                Vector2 point;
                if (!TryToUiPoint(rawX, rawY, out point)) return false;
                WindowStack stack = Find.WindowStack;
                if (stack == null) return false;
                for (int i = 0; i < stack.Windows.Count; i++)
                {
                    FloatMenu menu = stack.Windows[i] as FloatMenu;
                    if (menu != null && menu.windowRect.Contains(point)) return true;
                }
            }
            catch { }
            return false;
        }

        private static void CancelOpenFloatMenus()
        {
            try
            {
                WindowStack stack = Find.WindowStack;
                if (stack == null) return;
                List<FloatMenu> menus = new List<FloatMenu>();
                for (int i = 0; i < stack.Windows.Count; i++)
                {
                    FloatMenu menu = stack.Windows[i] as FloatMenu;
                    if (menu != null) menus.Add(menu);
                }
                if (menus.Count == 0) return;

                // Match vanilla click-outside: close every open FloatMenu, with one cancel sound
                // from the topmost menu.
                for (int i = menus.Count - 2; i >= 0; i--)
                {
                    try { menus[i].Close(false); } catch { }
                }
                try { menus[menus.Count - 1].Cancel(); }
                catch { try { menus[menus.Count - 1].Close(false); } catch { } }
                Refl.Info("touch outside FloatMenu cancelled " + menus.Count + " menu(s)");
            }
            catch (Exception e)
            {
                Refl.Err("FloatMenu touch cancel failed: " + e.Message);
            }
        }

        private static bool IsInRecentWindow(Vector2 point, long now)
        {
            for (int i = 0; i < _recentWindowCount; i++)
            {
                long delta = now - RecentWindowAt[i];
                if (delta >= 0L && delta <= RecentWindowMs && RecentWindows[i].Contains(point)) return true;
            }
            return false;
        }

        internal static bool CameraOnGUI_Prefix()
        {
            try
            {
                UnityEngine.Event current = UnityEngine.Event.current;
                if (current == null) return true;
                bool allow = AllowCameraInput(current.type, current.delta, current.mousePosition);
                if (!allow && !_cameraGuardLogged && Refl.LoggingEnabled)
                {
                    _cameraGuardLogged = true;
                    Refl.Info("touch UI: skipped camera wheel over a PortUI region");
                }
                return allow;
            }
            catch { return true; }
        }

        internal static bool AllowCameraInput(EventType kind, Vector2 delta, Vector2 point)
        {
            return kind != EventType.ScrollWheel || delta.y == 0f || !TouchFixSettingsMod.TouchUiFixEnabled
                || !IsInPortUiRegions(point, requireTouchMode: true);
        }

        internal static void BeforeMapGui_Prefix(RimWorld.MapInterface __instance)
        {
            try
            {
                var box = __instance?.selector?.dragBox;
                if (box?.active != true || !ColdStartGestureGuard.GuardEnabled
                    || UnityEngine.Event.current?.rawType != EventType.Repaint
                    || Input.GetMouseButton(0) || Input.GetMouseButtonDown(0) || Input.GetMouseButtonUp(0)) return;

                ResolvePortUi();
                if (_touchMode?.Invoke() != true) return;
                box.active = false;
                Refl.Info("touch UI: cleared orphaned selector drag on idle repaint");
            }
            catch (Exception error) { Refl.Warn("selector drag guard: " + error.Message); }
        }

        private static void ResolvePortUi()
        {
            if (_regionsResolved) return;
            _regionsResolved = true;
            Type controls = Refl.TPrefer("PortUI", "PortUI.LegacyMobileControls");
            _uiRegions = Refl.M(controls, "UiRegions")?.CreateDelegate<Func<Rect[]>>();
            if (_uiRegions == null)
                Refl.Warn("LegacyMobileControls.UiRegions not found; touch UI guard checks Window rects only");
            _touchMode = Refl.M(controls, "get_TouchMode")?.CreateDelegate<Func<bool>>();
            if (_touchMode == null)
                Refl.Warn("LegacyMobileControls.TouchMode not found; camera wheel and selector guards disabled");
        }

        private static bool IsInPortUiRegions(Vector2 point, bool requireTouchMode = false)
        {
            ResolvePortUi();
            if (_uiRegions == null || (requireTouchMode && _touchMode?.Invoke() != true)) return false;

            Rect[] regions = _uiRegions();
            if (regions == null) return false;
            for (int i = 0; i < regions.Length; i++)
            {
                if (regions[i].Contains(point)) return true;
            }
            return false;
        }

    }
}
