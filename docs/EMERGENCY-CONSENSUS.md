# EMERGENCY-CONSENSUS — 0.0.62 冷启动触摸回归紧急审查

> 由紧急攻防（ea1–ea8 + sig_truth）形成，分支 `emergency/consensus`，基线 `release/062`（sha bbfdb2a）。
> 记录时间：2026-12-24。ea1 攻击 (A)「设备装旧版」，ea2/ea3/ea5/ea6/ea7/ea8 互证，sig_truth 定稿。

## 共识

### 1. 设备部署的 mod 就是 1.30.4（result 版），不是旧版（支持：ea1, ea2, ea3, ea4, ea6, ea7, ea8, sig_truth）
- 设备日志 `/sdcard/Download/agenttouchfix.log:216,260` 抛 `Parameter "result" not found`——`result` 是 1.30.4 写法（`mod/Source/EdgeScrollFix.cs:96`）；旧版 `__result` 写法会抛 `A void operation has no result`（日志 :29/:71/:115/:172 早期段正是旧版错误文案，最新 01:46/01:56 已切 result 版）。
- 部署 DLL（解包 1.30.4.zip）含 `ResetStuckTwoFinger` 与 `ResetStuckToolOnRelease`——这两个方法只存在于 1.30.4（`git show`：38062cc/5a71631/fa7c89a=0，b8434fa=2/4cb621f=4）。
- 注：本地 `wtio-1304-artifact` 是陈旧/混合构建（#Strings 仅 `__result`、无独立 `result` token，sha256 13765071…），≠ 设备实际加载版，不能当部署指纹（sig_truth 取证）。

### 2. failed=1 根因 = TouchEdgeScroll 补丁参数绑定错误（支持：ea1, ea2, ea3, ea4, ea5, ea6, ea7, ea8, sig_truth）
- 目标方法：`private static void TouchEdgeScroll(ref bool __result)`（`decompile-062/PortUI/types/LegacyMobileControls.cs:406` / `PortUI.decompiled.cs:10667`）。
- 补丁方法：`internal static bool TouchEdgeScroll_Prefix(ref bool result)`（`mod/Source/EdgeScrollFix.cs:96`），注册于 `AgentTouchFixMod.cs:460`。
- Harmony 2.x 前缀参数按名绑定（无位置回退；位置绑定需显式 `__argN` 前缀名）——证据：`h_MethodCreatorTools.cs:391/438` 抛 `Parameter "{name}" not found`；设备日志 `agenttouchfix.log:29,71,115,172`（__result→「A void operation has no result」）与 `:216,260`（result→「Parameter result not found」）。
- `ref bool __result` 与 `ref bool result` 都失败（改名只是换一种失败），证明这是 1.30.4 自身的签名 bug，与部署版本无关。

### 3. em11 的「部署是 stale 1.29.0」说法被证伪（支持：ea1, ea2, ea3, ea4, ea6, ea7, ea8, sig_truth）
- em11 依据的审计克隆 `wtio-062a` 在 `fix/062-coldstart-guard` 分支（`git describe=v1.28.0-25-g38062cc`，`modVersion=1.29.0`），不在 `release/062` 上，是另一条分支的旧克隆，不能代表设备部署物。
- em10 的「Add=20 → stale 1.30.0/1.30.1」指纹推理也被直接 DLL 取证推翻（部署 DLL 已含 1.30.4 独有 ColdStart 方法，计数指纹不可靠）。

### 4. 正确修法定案：删参（sig_truth 裁定，支持：ea1, ea2, ea3, ea6, ea8, sig_truth）
- `internal static bool TouchEdgeScroll_Prefix() { return false; }`——零参前缀 Harmony 合法，绕开 `__result` void 陷阱与按名绑定；返回 false 跳过原生强制 false，使 EdgeScreenScroll 恢复可切换。

## 分歧

### D1. 三症状（底部锚点 / 单指缩放 / 区域上溢）是否已由 1.30.4 修复（未决）
- 多数（ea1/ea2/ea3/ea6/ea7/ea8）：1.30.4 已含 TwoFinger 复位（`ResetStuckTwoFinger`）与 ToolEnd 复位（`ResetStuckToolOnRelease`），源里已覆盖；但真机仍现 → 需排查 watchdog 门控（`NoFingersActive` fail-open）或症状另有根因（native/host 层）。
- ea5 补充：日志 WARN `MobileTouchInput.Process absorbing-window Any not matched; barrier patch skipped (0.0.62 layout changed)`，可能与「区域向上蔓延」相关，因果未证。
- 注：em10/em11 的「症状因旧版缺 reset」方向已被共识 1/3 证伪，不再作为分歧。

## 待定证据

### E1. 原生签名二次确认（sig_truth 已取证）
- 反编译：`LegacyMobileControls.cs:406` 与 `PortUI.decompiled.cs:10667` 均为 `private static void TouchEdgeScroll(ref bool __result)`，void 方法；方法体 `if(touch) __result=false;`。它自身是挂在 `Prefs.EdgeScreenScroll` getter 上的 Harmony 前缀（`LegacyMobileControls.cs:421`）。
- 结论：Harmony 二级 patch 边界不影响删参修复（前缀不读/写结果值）。
