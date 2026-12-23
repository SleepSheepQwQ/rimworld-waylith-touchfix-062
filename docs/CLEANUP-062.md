# WTIO Unified Touch Fix — 0.0.62 清理记录（1.30.2）

基线：`release/062`（head `aa9db75`）。本分支 `cleanup/merged-patches` 只删除被原生 0.0.62
**内联在普通代码路径里**的重复补丁，不重构保留项。判定依据为反编译产物
`artifacts/audit-062/decompile-062/`（PortUI.decompiled.cs 等），证据行号以该产物为准。

## PortUI External 门控（删除判据的前提）

PortUI 自己在 `Bootstrap.Install()` 里装了一整套与本 mod **同名同目标**的补丁
（`ToolPatches.HandleMapClicks/Tap/MouseCell/MouseMapPosition/QuickOrderWheel/DebugToolOnGUI`、
`TouchUiPatches.WindowStack/FloatMenu×3`、`Contact.ShowTip` on `TooltipHandler.TipRegion`），
但 `Install()` 开头先扫活动 mod 列表：

```
foreach (ModMetaData item in ModsConfig.ActiveModsInLoadOrder)
    if (string.Equals(item.PackageId, "sleepsheep.waylith.wtio", ...))
    { External = true; return; }
```

（`PortUI/types/Bootstrap.cs:57-90`；反编译 `PortUI.decompiled.cs:16452-16462`）

→ **只要本 mod 被加载，PortUI 的这套内置补丁就不安装**，改由本 mod 自己的
`AgentTouchFixMod.Bootstrap` 装同名副本。因此"原生已有补丁"**不能**作为删除依据——
删掉即彻底消失，没有兜底。

据此，只有**内联在普通方法体里、不依赖 Bootstrap/External 开关**的原生逻辑才算真替代：
- `Contact.Accept` 直接调原生 `ToggleFixLogic.ShouldSwallowPress/RecordRelease`
  （`PortUI.decompiled.cs:16632-16638`，`Contact.Accept` 是普通方法，不是补丁）。
- `MobileToggles.Tap` 挂在 `Widgets.ToggleInvisibleDraggable` 上，但由独立的
  `UiInstallStages.Stage("toggles", Essential: true)` 安装（`PortUI.decompiled.cs:15407-15409`），
  **不受 External 门控**，本 mod 加载时仍生效。
- `LegacyMobileControls.Prefix` 每帧重置 `pickerBounds`（`:10751`）、
  `MobileTouchInput.Process` 每帧重算 `nativeTarget`（`:14635-14641`）均为内联方法体代码。

被 External 门控覆盖、本 mod 加载时由本 mod 安装的补丁（**全部保留**）：
`ToolPatches.*`、`TouchUiPatches.*`（WindowStack/FloatMenu×3）、`Contact.ShowTip`（tooltip）。

## 删除判定表

