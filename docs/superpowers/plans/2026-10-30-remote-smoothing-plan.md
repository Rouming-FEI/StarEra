# 远端时间戳快照平滑 Implementation Plan

> **For agentic workers:** 沿已批准M3快照历史方案使用TDD；主代理独占Unity、Git和模拟日期游标，Unity运行期间冻结源码。

**Goal:** 从真实NfE快照历史读取远端角色样本，使用框架插值时间做Catmull-Rom表现，处理缺样、抖动、回绕及生命期变化。

**Architecture:** 纯算法处理有序时间样本；Networking集中封装1.14.3只读槽头适配及公开组件解码。Client Presentation系统串行读取既有历史，仅缓存当帧计算结果；在线视图消费独立姿态，不修改ghost或权威State。

**Tech Stack:** Unity6000.3.10f1、NfE1.14.3、Entities1.4.4、Mathematics、Windows IL2CPP。

## 固定边界

- 复用NfE已有有界快照/Jitter Buffer和NetworkTime.InterpolationTick/Fraction，不再采样Transform或叠加第二层延迟。fraction实际表示tick-1+fraction，按安装包SnapshotData.GetDataAtTick核对。
- 只应用远端角色，包括怪物和其他玩家；本地玩家继续现有权威显示路径，不将此步骤称为本地预测。客户端输入、事件和HUD读取原State。
- 单角色最多64个样本，时间用相对最新NetworkTick的TicksSince计算，处理31位回绕。重复/乱序槽只经排序去重进入算法，无效或不匹配SessionId/Id/Generation的历史不混入当前生命。
- 四点时间严格递增、覆盖目标区间且连续时使用非均匀时间Catmull-Rom；位置约束在中间两点的包围盒内以限制急转过冲。朝向使用独立最短角插值，输出有限单位方向。
- 缺四点降级双点线性；仅一个样本保持。目标超出最新样本时最多外推3tick且0.5米，超限保持最新点。相邻位移超过4米或超过每tick0.4米加0.5米容差则视作不连续，区间内保持前点，到达后点才切换，不跨段插值/外推。
- SnapshotData槽头为版本耦合私有布局：只读小端4字节，校验SnapshotSize/LatestIndex/缓冲整除/最多64槽，解码走公开SnapshotDataBufferComponentLookup。包升级须重跑适配测试，不能修改包、调用internal或使用probe手工时钟。
- lookup有可写offset缓存与同步点，仅在Client Presentation主线程当帧串行使用，不在Job并发共享或持有跨帧DynamicBuffer。姿态按Entity/Id/Generation保存，断线/销毁清缓存，Native对象由各自World管理。
- 记录四点/线性/保持/外推/不连续/无历史计数，不能宣称所有帧都四点或弱网效果已验收。本批不以专项性能收益为前置，不更改网络框架。

## 任务1：时间算法

- [x] 新增Simulation/RemotePoseInterpolation.cs与EditMode/RemotePoseInterpolationTests.cs；先stub RED，再实现不等间距端点/恒速、过冲、缺样、有限外推、角度、生命/位置不连续、重复时间拒绝、非有限数据及样本上限的GREEN。
- [x] 每1–2个文件逻辑变更及时提交，Unity生成meta一起提交。

## 任务2：版本适配与真实历史

- [x] 新增Networking/Netcode143SnapshotHistory.cs集中槽头边界/回绕；纯槽头测试RED/GREEN后，新增RemoteSmoothingSystem在Presentation读取真实CombatGhostState历史，形成独立姿态及统计。
- [x] PlayMode真实UDP测试先RED再GREEN：接收移动的远端Player/AI历史、有限输出/四点或降级、不得平滑本地Player、输入/权威值保持，断线和生命变化不沿用旧缓存。
- [x] 在NetworkCombatClient快照加入独立表现姿态；NetworkCombatController只将远端姿态复制到临时视觉State后Apply，输入、HUD和事件仍用原State。运行在线场景及完整PlayMode回归。

## 任务3：Player与证据

- [x] 三进程smoke增加远端历史解码/平滑计数证明，旧日志先拒绝，再实际构建IL2CPP、运行UDP。弱网丢包/抖动的视觉改善仍为后续对照验收，不能用本批普通网络证明替代。
- [x] 运行相关EditMode，核对实际包/源码、Native所有权、原生构建来源和工作区；写docs/development/remote-smoothing-verification.md、更新本计划与AGENTS。独立审查只有实际执行才记通过。

2026-10-30验证：完整EditMode515/515、完整PlayMode55/55，后补断线重入相关2/2；普通Release IL2CPP构建及真实UDP三进程通过。独立审查工具未有效执行，不计通过。原始证据、构建来源与限制见上述verification文档。

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode -Filter "StarEra.Tests.RemotePoseInterpolationTests;StarEra.Tests.Netcode143HistoryTests"
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode PlayMode -Filter StarEra.Tests
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1 -Configuration Release -TimeoutSeconds 3600
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-NetworkSmoke.ps1 -TimeoutSeconds 60
```

代码路径前缀Assets/StarEra/Runtime或Tests。下一步才接本地输入历史/确认/校正，不用独立World冒充Netcode自动rollback。
