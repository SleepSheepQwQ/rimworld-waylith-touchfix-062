# WTIO 0.0.62 — cold-start / stuck-gesture diagnosis & fix

Mod: WTIO Unified Touch Fix (sleepsheep.waylith.wtio), Waylith 0.0.62. Mod version 1.29.0.
This document records the root cause, evidence strength, the patch, its switches and
fallback, build/assertion results, and the remaining device-verification list.

## 1. Symptom

After a cold start (or after a gesture that never received its release), a selection /
drag region "spreads" upward from the bottom of the screen and follows the pointer. The
engine keeps acting as if the left mouse button is held down.

## 2. Root cause (evidence-backed)

On 0.0.62 the touch layer can drop the `ToolEnd`/`Up` release:

- a release landing in the UI zone is swallowed by `TouchUiPatches.Block` (`Process`
  `continue`s the `ToolEnd`, `drawingTool` stays true);
- a popup opening mid-batch hits `absorbInputAroundWindow` and `break`s, dropping the
  whole batch including `ToolEnd`;
- a full queue (128) silently drops non-`ToolEnd`/`ToolCancel` events.

When the release is lost, `MobileTouchInput.drawingTool` / `blockedTool` and
`ContextualActionToolbar` never reset, so the routing layer keeps synthesising a held
left button. `Selector.dragBox` then never clears — its only normal reset is
`Selector.cs:242` on `mouseUp` — and because the rectangle is "fixed anchor `start` +
current mouse position recomputed every frame", it slides/spreads with the pointer.

Evidence strength: **strong** for the queue/skip branches (`MobileTouchInput.Process`,
`TouchGestureEngine` decompile); **medium** for the "rectangle recomputes each frame"
part because `DragBox.cs` was not in the decompile batch (the recomputation is inferred
from the fact that `Selector.cs` only writes `start` once and `active` on up/dialog).

The vertical→zoom path is **not** a managed-layer bug: pinch scale never reaches the
game's zoom (which reads `Input.mouseScrollDelta`); the continuous zoom comes from
`WindowInputBridge.OnScrolled` having no throttle. Managed layer evidence: **strong
negative** for scale-driven zoom; the throttle gap is **strong** but device-unconfirmed.

## 3. Evidence table

All line numbers are against the local artifacts under
`/data/data/com.termux/files/usr/tmp/wtio-062a/artifacts/`; `DragBox.cs` was not
decompiled, so its line numbers are marked 待复核.

| Conclusion | Type.Method/Field | Assembly | Decompile line | Strength | Verification |
|---|---|---|---|---|---|
| Release landing in UI zone is swallowed: `Process` only clears `blockedTool` and `continue`s on `ToolEnd` while `drawingTool` stays true | PortUI.MobileTouchInput.Process | PortUI.dll | `PortUI.decompiled.cs:14666` (blockedTool check; `ToolEnd` branch 14673-14677) | Strong | Decompile comparison |
| Popup opening drops whole batch: `absorbInputAroundWindow` true → `break`, whole batch (incl. `ToolEnd`) dropped | PortUI.MobileTouchInput.Process | PortUI.dll | `PortUI.decompiled.cs:14695` | Strong | Decompile comparison |
| Full queue (128) silently drops non-`ToolEnd`/`ToolCancel`: `queue.Count<128` to `Add`, else only kind 14/15 clear queue + `ToolCancel` | PortUI.MobileTouchInput.Enqueue | PortUI.dll | `PortUI.decompiled.cs:14531-14540` | Strong | Decompile comparison |
| `TouchUiPatches.Block` judges UI point (`IsUiPoint`), entry of the drop branch | PortUI.TouchUiPatches.Block | PortUI.dll | `PortUI.decompiled.cs:18339-18351` | Strong | Decompile comparison |
| `TouchGestureEngine.state` is a private enum (Idle/Pending/Held/…/Two/Resume/Ignore) | PortUI.TouchGestureEngine.state | PortUI.dll | `PortUI.decompiled.cs:521-544` (class 521; State 524-537; state 544) | Strong | Decompile comparison |
| `Advance(long)` only advances Pending→Held and inertia, never resets state | PortUI.TouchGestureEngine.Advance | PortUI.dll | `PortUI.decompiled.cs:678-695` | Strong | Decompile comparison |
| `Cancel()` emits `DragEnd`/`ToolCancel` and returns Idle (reset entry) | PortUI.TouchGestureEngine.Cancel | PortUI.dll | `PortUI.decompiled.cs:636-647` | Strong | Decompile comparison |
| `dragBox` only writes `start` on `mouseDown` (189), `active=true` (189), only normal reset is `mouseUp` `active=false` (242) | RimWorld.Selector.dragBox / HandleMapClicks | Assembly-CSharp.dll | `RimWorld.Selector.cs:14` (field); 189-190 (write start/active); 236-242 (mouseUp reset, 242 active=false) | Strong | Decompile comparison |
| `MapInterface` each frame calls `selector.dragBox.DragBoxOnGUI()` to draw the rectangle | RimWorld.MapInterface.MapOnGUI | Assembly-CSharp.dll | `RimWorld.MapInterface.cs:45` | Strong | Decompile comparison |
| `Notify_SwitchedMap` resets `dragBox.active=false`, clears selection, drops targeting (cold-start reset reference) | RimWorld.MapInterface.Notify_SwitchedMap | Assembly-CSharp.dll | `RimWorld.MapInterface.cs:193-214` (method 193; `dragBox.active=false` 195) | Strong | Decompile comparison |
| `WindowInputBridge.OnScrolled` passes scroll to the game without throttle (one source of the continuous-zoom feel) | RimWorld.WindowInputBridge.OnScrolled | RimWorld.dll | `RimWorld.decompiled.cs:1984-2000` (method 1984) | Strong (throttle gap) / device-unconfirmed | Decompile comparison |
| Game zoom reads `Input.mouseScrollDelta`; managed pinch scale never reaches this path | RimWorld input dispatch | RimWorld.dll | `RimWorld.decompiled.cs:6566-6569` (`mouseScrollDelta` consume 6566-6569) | Strong (negative: scale not reaching zoom) | Decompile comparison |

