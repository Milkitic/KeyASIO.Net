# osu!stable 状态读取与离线回归

从仓库根目录运行。日常回归只需要项目的 .NET SDK 和依赖。测试不打开游戏、不读本机谱面，也不等待真实时间。

```sh
dotnet test tests/KeyAsio.UnitTests --filter "FullyQualifiedName~Stable"
dotnet run --project tests/MemoryReadingTest -- --replay tests/KeyAsio.UnitTests/Stable/selection-retry.jsonl
```

如果本机调试进程占用了输出文件，可在 `dotnet test` 后加 `-p:BaseOutputPath=bin/StableChecks/`。

## 从哪一层定位问题

| 要核对的行为 | 可执行的检查 |
| --- | --- |
| 游戏自身有哪些模式、谁先写入 | 可选的 `--verify-stable` 读本机程序集，核对下表中的 IL 位置 |
| 读到的数值、指针和字符串是否正确 | [StableMemoryReaderTests](../tests/KeyAsio.UnitTests/Stable/StableMemoryReaderTests.cs) 用独立构造的 32 位内存布局跑真实的 `MemoryProfile`、`MemoryContext` 和 `StableMemoryReader` |
| 一次采样最终产生什么事件 | [StableReplayTests](../tests/KeyAsio.UnitTests/Stable/StableReplayTests.cs) 经过 `MemoryReadObject.Apply`、stable 数据源和协调器，检查回调当时的谱面、分数、连击和时钟 |
| 进入状态后是否加载谱面、清空音效 | [MusicStateTests](../tests/KeyAsio.UnitTests/Music/MusicStateTests.cs) 使用临时谱面、真实状态机和模拟音频设备 |

例如 [示例轨迹](../tests/KeyAsio.UnitTests/Stable/selection-retry.jsonl) 的第 52 ms 前后读到 5 和 2，整次采样丢弃。第 54 ms 已是游玩但文件名缺失，等待完整谱面。第 56 ms 用新谱面和负时间开局。第 1120 ms 在同一模式中回退，无需伪造一次选曲。时间点都是为测试构造的，不能据此推出游戏一定在几毫秒后写入字段。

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

[校验工具](../tests/MemoryReadingTest/StableContract.cs) 对版本不符、模式表变化或关键指令不符返回非零退出码。更换基线前重新核对写入路径，并补充对应的离线用例。仓库中不存放游戏文件、反编译源码或内存转储。

## KeyAsio 的采样和判定规则

- 每次采样重新解析动态指针，前后读两次模式。读失败、读不满或前后模式冲突时，不把无效值当作零。两次模式不同或缺失时整帧无效。前后相同仍无法排除两次读取之间发生了完整往返。
- 默认 2 ms 采样时钟，50 ms 采样普通字段。模式改变或游玩时原始时间回退超过 100 ms 会提前读普通字段。100 ms 是应用策略，无法单凭回退区分重试和回放跳转。
- 进入 Play 要求该次读到完整路径和时间。等待期间输出本地 `Unknown`，下次采样重试。持续游玩时短读保留上一有效值，计数为零则按零处理。整帧提交之后才发布一次变更。相同状态下切换谱面会重新进入游玩。
- 跨状态或换谱面时重置时间锚点。第一帧忽略前一段时间线的时间值。退出游玩清除回放标志、分数、连击、统计和误差游标。断开时清空玩家、Mods、谱面和时间。
- [虚拟时钟](../tests/MemoryReadingTest/StableTrace.cs) 在每次采样时求一次预测时间。它不模拟操作系统的线程调度、音频硬件和每一次独立的音频回调。

## 把一次现场问题变成用例

只有缺少输入证据时才需要录制。用默认 Debug 构建，指定一个尚不存在的文件。按 Ctrl+C 正常结束并写完队列。录制默认采用 50 ms 和 2 ms 间隔。写入队列满时会报错，不会静默丢帧。

```sh
dotnet run --project tests/MemoryReadingTest -- --record local.stable.jsonl
dotnet run --project tests/MemoryReadingTest -- --replay local.stable.jsonl
```

每行一条 JSON。录制时用稳定别名替换用户名、歌曲根目录、谱面目录和文件名，保留进程 ID、时序、分数及判定数据。分享前仍应检查内容。输入是解析后的字段，位于状态判断之前，不含原始进程字节。

```jsonl
{"atMs":0,"processId":1,"rawStatus":2,"audioTime":-100,"general":{"statusAfter":2,"songsDirectory":"Songs","folderName":"Set1","osuFileName":"A.osu","mods":64,"combo":0}}
{"atMs":2,"processId":1,"rawStatus":2,"audioTime":-97}
{"atMs":4,"processId":0}
```

- `atMs` 是非递减的采样时间，`audioTime` 是可回退的游戏时间。`processId=0` 表示断开。
- 首次连接和模式变化应提供 `general`。其中 `statusAfter` 是第二次模式读取值。普通计时帧省略 `general` 表示前后模式一致。缺失的可选字段表示未读到，和显式的 0、false、空字符串有区别。
- `hitErrors.index` 是读完后的游标，`values` 只含本次新增的误差。截取轨迹时从具有完整上下文的普通帧开始，保留触发问题前的时钟和游标。
- 将最短轨迹放到 `tests/KeyAsio.UnitTests/Stable/` 下，用 `StableTrace.Read` 和 `StableReplay.Step` 断言出错帧与恢复帧。若怀疑是内存布局或短读，直接在模拟内存上修改字节或注入读取中断。

静态检查无法验证运行时 JIT 特征码与各字段的对应关系。模拟内存测试替换了特征搜索结果和系统读操作。只有核对真实地址、特定版本字段对应关系或实际调度时才需要实机验证。
