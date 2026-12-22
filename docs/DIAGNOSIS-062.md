# WTIO 0.0.62 — cold-start / stuck-gesture diagnosis & fix

**结论：** 0.0.62 的触摸层会丢 `ToolEnd`/`Up` 释放事件，导致 `drawingTool`/`blockedTool` 与
`ContextualActionToolbar` 永不复位，路由层持续合成"按住左键"，`Selector.dragBox` 因此每帧
重算矩形而"向上扩散"。修复（`ColdStartGestureGuard.cs`）只做状态复位与取消，**不放行任何被拦输入**。
Mod 版本 **1.29.0**，分支 **`docs/evidence`**（基于 `fix/062-coldstart-guard`）。

本文所有行号以本地产物 `/data/data/com.termux/files/usr/tmp/wtio-062a/artifacts/` 下现有反编译为准；
`DragBox.cs` 未反编译，相关行号标"行号待复核"。

## 1. Symptom

冷启动（或某手势从未收到释放）后，选区/拖拽矩形从屏幕底部向上"扩散"并跟随指针；引擎持续
表现得像左键按住。

## 2. Evidence table

| 结论 | 类型.方法/字段 | 程序集 | 反编译行号 | 强度 | 验证方式 |
|---|---|---|---|---|---|
| 释放落在 UI 区被吞：`Process` 在 `blockedTool` 时对 `ToolEnd` 只清 `blockedTool` 并 `continue`，`drawingTool` 保持 true | PortUI.MobileTouchInput.Process | PortUI.dll | `PortUI.decompiled.cs:14664-14678`（`blockedTool` 判定 14666；`ToolEnd` 分支 14673-14677） | 强 | 反编译对照 |
| 弹窗打开时整批丢弃：`absorbInputAroundWindow` 为真即 `break`，整批（含 `ToolEnd`）被丢 | PortUI.MobileTouchInput.Process | PortUI.dll | `PortUI.decompiled.cs:14695` | 强 | 反编译对照 |
| 队列满(128)静默丢弃非 `ToolEnd`/`ToolCancel` 事件：`queue.Count<128` 才 `Add`，否则仅对 kind 14/15 清队列补 `ToolCancel` | PortUI.MobileTouchInput.Enqueue | PortUI.dll | `PortUI.decompiled.cs:14531-14540` | 强 | 反编译对照 |
| `TouchUiPatches.Block` 判定 UI 点（`IsUiPoint`），是丢弃分支的入口 | PortUI.TouchUiPatches.Block | PortUI.dll | `PortUI.decompiled.cs:18339-18351` | 强 | 反编译对照 |
| `TouchGestureEngine.state` 为私有枚举（Idle/Pending/Held/…/Two/Resume/Ignore） | PortUI.TouchGestureEngine.state | PortUI.dll | `PortUI.decompiled.cs:521-544`（class 521；State 524-537；state 544） | 强 | 反编译对照 |
| `Advance(long)` 只推进 Pending→Held 与惯性，不复位 state | PortUI.TouchGestureEngine.Advance | PortUI.dll | `PortUI.decompiled.cs:678-695` | 强 | 反编译对照 |
| `Cancel()` 发 `DragEnd`/`ToolCancel` 并回 Idle（复位入口） | PortUI.TouchGestureEngine.Cancel | PortUI.dll | `PortUI.decompiled.cs:636-647` | 强 | 反编译对照 |
| `dragBox` 仅在 `mouseDown` 写 `start`（189）、`active=true`（189），唯一正常复位是 `mouseUp` 的 `active=false`（242） | RimWorld.Selector.dragBox / HandleMapClicks | Assembly-CSharp.dll | `RimWorld.Selector.cs:14`（字段）；189-190（写 start/active）；236-242（mouseUp 复位，242 为 `active=false`） | 强 | 反编译对照 |
| `MapInterface` 每帧调 `selector.dragBox.DragBoxOnGUI()` 绘制矩形 | RimWorld.MapInterface.MapOnGUI | Assembly-CSharp.dll | `RimWorld.MapInterface.cs:45` | 强 | 反编译对照 |
| `Notify_SwitchedMap` 复位 `dragBox.active=false`、清选择、去 targeting（冷启动复位参照） | RimWorld.MapInterface.Notify_SwitchedMap | Assembly-CSharp.dll | `RimWorld.MapInterface.cs:193-214`（方法 193；`dragBox.active=false` 195） | 强 | 反编译对照 |
| `WindowInputBridge.OnScrolled` 无节流地把滚动透传给游戏（连续缩放手感来源之一） | RimWorld.WindowInputBridge.OnScrolled | RimWorld.dll | `RimWorld.decompiled.cs:1984-2000`（方法 1984） | 强（节流缺口）/设备未确认 | 反编译对照 |
| 游戏缩放读 `Input.mouseScrollDelta`，托管层捏合 scale 不到此路径 | RimWorld 输入分发 | RimWorld.dll | `RimWorld.decompiled.cs:6566-6569`（`mouseScrollDelta` 消费 6566-6569） | 强（负向：scale 不达缩放） | 反编译对照 |

