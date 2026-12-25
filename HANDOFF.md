# AI 交接：WTIO 1.33.6（2026-12-25）

**从 `release/062` 继续，不是 `main`。** 目标为 RimWorld 1.7 / Waylith Android 0.0.62。当前是候选草稿，CI 已过，未安装、未做真机验收。后续直接更新本文件，交接只写中文。

## 到了哪一步

[代码 b9c5765](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/commit/b9c57654408281ab63202090a18ef47ce660602c) 已完成 `BUILD.md` 里 1.33.5 评审提出的处理阶段回放和复位重构。不要把那段历史评审当作待办。

- [旧版对照](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/actions/runs/51827690962)：DLL 与 1.33.5 草稿一致。只开抬手复位，模拟取消被吞、工具栏仍活动且 `drawingTool=false`。断言 11 通过，断言 12 抓到 `End=1 Cancel=0`。
- [发布分支 CI](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/actions/runs/51828399846)：构建及回放通过，断言 11 为 15/15，断言 12 为 25/25。相同场景变为 `End=0 Cancel=1`；故意把取消换成结束会被识别。原生已处理时补丁额外调用为零。
- [手势守卫](mod/Source/ColdStartGestureGuard.cs) 用 `TouchSignals.Classify` 区分起手、释放和取消。新起手覆盖旧信号，同批取消优先于迟到的结束；切图优先。原生 `End()` 只设置 `released`，不是直接下达地图命令。
- [回放](host/ToolFinishReplay.cs) 运行打包 DLL 的 `Enqueue_Prefix` 和 `Process_Postfix`，使用真实信号、输入字段及 `Find` 访问器。原生处理后的状态由测试提供，工具栏是计数替身。未跑完整原生队列、并发输入或 Android UI。Linux 上随游戏提供的 Harmony 挂钩报 `PlatformTriple.CreateCurrentSystem`，所以用隔离加载；**不要安装 `host/Probe`**。

## 下一步

1. 先确认能否在真机重现“取消后工具栏仍活动”。未经用户同意不占前台、不强停、不换装。获准后备份配置，记录设备、图形后端、加载顺序、实际加载的 DLL 哈希、版本与挂载日志。
2. 排除 `agenttouchfix.guard`、`agenttouchfix.toolendreset` 启动文件覆盖。主守卫默认开，抬手复位默认关。先仅开复位，再双开、仅开守卫、双关对照。读档后拖动建造工具，用第二指打断；取消不应弹确认栏，正常抬手应正常显示。再试跨 UI 抬手、紧接长按、切图，记录画面和日志。发布前完成 [真机矩阵](BUILD.md#final-acceptance-still-required)。
3. 若暂时不能上机，优先补队列溢出对照：0.0.62 的 `Enqueue` 在队列满 128 时可将工具终止信号改写为 `ToolCancel`，前缀看到的却是入参。当前回放没有覆盖这个转换。先取证，别把它当成已复现的真机故障。

## 核对交付物

```sh
gh run view 51828399846 --json headSha,conclusion,jobs
gh release view v1.33.6 --json isDraft,targetCommitish,assets
```

`/sdcard/Download/WTIOUnifiedTouchFix-1.33.6.zip` 来自上述发布分支运行，旁边有 `.sha256`。包名 `sleepsheep.waylith.wtio`。

| 文件 | SHA-256 |
|---|---|
| ZIP | `f9105f004af8e71f2c5159f59dc3dc26974fde30ceedddff46a330dd1235d538` |
| `WTIOUnifiedTouchFix.dll` | `29a7f5d5127458f03ce1f4223f43d37ac007730dbea042dfe95465f896a81759` |
