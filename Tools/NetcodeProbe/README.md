# Netcode 接入验证工具

此目录是独立研究工具，不会被主工程编译。脚本将 C# 文件复制到 `.git/experiments/netcode-probe/Assets/Editor`，由 Unity 生成实验工程和 meta；不要将它们复制到游戏的 Assets。

## 运行

在仓库根目录使用 PowerShell 7：

```powershell
rtk proxy pwsh -NoProfile -File Tools/NetcodeProbe/Run-Probe.ps1
```

Editor 安装位置不同时：

```powershell
rtk proxy pwsh -NoProfile -File Tools/NetcodeProbe/Run-Probe.ps1 `
    -EditorPath 'C:/Your Unity/Editor/Unity.exe'
```

需要已安装并可获得许可证的 Unity 6000.3.10f1，以及首次安装依赖时的网络访问。脚本不安装 Editor，不更改主工程依赖，不删除旧实验目录；若发现不完整工程会停止并保留日志。每个 Unity 进程默认最多运行 600 秒，超时只终止该实验进程。

依赖通过 Package Manager Client API 安装：Netcode 1.14.3、Test Framework 1.6.0。2026-10-04 实验实际解析到 Entities 1.4.4、Transport 2.6.0；传递依赖由隔离工程的 packages-lock.json 记录，未来重新解析可能变化，复测时需核对。

## 检查范围

- 一个服务端 World、两个客户端 World，同一 Editor 进程中使用三个 UDP socket；不是 IPC，也不是远程部署测试。
- 手动推进 60Hz 模拟时钟；禁用 EditMode 默认时间系统，避免引擎 DeltaTime=0 覆盖实验时钟。
- 验证不同观察者集合、退出/重入相关集合和服务端实体保留。
- 从实际接收的 32 槽历史中解码位置，验证四点插值端点和不等时间间隔直线样本。
- 两个实体分别放入两个空间分组；使用框架距离权重和缩放后阈值，在 160 帧窗口统计快照槽更新次数，并交换观察位置再测。
- 分组实验配置 256 字节快照目标和优先级阈值；两实体不构成带宽饱和压测。降频证据来自权重加阈值，不能归因于仅设置小包预算。

## 边界与清理

本工具使用托管集合及同步等待，目的是验证接入口，不是性能实现。没有实现完整四叉树/磁滞状态机、真实渲染时间线上的 Jitter Buffer、丢包注入或 IL2CPP Player。

历史 tick 读取依赖 1.14.3 的槽头布局，仅支持 Windows little-endian；它属于版本适配，不是稳定公开契约。快照解码使用公开 API，没有改动包源码。

批处理不触发正常退出 PlayMode 回调。实验结束后通过反射调用包测试使用的 `Netcode.DisposeAfterEnterEditMode`，清理全局 GameObject bridge 分配；此处是实验专用生命周期适配，不应复制到游戏运行代码。若包更改该钩子，明确失败。

完整日志在 `.git/experiments/netcode-runtime.log`。包装脚本要求 Unity 退出码为 0、八项检查完成，且没有编译错误、运行时异常或原生泄漏报告。
