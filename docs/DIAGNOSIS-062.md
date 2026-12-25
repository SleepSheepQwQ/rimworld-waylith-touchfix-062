# WTIO 0.0.62 — cold-start / stuck-gesture diagnosis & fix

Mod: WTIO Unified Touch Fix (sleepsheep.waylith.wtio), Waylith 0.0.62.

[中文](../BUILD.md#zh-1335) · [English](../BUILD.md#en-1335) · [Русский](../BUILD.md#ru-1335)

**Historical diagnosis through 1.33.4.** See the linked 1.33.5 notes for the current
switches and test protocol. The former `Advance_Postfix` and `ResetStuckTwoFinger`
described below are absent (host assertion 9). PortUI signals describe gestures, not
a physical finger count. Use a build with live settings for same-session comparisons:
1.33.4 cached both switches on first use.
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

## 3. The fix — `mod/Source/ColdStartGestureGuard.cs`

All reflection-only (no PortUI / RwHost / UnityEngine compile-time dependency), all fail
soft, Harmony ID prefix unchanged (`sleepsheep.waylith.wtio`).

1. **Watchdog (default on)**
   - **Precondition: a finger must actually be gone.** The guard uses only the mod's own
     down-count, maintained by a Prefix on `PortUI.MobileTouchInput.Enqueue` (Cursor = finger
     down, the terminal signals Tap/DoubleTap/Context/DragEnd/ToolEnd/ToolCancel/Pause/CyclePawn =
     finger up). This is exactly what PortUI saw and is provable/assertable. It deliberately
     does **not** consult `UnityEngine.Input.touchCount`: the shipped 0.0.62 `UnityStubs`
     implementation returns `0` even while a live touch is held, which would cancel a real drag.
     Before a terminal signal is observed, the guard fails open and never acts.
   - Postfix `Ports1de.TouchGestureEngine.Advance(long)`: reads private `state`/`lastMove`
     (reflection, `NonPublic`); only when `state != Idle` **and** no finger is down, calls the public `Cancel()` so `DragEnd`/
     `ToolCancel` are emitted and the engine returns to `Idle`.
   - Postfix `PortUI.MobileTouchInput.Process(bool)`: only when `drawingTool`/`blockedTool`
     are stuck **and** no finger is down, clears them (+ `ready`) and
     calls `ContextualActionToolbar.Cancel(deselect:false)`. While a finger is down it only
     refreshes the timestamp and never clears state.
2. **ColdStartReset (default on)** — one-shot latch on the first frame after a new
   `MapInterface` instance: clears `Selector.dragBox.active`, cancels the toolbar and
   resets tool state. Equivalent to `MapInterface.Notify_SwitchedMap`'s reset minus the
   camera reposition (the camera position is deliberately left untouched).
3. **PinchGuard (default off)** — Prefix `PortUI.TouchGestureEngine.Move`: only when the
   switch is on, blocks a gesture that would scale with `twoAt<=0` while the engine is in
   a `Two`/`Resume` state. Single-finger Pan/Scroll/Drag/Tool are never blocked.
   **Device-verification pending**: the managed layer does not currently consume scale
   for zoom, so this is a verified no-op on today's build until confirmed on hardware.

## 3b. Phantom pinch (Two/Resume stuck) — the other half

`Ports1de.TouchGestureEngine.state` gets stuck in `Two`/`Resume`: a synthetic
bottom-down with no paired up calls `SecondDown` (`state = Two`, `twoAt = time`),
and only a paired `SecondUp` resets it; `Advance(long)` has **no timeout** for
`Two`/`Resume`. The engine then treats a single finger as the second finger, so
vertical drags zoom instead of panning, and the no-finger watchdog is blocked
because `touchCount` never reaches 0 (the orphan down keeps a finger counted).

Fix: `ColdStartGestureGuard.ResetStuckTwoFinger()` (Postfix on
`TouchGestureEngine.Advance`) forces the engine back to `Idle` and clears the
`two*` fields only when the engine is in `Two`/`Resume` **and** no finger is down. Gated by
`WTIO_Settings_TwoFingerReset` (default on) / `agenttouchfix.twofingerreset`.
Accepted tradeoff (documented in the method): a genuine two-finger hold longer
than the threshold is reset; a live moving pinch is never cut.

## 4. Switches & fallback

- Mod setting **"guard"** (default **on**) merges watchdog + cold-start reset. The file
  `agenttouchfix.guard` forces the master guard on.
- Mod setting **"pinch"** (default **off**) enables the pinch guard.
- **Fallback:** turning "guard" off makes the mod behaviour identical to the unguarded
  build; the pinch guard is independently off by default. No other behaviour changes.
- **Fail-open:** until the PortUI signal pipeline reports a terminal signal, both watchdogs
  never act, so a live finger is never cut short and a genuine stuck state is left for the user
  to clear manually. The time constants (`StuckMs` /
  `TwoFingerStuckMs` / `TwoFingerStuckFrames`) are removed in 1.33.0: the reset is now purely
  signal-driven (a `ToolEnd`/`ToolCancel` is force-finished the moment it is observed), so no
  hold-duration threshold can cut a live gesture.

## 5. Removed legacy code (user-authorized)

- Deleted `InputReleasePatches.cs` and `PointerPatches.cs` (whole files).
- Removed the legacy `TouchActivity.Note(object)`, `CursorPark`, `Touch_Postfix` and the
  legacy `MotionEvent` branch in `TooltipPatches.Touch_Prefix`.
- Removed the three `LegacyAvailable` registration blocks in `AgentTouchFixMod.Bootstrap`
  and the matching `Gesture` / `MouseRelease` / `Lifecycle` settings entries.

Harmony IDs, package id, assembly name and the `AgentTouchFix` namespace are untouched.

## 6. Host assertions (`host/Gate.cs`)

Three new hard assertions (the host job now reuses the build-mod artifact and stages the mod assembly
next to the game DLLs):
- **assert 4** — game targets exist (`Ports1de.TouchGestureEngine.Advance/Move`,
  `MobileTouchInput.Process/Enqueue`, private `state`/`lastMove`, `drawingTool`/`blockedTool`)
  **and** the mod carries `_downCount` and `NoFingersActive`; the unsafe `RuntimeTouchCount`
  fallback is absent because `UnityStubs.Input.touchCount` is fixed at zero.
- **assert 5** — the mod assembly contains `AgentTouchFix.ColdStartGestureGuard` with its
  `Advance_Postfix` / `Process_Postfix` / `Move_Prefix` / `Enqueue_Prefix` methods.
- **assert 6** — the mod assembly does not reference `UnityEngine`.
- **DragBox kind** — not statically asserted (host cannot resolve the base type
  without Mono.Cecil). `ClearDragBox` handles both cases: it mutates the box in place
  and, if `dragBox` is a value type, writes the mutated copy back via `SetValue`.

## 7. Build & CI

The `ci` workflow `build-mod` compiles `mod/AgentTouchFix.csproj` (Release) and stages the mod;
the `host` job runs `host/Gate.cs` over the real DLLs. Commit `99dd306` on `release/062`
was verified by CI run `51808699300`: both `build-mod` and `host` passed, including asserts 1–10.
The resulting 1.33.4 archive is a candidate only; it has not been installed or launched on Android.

## 8. Remaining device-verification list

- Confirm the spreading rectangle is gone after a cold start and after a release that
  lands in the UI zone.
- Confirm a held drag / long hold longer than any threshold is not cut, i.e. the
  no-finger gate keeps the watchdog from firing while a finger is down; tune the
  signal-driven reset only if a genuinely stuck state with no finger is not recovered in time.
- Confirm pinch-guard behaviour on hardware (currently a no-op until scale reaches the
  game).
- Confirm the vertical→zoom throttle gap is real (the managed layer shows no throttle;
  the fix for that, if needed, belongs in the native/host layer, not here).
