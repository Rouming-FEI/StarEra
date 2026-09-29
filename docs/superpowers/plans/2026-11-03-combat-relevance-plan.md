# 战斗相关订阅与表现缓存实施计划

> 使用 writing-plans / executing-plans，沿用已批准的 M4 范围和现有工作树。

**目标：** 补齐命中相关实体的限时订阅、可靠事件按连接路由及客户端视图复用。

**架构：** 权威桥保留本批逐 tick 事件；AOI 根据命中记录更新独立威胁缓存，随后事件系统按本次相关集合分配每连接序号并可靠发送。客户端池只管理表现对象，不保存网络实体或快照历史。

**技术基线：** Unity 6000.3.10f1、Entities 1.4.4、NfE 1.14.3；不改 ghost v5 或包源码。

## 1. 表现池

文件：`Assets/StarEra/Runtime/Client/ActorViewPool.cs`、`Assets/StarEra/Tests/PlayMode/ActorViewPoolTests.cs`。

- [x] 添加可编译骨架和行为测试，执行 `Tools/Unity/Run-Tests.ps1 -Mode PlayMode -Filter StarEra.Tests.ActorViewPoolTests`，确认未复用导致 RED。
- [x] 按模板复用，优先匹配原 ActorId/Generation；空闲总容量默认64，5秒超时，满额淘汰最早回收项。时间使用客户端本地单调时间。
- [x] Rent 返回隐藏对象，调用方应用新姿态后激活；对象显式归属 owner scene；重复 Return 和非本池对象拒绝。
- [x] 验证复用、模板隔离、容量、超时、场景归属、Clear/Dispose 回收，GREEN 后提交资产及 meta。

文件：`ActorView.cs`、`NetworkCombatController.cs`（同一 Runtime/Client 目录）。

- [x] 先覆盖复用后的受击反馈清理，再将 Bind 重置闪白及材质覆盖。
- [x] Controller 出视野时 Return，重入时 Rent，Generation 改变重新绑定；Views 仅公开活动租用项。
- [x] 每帧 Trim；断线、禁用和销毁时 Clear，清除相机/HUD/事件历史。
- [x] 执行表现池与 NetworkCombatSceneTests，GREEN 后分批提交。

## 2. 威胁缓存

文件：`Runtime/Simulation/CombatThreatCache.cs`、`Tests/EditMode/CombatThreatCacheTests.cs`（相对于 Assets/StarEra）。

- [x] 先写测试观察 RED，再实现最多32条的每观察者威胁缓存；实际 Hit 才刷新，默认180tick，最大256米。
- [x] ActorId/Generation 双向匹配；超时、换代、删除、区域/高度隔离和观察者传送立即清理，容量满时确定性淘汰最早记录。
- [x] 使用 AOI 自有网络时钟，不比较事件模拟 tick 与 AOI tick；记录本批事件时统一锚定本次 AOI tick。
- [x] 验证过期、刷新、身份、边界、容量和单调时间；GREEN 后提交。

## 3. 服务端接线与事件路由

文件：`Runtime/Networking/CombatAoiSystem.cs`、`CombatServerEvents.cs`、`CombatServerSystem.cs`、`CombatEventRoutingSystem.cs`。

- [x] 搜索 CaptureEvents/FlushEvents/CombatAoiSettings 调用点；服务端内部接口变更，不修改网络Schema。
- [x] 权威桥保存最多512条本批事件，溢出显式断开事件连接，不能静默丢失；保留逐子tick顺序。
- [x] AOI在空间集合之外叠加威胁集合，二者分别缓存；只有身份有效且同空间的命中双方能建立保留。
- [x] 事件系统在AOI之后、GhostSend之前过滤：自己的事件始终交付，其他事件任一端当前相关才交付；每连接筛选后分配连续序号，不合并事件。
- [x] 状态统计在实际发送后刷新；断线和换代重建缓存，生命周期事件的旧 Generation 不影响新生命。
- [x] 真实UDP验证远处连接不收到事件、重入后序号连续、相关命中不丢失以及威胁过期/空间隔离；分批GREEN后提交。

## 4. 回归和记录

- [x] 完整 EditMode / PlayMode，核对运行错误和 Native 泄漏；源码冻结期间不修改 Assets/Packages/ProjectSettings。
- [x] Server / Client Release IL2CPP构建，Dedicated三独立进程smoke；原生smoke仅证明近场兼容。
- [x] 请求只读审查两次，代理均反馈任务正文为空；未获得有效独立报告，已如实记录，不记为审查通过。
- [x] 在 `docs/development/combat-relevance-verification.md` 记录 RED/GREEN、构建与未测项，更新 AGENTS.md。
- [x] 检查模拟日期严格递增、固定日程剩余槽与工作区；不推送或合并。

执行结果：完整EditMode583/583，场景启动修复后完整PlayMode82/82；Server与修复后Client Release IL2CPP构建及Dedicated三进程smoke通过。首次原生异常经实际场景加载测试复现后修复；原始失败与产物来源见验证文档。容量、带宽、弱网和完整独立审查仍待验收。
