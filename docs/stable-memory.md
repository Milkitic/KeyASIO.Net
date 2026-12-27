# osu!stable 状态读取与离线回归

从仓库根目录运行。日常回归只需要项目的 .NET SDK 和依赖。测试不打开游戏、不读本机谱面，也不等待真实时间。

```sh
dotnet test tests/KeyAsio.UnitTests --filter "FullyQualifiedName~Stable"
dotnet run --project tests/MemoryReadingTest -- --replay tests/KeyAsio.UnitTests/Stable/selection-retry.jsonl
dotnet run --project tests/MemoryReadingTest -- --events tests/KeyAsio.UnitTests/Stable/preview-miss.jsonl
```

如果本机调试进程占用了输出文件，可在 `dotnet test` 后加 `-p:BaseOutputPath=bin/StableChecks/`。

## 从哪一层定位问题

| 要核对的行为 | 可执行的检查 |
| --- | --- |
| 游戏自身有哪些模式、谁先写入 | 可选的 `--verify-stable` 读本机程序集，核对下表中的 IL 位置 |
| 读到的数值、指针和字符串是否正确 | [StableMemoryReaderTests](../tests/KeyAsio.UnitTests/Stable/StableMemoryReaderTests.cs) 用独立构造的 32 位内存布局跑真实的 `MemoryProfile`、`MemoryContext` 和 `StableMemoryReader` |
| 一次采样最终产生什么事件 | [StableReplayTests](../tests/KeyAsio.UnitTests/Stable/StableReplayTests.cs) 经过 `MemoryReadObject.Apply`、stable 数据源和协调器，检查回调当时的谱面、分数、连击和时钟 |
| 回放输入、谱面物件和结算信息能否正确对应 | [StableOsrTests](../tests/KeyAsio.UnitTests/Stable/StableOsrTests.cs) 用合成的二进制回放和临时谱面检查完整导入、时间换算、按键变化、MD5 不匹配和缺失字段 |
| 进入状态后是否加载谱面、清空音效 | [MusicStateTests](../tests/KeyAsio.UnitTests/Music/MusicStateTests.cs) 使用临时谱面、真实状态机和模拟音频设备 |

例如 [示例轨迹](../tests/KeyAsio.UnitTests/Stable/selection-retry.jsonl) 的第 52 ms 前后读到 5 和 2，整次采样丢弃。第 54 ms 已是游玩但文件名缺失，等待完整谱面。第 56 ms 用新谱面和负时间开局。第 1120 ms 在同一模式中回退，无需伪造一次选曲。时间点都是为测试构造的，不能据此推出游戏一定在几毫秒后写入字段。

从旧录制截取的 [19 帧回归用例](../tests/KeyAsio.UnitTests/Stable/preview-miss.jsonl) 保留了两个问题。第 9783 ms 切到 Play 后仍读到试听时间 124342，接着读到 0、124464、0，直到第 11747 ms 才出现 -40。第 77837 ms 读到 Miss 时连击仍是 230，第 77871 ms 的旧版普通采样才读到 0。两次观测相差 34 ms，无法据此推断游戏晚了 34 ms 写入。测试还会独立改变快慢轮询的相位和文件名可读的时机，检查 300 种开局组合。

## 不开游戏，用已有回放复现输入

准备同一次游玩的 stable `.osr` 和对应版本的 `.osu`，输出路径须为新文件。只读取回放和谱面文本，不读取音频、图片或皮肤。

```sh
dotnet run --project tests/MemoryReadingTest -- --from-osr play.osr map.osu offline.stable.jsonl
dotnet run --project tests/MemoryReadingTest -- --events offline.stable.jsonl
dotnet run --project tests/MemoryReadingTest -- --replay offline.stable.jsonl
```

- `--from-osr` 用回放头的 MD5 验证谱面版本。导入器保留每一帧的游戏时间、原始 X/Y 和按键位。同一毫秒内按下又松开、补写前一毫秒的帧都按原顺序保留。跳过标记参与时间累加，不计入输入。随机种子单独排除。
- `--events` 输出按键变化、物件开始、判定统计变化等事件。标准模式的 X/Y 是游戏坐标，K1/K2 自带的鼠标位只计一次。mania 用 X 表示按键列的位图。连续移动的每一帧都保存在 JSONL 的 `input.frames` 里。输入时间来自游戏回放，无法由此得知物理设备的精确触发时间。
- `--replay` 逐次打印采样结果和同步层的预测时间。导入时模拟选曲、游玩、结算和断开，按 DT/NC/HT 换算经过时间。这些模拟状态不能证明一局实际如何开始或结束。
- `objectStarts` 是原谱面的物件起点，不推演转换谱、Mods 改位、滑条子判定或逐物件命中。`replayHeader` 只含最终分数、最大连击和判定汇总。`replayLife` 是回放生命曲线。导入器不会把结算数值填入实时分数、连击或判定。测试特定断连时机时直接构造 `play`、`statistics` 和 `hitErrors`，或使用已有采样。

