
## Root cause (v0.0.62)

- `UnityEngine.Input` (UnityStubs.dll) delegates to `InputSystem`/`Mouse.current`;
  `GetMouseButton`/`GetMouseButtonDown`/`GetMouseButtonUp` only flip on the **edge**
  via `InputRuntime.QueueMouseButton` — a held button stays `isPressed == true`
  until a release edge is queued.
- `Waylith.Windowing.WindowInputBridge.OnButton` gates release with `IsGamePointer`:
  when `IsGamePointer` blocks the release, `InputSystem.QueueMouseButton` never sees
  the up-edge, so `Mouse.current.leftButton.isPressed` stays true forever.
