# 权威战斗状态复制验证

实际验证日期：2026-10-29。工作树graybox-combat；当前功能源码6394830。Git日期使用模拟日程，不代表实际工作时间。本批完成M3的服务端模拟、连接角色分配与ghost状态复制子步骤，尚未完成输入、预测、表现或完整M3验收。

## 实现边界

- Networking单向引用Simulation/Dots。Server专用CombatServerSystem持有独立DotsCombatWorld，60Hz运行；每个网络batch逐tick调用现有Step，最大batch4。CombatNetworkClock检查连续性、重复、非法/逆序tick及31位回绕，不把网络tick直接转换为永久模拟时钟。
- 每World在Listen/Connect前通过同一factory创建固定名称的Interpolated ghost prefab，复制完整ActorState、SimulationTick、SessionId、OwnerEpoch及GhostOwner。成功注册的metadata blob由GhostCollectionSystem释放。Client发Join不等待NumLoadedPrefabs，避免InGame循环依赖。
- Server创建8个小怪、1个精英；已握手连接分配一个Player。实际SourceConnection上的NetworkId/Epoch决定归属；ActorId和Generation仍由模拟维护。独立cleanup保留退场信息，SessionCleanup先删身份也能完成角色退场。
- 断线后角色Retire并移除ghost；重连重新加入，优先复用槽，Generation与Epoch递增。初版64槽、最多32连接是配置，不是容量证明。客户端没有权威DotsCombatWorld，不裁决移动或伤害。
- 当前仅空输入推进服务端AI并复制状态；关键战斗事件可靠交付尚未接入，不能从状态快照推断事件保证。客户端画面/键鼠入口、输入所有权校验与预测仍待后续实现。

## 自动化证据

XML/log保存在工作树Logs，未入Git。使用Tools/Unity/Run-Tests.ps1和Unity6000.3.10f1；运行时冻结源码。

| 运行 | XML文件 | 结果 |
|---|---|---|
| 时钟RED | editmode-20261029-160306-6735.xml | 11项均预期失败 |
| 时钟GREEN | editmode-20261029-160500-6571.xml | 11/11通过 |
| 真实UDP复制RED | playmode-20261029-160758-3781.xml | 2项均因缺少角色基线而失败 |
| 真实UDP复制GREEN | playmode-20261029-161218-9621.xml | 2/2通过 |
| 首轮完整PlayMode | playmode-20261029-162052-9750.xml | 42/42通过 |
| 相关EditMode | editmode-20261029-162320-6809.xml | 54/54通过 |
| World释放新增检查 | playmode-20261029-163547-0619.xml | 2通过、1失败，发现客户端误建Server状态 |
| 修复后完整PlayMode | playmode-20261029-163822-8976.xml | 43/43通过，0失败、0跳过 |

新增释放检查确认：服务端只创建一个自有战斗World，客户端没有CombatServerStatus，销毁服务端后战斗World数量恢复且客户端World仍在。失败根因是GameServer/GameClient共享Live位，原非零按位判断误识别角色；6394830改用包公开world.IsServer()，相关行为及完整PlayMode复测通过。

复制测试覆盖双Client当前基线、不同Player所有者、AI移动与模拟推进、断线移除、晚加入完整状态、槽位数保持11及新Generation/Epoch。未执行32连接或弱网容量验收。当前完整EditMode最近一次是2026-10-26的442项；本次仅跑相关54项，不伪称重跑全量。

## 普通IL2CPP与独立进程

最终构建日志：Logs/windows-build-20261029-164013-4258.log。Release/OptimizeSpeed，0错误、0警告；耗时00:01:07.4440409，GUID为28231a3c24e34aabb895998d52a5835c。源码6394830e40dd98f98684be2e3d7d071ac7e5860d，构建前工作区干净、构建期间源码无变化。

最终运行目录：Builds/NetworkRuns/udp-20261029-164258-2186；runner-validation.json记录全运行时哈希、来源和进程信息。指纹12d05a8435c3d4c8dd51b123645bc2d9cf88f47e8ce7f28ae4c2ac65ebb56988。

- 三个独立headless普通Windows IL2CPP进程均退出0，耗时23.1685818秒；Server PID19680，Clients PID27240/27204，UDP端口56202。
- SessionId为5748437651286811374；两个Client分别NetworkId1/2、Epoch1/2、ActorId10/11、Generation1，均收到11角色且观察到模拟tick继续推进。
- Server接纳2、离开2、最终ActiveConnections0、峰值2、拒绝0。Native证明含状态复制与连接离开；断线角色移除/复用的直接断言来自上述PlayMode测试。
- 新runner先以2026-10-24旧会话日志得到缺少COMBAT证明的预期拒绝；最终Native运行通过同一生产校验函数，不以旧握手日志充当复制成功。

修复前另一次构建GUID为d196031b8ab24ff984bb0f20def69ecd、运行目录udp-20261029-163133-7686，状态复制通过；随后新增检查暴露角色判断错误。该轮日志保留为历史，不代表最终修复源码。最终构建和运行已重做。

两轮Native日志均保留既有跨Server/Client系统UpdateAfter/Before目标不存在的非致命排序警告；不是构建错误或本批新增异常，不能称运行日志零警告。本批两次独立审查工具均返回空任务而未执行，已由主代理核对包源码、依赖与生命周期；不记录为独立审查通过。

## 后续验收

下一步接通真实连接输入gate、服务器确认输入与键鼠表现，再补关键事件生命期/交付、预测校正和远端Catmull-Rom。Dedicated Server模块仍缺，当前普通Player服务端模式不等于Dedicated构建。AOI/Interest、流式地图、Lua/CI与专项性能目标继续保留，整体功能优先。