## 已核对的客户端行为

```sh
dotnet run --project tests/MemoryReadingTest -- --verify-stable "X:/Games/osu!/osu!.exe"
```

将参数替换为本机文件路径。工具用 dnlib 静态读取元数据和 IL，不加载执行目标。基线模块 MVID 为 `97050900-6c34-40e9-605d-a12f782578c1`。下表使用十六进制 MethodDef RID 和 IL 偏移。字段编号只在这一版模块中有意义。

| 位置 | 静态证据 | 对读取端的意义 |
| --- | --- | --- |
| `osu.OsuModes`、`3BAF +0091` | 0 至 23 共 24 个值。当前模式初始化为 10，即客户端的 Unknown | 项目沿用 `GameStartup=10`，与本地的 `Unknown`、`NotRunning` 哨兵区分 |
| `3BF6 +0063…0072`、`+024E…0255` | 当前模式存入上一模式，待切换模式写入当前模式，然后按当前模式分支 | 一次读到 2 不能证明播放器已初始化完毕 |
| `3BF6 +0350`、`+0564`，`13E2 +0001…0006`、`+03CC` | 普通 Play 分支构造播放器，之后才调用虚方法。对应重写从全局对象取谱面引用，后续路径还访问 Mods | 不把旧选曲的残留字段当成新局数据 |
| `3BF6 +0396…0398`、`+04CB` | 选曲分支可改写当前模式为 19。19 是 BeatmapImport，有独立构造路径 | stable 导入不启动游玩。lazer 插件另用 19 表示 PlayerLoader |
| `3BF6 +0041…0051` | 7、14、17、18 共用一处跳过清理调用的分支，枚举分别表示四种结算 | KeyAsio 统一路由到结算处理 |
| `140E +002E…004B`、`1400 +0015`、`13E2 +0540…0549` | 存在两条重新请求 Play 的路径，其中一条调用计数更新。上个模式非 Play 时有重置计数的分支 | 重试未必经过其他模式。`Retries` 作为诊断字段，不能独立证明发生了重试 |
| `1414 +0207…0208`、`3176 +03BC/+03C8` | 时间字段有取负写入和不同的更新分支 | 保留有符号时间。负值本身不表示读失败 |
| `1446 +00B3…00D8`、`+00E8…0117`、`+01C3…01CE` | 可以补写时间减一的帧。mania 写按键列，其他模式读取 X/Y。满足条件时追加到分数对象的回放列表 | 保留输入帧顺序，单独存放游戏时间和读取时间 |
| `45EF`、`45F2`、`13F6 +01BD…01FC` | 帧构造器及按键掩码，跳过时插入两个坐标为 (256, -500) 的标记 | 读取时校验派生按键标志，分析时排除跳过标记 |
| `143E +002D…0042` | 误差值写入另一个整数列表 | 没有输入时不能仅凭误差反推按键或光标位置 |
| `1113 +11CE…11EA` | 先用 Math.Max 写入 Int32 最大连击，随后转换为 UInt16 写当前连击 | 最大连击读取 4 字节。当前连击和六项判定计数读取无符号 2 字节 |

校验器还按这一版 x86 桌面 CLR 的字段分组规则，从模块元数据计算分数和回放帧两个类的字段偏移，与实际生效的内存配置对照。分数对象中的回放和误差列表分别位于 `+0x34`、`+0x38`，帧的 X、Y、按键、时间分别位于 `+4`、`+8`、`+0xC`、`+0x10`。这个模型只覆盖上表中的版本和类型。若有更新过的配置文件放在工具输出目录，它优先于程序集内置规则。

[校验工具](../tests/MemoryReadingTest/StableContract.cs) 对版本不符、模式表变化或关键指令不符返回非零退出码。更换基线前重新核对写入路径，并补充对应的离线用例。仓库中不存放游戏文件、反编译源码或内存转储。

## KeyAsio 的采样和判定规则

