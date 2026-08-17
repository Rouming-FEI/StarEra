# 战斗角色退场与槽位复用 Implementation Plan

> **For agentic workers:** 沿已批准M3设计执行，使用TDD与独立审查；主代理串行管理Unity、Git和模拟日程。Unity运行时冻结源码。

**Goal:** 为权威联机提供可重复退场的角色槽位，断线角色不再参与模拟，重用槽位不会继承旧生命状态。

**Architecture:** 保留稳定连续ActorId和Id-1索引，在ActorState增加默认false的Retired标记。退场是生命周期操作，区别于死亡；Spawn优先重用未耗尽Generation的退场槽位。参考与DOTS后端共享规则，DOTS只在没有排队tick、Job或复制读者时修改槽位。

**Tech Stack:** Unity6000.3.10f1、Entities1.4.4、Burst1.8.28、纯C#参考规则与Unity Test Framework。

## 边界与影响

- 已搜索ICombatWorld、CombatSpawn、Generation及状态比较调用方。接口现有实现仅CombatWorld、DotsCombatWorld；Client控制器和Benchmark只消费现有方法，不自动退场。
- Actors/ActorCount/EntityCount继续表示已分配槽位，包含退场槽；不压缩列表，不把NetworkId或Entity.Index变为ActorId。
- 新增`bool RetireActor(int id, uint generation)`：不存在ID仍抛参数异常；旧Generation或重复退场返回false，正确生命首次退场返回true。
- Spawn优先按稳定ID选择`Retired && Generation < uint.MaxValue`槽；新生命Generation加一，其他状态完全重新初始化。Generation耗尽的槽永久退役，不回绕；DOTS满容量时保持原异常语义。
- 退场槽不移动、不受伤、不造成伤害、不成为AI目标、不自动复活；无效的内部退场命令在推进tick前拒绝。网络输入所有权和外部消息拒绝计数属于下一子步骤。
- 本批不引入ghost或网络玩家，不宣称已经完成断线到战斗的产品接线。后续连接驱动必须在受控tick边界调用此接口。

## 任务1：生命状态与共享规则

文件：`Runtime/Simulation/CombatTypes.cs`、`CombatSpawn.cs`、`CombatRules.cs`、`ActorTick.cs`、`EnemyBrain.cs`；路径前缀均为`Assets/StarEra/`。

- [x] 增加Retired数据声明与最小接口占位后，先写`Tests/EditMode/CombatLifetimeRulesTests.cs`：退场幂等/旧生命拒绝、复用重置/耗尽拒绝，以及正生命值退场角色的动作、伤害、AI、复活隔离。先观察真实断言失败，再补实现。
- [x] 退场入口校验Id、Generation与Retired；保留位置/生命值用于检查，停止动作并清空BufferedAttack/MotionDirection。复用通过CombatSpawn.Create重新校验种类和位置，再推进Generation。
- [x] ActorTick最前面忽略Retired；CombatRules拒绝退场动作/伤害/复活并停止AdvanceAction；EnemyBrain同时排除退场敌人与目标。
- [x] 运行下列EditMode命令，要求零编译错误、相关测试全通过；每1–2个逻辑文件及meta分批提交。

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode -Filter "StarEra.Tests.CombatLifetimeRulesTests;StarEra.Tests.CombatRulesTests;StarEra.Tests.EnemyBrainTests"
```

## 任务2：参考World与DOTS槽位

文件：`ICombatWorld.cs`、`CombatWorld.cs`、`Runtime/Dots/DotsCombatWorld.cs`、`CombatEntityJobs.cs`、`CombatHitJobs.cs`；测试`Tests/EditMode/CombatLifetimeWorldTests.cs`。

- [x] 增加接口与最小占位，编写双后端参数化行为测试并运行RED：退场后不获AI/伤害、退场攻击者不继续命中、死敌退场不复活、容量内反复复用且旧Generation不能退场新生命。
- [x] Reference重置该槽的brain/snapshot/command/present；DOTS重置ActorComponent、LocalTransform、After及托管槽，不创建第二个Entity。先成功构造新状态再写回，非法Spawn不改变旧槽。
- [x] DOTS的退场/Spawn均拒绝排队、在途或复制读者；测试三个状态，Complete之后重试成功。Dispose及故障门面规则保持。
- [x] 两后端命令验证拒绝Retired；AI候选、命中候选、稳定结算、命中缓存清理显式跳过Retired，不能只依赖Health变成零。
- [x] 运行生命周期测试GREEN及原边界测试；按1–2个文件拆分提交，Unity生成meta一起提交。

## 任务3：等价性与交付证据

- [x] 更新`Tests/EditMode/DotsReplayTests.cs`和`Runtime/Client/Benchmark/BenchmarkPreflight.cs`的状态比较，确保Retired差异可被发现；先用不一致状态观察RED，再改比较器。
- [x] 运行完整EditMode与PlayMode回归；若只有纯模拟路径变化，不为本批重复IL2CPP会话构建，也不将旧构建当本批运行证明。
- [x] 独立审查生命周期、Native依赖、槽位重置与测试边界，修复实际问题后再确认结果。
- [x] 写入`docs/development/combat-lifetime-verification.md`并更新本计划，记录实际XML/日志和剩余网络接线；检查diff、提交时间与工作区。

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode -Filter StarEra.Tests
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode PlayMode -Filter StarEra.Tests
```