## 3. Unconfirmed list（未证实清单）

- **dragBox 每帧重算**：`DragBox.cs` 未反编译。`Selector.cs` 只写一次 `start`、在 up/dialog 写 `active`，
  矩形"固定 anchor + 当前鼠标位置每帧重算"是从此推断的，强度 **中**，行号待复核。
- **单指竖直→缩放**：托管层否定（scale 不达 `Input.mouseScrollDelta`），但原生层未取证，强度 **弱**。
- **`IWindowHandler` 原生 Up 丢失路径**：未反编译/未取证。
- **`StuckMs=1500` 实际手感**：纯参数，未在真机验证长按是否被误切。

## 4. Constraint compliance matrix（约束合规矩阵）

| 需求项 | 实现位置 | 证据 |
|---|---|---|
| 仅 0.0.62 | `docs/DIAGNOSIS-062.md` 标题；`About.xml` 描述限定 0.0.62 | 文档 + `mod/About.xml` |
| 编译期零 UnityEngine 真实引用（引 UnityStubs，不引 UnityEngine 程序集） | `mod/AgentTouchFix.csproj:33-36`（仅 `UnityStubs`/`Assembly-CSharp`/`0Harmony`） | csproj 对照 |
| 反射解析私有成员 | `ColdStartGestureGuard.cs` 全篇 `Refl.F/Prop`、`BindingFlags.NonPublic`（`ReadState`/`ReadTwoAt`/`ClearDragBox`） | 源码 |
| 不碰 RequestMemoryTrim/PushTexture 等 | 未在改动文件中出现 | 源码扫描 |
| 不改 Harmony ID/包名/程序集名/对外名称 | `AgentTouchFixMod` H.Id 不变；`packageId=sleepsheep.waylith.wtio`；`AssemblyName=WTIOUnifiedTouchFix` | `About.xml` + csproj |
| 新增开关可单独关闭并有回退 | `guard`（默认 on）/`pinch`（默认 off）；关 `guard` 即等价于无守护构建 | `ColdStartGestureGuard.cs` + `TouchFixSettingsMod.cs:135-144` |
| 未放宽输入屏障、未吞地图指令；修复只做状态复位与取消，不放行被拦输入 | 三个分支均只清状态/调 `Cancel()`，无输入放行代码 | `ColdStartGestureGuard.cs`（`Advance_Postfix`/`Process_Postfix`/`ColdStartReset`） |
| 版本与三语键同步 | `modVersion=1.29.0`（`About.xml`）；设置项用 `WTIO_Settings_*.Translate()` 本地化键 | `About.xml` + `TouchFixSettingsMod.cs` |

## 5. The fix — `mod/Source/ColdStartGestureGuard.cs`

全反射（无 PortUI/RwHost/UnityEngine 编译期依赖），全 fail-soft，Harmony ID 不变
（`sleepsheep.waylith.wtio`）。

