# WTIO Unified Touch Fix — build and verification notes

Current build and verification record for the Waylith 0.0.47 port. Historical v5–v10 notes are available in git history; do not use the old AgentTouchFix notes as the current contract.

## Current identity

| item | value |
|---|---|
| Mod | `WTIO Unified Touch Fix` |
| packageId | `sleepsheep.waylith.wtio` |
| Project | `mod/AgentTouchFix.csproj` (legacy project filename) |
| Assembly | `WTIOUnifiedTouchFix.dll` |
| Version | `1.28.0` |
| Target | RimWorld 1.7 / Waylith Android `0.0.62` (`com.ports1de.waylith`) |
| License | MIT |

The source namespace remains `AgentTouchFix` internally, and the `agenttouchfix.*` startup filenames are retained for upgrade compatibility. The user-facing mod name, package ID, assembly name, artifact name, Harmony ID, and console/log prefix are unified as WTIO / `sleepsheep.waylith.wtio`.

## Waylith 0.0.47 adaptation

- `RwHost.dll` no longer exists. `PortUI.MobileSelectionController` and `PortUI.MobileTouchInput` are live 0.0.47 touch types. `Ports1de.TouchGestureEngine` exists in `PortUI.dll` only as an unreferenced carry-over: `contract-0047` decompiles the full assembly and verifies that no managed class calls it.
- `Ports1de.TouchSignal` values are resolved by name at startup; the mod never treats the `int signal` parameter as an Android `MotionEvent` action code.
- The legacy `RwHost` engine resolves `TouchGestureEngine.State` by name, so no numeric state constants are hard-coded.
- The `SecondUp` recovery patches are installed only when a live legacy engine is reachable. On 0.0.47 the `PortUI` copy has no managed caller, so it is not patched and settings/logs report pointer recovery as `N/A`.
- `MobileTouchInput.Enqueue` signals drive tooltip state: `Cursor` begins a touch, drag/pan/scroll/tool movement marks it non-stationary, final signals release, and only a stationary 500 ms hold allows a tooltip.
- Precise selection filters only real selection taps. Developer-tool snapping and building double-tap enter an unfiltered candidate query, so PortUI's radius proposals remain available before their own footprint/16 dp rules are applied.
- Waylith 0.0.47 suppresses `TooltipHandler` directly from semantic touch state and never moves the virtual cursor off screen; cursor parking remains only for legacy `RwHost` (`QueueMouseMove(Vector2)` or `glfwAndroidPushCursorPos`). Avoiding an off-screen virtual cursor removes bottom-left menu placement and phantom drag-box origins.
- `Verse.FloatMenu.SetInitialSizeAndPosition` normally places a menu from `UI.MousePositionOnUIInverted`, while `UpdateBaseColor` closes it when the cursor is more than 95 px away. Touch menus compute their rect directly from the latest finger point through `TouchMenuPlacement` (vanilla 4 px shift and screen clamp) and set `vanishIfMouseDistant=false`. This is controlled by `menuPlacementFixEnabled`, separate from `touchUiFixEnabled`; outside touches call `FloatMenu.Cancel()` as the mobile click-outside equivalent.
- Vanilla `FloatMenu` and `MainTabWindow` deliberately leave `Window.absorbInputAroundWindow` false, while `MobileTouchInput.Process` is the only map-input path that tests that flag. The touch-UI guard stores the first absolute point of each batch, hit-tests it on the main thread against active/recent `Window.windowRect` and `LegacyMobileControls.UiRegions()`, and replaces only the existing `Enumerable.Any<Window>` barrier through a small transpiler. The queue drains normally and all map branches stop at that barrier; no private queue fields are mutated.
- `RwHost.MainActivity` mouse/key lifecycle patches are installed only when `RwHost` is present. The settings UI shows those legacy switches as `N/A` / `不可用` / `Н/Д` on 0.0.47 because `WindowInputBridge.OnFocusChanged` calls `InputSystem.ResetAllInput()` upstream.
- The in-game settings UI uses RimWorld Keyed translations via `.Translate()` and follows the game language: English, Simplified Chinese, and Russian are shipped under `Languages/`, and other languages fall back to English.
- Diagnostic file logging is off by default. The persistent Mod settings switch opens both rotating writers explicitly; while off, the mod creates no log file and performs no file-log writes. `agenttouchfix.diag` is the explicit CI/device override that additionally mirrors info lines to RimWorld's console. Only a genuine bootstrap patch failure still calls `Verse.Log.Error` once.
- No texture/memory governor or icon/glyph patches are installed. The CI guard rejects those strings from the produced mod DLL.