- 每次采样重新解析动态指针，前后读两次模式。读失败、读不满或前后模式冲突时，不把无效值当作零。两次模式不同或缺失时整帧无效。前后相同仍无法排除两次读取之间发生了完整往返。
- 默认每 2 ms 采样时钟、分数、连击、判定统计和误差。每 50 ms 读取谱面、Mods、用户名等普通字段。模式改变或游玩时原始时间回退超过 100 ms 会提前读普通字段。100 ms 是应用策略，无法单凭回退区分重试和回放跳转。
- 从有正时间的试听界面进入 Play 时允许先加载谱面，暂缓预测时钟和音效处理。读到负时间、已有得分或判定、或两次有效的正时间向前推进时解除等待。首个正时间须低于原试听时间或已有连击字段或统计字段。这是同步层的保护策略，原始读数完整保留。
- 进入 Play 要求该次读到完整路径和时间。等待期间输出本地 `Unknown`，下次采样重试。持续游玩时短读保留上一有效值，计数为零则按零处理。整帧提交之后才发布一次变更。相同状态下切换谱面会重新进入游玩。
- 跨状态或换谱面时重置时间锚点。第一帧忽略前一段时间线的时间值。退出游玩清除回放标志、分数、连击、统计和误差游标。断开时清空玩家、Mods、谱面和时间。
- [虚拟时钟](../tests/MemoryReadingTest/StableTrace.cs) 在每次采样时求一次预测时间。它不模拟操作系统的线程调度、音频硬件和每一次独立的音频回调。

## 把一次现场问题变成用例

只有缺少输入证据时才需要录制。用默认 Debug 构建，指定一个尚不存在的文件。按 Ctrl+C 正常结束并写完队列。录制默认采用 50 ms 和 2 ms 间隔。写入队列满时会报错，不会静默丢帧。

```sh
dotnet run --project tests/MemoryReadingTest -- --record local.stable.jsonl
dotnet run --project tests/MemoryReadingTest -- --record share.stable.jsonl --redact
dotnet run --project tests/MemoryReadingTest -- --events local.stable.jsonl map.osu
dotnet run --project tests/MemoryReadingTest -- --replay local.stable.jsonl
```

每行一条 JSON，记录状态判断前读到的字段。默认保留 Songs 根目录、谱面文件夹、文件名、MD5 和难度，游戏用户名始终使用别名。绝对路径可能包含系统用户名。分享时可在录制时加 `--redact` 替换路径和文件名并去掉 MD5，输入、难度、进程 ID、时序和成绩仍会保留。旧文件中被替换的名字和未记录的输入无法复原。

`--events` 可省略最后的谱面参数。显式指定时会校验 MD5，再列出物件时间。工具不会根据录制文件中的路径自动打开本机文件。

```jsonl
{"atMs":0,"processId":1,"rawStatus":2,"audioTime":-100,"general":{"statusAfter":2,"songsDirectory":"Songs","folderName":"Set1","osuFileName":"A.osu","mods":64,"gameMode":0},"play":{"score":0,"combo":0}}
{"atMs":2,"processId":1,"rawStatus":2,"audioTime":-97,"input":{"firstIndex":0,"frames":[{"time":-98,"x":20,"y":10,"buttons":5}]}}
{"atMs":4,"processId":0}
```

- `atMs` 是非递减的采样时间，`audioTime` 是可回退的游戏时间。`processId=0` 表示断开。
- 首次连接和模式变化应提供 `general`。其中 `statusAfter` 是第二次模式读取值。普通计时帧省略 `general` 表示前后模式一致。缺失的可选字段表示未读到，和显式的 0、false、空字符串有区别。
- `hitErrors.index` 是读完后的游标，`values` 只含本次新增的误差。截取轨迹时从具有完整上下文的普通帧开始，保留触发问题前的时钟和游标。
- `play` 存放快采样分数、连击和可选的最大连击、血量。旧文件的 `general.score` 等字段仍可回放。内存中的 `play.health` 和回放的 `replayLife` 保留各自单位。判定统计、误差、连击、输入是独立观测，不能强制一一配对。
- 仅录制工具尝试读取回放列表。根据相邻字段和 x86 布局推定 `ComboBase+0x34` 是回放列表，`+0x38` 是误差列表。每轮读取最多 128 个新增帧，检查容量、列表前后是否一致及六个按键标志。缺失、短读或不一致时不推进输入游标。没有有效输入时 `--events` 会明确提示。
- 将最短轨迹放到 `tests/KeyAsio.UnitTests/Stable/` 下，用 `StableTrace.Read` 和 `StableReplay.Step` 断言出错帧与恢复帧。若怀疑是内存布局或短读，直接在模拟内存上修改字节或注入读取中断。

静态检查无法验证运行时 JIT 特征码与各字段的对应关系。模拟内存测试替换了特征搜索结果和系统读操作。只有核对真实地址、特定版本字段对应关系或实际调度时才需要实机验证。
