# EMERGENCY-CONSENSUS — 0.0.62 冷启动触摸回归紧急审查

> 由紧急攻防（ea1–ea8 + sig_truth）形成，分支 `emergency/consensus`，基线 `release/062`（sha bbfdb2a）。
> 记录时间：2026-12-24。

## 共识

### 1. 设备部署的 mod 就是 1.30.4，不是旧版（支持：ea1, ea2, ea3, ea4, ea5, ea6, ea7, ea8, sig_truth）
- 部署物 `wtio-1304-artifact/extracted/.../About.xml` = `<modVersion>1.30.4</modVersion>`。
- 部署 DLL（解包 1.30.4.zip）含 `ResetStuckTwoFinger` 与 `ResetStuckToolOnRelease`（grep 各命中 1 次）——这两个方法只存在于 1.30.4，旧版（wtio-062a 的 `fix/062-coldstart-guard` 分支）源码 0 处。
- 设备日志 `/sdcard/Download/agenttouchfix.log:216,260` 抛 `Parameter "result" not found`。`result` 是 1.30.4 写法（`mod/Source/EdgeScrollFix.cs:96`）；旧版 `__result` 写法会抛 `A void operation has no result`（日志 :29/:71/:115/:172 早期段正是旧版错误文案，最新 01:46/01:56 已切到 result 版）。
- 日志 :231,275 `patch summary: ok=19 skipped=0 failed=1` 与 1.30.4 的 21 个 `Add(` 减 1 个条件分支（WTIO_IME 默认不编译）一致，进一步排除旧版。

### 2. failed=1 根因 = TouchEdgeScroll 补丁参数绑定错误（支持：ea1, ea2, ea3, ea4, ea5, ea6, ea7, ea8, sig_truth）
- 目标方法：`private static void TouchEdgeScroll(ref bool __result)`（`decompile-062/PortUI/types/LegacyMobileControls.cs:406` / `PortUI.decompiled.cs:10667`）。
- 补丁方法：`internal static bool TouchEdgeScroll_Prefix(ref bool result)`（`mod/Source/EdgeScrollFix.cs:96`）。
- 真机日志抛 `Parameter "result" not found`（Harmony 按名绑定，无位置回退），即 `result` 参数名对不上目标 `__result`，patch 安装即抛异常 → `AgentTouchFixMod.cs` 的 `Add()` catch → `failed=1`。
- 44e2a2c 把 `__result` 改 `result` 并未解决（改后撞按名绑定），证明这是 1.30.4 自身的签名 bug，与部署版本无关。

### 3. em11 的「部署是 stale 1.29.0」说法被证伪（支持：ea1, ea2, ea3, ea4, ea5, ea6, ea7, ea8, sig_truth）
- em11 依据的审计克隆 `wtio-062a` 在 `fix/062-coldstart-guard` 分支（`git describe=v1.28.0-25-g38062cc`，`modVersion=1.29.0`），不在 `release/062` 上，是另一条分支的旧克隆，不能代表设备部署物。
- 该克隆的 `EdgeScrollFix.cs:160` 仍 `__result`、`ColdStartGestureGuard.cs` 无 TwoFinger/ToolEnd reset——这些是旧分支特征，不是设备实际运行版本。

## 分歧

### D1. TouchEdgeScroll 补丁的正确修法
- **删参**（`TouchEdgeScroll_Prefix() { return false; }`，零参前缀）：ea1, ea2, ea3, ea6, ea8, sig_truth 支持——零参前缀 Harmony 合法，绕开 `__result` void 陷阱与按名绑定。
- **改 getter 前缀**：ea7 倾向——直接 patch `Prefs.EdgeScreenScroll` getter 而非 void 方法，语义更干净。
- **删除该补丁**：ea2, ea4 倾向——EdgeScreenScroll 与三症状无关（em7 已证），删补丁可避免它污染 patch 摘要。
- 共同点：failed=1 与三症状（底部锚点/单指缩放/区域上溢）无关，EdgeScreenScroll 只影响「开关不可切换」。

### D2. 三症状（底部锚点 / 单指缩放 / 区域上溢）是否已由 1.30.4 修复
- ea1/ea2/ea3/ea4/ea5/ea6/ea7/ea8 倾向：1.30.4 已含 TwoFinger 复位（`ResetStuckTwoFinger`）与 ToolEnd 复位（`ResetStuckToolOnRelease`），源里已覆盖；但真机仍现 → 需排查 watchdog 门控（`NoFingersActive` fail-open）或症状另有根因（native/host 层）。
- em10/em11 倾向（已被证伪方向）：认为症状因旧版缺失 reset——与共识 1 矛盾，其 stale 前提不成立。

## 待定证据

### E1. TouchEdgeScroll 原生签名确认（sig_truth 取证中）
- 反编译：`decompile-062/PortUI/types/LegacyMobileControls.cs:406` 与 `PortUI.decompiled.cs:10667` 均为 `private static void TouchEdgeScroll(ref bool __result)`，void 方法。
- 待确认：PortUI 该方法本身是否已是 Harmony 前缀（`LegacyMobileControls.cs:421` 挂到 `Prefs.EdgeScreenScroll` getter）——若是，再打前缀是否受 Harmony 二级 patch 边界影响。

### E2. 正确修法定案（待 sig_truth 定）
- 删参 / 改 getter 前缀 / 删除补丁 三选一，需 sig_truth 对原生签名与 Harmony 绑定语义做最终裁定。

### E3. 真机 watchdog 是否触发
- 日志显示 ColdStart 补丁已 ok 安装，但三症状仍在；待真机确认 `NoFingersActive` 门控与 `StuckMs=1500` 是否触发，或症状根因在 native/host 层（`WindowInputBridge.OnScrolled` 无节流）。