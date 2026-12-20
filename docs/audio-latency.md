# 音频低延迟路径

项目的 WASAPI 播放链路使用 NAudio 3.4.0 的 `WasapiPlayerBuilder`。设备创建时启用事件同步、MMCSS `Pro Audio` 线程优先级和 `GameMedia` 音频类别。

## 设置含义

- **使用最小缓冲区**。ASIO 使用驱动声明的最小合法帧数。WASAPI 独占模式读取设备报告的最小周期。WASAPI 共享模式请求 NAudio 的 `IAudioClient3` 最小引擎周期。
- **WASAPI 原始模式**。请求 `IAudioClient2` raw stream，跳过可选的系统音效处理。设备拒绝时，程序用同样的设备和缓冲设置重试普通模式，并在仪表盘标记回退。
- **共享模式采样率**。启用最小缓冲时，如果设备混音采样率与用户设置不同，音频图会切换到设备混音采样率。这样能满足 `IAudioClient3` 不做采样率转换的约束。关闭最小缓冲时保留原有采样率行为。
- **目标延迟**。关闭最小缓冲时仍按原设置传给 NAudio。共享模式目标为 0 ms 也会走最小周期尝试，无法使用时回退到安全的 10 ms 请求值。

仪表盘显示 NAudio 协商后的 WASAPI 平均延迟、`IAudioClient3` 是否生效和 RAW 是否回退。ASIO 显示驱动实际输出延迟与当前帧缓冲。

启动播放前，音频引擎会根据 NAudio 协商出的平均延迟或 ASIO 实际帧数，提前准备自研混音器的工作缓冲区。这样首个实时回调不会因为扩容而触发托管数组分配，稳定运行阶段仍复用同一块缓冲区。

## 设备验证

低延迟取决于声卡驱动、Windows 音频引擎和系统负载。项目不能用缓冲帧数推断扬声器端到端延迟。应在物理设备上测量爆音、丢帧、启动停止和长时间运行。

本机默认输出设备的检查结果如下。

- 混音格式是 44.1 kHz，IAudioClient3 可用
- 共享模式最小引擎周期是 441 帧，也就是约 10 ms
- 共享模式在 48 kHz 请求下启用最小缓冲时，音频图自动使用 44.1 kHz
- 当前设备拒绝 RAW，程序成功回退普通模式
- 这些数据不代表所有声卡，也不替代物理端到端测量

相关官方接口说明见 [NAudio WasapiPlayer 文档](https://github.com/naudio/NAudio/blob/v3.4.0/Docs/WasapiPlayer.md) 和 [NAudio 3 迁移指引](https://github.com/naudio/NAudio/blob/v3.4.0/Docs/MigratingFromNAudio2.md)。
