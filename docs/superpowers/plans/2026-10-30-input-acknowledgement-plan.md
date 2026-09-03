# 权威输入确认 Implementation Plan

> **For agentic workers:** 沿已批准M3本地输入确认与预测/校正方向，使用TDD和executing-plans逐项实施。主代理独占Unity、Git及模拟日程，复用graybox-combat工作树，Unity运行期间冻结源码。

**Goal:** 将实际消费输入的序号与模拟tick绑定到同一份权威角色快照，使Client能区分发送、接收和消费，为后续本地校正提供依据。

**Architecture:** CombatInputBuffer记录实际生成命令时的序号/tick；Publish在Step完成后读取当前生命的确认结果，写入CombatGhostState。NetworkCombatClient仅向本地角色快照暴露确认值。沿用现有RPC、Netcode快照历史和权威模拟，不新增确认RPC。

**Tech Stack:** Unity6000.3.10f1、NfE1.14.3、Entities1.4.4、Windows IL2CPP。

## 语义与影响范围

- `LastInputSequence`表示最后交给模拟的输入，`LastInputTick`表示该命令实际消费tick；不是接收tick、ObservedTick或当前发布tick，也不证明技能成功、命中或造成伤害。
- 尚在队列、被拒绝或过期丢弃的输入不推进确认；后续更大序号可越过已经丢弃的旧输入，因此不是每条输入成功的累计证明。移动保留不反复推进确认时间。
- 每个连接/ActorId/Generation隔离确认；读取时刷新当前生命，防止Respawn在同一batch结束后把旧生命确认附到新Generation。生命变化清零确认，连接内highWater不回退。
- 只确认已提交Step后的状态；Publish之前不发。快照`LastInputTick <= SimulationTick`，零序号/零tick必须成对。
- 影响：CombatInputBuffer及其EditMode；CombatGhostComponents/CombatGhostFactory的网络Schema；CombatServerSystem.Publish；NetworkCombatClient/NetworkActorSnapshot；真实UDP测试及NetworkInputSmoke/runner。已搜索全部调用方；远端平滑仍解码完整新组件但不消费确认字段。
- ghost命名推进v2，同构建Client/Server必须同步更新；使用Netcode序列化布局校验拒绝不兼容构建，不承诺跨版本在线兼容。本批不把输入确认称为预测、rollback或弱网验收。

## 任务1：确认的消费与生命期规则

- [x] CombatInputBuffer增加`ReadAcknowledgement(ActorState actor, out ulong sequence, out ulong tick)`，先以零值stub配合EditMode RED。
- [x] 在Consume实际取出有效输入时保存tick；读取先RefreshLife，清生命时连同tick归零。示例：Enqueue(seq1,100)读0/0，Consume(101)读1/101，Consume(102)仍读1/101；Generation++后不必再Consume就读0/0。
- [x] 覆盖接收不确认、批量逐tick、过期不确认、拒绝不确认、移动保持、退休/换代及highWater保留。运行相关EditMode GREEN，每1–2文件提交。

## 任务2：同快照复制与Client消费者

- [x] Ghost添加两个`[GhostField] public ulong LastInputSequence/LastInputTick`，prefab命名v2；先通过编译/既有回归再提交这两文件。
- [x] 新增PlayMode真实UDP测试：发送移动/按键后读到序号与消费tick，拒绝包不推进；复活后旧确认归零、重入无旧确认。先RED再Publish最小接线GREEN。
- [x] Publish在Step后读取actor当前生命的确认并写入ghost；NPC写零。输入确认同角色State一起复制，检查tick不晚于快照、保持不重打时间。
- [x] NetworkActorSnapshot增加`LastInputSequence/LastInputTick`；只给IsLocal填值，远端零值。先扩展Client真实UDP断言RED，再接线GREEN。原State、事件和远端Presentation不回写。

## 任务3：原生验证与记录

- [x] 三进程INPUT证明增加确认序号/消费tick/快照tick；runner先拒绝旧日志，再支持新字段，核验ack大于零且不大于发送序号，tick不大于快照。
- [x] 跑相关EditMode和完整PlayMode；Release IL2CPP构建后跑三独立进程UDP，保留原始来源与hash。源码构建期间冻结。
- [x] 按实际结果更新本计划、AGENTS与docs/development/input-acknowledgement-verification.md；不把旧构建记录改写成新代码证据。独立审查只有实际执行才记通过。

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode -Filter StarEra.Tests.CombatInputBufferTests
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode PlayMode -Filter StarEra.Tests
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1 -Configuration Release -TimeoutSeconds 3600
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-NetworkSmoke.ps1 -TimeoutSeconds 60
```

代码路径前缀Assets/StarEra/Runtime或Tests。后续预测必须另行确定本地tick映射和输入回放规则，不能仅从最后序号推导精确逐tick重演。

2026-10-30验证：相关EditMode24/24、输入确认UDP4/4、完整PlayMode60/60，普通Release IL2CPP构建及三独立进程UDP通过。测试时机错误与首轮连接超时保留原始记录；独立审查工具未有效执行，不计通过。实际来源、日志、消费tick与边界见input-acknowledgement-verification文档。
