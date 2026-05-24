# Netcode for Entities 接入可行性核查

源码核查日期：2026-10-03；隔离实验日期：2026-10-04。Git 日期为用户指定的模拟开发日期，不代表实际研究日期。

## 结论与验证等级

用户已接受按空间/移动状态分组、按观察者调整同步优先级。源码核查后的隔离实验完成了八项基础断言，建议首阶段优先采用 Netcode for Entities + Unity Transport。主工程未安装这些包，完整玩法与性能验收仍未完成。

| 要求 | 源码及基础实验结论 | 需要进一步验证的边界 |
|---|---|---|
| 四叉树磁滞 AOI | 两个观察者不同集合、退出与重新进入的生命周期已通过实验 | 自定义四叉树、磁滞状态机、弱网及并发依赖 |
| 动态同步降频 | 分组权重加阈值已产生按观察者变化的更新频率 | 移动/可见性权重、实际带宽、饱和负载与更长时间的公平性 |
| 时间戳历史与 Catmull-Rom | 已从真实接收历史中解码样本并执行四点计算 | 渲染时间线接入、抖动/丢包、回绕/传送、并行与 IL2CPP |

分组粒度已获用户确认。本次证据支持继续基于 Netcode 实现，不构成带宽节省比例、弱网手感或 32 人/500 实体性能达标的证明。后续若改为逐实体逐连接独立目标频率，需要重新评估。

## 核查对象与复现来源

- 工程：Unity 6000.3.10f1，HDRP 17.3.0。
- 官方 Unity 6.3 手册将 Netcode for Entities 1.14.3 列为正式发布版本。
- Registry 元数据：`com.unity.netcode@1.14.3`，发布日期 2026-09-15。
- 包依赖声明：Entities 1.4.4、Unity Transport 2.5.3；这不是主工程已安装版本或实际解析结果。
- 官方压缩包 SHA1：`5cefe136ad1fee278928cdf354b361b3331f4dcc`，下载校验匹配。
- 本机研究副本：`.git/research/netcode-1.14.3/package`，未入版本控制；其他机器需按官方地址重新取得相同包。
- 下述路径及行号均相对于该官方包根目录。

