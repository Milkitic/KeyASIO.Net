# 音频低延迟路径

项目的 WASAPI 播放链路使用 NAudio 3.4.0 的 `WasapiPlayerBuilder`。设备创建时启用事件同步、MMCSS `Pro Audio` 线程优先级和 `GameMedia` 音频类别。

## 设置含义

- **使用最小缓冲区**。ASIO 在设置采样率后读取驱动允许的最小帧数，驱动重置时重新读取。WASAPI 独占模式读取设备报告的最小周期。WASAPI 共享模式请求 NAudio 的 `IAudioClient3` 最小引擎周期。
- **WASAPI 原始模式**。请求 `IAudioClient2` raw stream，跳过可选的系统音效处理。设备拒绝 RAW 或缺少 `IAudioClient2` 时，程序保留设备和缓冲设置，用新的客户端重试普通模式，并在仪表盘标记回退。
- **共享模式采样率**。启用最小缓冲区或将目标延迟设为 0 ms 时，程序尝试自动匹配 Windows 混音采样率。低延迟生效后，设置页显示实际采样率。回退到普通共享模式时，可重新手动选择采样率。用户保存的采样率始终用于设置恢复和设备回滚。
- **目标延迟**。关闭最小缓冲时仍按原设置传给 NAudio。共享模式目标为 0 ms 也会走最小周期尝试，无法使用时回退到安全的 10 ms 请求值。

仪表盘显示 NAudio 协商后的 WASAPI 平均延迟、`IAudioClient3` 是否生效和 RAW 是否回退。ASIO 显示驱动实际输出延迟与当前帧缓冲。

音乐、皮肤音效、打击音和循环音按引擎实际采样率解码。相同文件只有在目标采样率相同时才会复用已解码的 PCM。切换设备后，旧的后台任务无法覆盖新设备的音效映射。

启动播放前，音频引擎会根据 NAudio 协商出的平均延迟或 ASIO 实际帧数，提前准备混音器的工作缓冲区。ASIO 驱动重置或更改缓冲大小时，引擎会在重新初始化后、恢复播放前按新帧数检查并扩容。

## 设备验证

低延迟取决于声卡驱动、Windows 音频引擎和系统负载。项目不能用缓冲帧数推断扬声器端到端延迟。应在物理设备上测量爆音、丢帧、启动停止和长时间运行。

本机默认输出设备的检查结果如下。

- 混音格式是 44.1 kHz，IAudioClient3 可用
- 共享模式最小引擎周期是 441 帧，也就是约 10 ms
- 共享模式在 48 kHz 请求下启用最小缓冲时，音频图自动使用 44.1 kHz
- 本次共享模式检查中，默认设备接受了 RAW 请求。拒绝 RAW 和缺少 `IAudioClient2` 的回退路径由模拟测试覆盖
- 这些数据不代表所有声卡，也不替代物理端到端测量

相关官方接口说明见 [NAudio WasapiPlayer 文档](https://github.com/naudio/NAudio/blob/v3.4.0/Docs/WasapiPlayer.md) 和 [NAudio 3 迁移指引](https://github.com/naudio/NAudio/blob/v3.4.0/Docs/MigratingFromNAudio2.md)。