1. **Watchdog（默认 on）**
   - 前置（双源证明"手指已离开"）：主源 = mod 自维护 down-count（`Enqueue` Prefix，Cursor=按下，
     Tap/DoubleTap/Context/DragEnd/ToolEnd/ToolCancel/Pause/CyclePawn=抬起）；辅源 = 运行时反射
     `UnityEngine.Input.touchCount`（读 0 才允许触发）。两源都无法证明"无手指"则 fail-open 永不动作。
   - Postfix `Ports1de.TouchGestureEngine.Advance(long)`：反射读私有 `state`/`lastMove`；仅当
     `state!=Idle`、`time-lastMove>StuckMs(1500)` 且无手指时调公有 `Cancel()`，发 `DragEnd`/`ToolCancel` 回 Idle。
   - Postfix `PortUI.MobileTouchInput.Process(bool)`：仅当 `drawingTool`/`blockedTool` 卡住 `>StuckMs` 且
     无手指时清空（+`ready`）并 `ContextualActionToolbar.Cancel(deselect:false)`；手指按下时只刷新时间戳。
2. **ColdStartReset（默认 on）** — 新 `MapInterface` 首帧一次性 latch：清 `Selector.dragBox.active`、
   取消工具栏、复位工具态（等价 `Notify_SwitchedMap` 复位，不动相机）。
3. **PinchGuard（默认 off）** — Prefix `PortUI.TouchGestureEngine.Move`：仅开关开时拦截 `twoAt<=0`
   却处于 Two/Resume 的缩放手势；单指 Pan/Scroll/Drag/Tool 永不拦。设备验证待定（今日构建为 no-op）。

## 6. Switches & fallback

- 设置 **"guard"**（默认 on）合并 watchdog + cold-start reset；文件 `agenttouchfix.guard` 强制主开关。
- 设置 **"pinch"**（默认 off）启用捏合守护。
- **回退**：关 `guard` 即等价于无守护构建；`pinch` 独立默认关。无其它行为变化。
- **Fail-open**：两源都无法证明"无手指"时两 watchdog 永不动作，真卡死交由用户手动清除。
  `StuckMs=1500` 因无手指门已防长按误触发而保留。

## 7. Removed legacy code（0.0.47-era，用户授权）

- 删除 `InputReleasePatches.cs`、`PointerPatches.cs`（整文件）。
- 移除 legacy `TouchActivity.Note`、`CursorPark`、`Touch_Postfix`、`TooltipPatches.Touch_Prefix` 的
  legacy `MotionEvent` 分支，及 `AgentTouchFixMod.Bootstrap` 三个 `LegacyAvailable` 注册块与对应设置项。
- Harmony ID、包 id、程序集名、`AgentTouchFix` 命名空间均不动。

## 8. Host assertions（`host/Gate.cs`）

- assert 4：游戏目标存在（`TouchGestureEngine.Advance/Move`、`MobileTouchInput.Process/Enqueue`、
  私有 `state`/`lastMove`、`drawingTool`/`blockedTool`）且 mod 含 `_downCount`/`NoFingersActive`。
- assert 5：mod 程序集含 `AgentTouchFix.ColdStartGestureGuard` 及 `Advance_Postfix`/`Process_Postfix`/
  `Move_Prefix`/`Enqueue_Prefix`。
- assert 6：mod 程序集不引用 `UnityEngine`。
- DragBox kind：静态不断言（host 无 Mono.Cecil 无法解析基类型）；`ClearDragBox` 就地改 + 值类型回写。

## 9. Build & CI

`ci` 的 `build-mod` 编译 `mod/AgentTouchFix.csproj`(Release) 并 stage mod；`host` 跑 `host/Gate.cs`
对真实 DLL。记录见 commit/CI（分支 `fix/062-coldstart-guard`）。

## 10. Remaining device-verification list

- 确认冷启动及"释放落在 UI 区"后扩散矩形消失。
- 确认长按/长拖 `>StuckMs(1500)` 不被误切（无手指门生效）；仅在真卡死且无手指时调 `StuckMs`。
- 确认硬件上 pinch-guard 行为（今日为 no-op）。
- 确认竖直→缩放节流缺口是否真实（managed 层无节流；若需修在 native/host 层，不在本文范围）。