## Build

Build in GitHub Actions (or an environment with the fetched runtime DLLs):

```sh
dotnet build mod/AgentTouchFix.csproj -c Release -v minimal
```

Expected output: `mod/bin/Release/WTIOUnifiedTouchFix.dll`.

The packaged layout is:

```text
WTIOUnifiedTouchFix/About/About.xml
WTIOUnifiedTouchFix/Assemblies/WTIOUnifiedTouchFix.dll
WTIOUnifiedTouchFix/Languages/{English,ChineseSimplified,Russian}/Keyed/WTIO_Unified.xml
```

The artifact name is `WTIOUnifiedTouchFix.zip`. The build stage rejects vanilla/game assemblies and checks for the 0.0.47 touch target literals.

## CI gates

- `build-mod`: builds the mod, runs the Harmony generic-prefix probe, stages and zips the mod, and runs reference/removal/switch assertions.
- `contract-0047`: decompiles the actual `Ports1de.TouchSignal`, `PortUI.MobileTouchInput`, `PortUI.MobileSelectionController`, `Ports1de.TextEditMailbox`, `Ports1de.TextEditTarget`, `UnityEngine.InputSystem.InputSystem`, `RimWorldWaylith.WindowInputBridge`, `Verse.TooltipHandler`, `Verse.FloatMenu`, `Verse.FloatMenuMap`, `Verse.Window`, and `Verse.WindowStack` types, plus the full `PortUI.dll` project. It verifies that `Ports1de.TouchGestureEngine` has no managed caller and that `NativeTextBridge` drives `TextEditMailbox.TryTake/Begin/Complete`; it also pins `LegacyMobileControls.UiRegions()`, the existing `Enumerable.Any<Window>` input barrier, `FloatMenu.Cancel()` / click-outside / `vanishIfMouseDistant` / placement, absolute/delta signal coordinates, menu overrides, and focus reset.
- `unit-tests`: touch-menu placement/clamping, touch-UI batch ownership, context-menu hand-off boundaries, GUI.Button checkbox simulation, toggle logic, drag probe, and widget dedupe probe.
- `host`: metadata/static assertions over the real game assemblies.
- `build-devtools`: builds the separate developer-tools project.

## Headless verification

`.github/workflows/headless.yml` assembles the real managed port on Linux, using real 0.0.47 game assemblies committed as CI-only dependencies under `ci/deps/` (hashes in `ci/deps/SHA256SUMS`, provenance in `ci/deps/PROVENANCE.md`).

The workflow:

1. builds the mod and installs it under `run/Mods/sleepsheep.waylith.wtio`;
2. adds `sleepsheep.waylith.wtio` to the deterministic `ModsConfig.xml`;
3. creates `agenttouchfix.diag` explicitly and boots the real host with `-QuitAfterBoot -Verbose`; ordinary builds do not write that file or create a log while the switch is off;
4. requires `initialize finished`, `exit_code=0`, resolved `TouchSignal` names, the explicit pointer-recovery `N/A` marker for the unreferenced PortUI engine, and runtime resolution attempts for `WindowStackOnGUI`, `FloatMenu.SetInitialSizeAndPosition`, `FloatMenu.DoWindowContents`, `FloatMenu.PreOptionChosen`, and `MobileTouchInput.Process` in `agenttouchfix.log`; if `patch summary` has failures, every one must be the known stock-CoreCLR `MonoMod` detour factory `NotImplementedException`;
5. restores the vanilla config and runs the existing icon scenario.

