# 可靠战斗事件与生命期隔离 Implementation Plan

> **For agentic workers:** 沿已批准M3范围使用TDD；主代理串行管理Unity、Git与日程，运行Unity时冻结源码。

**Goal:** 每个服务端子tick的战斗事件可靠送达当前连接，去重并隔离角色生命期；有界队列过载明确断开，不静默丢弃关键事件。

**Architecture:** Simulation事件在产生时记录Source/Target Generation。Server为每连接维护有界outbox，通过可靠RPC发送独立Sequence并接收累计Ack；Client维护顺序收件箱，先持久到有界内存队列再确认，表现按当前Generation匹配。

**Tech Stack:** Unity6000.3.10f1、NfE1.14.3、Transport2.6.0、现有参考/DOTS模拟及ActorView。

## 固定边界

- 事件包括ActionStarted、Hit、Died、Respawned；出生/退场仍由ghost生命周期负责。新增SourceGeneration/TargetGeneration，Source为0的Respawned使用SourceGeneration0，其余有ID即必须有正Generation。
- 单连接Sequence从1递增，SessionId/Epoch隔离；不跨连接恢复历史，晚加入只接收加入后的事件且由ghost取得完整当前状态。序号耗尽拒绝继续发送，不回绕。
- Server outbox容量512，最多32条每更新每连接；可靠RPC发送一次，累计Ack只允许推进到已发送序号。未确认超过600模拟tick或容量耗尽时明确请求断开，保留计数，不把它写作可靠无限容量。
- Client inbox容量512，只有下一Sequence可入队，重复序号不重复交付并可重发Ack；缺号、身份不符或容量耗尽明确断开，不先确认再丢弃。客户端消费按序并丢弃不适用的旧生命表现，不回写权威状态。
- ghost与RPC到达时序独立。表现队列保留未来tick/暂未生成角色最多120tick，容量128；当前Generation更高直接丢旧事件，匹配则交付，超时或本地无消费者属于表现忽略并计数，不影响已接收的权威事件或伪装成新生命命中。
- Ack从实际SourceConnection校验，客户端只能确认自己的stream；错向Event/Ack必须消费并断开实际来源。服务端每子tickStep后立即收集Events，不能只发布batch末尾。
- 本批不实现预测、Catmull-Rom、AOI或伤害飘字新资产。复用ActorView现有命中闪烁；Died/Respawned仍由完整状态驱动画面，事件提供一次性交付数据。

## 任务1：模拟生命字段

- [x] CombatTypes新增字段，新增`Tests/EditMode/CombatEventLifetimeTests.cs`先跑RED；参考与DOTS同时补齐事件产生字段，覆盖换代后的命中、死亡与复活。
- [x] 回放/benchmark事件比较加入生命字段；相关边界与生命周期测试GREEN，每1–2个文件及时提交，meta成对。

## 任务2：有界可靠流

- [x] 新增Networking下`CombatEventProtocol.cs`、`CombatEventOutbox.cs`、`CombatEventInbox.cs`及EditMode行为测试。先stub RED再GREEN：序号/累计Ack、容量、重复、缺号、身份、未确认超时，不依赖Unity网络mock。
- [x] Server partial在Reconcile分配/撤销outbox，逐Step收集，处理实际连接Ack并限额Flush；Client系统消费实际RPC，接纳后Ack，断线清理；NetworkCombatClient提供消费接口。
- [x] 真实UDP测试RED/GREEN：双Client同一攻击事件各交付一次，Ack清空backlog、伪造Ack不清别人、断线/重连清旧流及错向RPC。

## 任务3：表现与Player

- [x] 在线controller排队生命周期事件，按快照tick/Generation交给ActorView；自动化验证重复/旧代不影响新角色、未来事件等待有界。
- [x] 完整PlayMode与相关EditMode回归；三进程smoke新增事件接收与Ack证明，旧日志先拒绝，再实际IL2CPP构建运行。
- [x] 更新`docs/development/network-events-verification.md`、本计划与AGENTS，明确实际测试、原生构建来源及剩余预测/弱网/容量范围；不把独立审查工具失败算通过。

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode -Filter StarEra.Tests.CombatEventLifetimeTests
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode PlayMode -Filter StarEra.Tests
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1 -Configuration Release -TimeoutSeconds 3600
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-NetworkSmoke.ps1 -TimeoutSeconds 60
```

路径前缀Assets/StarEra/（docs/Tools除外）。可靠指保持连接、容量/超时预算内的顺序交付，非跨重连持久消息服务。性能专项后置。