Sources: [Unity 6.3 包版本](https://docs.unity3d.com/6000.3/Documentation/Manual/com.unity.netcode.html)、[官方 Registry](https://packages.unity.com/com.unity.netcode)、[官方 1.14.3 压缩包](https://download.packages.unity.com/com.unity.netcode/-/com.unity.netcode-1.14.3.tgz)。

## 1. AOI：有合适的公开接入口

`Runtime/Snapshot/GhostRelevancy.cs:35` 定义连接与 ghost ID 的键；`:93` 定义公开配置组件，`:105` 定义模式，`:112` 暴露相关集合。可以由我们的四叉树查询和磁滞状态机产生集合，再交给框架发送。

`Runtime/Snapshot/GhostChunkSerializer.cs:1778` 开始处理相关性；`:1797` 按连接和 ghost 查询，`:1806` 明确重新生成前要等待旧销毁确认；`:1813` 清理历史基线，`:1819` 将不再相关的实体加入待销毁队列。

因此必须区分：

- 保持相关但降频：客户端保留网络实体。
- 退出相关集合：客户端会移除网络实体，不等于服务端实体死亡。
- 表现对象池：独立于网络实体生命周期管理；不能把不受框架控制的池化实体冒充仍存活的 ghost。

磁滞应在集合变更前应用：进入半径小于退出半径，短暂越界保持原相关状态，超过退出条件才移除。四叉树候选查询之外保留精确距离、高度/区域及战斗例外规则。

证据测试：`Tests/Editor/RelevancyTests.cs:288` 的 `MarkedIrrelevantIsDespawned`，以及 `:393` 的运行时重新设为相关测试。本轮只读了这些测试，没有执行，不报告为测试通过。

## 2. 同步调度：逐连接，但以实体分组为粒度

`Runtime/Snapshot/GhostImportance.cs:17` 的 `PrioChunk` 包含一个 `ArchetypeChunk` 和优先级；`:113` 的批量回调、`:133` 的函数指针和 `:138` 的连接数据类型构成公开扩展点。`:155` 的分组数据类型要求使用 shared component。

`Runtime/Snapshot/GhostSendSystem.cs:1578` 标注结构变更会影响限频；`:1582` 先按 MaxSendRate 筛选，`:1606` 使用距上次发送的 tick 数累积优先级，`:1636` 调用自定义批量优先级函数，`:1659` 进行缩放后的阈值过滤，`:1674` 排序。

可以按观察者距离等因素改变分组优先级，结合预算和阈值实现远端少发、近端多发。但仅调低权重且预算充足时，不一定减少发送。MaxSendRate 是上限而非保证频率，也不是每个观察者下的每个实体都有一个独立设置。

距离、移动状态与可见性需要我们计算，再聚合到分组调度信息。不能假设同一内存分组天然包含空间接近、运动状态一致的实体；按 shared component 重分组会带来结构变更成本。不要为伪造逐实体调度给每个实体独占一个 chunk。

`Documentation~/optimization/optimize-ghosts.md:14` 明确优先级在 chunk 层面计算，`:19` 说明 age 基于上次发送而不是上次确认；`:54` 提醒频繁重分组的成本。这里的 ECS chunk 是内存分组，不等于 Addressables 地图 chunk。

静止实体的状态复制可利用变化检测和静态优化减少冗余，但不是通用事件合并器。伤害、生成/销毁及关键技能事件仍需单独定义可靠交付与幂等处理。优先级必须保留正值和 age 效果，并实测最大更新间隔；预算长期不足时不能保证最低刷新频率，应记录并触发明确的超载策略。

## 3. Catmull-Rom：可读原始槽，四点时间选样并非现成能力

公开 API `SnapshotDataBufferComponentLookup.TryGetComponentDataFromSnapshotHistory<T>` 位于 `Runtime/Snapshot/SnapshotDataBufferComponentLookup.cs:134`，可以指定历史槽并解码根实体的组件数据。`:126` 限制了不能通过该接口读取子实体组件或动态 buffer。

`:188` 构造解码参数时将 before/after 指向同一个槽，因此能取得该槽解码后的样本，而不是再次采集已经平滑过的 Transform。`Tests/Editor/SnapshotDataBufferLookupTests.cs:66` 有读取 LocalTransform 的测试示例，但不是完整的四点插值测试。

`Runtime/Snapshot/SnapshotDataLookupHelper.cs:31` 有公开构造入口，`:68` 创建 lookup；`:61` 明确创建 lookup 会引入同步点。lookup 的偏移缓存是可写 NativeHashMap（`SnapshotDataBufferComponentLookup.cs:224`），因此不能只因源快照是只读，就假设可安全用于任意并行 Job。原型需检查安全句柄、缓存写入和 Job 依赖；首次验证可串行取样再并行计算。

适配边界与未覆盖项：

- `SnapshotData.cs:119`、`:123` 公开槽大小与最新索引，但读取槽 tick 的 `GetLatestTick`（`:147`）、历史索引和 `GetDataAtTick`（`:205`）属于 internal。
- 源码在槽头读取 tick；直接读取这段字节布局有版本耦合。若采用它，应集中在只读适配器中，按实际 buffer 长度计算槽数，校验边界、无效 tick、回绕与实体生命周期。不能调用 internal 方法或将字节布局当作稳定公共契约。
- 另一个可研究方向是在自有姿态组件携带样本时间，但它会影响数据量与静止状态变化检测，不能未经验证直接采用。
- `Runtime/PredictionTicking/NetworkTime.cs:114`、`:118` 提供公共插值 tick 和小数部分。建议复用这一条渲染时间线，而不是再叠加独立延迟。
- 四点 Catmull-Rom 需要足够的前后样本；降频或抖动时未来控制点可能不足。必须统计降级次数，并提供双点插值/有限外推策略，不能保证所有帧都进行四点插值。
- 自定义插值输出到独立表现姿态，不覆盖预测/权威模拟状态；避免框架插值和自定义插值共同驱动同一表现对象。

隔离实验已证明原始槽解码与四点计算可以在不修改包源码的情况下运行。实验读取槽头的四个字节以获得 tick；完整呈现系统、并行性能及 IL2CPP 仍须验证，不能把计算断言等同于弱网视觉效果。

Sources: [历史槽读取 API](https://docs.unity3d.com/Packages/com.unity.netcode@1.14/api/Unity.NetCode.LowLevel.SnapshotDataBufferComponentLookup.html)。

## 2026-10-04 隔离实验结果

实验代码及复现命令位于 `Tools/NetcodeProbe/README.md`，机器可读结果位于 `docs/research/netcode-probe-results.json`。工程位于 `.git/experiments/netcode-probe`，由 Editor 通过 Client API 安装依赖，未改动游戏工程。

实际版本：Unity 6000.3.10f1、Netcode 1.14.3、Entities 1.4.4、Transport 2.6.0、Burst 1.8.28、Collections 2.6.4、Test Framework 1.6.0。一个 Editor 进程内运行一台服务端和两个客户端 World，使用真实 UDP socket；不是 IPC，也不是跨机联机。

通过项：UDP 监听、两个连接、逐观察者相关集合、退出集合且服务端实体仍存在、重新进入集合、真实快照历史至少四个不同位置、四点时间插值基础检查、观察者交换后的分组降频。读取到 32 个有效历史样本。

| 160 个模拟帧内的实体快照更新次数 | 客户端 A：组 1 / 组 2 | 客户端 B：组 1 / 组 2 |
|---|---|---|
| 初始位置 | 160 / 10 | 10 / 160 |
| 交换观察位置 | 10 / 160 | 160 / 10 |

实验使用两个实体、两个分组，256 字节快照目标，以及缩放后优先级阈值。它验证权重加阈值能产生降频且低优先级组在此窗口内仍获更新；没有测量实际收发字节，也没有制造带宽饱和，不能将 16:1 更新次数比解释为带宽降低 16 倍。

```text
Unity exit code: 0
[NetcodeProbe] PASS 8 checks; history=32
Compile/runtime exception/native leak scan: PASS
```

实验基础设施修正：手动推进时钟时禁用 UpdateWorldTimeSystem；DynamicBuffer 不支持大小不同的元素重解释，因此改为只读字节解码。批处理不触发退出 PlayMode 回调，测试清理通过反射调用包自身的 EditMode 清理钩子；这是实验代码的生命周期处理，不是游戏运行代码，也不属于快照适配路径。最终日志未发现四项全局分配的泄漏报告。

## 仍需完成的产品验收

以下为产品实现后的验收门槛。基础实验只覆盖其中部分接入口，不能将整项标记为完成：

1. AOI：两个观察者看到不同集合；反复进出磁滞带不重复生成/销毁；真正退出及重新进入后基线正确；高延迟下检查待销毁确认路径。
2. 调度：相同实体、数据及链路条件下比较默认全量策略与定制策略的字节数、更新间隔分布及近端响应；同时检查预算充足/紧张两种情况和静止转移动。
3. 插值：确认从四个真实历史槽读取不同样本；覆盖不等 tick 间隔、丢包、重复、乱序、静止恢复、传送和 tick 回绕，记录轨迹误差、降级率及总视觉延迟。
4. 运行安全：检查 Job 安全依赖、Native 容器生命周期、同步点开销和 IL2CPP Player 的编译/执行，不能仅凭 Editor 成功作结论。
5. 容量：前述功能门槛通过后，再验证 32 个真实协议连接、200–500 实体与目标设备性能；本次没有带宽节省或 60 FPS 达标证据。

已确认的设计边界：允许按空间/状态分组并按观察者调整优先级；实际频率受网络和服务端预算约束。
