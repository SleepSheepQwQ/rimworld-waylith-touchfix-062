# WTIO Unified Touch Fix — build and verification notes

Current build and verification record for the Waylith Android port (target 0.0.62).

[AI 接手请先读 HANDOFF.md](HANDOFF.md)

## Current identity

| item | value |
|---|---|
| Mod | `WTIO Unified Touch Fix` |
| packageId | `sleepsheep.waylith.wtio` |
| Project | `mod/AgentTouchFix.csproj` (legacy project filename) |
| Assembly | `WTIOUnifiedTouchFix.dll` |
| Version | `1.33.9` (candidate) |
| Target | RimWorld 1.7 / Waylith Android `0.0.62` (`com.ports1de.waylith`) |
| License | MIT |

The source namespace remains `AgentTouchFix` internally, and the `agenttouchfix.*` startup filenames are retained for upgrade compatibility. The user-facing mod name, package ID, assembly name, artifact name, Harmony ID, and console/log prefix are unified as WTIO / `sleepsheep.waylith.wtio`.

## Build

Build in GitHub Actions (or an environment with the fetched runtime DLLs):

```sh
bash ci/fetch-dlls.sh v0.0.62 dlls/0.0.62
dotnet build mod/AgentTouchFix.csproj -c Release -v minimal -p:ReferenceDir=../dlls/0.0.62
```

Expected output: `mod/bin/Release/WTIOUnifiedTouchFix.dll`.

The packaged layout is:

```text
WTIOUnifiedTouchFix/About/About.xml
WTIOUnifiedTouchFix/Assemblies/WTIOUnifiedTouchFix.dll
WTIOUnifiedTouchFix/Languages/{English,ChineseSimplified,Russian}/Keyed/WTIO_Unified.xml
```

The artifact name is `WTIOUnifiedTouchFix.zip`. The build stage rejects vanilla/game assemblies staged into the mod.

## 1.33.7 — preserve cancellation on queue overflow