## 4. Unconfirmed list (未证实清单)

- **dragBox recomputed each frame**: `DragBox.cs` was not decompiled. `Selector.cs` writes
  `start` once and `active` on up/dialog; "fixed anchor + current mouse recomputed each
  frame" is inferred from this, strength **medium**, line numbers 待复核.
- **Single-finger vertical→zoom**: managed layer negative (scale not reaching
  `Input.mouseScrollDelta`), native layer not evidenced, strength **weak**.
- **`IWindowHandler` native Up-loss path**: not decompiled / not evidenced.
- **`StuckMs=1500` actual feel**: pure parameter, not verified on device for long-hold
  false-cut.

## 5. Constraint compliance matrix (约束合规矩阵)

| Requirement | Implementation location | Evidence |
|---|---|---|
| Only 0.0.62 | doc title; `About.xml` description limited to 0.0.62 | doc + `mod/About.xml` |
| Zero compile-time `UnityEngine` real reference (uses `UnityStubs`, not `UnityEngine` assembly) | `mod/AgentTouchFix.csproj:33-36` (only `UnityStubs`/`Assembly-CSharp`/`0Harmony`) | csproj comparison |
| Reflection resolves private members | `ColdStartGestureGuard.cs` all `Refl.F/Prop`, `BindingFlags.NonPublic` (`ReadState`/`ReadTwoAt`/`ClearDragBox`) | source |
| Does not touch `RequestMemoryTrim`/`PushTexture` | not present in changed files | source scan |
| Does not change Harmony ID / package id / assembly name / external name | `AgentTouchFixMod` H.Id unchanged; `packageId=sleepsheep.waylith.wtio`; `AssemblyName=WTIOUnifiedTouchFix` | `About.xml` + csproj |
| New switches individually disableable with fallback | `guard` (default on) / `pinch` (default off); off `guard` == unguarded build | `ColdStartGestureGuard.cs` + `TouchFixSettingsMod.cs:135-144` |
| Does not relax input barrier, does not swallow map commands; fix only resets state/cancels, does not release blocked input | all three branches only clear state / call `Cancel()`, no input-release code | `ColdStartGestureGuard.cs` (`Advance_Postfix`/`Process_Postfix`/`ColdStartReset`) |
| Version and trilingual keys synced | `modVersion=1.29.0` (`About.xml`); settings use `WTIO_Settings_*.Translate()` localization keys | `About.xml` + `TouchFixSettingsMod.cs` |

## 6. The fix — `mod/Source/ColdStartGestureGuard.cs`

All reflection-only (no PortUI / RwHost / UnityEngine compile-time dependency), all fail
soft, Harmony ID prefix unchanged (`sleepsheep.waylith.wtio`).

1. **Watchdog (default on)**
   - **Precondition (both watchdogs): a finger must actually be gone — two independent
     sources.** Primary: the mod's own down-count, maintained by a Prefix on
     `PortUI.MobileTouchInput.Enqueue` (Cursor = finger down, the terminal signals
     Tap/DoubleTap/Context/DragEnd/ToolEnd/ToolCancel/Pause/CyclePawn = finger up). This is
     exactly what PortUI saw and is provable/assertable. Secondary (rescue for a swallowed
     native Up that leaves the count stuck at 1): `UnityEngine.Input.touchCount` resolved
     at runtime from the loaded assemblies; if it reads 0 the watchdog may still fire. If
     **neither** source can prove "no finger", the watchdog **fails open and never acts**.
   - Postfix `Ports1de.TouchGestureEngine.Advance(long)`: reads private `state`/`lastMove`
     (reflection, `NonPublic`); only when `state != Idle`, `time - lastMove > StuckMs`
     (1500 ms) **and** no finger is down, calls the public `Cancel()` so `DragEnd`/
     `ToolCancel` are emitted and the engine returns to `Idle`.
   - Postfix `PortUI.MobileTouchInput.Process(bool)`: only when `drawingTool`/`blockedTool`
     have been stuck for `> StuckMs` **and** no finger is down, clears them (+ `ready`) and
     calls `ContextualActionToolbar.Cancel(deselect:false)`. While a finger is down it only
     refreshes the timestamp and never clears state.
