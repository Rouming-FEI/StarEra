# 权威战斗状态复制 Implementation Plan

> **For agentic workers:** 使用TDD与独立审查执行。主代理独占Unity、Git、日程游标；Unity运行期间冻结源码，沿用现有feature/graybox-combat工作树。

**Goal:** 服务端网络tick驱动现有DOTS战斗，给真实连接分配玩家，向两个Client复制完整角色状态；断线撤销角色并安全复用槽位。

**Architecture:** Networking单向引用Simulation/Dots。Server专用系统持有一个独立DotsCombatWorld，按NetworkTime的batch逐步推进；相同工厂在Listen/Connect前注册一个纯状态ghost prefab。客户端只读ghost，不运行权威模拟。

**Tech Stack:** Unity6000.3.10f1、Entities1.4.4、NfE1.14.3、Transport2.6.0、Burst、Windows IL2CPP。

## 固定边界

- 沿已批准整体设计推进M3；本批接线先于输入、预测与表现，不标记完整联机战斗或M3验收。已有离线/benchmark入口保持。
- NetworkSession创建每World唯一prefab，再连接；不等待Client NumLoadedPrefabs才Join，避免InGame依赖死锁。ConvertToGhostPrefab成功注册的blob归GhostCollectionSystem，不手动释放。
- ghost wrapper复制ActorState、模拟Tick和所有者Epoch；GhostOwner使用真实NetworkId。稳定ActorId/Generation仍属于模拟，NetworkId与Epoch不能代替它。
- Player槽由服务端在受控tick边界分配。每连接最多一个；失效、主动断开、超时均从实际连接状态判定，先退场再删除ghost。独立cleanup组件保留ActorId，避免SessionCleanup先删身份导致泄漏。
- Server保留8个小怪和1个精英，初版容量64槽，连接上限仍32；不是容量验收。Spawn优先复用退场槽，新连接是新生命，不恢复旧身份。
- Server配置60Hz、最大batch4，每个子tick调用一次Step；网络tick回绕只用于连续性映射，不直接当永久ulong时钟。重复末tick不再模拟，跳步/逆序显式拒绝，不能静默丢模拟时间。
- 死亡/复活及关键事件可靠投递、输入所有权、预测/校正、Catmull-Rom、AOI仍属后续步骤。当前只复制完整权威状态；不从可丢弃快照宣称已保证战斗事件交付。

## 任务1：网络时钟与协议状态

- [x] 新增`Runtime/Networking/CombatNetworkClock.cs`及`Tests/EditMode/CombatNetworkClockTests.cs`。接口`ulong Tick`、`int Advance(NetworkTick end,int batch)`；先最小stub与测试跑RED，再实现连续/重复/逆序/batch1..4/回绕/非法参数不改状态，运行GREEN。
- [x] 修改Networking asmdef引用Simulation/Dots；EditMode测试asmdef引用Unity.NetCode。新增`CombatGhostComponents.cs`：State wrapper、prefab单例、服务端状态、连接角色cleanup。声明本身不代表复制成功。
- [x] 按1–2个文件及时提交；Unity生成meta成对提交。

## 任务2：prefab与服务端桥接

- [x] 新增`Tests/PlayMode/NetworkCombatStateTests.cs`：真实UDP双Client取得9敌人+各自Player完整状态，owner/Epoch隔离、服务端模拟持续推进；先观察缺少复制的RED。
- [x] 新增`CombatGhostPrefab.cs`统一创建State/GhostOwner后Convert；NetworkSession.Start在World建立后、Listen/Connect前调用。固定Name与Interpolated模式，字段Clamp/无浮点量化；不修改框架包。
- [x] 新增`CombatServerSystem.cs`：Require配置/prefab/NetworkTime，握手后接纳；根据真实连接状态清理独立角色cleanup；逐batch Step空输入推进AI并更新ghost，所有者随复活Generation更新；OnDestroy释放自有DotsCombatWorld。
- [x] 测试晚加入完整基线、断线移除、重连新Epoch/Generation、角色槽数量不增长、World.Dispose只释放自己的战斗World；每个等待有超时并明确失败。
- [x] 运行PlayMode GREEN与完整会话回归，检查生成serializer和原生资源生命周期；分批提交已验证文件。

## 任务3：Player与证据

- [x] 运行时钟EditMode及完整PlayMode回归，复核生命周期/系统顺序/Native所有权；独立审查工具两次返回空任务而未执行，明确保留此限制。释放测试发现并修复角色判断问题，随后完整PlayMode43/43及Native复测。
- [x] 构建普通Windows IL2CPP并运行三独立进程会话smoke，核查新ghost路径的实际复制证据；普通Player服务端模式仍不等于Dedicated Server构建。
- [x] 更新本计划及`docs/development/network-combat-state-verification.md`，记录实际源码、XML/日志、构建及剩余接线。Git日期继续消费固定日程，不延长2026-10-23截止日。

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode -Filter StarEra.Tests.CombatNetworkClockTests
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode PlayMode -Filter StarEra.Tests
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1 -Configuration Release -TimeoutSeconds 3600
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-NetworkSmoke.ps1 -TimeoutSeconds 60
```

路径前缀均为Assets/StarEra/（Tools与docs除外）。本批API签名以已安装包源码和`.git/research/m3-runtime-ghost-api-20261026.md`核对；serializer和系统接线的实际运行结果见`docs/development/network-combat-state-verification.md`，不能扩展为输入/预测验收。
