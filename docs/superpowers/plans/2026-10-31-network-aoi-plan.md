# 四叉树磁滞网络 AOI 实施计划

> 执行方式：executing-plans；复用现有工作树，主代理串行管理 Unity、索引与提交日程。

**目标：** 在已批准的 M4 总设计内，先完成逐观察者磁滞 AOI 与真实 Ghost 订阅，不把本批视为同步降频或带宽验收。

**架构：** Simulation 内使用固定深度四叉树索引快照，观察者缓存负责进入/退出距离、延迟、区域/高度及 Generation。Networking 在 Combat 发布后、GhostSend 前把当前集合转换为 SetIsRelevant；不改协议，不过滤可靠事件，不修改权威状态或客户端插值。

**技术基线：** Unity 6000.3.10f1、NfE 1.14.3、Entities 1.4.4；核对已安装 GhostRelevancy 源码。网络实体身份继续使用 ActorId/Generation，相关映射才使用框架 Ghost ID。

## 1. 有界四叉树

文件：`Runtime/Simulation/AoiQuadtree.cs`、`Tests/EditMode/AoiQuadtreeTests.cs`（相对于 Assets/StarEra）。

- [ ] 先添加可编译骨架与行为测试，运行 EditMode 观察查询失败。
- [ ] 节点/条目容量预分配；按 XZ 重建，查询使用节点裁剪和精确圆距离，支持稳定 ID 查找。
- [ ] 验证空树、边界、重复 ID、容量、无效坐标、重建清除、500 点结果与暴力扫描一致；Unity 生成 meta，GREEN 后提交。

## 2. 磁滞订阅缓存

文件：`Runtime/Simulation/AoiObserver.cs`、`Tests/EditMode/AoiObserverTests.cs`。

- [ ] 测试首次只进入较小半径、已订阅保留较大半径、连续越界延迟、返回取消计时、删除/换代/区域/高度隔离和 tick 倒退拒绝。
- [ ] 固定容量，按 tick 而非墙钟；每次结果按 ID 排序，销毁/断线通过移除观察者清缓存；不无限保留对象。
- [ ] 测试后实现并提交。默认参数进入64米、退出80米、延迟30模拟tick、高度差12米，服务端配置可替换。

## 3. 服务端 Ghost 相关集合

文件：`Runtime/Networking/CombatAoiSystem.cs`、`Tests/PlayMode/NetworkAoiTests.cs`，必要配置同文件。

- [ ] 先写真实 UDP 测试：冻结权威桥的测试夹具移动已发布 ghost，远端退出/回入能在 Client 看到实际移除/完整基线恢复；本地角色始终保留。
- [ ] 创建服务端配置与统计，定深树默认1024米、容量1024；只索引非退场有效身份的战斗 ghost，当前平面区域显式为0/高度0。
- [ ] OnUpdate 在 CombatServerSystem 后、GhostSendSystem 前，获取最新状态并完成相关 Job 依赖后修改框架拥有的 relevancy map，不自行 Dispose 框架容器。
- [ ] 每个真实连接拥有独立缓存，以连接 Entity 和 Epoch/Generation 清理复用状态。每帧重建 Native 相关映射，未分配 Ghost ID 延后纳入，自身恒定相关；断线缓存立即清理。
- [ ] 网络时钟为 AOI tick 来源，支持模拟 batch；配置或 World 生命周期重置全部缓存。配置无效明确失败，不退回全世界广播。
- [ ] 验证磁滞与真实移除/回入、换代、双观察者独立、断线清理；提交。

## 4. 回归与证据

- [ ] 完整 EditMode 及相关网络 PlayMode；现有11实体初始区在64米内，既有普通联机行为应保持。
- [ ] 实际 Dedicated IL2CPP 构建并运行既有两客户端 smoke；若发现构建问题先定位修复，不以 Editor 通过代替。
- [ ] 更新 AGENTS.md 与 `docs/development/network-aoi-verification.md`，记录运行证据、同步降频/状态合并/事件路由/带宽/表现对象池仍待接入。
- [ ] 按每1–2个逻辑文件分批提交（资产及meta同批），复查日程与干净工作区。