| 补丁（含保留项） | 判定 | 原生代码片段（≤5 行 + file:line） | 等价性论证（一句话） | 误删后果（具体症状） | DLL 证据（类型.方法+行号） | 处理 |
|---|---|---|---|---|---|---|
| `ToggleFixPatches` / `ToggleFixLogic`（复选框隐形拖拽回弹） | **保留（1.30.2 回滚）** | 原生 `MobileToggles.Tap` 挂 `Widgets.ToggleInvisibleDraggable` 并 `return false` 抑制原体：`h.Patch(AccessTools.Method(typeof(Widgets),"ToggleInvisibleDraggable"), new HarmonyMethod(typeof(MobileToggles),"Tap"))`（`PortUI.decompiled.cs:14386`）；`Tap`→`Press`→`Contact.Accept(rect)`（`:14453`）；`Contact.Accept` 调原生 `ToggleFixLogic.ShouldSwallowPress/RecordRelease`（`:16632-16638`）；原生 `ToggleFixLogic` 与 mod 版逐行等价（`SwallowWindowMs=90`/`SameSpotPx=24`，`:17439` 起）；门控证据 `:14460`/`:16623`：`MobileToggles.Tap` 有 `if (Bootstrap.External || !TouchMode) return true;`、`Contact.Accept` 同理，wtio 加载即 External=true 原生空转 | 原生在同方法上已有等价前缀（独立 stage，不受 External 门控）并自管单次翻转，幻影二次按压由内联 `Contact.Accept` 吞掉，mod 的 rect 去重冗余 | 若误删则无回归（原生链仍在且不受门控）；若误删的是原生等价链则复选框回弹，但原生链仍在，无影响 | `PortUI.MobileToggles.Tap` `:14386,14453`；`PortUI.Contact.Accept` `:16632`；`PortUI.ToggleFixLogic` `:17439` | 1.30.2 回滚：恢复 `ToggleFixPatches.cs`、`AgentTouchFixMod` 的 `Bind()`/`StartupBlocked`/`TogglePrefix()`/`ToggleInvisibleDraggable` 注册、设置项与三语键；`ToggleFixLogic.cs` 不用恢复（mod 版不依赖） |
| `EdgeScrollFix` Fix1（pickerBounds 陈旧） | **删除** | 原生 `LegacyMobileControls.Prefix` 每帧 repaint 重置：`if (Event.current.type == EventType.repaint) { ... pickerBounds = default; }`（`PortUI.decompiled.cs:10751`） | 原生每帧把 pickerBounds 归零（内联方法体，非 Bootstrap 补丁），mod 的 `ObservePicker` 清理由此冗余 | 误删无回归（原生已覆盖）；若原生未覆盖则 gravship 落地后底部触控被陈旧矩形吞掉 | `PortUI.LegacyMobileControls.Prefix` `:10751` | 删 `ObservePicker_Prefix` 及注册 |
| `EdgeScrollFix` Fix2（nativeTarget 陈旧 IsTargeting） | **保留** | 原生 `MobileTouchInput.Process` 每帧重算：`nativeTarget = (byte)num != 0;`，其中 `num = (mapUI != null && mapUI.targeter?.IsTargeting == true) ? 1 : 0`（`PortUI.decompiled.cs:14635-14641`） | nativeTarget **只在 repaint 的 `Process` 里重算**（`:14641`），而 `Enqueue` 由手势引擎在 Process 之外调用；退出 targeting 当帧 `Enqueue` 读到旧值，原方法短路、整条触摸丢 Begin/Move/End（上下拖变缩放、左右滑变框选）。`Process_Postfix` 冗余可删，`Enqueue_Prefix` 必须保留 | 误删 `Enqueue_Prefix` 则退出 targeting 当帧丢触摸 | `PortUI.MobileTouchInput.Process` `:14641`；调用点 `PortUI.decompiled.cs` Enqueue 路径 | 删 `EdgeScrollFix.Process_Postfix`（冗余），保留 `Enqueue_Prefix` 及注册；注意 `ColdStartGestureGuard.Process_Postfix` 是另一个补丁，**保留** |
| `EdgeScrollFix` Fix3（EdgeScreenScroll 强制 false） | **保留** | 原生 `TouchEdgeScroll` 仍无条件 `__result = false`（touch 时）（`PortUI.decompiled.cs:10667-10672`） | 原生未修，设置仍不可切换 | 删后 EdgeScreenScroll 设置恢复不可切换 | `PortUI.LegacyMobileControls.TouchEdgeScroll` `:10667` | 保留 `TouchEdgeScroll_Prefix` |
| `DoubleTapSelect`（建筑双击全选） | **保留** | 原生 `Tap` 双击分支仍限 `same.def.category == ThingCategory.Item`（`MobileSelectionController.cs:128`） | 原生只对 Item 生效，建筑双击无法全选，补丁独有 | 删后双击建筑退回单选，正是要修的 bug | `PortUI.MobileSelectionController.Tap` `MobileSelectionController.cs:128` | 不动 |
| `PickMode`（精确拾取） | **保留** | 原生 `Candidates` 仍保留 28.8px/5x5 半径搜索（仅 `!Bootstrap.Touch` 门控，`MobileSelectionController.cs:86-102`） | 原生无独立 exact 开关，补丁提供的新设置原生缺失 | 删后 exact 模式失效，点空地跳最近实体 | `PortUI.MobileSelectionController.Candidates` `MobileSelectionController.cs:86-102` | 不动 |
| `SnapGeometry` / `ToolPatches`（触点吸附/取格） | **保留** | 原生 `Verse.UI.MouseCell` 仍读 `Input.mousePosition`（`Verse.UI.cs:121-123`），无吸附实现 | 原生无吸附/触摸取格；且 PortUI 的同名 `ToolPatches` 补丁受 External 门控，本 mod 加载时不安装，删了无兜底 | 删后工具点击读旧光标、吸附失效 | `Verse.UI.MouseCell` `Verse.UI.cs:121-123` | 不动 |
| `TouchUiPatches` / `TouchMenuPlacement` / `ContextMenuPolicy`（UI 命中/菜单归属） | **保留** | 原生 `FloatMenu` 锚虚拟光标（`FloatMenu.cs:214`），`vanishIfMouseDistant=true`（`:12`），无触摸归属交接点 | 原生未修菜单定位/归属/点外取消；PortUI 同名补丁受 External 门控，本 mod 加载时不安装 | 删后菜单跑屏幕角、一开即因距离自动关闭、点击穿透 | `Verse.FloatMenu.SetInitialSizeAndPosition` `FloatMenu.cs:214` | 不动 |
| `TooltipPatches`（tooltip 抑制） | **保留（本次不删）** | 原生 `Contact.ShowTip` 已按触摸/按住处理（`Contact.cs:59`，安装 `:16480-16486`） | 原生已覆盖核心抑制，mod 为超集；但 PortUI 的 `Contact.ShowTip` 补丁受 External 门控，本 mod 加载时不安装，故本次按任务清单只删复选框与 EdgeScrollFix 两项，Tooltip 暂不删 | 本次不涉及 | `PortUI.Contact.ShowTip` `Contact.cs:59` | 本次不动（审计标冗余，留待后续） |
| `TextInputPatches`（IME 文本） | **保留（待真机）** | 原生 `TextEditMailbox.TryTake` 仍精确 record-struct 相等（`PortUI.decompiled.cs:183,192`） | 原生未修宽松匹配；IME 候选窗/焦点属 Java/Waylith 侧，C# 证据不足 | 删后中文输入丢字/焦点丢失 | `Ports1de.TextEditMailbox.TryTake` `PortUI.decompiled.cs:183` | 不动，待真机 |
| `ColdStartGestureGuard` / `TouchSignals` / `UiTouchPolicy` | **保留** | 无原生等价（cold-start 守卫原生缺失） | 补丁独有，非死代码 | 删后冷启动手势卡死复发 | — | 不动 |

## 仍需真机

- IME 候选窗 / 组合串 / 焦点丢失：Java/Waylith 原生侧，C# 反编译证据不足，待真机。
- DebugTool 去重前缀（`ToolPatches.DebugToolOnGUI_Prefix`）对触摸路径无意义（触摸已由 `Tap_Prefix` 接管），去重仅防同帧真实 MouseDown 二次触发；是否移除属可选清理，未列入本次删除清单。
- tooltip 与原生 500ms 差异：原生 `Contact.ShowTip` 按住阈值与 mod 的 park/suppress/off 开关存在语义差，真机确认后再定。