[中文](#zh-1337) · [English](#en-1337) · [Русский](#ru-1337)

**2026-12-25** · `release/062` · [c60999e](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/commit/c60999e035462f4b2b0902e37c4c2441cc83197f) · [1.33.6 control](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/actions/runs/51829934075) · [stage](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/actions/runs/51830716649) · [release CI](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/actions/runs/51830924766)

[Guard](mod/Source/ColdStartGestureGuard.cs) · [Queue replay](host/MobileQueueReplay.cs) · [Scenarios](host/ToolFinishReplay.cs) · [Test boundaries](host/README.md)

`build-mod` PASS · `host` PASS · `assert2` INFO · `assert11` 15 checks · `assert12` 25 checks · `assert13` 26 checks

| Release CI 51830924766 | SHA-256 |
|---|---|
| `WTIOUnifiedTouchFix-1.33.7.zip` | `d069cdf13f560034f8b3cba2356445568bf8ff74961abc602e11523e2ba3b35d` |
| `WTIOUnifiedTouchFix.dll` | `192103ccf3d309efc1d56761d525256d2964e2432c78b6583901f3ea8ab6122c` |

### ZH 1337

1.33.6 已区分直接取消和抬手。1.33.7 处理另一种情况：队列已满时，游戏把 `ToolEnd` 换成唯一一条 `ToolCancel`，返回值仍为真。开启「抬手复位」时，补丁在入队后只读核对该命令。剩一个空位时仍按正常抬手处理。默认主守卫开，抬手复位关。

断言 13 运行真实入队和取消批次处理，模拟活动工具栏。`blockedTool` 使游戏跳过取消时，旧版补发 `End()`，新版补发一次 `Cancel(false)`。**草稿，未验证 Android UI 或并发输入。**

### EN 1337

1.33.6 separated explicit cancellation from release. A full queue can also replace `ToolEnd` with a single `ToolCancel` while returning true. With tool-end reset enabled, 1.33.7 checks the actual command without modifying the queue. One free slot still admits a normal release. The guard defaults on and reset defaults off.

Assertion 13 runs real enqueue and cancellation processing with a simulated active toolbar. When `blockedTool` skips cancellation, recovery now calls `Cancel(false)` once instead of `End()`. **Draft; Android UI and concurrent input remain unverified.**

### RU 1337

В 1.33.6 явная отмена уже отличалась от отпускания. При полной очереди игра заменяет `ToolEnd` единственной командой `ToolCancel`, но возвращает `true`. В 1.33.7 при включённом сбросе мод проверяет команду, не меняя очередь. Если осталось одно место, отпускание обрабатывается как обычно. По умолчанию защита включена, сброс выключен.

Проверка 13 выполняет реальную постановку в очередь и обработку отмены с имитацией активной панели. Если `blockedTool` препятствует отмене, мод один раз вызывает `Cancel(false)` вместо `End()`. **Черновик; интерфейс Android и параллельный ввод не проверены.**

## 1.33.9 — touch press gate before selector

[中文](#zh-1338) · [English](#en-1338) · [Русский](#ru-1338)

**2026-12-26** · `stage/062-queue-overflow` · [3ddd39f](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/commit/3ddd39fc65dc82bd426a02e1732feabd83e81470f) · [dc6ddde](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/commit/dc6ddde84310f6b9c1fcc37ada8484d52730c233) · [CI 51914915172](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/actions/runs/51914915172)

`build-mod` PASS · `host` PASS · `assert1`–`assert13` PASS

### ZH 1339

Waylith 的 `WindowInputBridge` 会在触摸按下时立即注入左键 `MouseDown`，导致 RimWorld `Selector` 在触摸引擎确认手势前就建立 `DragBox`。1.33.9 在桥接器 `OnButton` 处识别 PortMobile 的 `TouchInProgress`/`PointerFromFinger`，先门控合成触摸 `MouseDown`；只有收到 PortUI 的 `DragBegin`（长按后开始移动）才按原始起点建立框选。未长按的平移、点击、界面手势和双指起手不建立框选，硬件鼠标不受影响。CI 未覆盖 Android UI、并发输入或真机画面。

补充：`WindowInputBridge` 的触摸左键按下先于 `MobileTouchInput.Enqueue(Cursor)`，因此选择器门控同时从桥接器 `OnButton` 记录主触摸按下；硬件鼠标和第二指不参与。没有这条早期记录，`Enqueue` 门控只能在错误的 `MouseDown` 之后才生效。

### EN 1338

Waylith's `WindowInputBridge` injects a left `MouseDown` as soon as a touch is pressed, so RimWorld's `Selector` can arm `DragBox` before the gesture engine classifies the touch. 1.33.8 leaves the bridge and hardware mouse path unchanged: the selector gates the synthetic touch `MouseDown` and arms a box only after PortUI emits `DragBegin` (movement after the long-press threshold), using the original touch point. Short pans, taps, UI gestures and two-finger starts do not arm a box. CI does not cover Android UI, concurrent input or device pixels.

### RU 1338

`WindowInputBridge` Waylith сразу создаёт левый `MouseDown` при касании, поэтому `Selector` RimWorld может включить `DragBox` до классификации жеста. В 1.33.8 мост ввода и аппаратная мышь не изменяются: селектор блокирует синтетический `MouseDown` касания и создаёт рамку только после `DragBegin` от PortUI (движение после порога долгого нажатия), используя исходную точку. Короткие панорамирования, нажатия, жесты интерфейса и начало жеста двумя пальцами рамку не создают. CI не проверяет Android UI, конкурентный ввод или пиксели устройства.

## 1.33.5 — live gesture switches

[中文](#zh-1335) · [English](#en-1335) · [Русский](#ru-1335)

**2026-12-25** · `release/062` · [6431f4a](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/commit/6431f4aa824276a7444634f339a00b5f5f1bf7ed) · [CI 51815491937](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/actions/runs/51815491937) · `build-mod` PASS · `host` PASS · `assert2` INFO · `assert11` 15/15

| 1.33.5 | SHA-256 |
|---|---|
| `WTIOUnifiedTouchFix-1.33.5.zip` | `824fa1f14b44fa7bde96e172a1ecb6df9d982327154cd0565c60c644c653f5f3` |
| `WTIOUnifiedTouchFix.dll` | `7b0c6fe98cdc8ab842681a28a765d757ccabff8860b8196257ac420043c792fb` |

[5213acf](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/commit/5213acf0223b4fc9424aa00ef45678b4e3903768) · [CI 51816286491](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/actions/runs/51816286491) · `build-mod` PASS · `host` PASS · `assert11` 15/15 · same DLL SHA-256 as `6431f4a`

Review: [ColdStartGestureGuard](mod/Source/ColdStartGestureGuard.cs) · [TouchSignals](mod/Source/TouchSignals.cs) · [Host replay](host/Gate.cs)

### ZH 1335

仅缓存启动文件的强制开启标记。主守卫（默认开）和抬手复位（默认关）分别读取实时设置。新手势开始后，同批次的旧抬手或取消不再触发强制复位。主守卫关闭时仍记录地图变化，避免局中开启时误判为冷启动。

[旧版对照](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/actions/runs/51815073870)在第一次关闭主守卫时失败。新回放检查打包 DLL 的开关与入队状态，不执行工具栏或 Android 界面。**草稿，待真机。** 核对 DLL 与挂载日志后，先关抬手复位，同一地图内主守卫开→关→开，分别测试跨 UI 抬手、平移、紧接着的新长按；再关主守卫只开抬手复位。启动强制文件会覆盖开关。

**代码评审：风险待验证，重构尚未实施。** `Process_Postfix` 中三条复位路径可能重复清理。`ToolEnd` 和 `ToolCancel` 共用 `_toolEndSeen`，强制复位时若工具栏仍活动，取消信号也可能走到 `End()`。断言 11 的 15 项检查止于入队状态，不能证明真机发生了误提交。

1. 先补处理阶段回放，记录 `End()` 和 `Cancel()` 的调用次数。取消不得调用 `End()`，同一手势最多收尾一次，旧释放不得中断新长按。用故意把取消当结束的反例验证测试能失败。
2. 再考虑复用 `TouchSignals.Classify`，避免逐事件反射和字符串匹配。用 `Unknown / Active / Released / Cancelled` 明确区分手势状态，由一处决定并执行复位。保留独立开关和冷启动行为。

### EN 1335

Only startup file overrides are cached. The guard (default on) and tool-end reset (default off) read settings independently. A new gesture supersedes a queued end or cancellation. Tracking map changes while disabled avoids a false cold start on re-enable.

Run 51815073870 failed on the first guard opt-out with 1.33.4. Replay checks settings and enqueue state, not the toolbar or Android UI. **Draft; device verification pending.** Match DLL and patch logs. Without forced flags, keep reset off and switch guard on → off → on in one map. Release over UI, pan and immediately hold again. Repeat with reset alone.

**Review: unverified risk; refactor not implemented.** Three cleanup paths in `Process_Postfix` overlap. `ToolEnd` and `ToolCancel` share `_toolEndSeen`, so forced cleanup may call `End()` on cancellation if the toolbar is still active. The 15 checks in assertion 11 stop at enqueue state and do not demonstrate an unintended action on Android.

1. First replay processing and count `End()` and `Cancel()` calls. Cancellation must never call `End()`, each gesture may finish at most once, and an old release must not interrupt a new hold. Require a deliberately misrouted cancellation to fail the test.
2. Then consider reusing `TouchSignals.Classify` instead of per-event reflection and string comparisons. Represent `Unknown / Active / Released / Cancelled` explicitly and centralize the reset decision and execution. Preserve independent switches and cold-start behavior.

### RU 1335

Кешируются только принудительные настройки из файлов запуска. Защита (по умолчанию включена) и сброс при отпускании (выключен) переключаются независимо. Новый жест отменяет отложенный сброс предыдущего. Смена карты отслеживается и при отключённой защите, чтобы её включение не вызывало повторный сброс.

Версия 1.33.4 не прошла первое отключение защиты в запуске 51815073870. Проверены настройки и состояние очереди, но не панель инструментов и не интерфейс Android. **Черновик, нужна проверка на устройстве.** Сверьте DLL и журнал патчей. Без принудительных флагов отключите сброс и на одной карте включите, выключите и снова включите защиту. Отпустите палец над интерфейсом, сдвиньте карту и сразу начните новое удержание. Повторите только со сбросом.

**Ревью: риск не подтверждён, рефакторинг не выполнен.** В `Process_Postfix` три пути сброса частично дублируются. `ToolEnd` и `ToolCancel` используют общий флаг `_toolEndSeen`. Если панель всё ещё активна, принудительный сброс при отмене может вызвать `End()`. Все 15 проверок блока 11 заканчиваются на этапе постановки в очередь и не доказывают ошибочное действие на Android.

1. Сначала проверить обработку очереди и подсчитать вызовы `End()` и `Cancel()`. Отмена не должна вызывать `End()`, жест должен завершаться не более одного раза, а старое отпускание не должно прерывать новое удержание. Тест должен выявлять намеренную подмену отмены завершением.
2. Затем рассмотреть `TouchSignals.Classify` вместо рефлексии и сравнения строк при каждом событии. Явно различать `Unknown / Active / Released / Cancelled` и выполнять сброс в одном месте. Сохранить независимость переключателей и поведение при холодном запуске.

## 1.33.4 — signal-only finger gate

[中文](#zh-1334) · [English](#en-1334) · [Русский](#ru-1334)

**2026-12-25** · `release/062` · [99dd306](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/commit/99dd306d0a8bf5e6d555b544891d18e5ac7aa737) · [CI 51808699300](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/actions/runs/51808699300) · `build-mod` PASS · `host` PASS · `assert2` INFO

| 1.33.4 | SHA-256 |
|---|---|
| `WTIOUnifiedTouchFix-1.33.4.zip` | `070e4b5436b2a586848c6cfc02b4b07e99f65507bfca5592b2ca02a7da010029` |
| `WTIOUnifiedTouchFix.dll` | `6b5ba6523bc670466b726bff4965914f7df15947cd5d94e18d05ff2426b6045d` |

### ZH 1334

**进度：CI 通过，候选包已生成，待真机验收。** 这一版撤掉了不安全的
`UnityEngine.Input.touchCount` 运行时兜底：0.0.62 随包的 `UnityStubs.Input.touchCount`
实现固定返回 `0`，不能用来判断真实手指是否仍按住。守卫现在只信
`MobileTouchInput.Enqueue` 的 Cursor/终止信号计数；未看到终止信号前保持 fail-open，不会
打断长按或双指手势。CI 主机回放与打包均通过，包已同步到设备共享下载目录；尚未安装或启动游戏。

真机下一步：先核对 DLL 哈希和 Harmony 挂载，再分别对照守卫开/关测试跨 UI 抬手、底栏上下滑、
长按框选、双击、双指缩放和硬件鼠标。1.33.4 是策略修正，不把 CI 回放当成 Android 画面验收。

### EN 1334

**Status: CI passed; candidate packaged; device verification pending.** This version removes the
unsafe runtime `UnityEngine.Input.touchCount` fallback: the shipped 0.0.62
`UnityStubs.Input.touchCount` getter is a constant `0`, so it cannot prove that a real finger is
gone. The guard now trusts only the `MobileTouchInput.Enqueue` Cursor/terminal signal count and
fails open until a terminal signal is observed, preserving held and two-finger gestures. Build and
host replay passed; the archive was copied to the device shared download directory. The game was
not installed or started.

On device, first match the DLL hash and Harmony attachment, then compare guard on/off for release
over UI, bottom-bar swipes, held selection, double taps, pinch zoom and hardware mouse input.
This is a policy correction; CI replay is not Android rendering validation.

### RU 1334

**Статус: CI пройден, кандидат собран, проверка на устройстве впереди.** В этой версии удалён
небезопасный запасной путь через `UnityEngine.Input.touchCount`: в поставляемом `UnityStubs` для
0.0.62 геттер всегда возвращает `0` и не доказывает, что палец действительно отпущен. Защита
теперь доверяет только счётчику сигналов Cursor/завершения из `MobileTouchInput.Enqueue` и
остаётся fail-open до получения завершающего сигнала, не обрывая удержание и жест двумя пальцами.
Сборка и хостовое воспроизведение прошли; архив скопирован в общую папку загрузок устройства.
Игра не устанавливалась и не запускалась.

На устройстве сначала сверить хеш DLL и подключение Harmony, затем сравнить режимы защиты при
отпускании над интерфейсом, свайпах по нижней панели, длительном выделении, двойном нажатии,
масштабировании двумя пальцами и работе аппаратной мыши. Это исправление политики; CI не заменяет
проверку отрисовки на Android.

The previous theory proposed using `UnityEngine.Input.touchCount` as a rescue when the
PortUI down-count is stuck. Host evidence disproves that as a safe default: the shipped
`UnityStubs.Input.touchCount` getter is a constant `0`, so wiring it into the gate could
cancel a live touch. `ColdStartGestureGuard` therefore keeps the signal-only gate, removes the
unused runtime fallback and dead time field, and host assert 4 now fails if that fallback returns.
This is a policy correction; it does not claim Android device validation.

## 1.33.3 — stale map selection

[中文](#zh-1333) · [English](#en-1333) · [Русский](#ru-1333)

**2026-12-25** · `release/062` · [15f56ef](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/commit/15f56efd4f2eb96003d4a59d1d3f02f62e83bafe) · [CI 51797418622](https://github.com/SleepSheepQwQ/rimworld-waylith-touchfix-062/actions/runs/51797418622) · `build-mod` PASS · `host` PASS · `assert10` 12/12

| 1.33.3 | SHA-256 |
|---|---|
| `WTIOUnifiedTouchFix-1.33.3.zip` | `a35964337fbba405b3906196606fb6215d61dc9f27ae7da0cbe7dd5e1560e606` |
| `WTIOUnifiedTouchFix.dll` | `e890483318739cd78301b8f25fd5ea08c0f0fef9d6696d2642951fd3a8009b82` |

### ZH 1333

**进度：CI 通过，待真机验收。** `v1.33.3` 仍为未发布草稿，归档与 CI 产物哈希一致。宿主回放中，关闭守卫可复现残留框选，开启后在空闲重绘时清除。下一步先核对已安装 DLL 哈希及 Harmony 挂载，再分别验证跨界面抬手和底栏误缩放。若框选残留且 `mb=true` 持续不变，另查宿主释放路径。

0.0.62 的 `Event.Use()` 会把 `rawType` 也改为 `Used`。如果界面先消费抬手，`Selector.HandleMapClicks` 就可能看不到 `MouseUp`。`DragBox` 保存地图坐标，镜头移动时起点可以投影到屏外，不能凭这一点判断拖动已结束。定向分析：Actions `51795417802`。

启用「冷启动 / 卡死手势守卫」且处于触摸模式时，仅在重绘前、左键未按住且本帧没有按下或抬起时清除残留的 `selector.dragBox.active`。不补发鼠标事件，不执行选择。若底层仍报告按住，此保护不会中断拖动。可选跟踪的 `dragStart` 为地图 X/Z，`mbUp` 是左键抬起边沿。

真机对照：开关守卫各测一次，从地图长按拖到界面上抬手，再平移。确认没有残留框选，且点按、双击和正常长按框选仍可用。诊断标记：`cleared orphaned selector drag on idle repaint`。断言 10 不运行完整游戏或 Android Harmony 挂载。

### EN 1333

**Status: CI passed; device verification pending.** `v1.33.3` remains an unpublished draft matching the CI archive. In host replay, the stale box persisted with the guard off and cleared on idle repaint with it on. Next, verify the installed DLL hash and Harmony attachment, then test release over UI separately from bottom-bar zoom. If the box persists with `mb=true`, investigate the host release path.

In 0.0.62 `Event.Use()` changes `rawType` to `Used`, so a UI-consumed release may never reach `Selector.HandleMapClicks` as `MouseUp`. The anchor is a map point: panning can project it off screen even during a valid drag. See Actions `51795417802`.

In touch mode the stuck-gesture guard clears only `selector.dragBox.active` on a repaint with no held left button and neither button edge. It never injects input or selects objects. A missing release that leaves input held is intentionally not handled. Optional trace fields: map X/Z in `dragStart`, left release edge in `mbUp`.

On device, compare guard on/off: hold on the map, drag over UI, release and pan. Check for a leftover box, then test taps, double clicks and held selection. Assertion 10 does not run the full game or attach Harmony on Android.

### RU 1333

**Статус: CI пройден, проверка на устройстве впереди.** `v1.33.3` остаётся неопубликованным черновиком, хеш архива совпадает с CI. На стенде без защиты рамка оставалась, а с защитой исчезала при перерисовке без ввода. Далее сверить хеш установленной DLL и подключение Harmony, отдельно проверить отпускание над интерфейсом и масштабирование на нижней панели. Если рамка остаётся при постоянном `mb=true`, проверить обработку отпускания в хосте.

В 0.0.62 `Event.Use()` меняет и `rawType` на `Used`. Если интерфейс обработал отпускание, `Selector.HandleMapClicks` может не увидеть `MouseUp`. Начало рамки хранится в координатах карты и при перемещении камеры может оказаться за экраном даже во время обычного выделения. Анализ: Actions `51795417802`.

В сенсорном режиме защита от зависших жестов сбрасывает только `selector.dragBox.active` при перерисовке, если левая кнопка не удерживается и в этом кадре не было ни нажатия, ни отпускания. Защита не создаёт события и не выбирает объекты. Если ввод всё ещё сообщает об удержании, перетаскивание сохраняется. В трассировке `dragStart` показывает X/Z карты, `mbUp` — отпускание левой кнопки.

На устройстве с включённой и выключенной защитой начните выделение на карте, отпустите палец над интерфейсом и сдвиньте карту. Проверьте рамку, одиночное и двойное нажатие и длительное выделение. Проверка 10 не запускает игру и не устанавливает патчи Harmony на Android.

## 1.33.2 — touch UI wheel ownership

[中文](#zh) · [English](#en) · [Русский](#ru)

### ZH

在 0.0.62，宿主 `TouchControls.Translate` 把单指 UI 竖滑转成 `GameInput.Scroll`，不经过 `MobileTouchInput.Enqueue`。开启「触控界面防穿透」且处于触摸模式时，地图和世界相机跳过落在 `LegacyMobileControls.UiRegions()` 内的竖向滚轮事件。使用当前 GUI 坐标，不再除以 UI 缩放比例；不消耗或修改事件。

真机对照：在两种 UI 比例下分别从底栏向上、向下滑，检查相机距离不变；再检查列表滚动、地图平移、双指缩放和鼠标滚轮。关闭防穿透开关，对照同一动作。断言 8 静态检查前缀 IL 并回放托管判断，不启动 GUI，不证明 Android 上已生效。屏外框选另行排查。

### EN

On 0.0.62, `TouchControls.Translate` sends a vertical UI swipe to `GameInput.Scroll`, bypassing `MobileTouchInput.Enqueue`. With touch UI protection and touch mode on, the map and world cameras skip vertical wheel events inside the current `LegacyMobileControls.UiRegions()`. The event is already in GUI coordinates. The guard neither rescales nor consumes it.

On device, swipe both ways over the bottom bar at two UI scales. Check camera distance, list scrolling, map panning, pinch zoom and the hardware wheel. Repeat with protection off as a control. Assertion 8 inspects prefix IL and replays the decision without GUI startup; Android behavior and off-screen selection remain unverified.

### RU

В 0.0.62 `TouchControls.Translate` передаёт вертикальный жест по интерфейсу в `GameInput.Scroll`, минуя `MobileTouchInput.Enqueue`. При включённой защите интерфейса в сенсорном режиме камеры карты и мира пропускают вертикальную прокрутку внутри `LegacyMobileControls.UiRegions()`. Координаты GUI уже масштабированы. Событие остаётся доступным интерфейсу без изменений.

На устройстве проведите по нижней панели вверх и вниз при двух масштабах интерфейса. Проверьте расстояние камеры, прокрутку списков, перемещение карты, масштабирование двумя пальцами и колесо мыши. Повторите с выключенной защитой. Проверка 8 анализирует IL префикса и выполняет логику без запуска GUI. Поведение на Android и выделение за границами экрана ещё не проверены.

## 1.33.1 — pointer release

[中文](#zh-1) · [English](#en-1) · [Русский](#ru-1)

### ZH

`Waylith.Windowing.PointerEvent` 是 `readonly ref struct`。补丁通过 `in PointerEvent` 读取 `Id` 和 `Button` 属性，不能把事件装箱或传给旧的泛型前缀。构建时引用 `Waylith.Windowing.dll`，不把它打进模组。正常抬手走原生路径；主指切换、按钮为空或触摸取消时，仅补发同一窗口、同一指针缺失的释放。

断言 7 必须实际解析输入桥并回放事件，不再用元数据扫描代替。真机验收前核对运行库和模组哈希；测试单指拖动、第二指先抬、主指先抬、取消及切换地图。宿主回放不验证 Android 上的补丁安装或画面。

### EN

`Waylith.Windowing.PointerEvent` is a `readonly ref struct`. The hooks take `in PointerEvent` and read `Id` and `Button` directly instead of boxing the event or closing the old generic prefix over it. Reference `Waylith.Windowing.dll` at build time only; do not ship it. Keep normal releases native. For primary changes, null buttons and cancellation, replay only missing releases owned by the same window and pointer.

Assertion 7 requires the live resolver and event replay, not a metadata fallback. Match runtime and mod hashes before testing single-finger drag, both two-finger lift orders, cancellation and map changes. Host replay does not verify Android patch installation or rendering.

### RU

`Waylith.Windowing.PointerEvent` — `readonly ref struct`. Обработчики получают `in PointerEvent` и читают свойства `Id` и `Button` без упаковки и старого обобщённого префикса. `Waylith.Windowing.dll` нужна для сборки, но не входит в мод. Обычное отпускание обрабатывает игра. При смене основного касания, отсутствии кнопки или отмене восполняются только пропущенные отпускания для того же окна и указателя.

Проверка 7 требует реального поиска моста и воспроизведения событий вместо проверки одних метаданных. Перед тестом на устройстве сверьте хеши библиотек и мода. Проверьте перетаскивание одним пальцем, оба порядка отпускания двух пальцев, отмену и смену карты. Проверка на хосте не подтверждает установку патча и отрисовку на Android.

## 1.33.0 change summary

- `ColdStartGestureGuard` drops the time-based watchdog constants (`StuckMs`,
  `TwoFingerStuckMs`, `TwoFingerStuckFrames`): the stuck-state reset is now purely
  signal-driven. A release that lands in the UI strip is force-finished the moment a
  `ToolEnd`/`ToolCancel` is observed (`ForceToolEndFinish`); the cold-start path cancels the
  gesture engine and releases the mouse buttons (`ReleaseMouseButtons`) on the first frame
  after a new `MapInterface` instead of waiting on a timeout.
- `ReleaseMouseButtons` releases all mouse buttons through the runtime-resolved
  `WindowInputBridge.QueueMouseButton` (reflection-only, no compile-time UnityEngine reference),
  so a held left click left over from a swallowed release is cleared on cold start.
- host assert 9 (structural): the mod assembly contains `AgentTouchFix.ColdStartGestureGuard`
  with the private static `ReleaseMouseButtons` (falling back to `ColdStartReset`) reset methods,
  and no `StuckMs`/`TwoFingerStuckMs`/`TwoFingerStuckFrames` fields nor `Advance_Postfix`/
  `ResetStuckTwoFinger` methods remain; `AgentTouchFix.WindowBridgeReleasePatch` carries a
  static field whose name contains `Raised` and mentions `QueueMouseButton`.

## 1.31.3 change summary

- `WindowBridgeReleasePatch.ReleaseButton`: when the release carries a `Nullable<PointerButton>`
  with no value (no specific button to release), it now falls back to releasing the primary
  (left / 0) button via `InputSystem.QueueMouseButton(0, false, pos)` instead of returning, so a
  null-button release can no longer leave a button stuck down. Still gated by
  `agenttouchfix.windowrelease.off` (default on); the non-null path is unchanged.
- `WindowBridgeReleasePatch.Install`: if the `StaticConstructorOnStartup` scan runs before Waylith
  has loaded (zero candidates), it now registers a one-time delayed re-resolve through
  RimWorld's `LongEventHandler.ExecuteWhenFinished` (Assembly-CSharp compile-time reference; still
  zero UnityEngine references). The retry re-runs the same resolve+install once, logs INFO on
  success and ERROR if it still finds nothing. No ms/frame thresholds.
- First real interception logs one INFO line: `windowrelease hit: released button=<n> pos=<x>,<y>`
  (logged once via a static flag). The bridge scan was extracted into
  `internal static List<Type> ResolveCandidates(out int scannedAssemblies)`; host assert 7 now
  invokes that resolver and asserts a non-empty result whose first type name ends in
  `WindowInputBridge` with `OnButton` of 3 params / 3rd `bool` (no namespace-string assertion).

## 1.31.2 change summary

- `WindowBridgeReleasePatch.cs` now resolves the bridge type by METHOD SIGNATURE only, never by a
  hardcoded namespace/type name: it scans every loaded assembly for a type that has an
  `OnButton(window, ref PointerEvent, bool)` AND an `IsGamePointer(ref PointerEvent) -> bool`.
  The shipped 1.31.1 looked for `RimWorld.WindowInputBridge`, but the real type on 0.0.62 is
  `RimWorldWaylith.WindowInputBridge` (same `RimWorld.dll`, different namespace), so the patch was
  skipped as "patch methods missing". On a hit it logs the type full name + method signature +
  parameter types; on multiple hits it prefers the one whose `OnButton` param[1] element type name
  ends in `PointerEvent`, and if still ambiguous it installs every candidate. A miss now logs
  `ERROR` with the assembly count and candidate count instead of `WARN`. Switch unchanged:
  `agenttouchfix.windowrelease.off` (default on).

## 1.31.1 change summary

- Single-point root fix for RimWorld's own input bridge (`WindowBridgeReleasePatch.cs`): the bridge's
  `OnButton(window, in PointerEvent, bool pressed)` guards every release behind
  `IsGamePointer(e)`, so once the primary pointer switches the old pointer's release is dropped
  and `InputState.buttonDown[]` stays true until restart. The prefix now only intercepts the
  non-game-pointer release (`pressed == false && !IsGamePointer(e)`) and feeds it straight into
  `InputSystem.QueueMouseButton((int)e.Button, false, _position)`, returning `false`
  (skip the native drop). Presses and game-pointer releases still return `true` (native handles
  them). Reflection-only, fail soft, one `Refl.Warn` on failure. Switch
  `agenttouchfix.windowrelease.off` (default on).
- Removed the pointer-count compensation (`PointerReleasePatch.cs`) and the barrier
  break->continue transpiler (`BarrierContinuePatch.cs`): the root fix above makes both redundant.
- Diagnostic trace (`TracePatch.cs`) is now **default off**; `agenttouchfix.trace.on` enables it
  (the old `agenttouchfix.trace.off` switch is no longer read).
- `ToolEndReset` and `TwoFingerReset` stay default off; `SecondDownIdle` and `UpSecondUp` stay
  default on; `ClearDragBox` is only reached from the reset paths (no timers added).

## 1.30.8 change summary

- Diagnostic trace (`TracePatch.cs`, default on, `agenttouchfix.trace.off` to disable): a
  reflection-only, fail-soft per-frame logger that answers "which layer is stuck" in one line.
  Hangs on the same targets as the guard (`MobileTouchInput.Process` postfix,
  `TouchGestureEngine.Advance` postfix) and counts signals from `MobileTouchInput.Enqueue`.
  Emits `WTIO trace:` lines on a state change, a `draw`/`drag` change, every 120 frames, or on a
  `GetMouseButtonDown(0)` edge (max 3/s), capped at 400 lines (`WTIO trace: capped`).
  UnityEngine.Input is resolved at runtime (`Type.GetType("UnityEngine.Input, UnityEngine")`
  then an assembly scan) so there is still no compile-time UnityEngine reference.
  Fields: `state ptr mb mbDown mbEdge mouse draw block drag dragStart tool win sig uin uilm`.
- `uin` = UnityEngine.Input assembly full name; `uilm` = whether `GetMouseButton(int)` has an IL
  method body (`yes` = managed, Harmony-patchable; `no` = native icall, C# cannot fix).
  `mbEdge` = per-second count of `GetMouseButtonDown(0)==true` (30/60 per second means the host
  re-injects a down every frame). `dragStart` = `Selector.dragBox.start` (constant = pointer
  drift; changing every frame = host re-anchors).

## 1.30.6 change summary

- Fix 1 (tool end swallowed by the blocked branch): `ColdStartGestureGuard` now records a
  `ToolEnd`/`ToolCancel` in `Enqueue_Prefix` and, in `Process_Postfix`, forces the finish the
  `blockedTool` branch of `MobileTouchInput.Process` swallowed - `EndOrCancelToolbar()`
  (`End()` while the toolbar tool is still Active, else `Cancel()`), `drawingTool=false`,
  `blockedTool=false` and `ClearDragBox()`. Gated by the existing `WTIO_Settings_ToolEndReset`
  switch (default on); first trigger logs `WTIO reset: tool end forced (blocked swallow)`.
- Fix 2 (two-finger double timeout架空ed by `lastMove`): `ResetStuckTwoFinger` gains a
  frame-count trigger - `Advance_Postfix` counts consecutive `Two`/`Resume` frames into `_twoFrames`
  (a `SecondUp` leaves that state and resets it); `_twoFrames >= 120` forces `Idle` (also clearing
  `twoAt`/`lastMove`/`twoX`/`twoY`/`twoPan`/`twoMoved`). The existing time gate is kept, the two
  triggers are OR-ed.
- Fix 3 (drag box only cleared on map switch): `ClearDragBox()` is now also called from
  `WatchdogToolState` and `ResetStuckToolOnRelease`, so a stuck `Selector.dragBox.active` is cleared
  on every reset path, not just on a new `MapInterface`.

## 1.30.5 change summary

- Removed `EdgeScrollFix.TouchEdgeScroll_Prefix` (Fix 3): the native PortUI Harmony prefix on
  `Prefs.EdgeScreenScroll` (`LegacyMobileControls.TouchEdgeScroll`, LegacyMobileControls.cs:406-411)
  already forces the getter false in touch mode, installed via the `UiInstallStages` "controls"
  stage and NOT gated by `Bootstrap.External`, so it stays active while this mod is loaded. Our
  secondary prefix could never bind (by-name binding on a `void` single-ref method) and would only
  break the native semantics. Deleted — native covers it. See docs/CLEANUP-062.md.
- Fix B (device symptom): a `ToolEnd` that lands in the UI strip is swallowed by the
  `blockedTool` branch of `MobileTouchInput.Process`, which clears `blockedTool` and continues
  without ever resetting `drawingTool`; the routing layer then keeps synthesising a held left
  button and `Selector.dragBox` recomputes from its fixed anchor every frame, spreading upward.
  Added `ColdStartGestureGuard.ResetStuckToolOnRelease()` (Postfix on `MobileTouchInput.Process`),
  gated by the new `WTIO_Settings_ToolEndReset` switch (default on) / `agenttouchfix.toolendreset`
  file. It clears the stuck `drawingTool`/`blockedTool`/`ready` state and cancels the toolbar only
  when no finger is down (`NoFingersActive()`), so a live drag is never cut short and no map command
  is dispatched (the UI barrier is preserved). Counter-example reasoning is in the method's XML doc.
- Fix B2 (phantom pinch): `Ports1de.TouchGestureEngine.state` gets stuck in `Two`/`Resume` when a
  synthetic bottom-down has no paired up (`SecondDown` sets `Two` + `twoAt`; only `SecondUp`
  resets, and `Advance` has no timeout for `Two`/`Resume`), so a single finger is treated as the
  second finger (vertical = zoom) and the no-finger watchdog is blocked because `touchCount` never
  reaches 0. Added `ColdStartGestureGuard.ResetStuckTwoFinger()` (Postfix on `TouchGestureEngine.Advance`),
  gated by the new `WTIO_Settings_TwoFingerReset` switch (default on) / `agenttouchfix.twofingerreset`
  file. It forces the engine back to `Idle` and clears the `two*` fields only when the engine is in
  `Two`/`Resume` AND both `time-twoAt` and `time-lastMove` exceed the threshold (1500 ms), so a live
  moving pinch is never cut. Accepted tradeoff (noted in the method's XML doc): a genuine two-finger
  hold longer than the threshold is reset.

## 1.30.4 change summary

- Fix A (build/runtime): `EdgeScrollFix.TouchEdgeScroll_Prefix` no longer declares a `__result`
  parameter. `PortUI.LegacyMobileControls.TouchEdgeScroll` returns `void`, so Harmony 2.x treats a
  prefix parameter literally named `__result` as the result of a value-returning method and throws
  "A void operation has no result" at patch time (`failed=1`). The parameter is now a plain
  `ref bool result` that binds positionally to the native `ref bool` argument; the prefix still
  returns `false` to skip PortUI's forced-false, keeping `EdgeScreenScroll` toggleable.
- Fix B (device symptom): a `ToolEnd` that lands in the UI strip is swallowed by the
  `blockedTool` branch of `MobileTouchInput.Process`, which clears `blockedTool` and continues
  without ever resetting `drawingTool`; the routing layer then keeps synthesising a held left
  button and `Selector.dragBox` recomputes from its fixed anchor every frame, spreading upward.
  Added `ColdStartGestureGuard.ResetStuckToolOnRelease()` (Postfix on `MobileTouchInput.Process`),
  gated by the new `WTIO_Settings_ToolEndReset` switch (default on) / `agenttouchfix.toolendreset`
  file. It clears the stuck `drawingTool`/`blockedTool`/`ready` state and cancels the toolbar only
  when no finger is down (`NoFingersActive()`), so a live drag is never cut short and no map command
  is dispatched (the UI barrier is preserved). Counter-example reasoning is in the method's XML doc.
- Fix B2 (phantom pinch): `Ports1de.TouchGestureEngine.state` gets stuck in `Two`/`Resume` when a
  synthetic bottom-down has no paired up (`SecondDown` sets `Two` + `twoAt`; only `SecondUp`
  resets, and `Advance` has no timeout for `Two`/`Resume`), so a single finger is treated as the
  second finger (vertical = zoom) and the no-finger watchdog is blocked because `touchCount` never
  reaches 0. Added `ColdStartGestureGuard.ResetStuckTwoFinger()` (Postfix on `TouchGestureEngine.Advance`),
  gated by the new `WTIO_Settings_TwoFingerReset` switch (default on) / `agenttouchfix.twofingerreset`
  file. It forces the engine back to `Idle` and clears the `two*` fields only when the engine is in
  `Two`/`Resume` AND both `time-twoAt` and `time-lastMove` exceed the threshold (1500 ms), so a live
  moving pinch is never cut. Accepted tradeoff (noted in the method's XML doc): a genuine two-finger
  hold longer than the threshold is reset.

## 1.30.2 change summary

1.30.2 reverts the accidental removal of the checkbox snap-back fix (`ToggleFixPatches`)
from 1.30.0. The cleanup assumed native `MobileToggles.Tap` was an active, ungated
equivalent, but it is gated: `PortUI.decompiled.cs:14460` (`MobileToggles.Tap`) and
`:16623` (`Contact.Accept`) both early-return when `Bootstrap.External || !TouchMode`,
so once WTIO loads (`External = true`) the native chain is a no-op. Restored:
`ToggleFixPatches.cs`, the `AgentTouchFixMod` `Bind()`/`StartupBlocked`/`TogglePrefix()`
/`ToggleInvisibleDraggable` registration, the `checkboxFixEnabled` setting, and the
`WTIO_Settings_Checkbox` key in all three languages. Device regression check: a phantom
checkbox or needing two taps to toggle means the fix regressed.

## 1.30.1 change summary

1.30.1 fixes the two 0.0.62-specific breakages that made the 1.30.0 build fail/skip on real devices:
- `MobileTouchProcess_Transpiler` now matches the absorbing-window `Enumerable.Any` by the
  predicate delegate's element type (`Verse.Window`) instead of call position, so the second
  `Enumerable.Any` (`SelectedPawns.Any(p => p.Drafted ...)`) is left untouched; a miss now
  `Refl.Warn`s and returns the original instructions instead of throwing (`failed=1` root cause).
- The two `ColdStartGestureGuard` patches resolve `Ports1de.TouchGestureEngine` (was the wrong
  `PortUI.TouchGestureEngine` namespace), so the `Advance`/`Move` patches no longer register as
  `skipped`.
- Cleaned legacy wording from the three-language settings footer and docs; three-language
  key sets are identical.


Removed patches that native 0.0.62 already handles, so the mod only keeps what the
game still needs:
- Checkbox / toggle snap-back fix (`ToggleFixPatches` + `ToggleFixLogic`) removed in
  1.30.0 (native `MobileToggles.Tap` was assumed to be an ungated equivalent), then
  **reverted in 1.30.2** because `:14460`/`:16623` show the native chain is gated by
  `Bootstrap.External` and is a no-op once WTIO loads.
- `EdgeScrollFix` Fix 1 (pickerBounds staleness) removed: native resets
  `pickerBounds` every repaint frame (`PortUI.decompiled.cs:10751`), so the mod's
  clearing was redundant. Fix 2 (nativeTarget stale IsTargeting) is **kept**
  (`Enqueue_Prefix`, registered in `AgentTouchFixMod.cs`): `nativeTarget` is only
  recomputed inside repaint-gated `Process` (`:14641`), while `Enqueue` runs
  outside `Process`; on the frame targeting exits, `Enqueue` reads a stale value
  and drops the whole touch (Begin/Move/End). Fix 3 (EdgeScreenScroll forced-false)
  is kept because native still forces the getter to false (`:10667`).
- The `checkboxFixEnabled` setting and `WTIO_Settings_Checkbox` key were dropped in
  1.30.0 and **restored in 1.30.2** (all three languages).

## 1.29.0 change summary

0.0.62-focused release: added the cold-start / stuck-gesture guard plus the
experimental pinch zoom guard, and removed the legacy compatibility chain.

## CI gates (current, as of 2026-12-22)

- `build-mod` (`.github/workflows/ci.yml`): auto gate on push to `mod/**`, `ci/**`, `host/**`, or any `.github/workflows/**` file. Fetches the 0.0.62 runtime DLLs, builds the mod, stages the packaged layout, rejects vanilla/game assemblies staged into the mod, zips the artifact, and uploads it.
- `host` (`.github/workflows/ci.yml`, job `host`, needs `build-mod`): reuses the packaged DLL and runtime cache for metadata checks and [managed pointer replay](host/README.md). Exit code: 0 pass / 1 assertion failed / 2 harness could not run.
- `Analyze` (`.github/workflows/analyze.yml`): manual dispatch, or push to `main` that touches `ci/analyze.sh`, `ci/fetch-dlls.sh`, or the workflow file itself. Pulls both 0.0.58 and 0.0.62 DLL sets, decompiles with `ilspycmd`, diffs, and uploads `decompile-058`, `decompile-062`, and `diff-058-062.txt`. By default it decompiles the touch-related DLLs only and skips the 15 MB `Assembly-CSharp.dll`; dispatch with `full=true` to include it. This is not a blocking build gate. ILSpy against `Waylith.dll` returning rc=70 is tolerated when decompiled output is present; a non-empty `.cs` set is still required.

Each uploaded `decompile-*` artifact also contains a `types/` subdirectory per assembly with one pre-split `.cs` file per type, produced by `ci/split_types.sh`, so downstream readers can open a single type without grepping large files.

Not wired into CI — do not claim these run:

- `contract-0047`, `unit-tests`, and `build-devtools`: their scripts/directories are not tracked in this repo or are not connected to CI.

## Headless verification (placeholder)

`.github/workflows/headless.yml` is manual-dispatch-only and is a no-op placeholder. It does not run a real gate today because its CI harness is not tracked in the repo (`ci/report.py`, `ci/deps/SHA256SUMS`, and `game/`). To turn this into a real gate, commit those files first. The old headless narrative (real managed host, no-op shims, stock CoreCLR limitation) is superseded; device behavior remains unverified.

## Verification snapshot (2026-12-22)

- `build-mod`: success (2026-12-22).
- `Analyze`: success (2026-12-22).
- `host`: success (2026-12-22), `RESULT: PASS` — assert1 draw calls=1, assert2 phase-guards=2, assert3 callers=10/sites=13, selftest PASS.

## Final acceptance still required

Before marking a release ready, run on a real Android device and record:

- exact APK/mod artifact SHA-256, source commit, device model/Android/ABI, and active mod order;
- base game, mod-only, diagnostic-only, mod+diagnostic, and production mod-set cold starts;
- native two-finger gesture behavior, tooltip hold/release, exact selection, developer-tool touch, touch-UI hit testing, Architect/Animals and bottom-bar/gizmo buttons, finger-anchored blueprint/stuff/zone/fold-out menus without instant distance-close or click-through, native material-menu transitions, checkbox interaction, IME, and focus-loss behavior;
- after enabling the settings switch or creating `agenttouchfix.diag`, `agenttouchfix.log` must contain `TouchSignal observed: <Name>` lines for the signals exercised, proving the external `MobileTouchInput.Enqueue` bridge is actually live on the device;
- native crash/tombstone/logcat absence and an explicit negative control showing the gate can fail.

Until that evidence exists, the device boundary remains **unverified**.