2. **ColdStartReset (default on)** — one-shot latch on the first frame after a new
   `MapInterface` instance: clears `Selector.dragBox.active`, cancels the toolbar and
   resets tool state. Equivalent to `MapInterface.Notify_SwitchedMap`'s reset minus the
   camera reposition (the camera position is deliberately left untouched).
3. **PinchGuard (default off)** — Prefix `PortUI.TouchGestureEngine.Move`: only when the
   switch is on, blocks a gesture that would scale with `twoAt<=0` while the engine is in a
   `Two`/`Resume` state. Single-finger Pan/Scroll/Drag/Tool are never blocked.
   **Device-verification pending**: the managed layer does not currently consume scale
   for zoom, so this is a verified no-op on today's build until confirmed on hardware.

## 7. Switches & fallback

- Mod setting **"guard"** (default **on**) merges watchdog + cold-start reset. The file
  `agenttouchfix.guard` forces the master guard on.
- Mod setting **"pinch"** (default **off**) enables the pinch guard.
- **Fallback:** turning "guard" off makes the mod behaviour identical to the unguarded
  build; the pinch guard is independently off by default. No other behaviour changes.
- **Fail-open:** if neither the down-count nor the runtime `touchCount` can prove "no
  finger", both watchdogs never act, so a live finger is never cut short and a genuine
  stuck state is left for the user to clear manually. `StuckMs` stays 1500 ms because the
  no-finger gate already prevents false positives on long holds.

## 8. Legacy cleanup is NOT in this branch

This branch does **not** do the 0.0.47-era legacy cleanup. The user-authorized 0.0.47
compatibility-code cleanup lives on the independent branch `chore/drop-0047-legacy`
(which deletes `InputReleasePatches.cs` / `PointerPatches.cs`, removes the legacy
`TouchActivity.Note`/`CursorPark`/`Touch_Postfix`/`MotionEvent` branch and the three
`LegacyAvailable` registration blocks plus the matching `Gesture`/`MouseRelease`/
`Lifecycle` settings entries). The two branches can be reviewed and merged independently.

On this branch the legacy files and switches are still present: `InputReleasePatches.cs`
and `PointerPatches.cs` still exist, and the `Gesture` / `MouseRelease` / `Lifecycle`
switches remain in `TouchFixSettingsMod.cs`. Harmony IDs, package id, assembly name and
the `AgentTouchFix` namespace are untouched here as well.

## 9. Host assertions (`host/Gate.cs`)

Three new hard assertions (the host workflow now builds the mod and stages its assembly
next to the game DLLs):
- **assert 4** — game targets exist (`Ports1de.TouchGestureEngine.Advance/Move`,
  `MobileTouchInput.Process/Enqueue`, private `state`/`lastMove`, `drawingTool`/`blockedTool`)
  **and** the mod carries `_downCount` and `NoFingersActive`.
- **assert 5** — the mod assembly contains `AgentTouchFix.ColdStartGestureGuard` with its
  `Advance_Postfix` / `Process_Postfix` / `Move_Prefix` / `Enqueue_Prefix` methods.
- **assert 6** — the mod assembly does not reference `UnityEngine`.
- **DragBox kind** — not statically asserted (host cannot resolve the base type
  without Mono.Cecil). `ClearDragBox` handles both cases: it mutates the box in place
  and, if `dragBox` is a value type, writes the mutated copy back via `SetValue`.

## 10. Build & CI

`ci` workflow `build-mod` compiles `mod/AgentTouchFix.csproj` (Release) and stages the mod;
`host` workflow runs `host/Gate.cs` over the real DLLs. Results recorded in the commit /
CI runs (see branch `fix/062-coldstart-guard`).

## 11. Remaining device-verification list

- Confirm the spreading rectangle is gone after a cold start and after a release that
  lands in the UI zone.
- Confirm a held drag / long hold longer than `StuckMs` (1500 ms) is not cut, i.e. the
  no-finger gate keeps the watchdog from firing while a finger is down; tune `StuckMs`
  only if a genuinely stuck state with no finger is not recovered in time.
- Confirm pinch-guard behaviour on hardware (currently a no-op until scale reaches the
  game).
- Confirm the vertical→zoom throttle gap is real (the managed layer shows no throttle;
  the fix for that, if needed, belongs in the native/host layer, not here).
