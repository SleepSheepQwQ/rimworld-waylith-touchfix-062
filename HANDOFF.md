# AI 交接：WTIO 1.33.8（2026-12-26）

**从 `release/062` 继续，不是 `main`。** 目标为 RimWorld 1.7 / Waylith Android 0.0.62。1.33.8 是阶段候选，代码在 `stage/062-queue-overflow`，CI 已过，未安装、未做真机验收。后续直接更新本文件，交接只写中文。

## 本阶段：未长按横滑不建立框选

[代码 3ddd39f](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/commit/3ddd39fc65dc82bd426a02e1732feabd83e81470f) · [边界保护 dc6ddde](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/commit/dc6ddde84310f6b9c1fcc37ada8484d52730c233) · [CI 51914915172](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/actions/runs/51914915172)

1. 远端反编译确认：`WindowInputBridge` 在触摸按下时立即注入左键 `MouseDown`；RimWorld `Selector.HandleMapClicks` 随即设置 `DragBox.active=true`。触摸引擎稍后才把未长按移动分类为 `Pan`，所以旧补丁只能在事后清除残留框选。
2. `mod/Source/TouchSelectionHoldPatch.cs` 现在门控选择器的触摸 `MouseDown`。收到 `Cursor` 后先不建立框选，收到 PortUI `DragBegin` 才在 GUI 线程按原始触摸点建立 `DragBox`；`Pan`、点击、UI 手势和双指起手均不建立。硬件鼠标路径未改。
3. `build-mod` 与 `host` 通过，现有断言 1–13 全部通过。宿主没有 Android UI、并发输入或真实画面，因此当前仍是 `unverified`，不是设备验收结论。

真机复测必须区分：同一区域单指直接向上/下/左/右滑动均不出框；单指先按住超过长按时长再拖动可以框选；双指张开/捏合仍可缩放；硬件鼠标点按/拖动不变。未经明确同意不占前台、不强停、不换装。

## 本阶段：满队列改写抬手

[代码 c60999e](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/commit/c60999e035462f4b2b0902e37c4c2441cc83197f) · [阶段 CI](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/actions/runs/51830716649) · [发布分支 CI](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/actions/runs/51830924766) · [验证说明](BUILD.md#zh-1337)

1. [旧版对照](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/actions/runs/51829934075)的 DLL 与 1.33.6 草稿一致（`29a7f5d5…a81759`）。只开抬手复位，真实 `MobileTouchInput.Enqueue` 在 127 条后接纳 `ToolEnd`，在 128 条后清空队列只留 `ToolCancel`，两次都返回真。真实 `Process(true)` 在 `blockedTool=true` 时清除阻塞却跳过工具栏取消。模拟工具栏仍活动且 `drawingTool=false`，补丁误调 `End=1 Cancel=0`，只有断言 13 失败。
2. [守卫](mod/Source/ColdStartGestureGuard.cs)增加 `Enqueue_Postfix`。仅在待复位的 `ToolEnd` 入队返回真时，在原生 `gate` 锁内复制唯一命令，锁外核对 `Kind`。若确为 `ToolCancel`，把待处理释放改为取消，不写队列。原生已取消时补丁不重复处理。
3. 两次 CI 的包内文件一致。发布分支断言 11/12/13 分别有 15/25/26 个通过检查点，断言 2 仅提供信息。相同阻塞场景为 `End=0 Cancel=1`，省略新后缀可复现旧错误。也检查了最后一个空位、显式取消、迟到抬手、新起手、下一帧和仅开守卫。

[队列回放](host/MobileQueueReplay.cs)直接调用游戏 DLL，用原生 `released` 字段作标记，判断取消分支是否执行；[工具栏计数](host/ToolFinishReplay.cs)来自另一个加载上下文的替身。填充用的点击和后续起手没有在地图上执行。手动按顺序调用补丁，不代表 Android 已挂载，不证明真实玩家能触发该组合。**不要安装 `host/Probe`**。

## 上阶段：1.33.6

[代码 b9c5765](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/commit/b9c57654408281ab63202090a18ef47ce660602c) 已完成 `BUILD.md` 里 1.33.5 评审提出的处理阶段回放和复位重构。不要把那段历史评审当作待办。

- [旧版对照](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/actions/runs/51827690962)：DLL 与 1.33.5 草稿一致。只开抬手复位，模拟取消被吞、工具栏仍活动且 `drawingTool=false`。断言 11 通过，断言 12 抓到 `End=1 Cancel=0`。
- [发布分支 CI](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/actions/runs/51828399846)：构建及回放通过，断言 11 为 15/15，断言 12 为 25/25。相同场景变为 `End=0 Cancel=1`；故意把取消换成结束会被识别。原生已处理时补丁额外调用为零。
- [手势守卫](mod/Source/ColdStartGestureGuard.cs) 用 `TouchSignals.Classify` 区分起手、释放和取消。新起手覆盖旧信号，同批取消优先于迟到的结束；切图优先。原生 `End()` 只设置 `released`，不是直接下达地图命令。
- [回放](host/ToolFinishReplay.cs) 运行打包 DLL 的 `Enqueue_Prefix` 和 `Process_Postfix`，使用真实信号、输入字段及 `Find` 访问器。原生处理后的状态由测试提供，工具栏是计数替身。未跑完整原生队列、并发输入或 Android UI。Linux 上随游戏提供的 Harmony 挂钩报 `PlatformTriple.CreateCurrentSystem`，所以用隔离加载；**不要安装 `host/Probe`**。

## 下一步

1. 先确认能否在真机重现“取消后工具栏仍活动”。未经用户同意不占前台、不强停、不换装。获准后备份配置和旧模组，记录设备、图形后端、加载顺序和实际加载的 DLL 哈希。开启诊断时核对 `1.33.7 bootstrapping` 和 `patched PortUI.MobileTouchInput.Enqueue (gesture + queue)`。普通双指取消不能证明队列溢出。
2. 排除 `agenttouchfix.guard`、`agenttouchfix.toolendreset` 启动文件覆盖。主守卫默认开，抬手复位默认关。先仅开复位，再双开、仅开守卫、双关对照。读档后拖动建造工具，用第二指打断；取消不应弹确认栏，正常抬手应正常显示。再试跨 UI 抬手、紧接长按、切图，记录画面和日志。发布前完成 [真机矩阵](BUILD.md#final-acceptance-still-required)。
3. 若暂时不能上机，先查宿主调用线程，再做确定性交错回放：在原生 `Enqueue` 返回与补丁后缀之间插入 `Process` 排空或新起手。锁仅保护读取，未把入队、观察和消费合成原子操作；队列为空或不止一条时沿用原记录。先验证能否误补发或打断下一次长按，不要把并发风险写作真机结论。

## 核对交付物

```sh
gh run view 51830924766 --json headSha,conclusion,jobs
gh release view v1.33.7 --json isDraft,targetCommitish,assets
cd /sdcard/Download
sha256sum -c WTIOUnifiedTouchFix-1.33.7.zip.sha256
```

`/sdcard/Download/WTIOUnifiedTouchFix-1.33.7.zip` 与 GitHub 草稿均使用上述发布分支运行的 ZIP。包名 `sleepsheep.waylith.wtio`。重新构建后 ZIP 时间戳可能变化，不要用另一次运行的 ZIP 校验本次草稿。

| 文件 | SHA-256 |
|---|---|
| ZIP | `d069cdf13f560034f8b3cba2356445568bf8ff74961abc602e11523e2ba3b35d` |
| `WTIOUnifiedTouchFix.dll` | `192103ccf3d309efc1d56761d525256d2964e2432c78b6583901f3ea8ab6122c` |
