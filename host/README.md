
# host — metadata checks, pointer and touch queue replay

[Build](../BUILD.md) · [AI 交接](../HANDOFF.md) · [中文](../BUILD.md#zh-1337) · [English](../BUILD.md#en-1337) · [Русский](../BUILD.md#ru-1337)

Stage the packaged `WTIOUnifiedTouchFix.dll` alongside the runtime DLLs in `dlls/0.0.62`.
The host references `Waylith.Windowing.dll` to construct real stack-only pointer events.
Reading `UnityEngine.Event.type` initializes `GUI` and its skin, requiring `Waylith.UnityCompat.dll` outside the 0.0.62 release set. Assertion 8 checks the GUI adapter in IL and executes the packaged decision with the real PortUI state. It does not execute the GUI getter.
It does not start the game or attach Harmony to a running Android process.

```bash
dotnet run --project host/Host.csproj -c Release -- dlls/0.0.62
echo $?                                                     # 0 pass / 1 assertion failed / 2 harness could not run
```

`--force-fail` flips assert 1 to `FAIL` on purpose; the workflow's `demo_fail` dispatch input uses it to
show that the exit code (not the log text) is what turns the job red.

## The assertions

| # | kind | what it checks |
|---|------|----------------|
| 1 | hard | `Verse.Graphic.DrawMeshInt` (Assembly-CSharp) may only reach `UnityEngine.Graphics::DrawMesh`. Any other draw path (`DrawMeshNow`, `Internal_DrawMesh`, `DrawMeshCore`, `MeshDrawSubmission::Enqueue`, …) or a missing draw call → `FAIL`. |
| 2 | info | Walks the `UnityEngine.GUI::DrawTextureWithTexCoords` call chain (depth 3) and reports every read of the GUI event phase (`Event.current` / `Event.current.type`, `CheckOnGUI`) with the enum value it is compared against. Never fails the run. |
| 3 | hard (list) | Enumerates every method in every module that references `Waylith.Rendering.MeshDrawSubmission::Enqueue` (calls, `ldftn`/`ldvirtftn`), with call-site counts. Empty list → `FAIL` (the queue would be dead code). |
| 7 | hard | Require the mod resolver to find the real bridge. Invoke the packaged hooks with typed pointer events and capture synthetic button releases instead of sending input. Missing bindings, missed releases, duplicates, and cross-pointer releases fail the run. |
| 8 | hard | Check camera targets and event reads, reject `Event.Use` or event setters in the prefix, then replay `AllowCameraInput` using the runtime PortUI region array. Check both wheel signs, the bar boundary, mouse mode, horizontal scroll, drag, region replacement, and opt-out. |
| 10 | hard | Verify the map draw and selector raw-event call sites. Replay the packaged map prefix with real `InputSystem` button edges, `Event.Use()`, PortUI mode and a `DragBox`. A consumed up must leave a stale box with the guard off and clear it on an idle touch repaint with the guard on. Held drags, button-edge frames, layout and mouse mode must be untouched. |
| 11 | hard | Change both gesture switches on the same settings instance. Invoke the packaged `Enqueue_Prefix` with the real `Ports1de.TouchSignal` values. Require independent release tracking, cancellation of a pending end on a new start, and no stale release after both switches were disabled during input. |
| 12 | hard | [Tool finish replay](ToolFinishReplay.cs) checks the runtime toolbar ABI, invokes the packaged enqueue prefix and processing postfix, and counts calls on a [toolbar double](Probe/ContextualActionToolbar.cs) in an isolated load context. The real signal enum, input fields and `Find` getters are used with simulated post-native state. It does not run the native queue or Android UI. Never install `probe/PortUI.dll`. |
| 13 | hard | [Queue replay](MobileQueueReplay.cs) calls the packaged hooks around the actual 0.0.62 `Enqueue`. Check 127 vs 128 queued taps and inspect the resulting command. Run the game's `Process(true)` on cancellation batches with `blockedTool` both set and clear. Omitting just the observer must reproduce the wrong `End`. |

Assertion 13 sets the real toolbar's `released` field as a sentinel. Native `Cancel(false)` clears it; the blocked path consumes the cancellation without clearing it. A separate probe models whether a toolbar is still active and counts **only the mod's** calls. Filler taps and a follow-up `ToolBegin` are discarded before map dispatch; their post-processing states are simulated. Hooks are invoked explicitly in order. The test does not establish live Harmony attachment, simultaneous input/drain safety, or an Android reproduction.

Assertion 10 supplies the selector's pre/post-click state directly on uninitialized map and selector objects. It does not run `HandleMapClicks`, render an off-screen projection, or execute a UI widget. Calling `Use()` and reading `rawType` do not require the GUI-dependent `Event.type` getter.

Assertion 11 checks the effective switches and signal state before `Process`. It does not click the settings UI, read a device's startup flags, invoke the toolbar, or exercise concurrent Android input. The 1.33.4 negative control ([run 51815073870](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/actions/runs/51815073870)) failed at the first on → off transition, after the default settings passed.

A mutation self-test runs first: the assert-1 rule is fed a mutated call graph
(`DrawMeshNow`, `Internal_DrawMesh`, `Enqueue`, empty) and must reject each one. If it does not,
the harness is `BROKEN` and the run fails — a green run cannot be green by accident.

Every conclusion is printed as `[PASS] / [FAIL] / [INFO] / [FINDING] / [HIT]`, then a one-line
`[SUMMARY]` and a final `RESULT: PASS|FAIL`. The workflow also writes those lines to the job
summary and uploads `host-assertions.log`.

## Adding an assertion

1. Add a `Check...` method in `Gate.cs`, return the number of failures (0 = pass).
2. Call it from `RunAll` and add its status to the `[SUMMARY]` line. Failures must flow into the
   returned exit code; info-only findings must not.
3. Use `Meta.Methods(module, "Namespace.Type", "Method")` to find targets, `Meta.TryBody` +
   `Il.Decode` to walk IL, `module.Describe(token)` to name every call target.
4. If the rule is a pure decision function (like `DrawVerdict`), add a case to `SelfTest`.