For the .NET 10 runner, the CI-only `ci/depsresolver` startup hook redirects the four 11.0.0 framework-shadowed assemblies (`System.Text.Json`, `DiagnosticSource`, `IO.Pipelines`, `Text.Encodings.Web`) to the copies in the run directory, matching the game's app-local loading behavior.

The headless run uses no-op shims for the Android-only `Waylith.Injection` / `RimWorldWaylith.PrepatcherCompat` layer because `WaylithClr.*` is injected into the Android `System.Runtime` and does not exist in stock .NET 10. That layer must be validated on a real device.

A headless pass proves managed-host startup, assembly loading, target resolution, and the 0.0.47 reflection contracts. Actual Harmony detour execution is not available on stock CoreCLR and remains a device gate. It does **not** prove Android touch gestures, native Vulkan/VMA behavior, focus loss, or device UI behavior.

## Current verification snapshot

Last full CI + headless pass on `main`:

- Mod source commit: `1f2ab8582a0faf95622aad2ba696c82c00fac6dc`.
- `ci` run: `50541721442` — success (`build-mod`, `contract-0047`, `unit-tests`, `host`, `build-devtools`).
- `headless` run: `50541721422` — success (default-off boot proves neither `agenttouchfix.log` exists, then explicit `agenttouchfix.diag` opt-in verifies mod boot markers, runtime resolution attempts for `FloatMenu.SetInitialSizeAndPosition` / `MobileTouchInput.Process`, pointer-recovery `N/A`, vanilla boot, real map scenario, icon and color verification).
- Mod DLL: `WTIOUnifiedTouchFix.dll`, 87,552 bytes, SHA-256 `a6cc9439327f58a803fe413855afe9b95d7406d0e3e2298a14acb5e50fbb4597`.
- Package from that CI run: `WTIOUnifiedTouchFix.zip`, 40,520 bytes, SHA-256 `0cbcbae247a35ca7059912930add3e0d9965890a3421220987e5d5ce143c30b2` (the DLL is deterministic for a fixed source revision; the ZIP hash includes build timestamps and is specific to this artifact).
- Stock CoreCLR limitation: Harmony detours fail with `MonoMod.Core.Platforms.PlatformTriple.CreateCurrentSystem()` `NotImplementedException`; the headless gate accepts only that exact failure mode and still requires all 0.0.47 targets to resolve.
- `contract-0047` artifacts record no managed references to the PortUI engine, confirm the live `NativeTextBridge -> TextEditMailbox` and `LegacyMobileControls -> MobileTouchInput.Process` call chains, and pin `WindowStackOnGUI`, `Window.windowRect`, `LegacyMobileControls.UiRegions()`, `FloatMenu.Cancel()` / `closeOnClickedOutside` / placement, absolute Cursor/Tap coordinates, delta Pan/Scroll coordinates, and the existing input-barrier call replaced by the touch-UI transpiler.
- Android-only injection/prepatcher layer: replaced by `ci/headlessshim/` no-op shims for the headless run; this layer is not validated by CI.

## Final acceptance still required

Before marking a release ready, run on a real Android device and record:

- exact APK/mod artifact SHA-256, source commit, device model/Android/ABI, and active mod order;
- base game, mod-only, diagnostic-only, mod+diagnostic, and production mod-set cold starts;
- native two-finger gesture behavior and the explicit `N/A` presentation, tooltip hold/release, exact selection, developer-tool touch, touch-UI hit testing, Architect/Animals and bottom-bar/gizmo buttons, finger-anchored blueprint/stuff/zone/fold-out menus without instant distance-close or click-through, native material-menu transitions, checkbox interaction, IME, and focus-loss behavior;
- after enabling the settings switch or creating `agenttouchfix.diag`, `agenttouchfix.log` must contain `TouchSignal observed: <Name>` lines for the signals exercised, proving the external `MobileTouchInput.Enqueue` bridge is actually live on the device;
- native crash/tombstone/logcat absence and an explicit negative control showing the gate can fail.

Until that evidence exists, the device boundary remains **unverified**.
