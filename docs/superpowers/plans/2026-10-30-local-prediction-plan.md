# 本地角色预测与回滚 Implementation Plan

> **For agentic workers:** 使用executing-plans与TDD。主代理独占Unity、Git和模拟日程；运行Unity期间冻结源码。

**Goal:** 落实用户确认的A：本地玩家使用Netcode OwnerPredicted的备份/快照恢复/按tick重演，在输入确认前表现移动与动作，服务端结果纠正偏差。

**Architecture:** CombatGhostState保留未被预测逻辑修改的权威State。另设CombatPredictedState作为框架可备份/恢复的GhostField组件，仅在Server与预测Owner存在；Server每次Publish复制当前State、网络/战斗tick及输入resolver状态。Client在PredictedSimulationSystemGroup中仅对Simulate启用的本地玩家复用ActorTick.Advance，读取真实Command历史；视图消费预测State，HUD与事件继续用权威State。

**Tech Stack:** Unity6000.3.10f1、NfE1.14.3、Entities1.4.4、Windows IL2CPP。

## 固定边界

- Ghost模式改OwnerPredicted，NPC/其他玩家继续插值；新Schema命名v5。CombatPredictedState通过GhostComponent限定AllPredicted并OnlyPredictedClients，不为所有远端角色复制第二份State。
- 组件包含State、SimulationTick、NetworkTick和CombatTickInputState；后者连同HighWater必须参与框架恢复，避免回滚后重复触发按键。服务器复制当前生命resolver状态，不以LastSequence代替跨生命HighWater。
- 纯CombatActorPrediction.TryAdvance以成对锚点映射当前网络tick，最多4个连续子tick，按每个子tick调用resolver再ActorTick；无输入也推进已有动作和死亡保持。拒绝无效/倒退/超范围tick不改状态。
- 不预测命中、伤害、奖励或复活，Respawn位在Client模拟前屏蔽；权威死亡可取消本地动作。客户端只编排本地移动/动作表现，不生成可靠战斗事件。
- 为明确离散60Hz语义，Client跳过partial tick，初版只在完整tick推进；沿用框架默认预测batch1，纯函数仍支持最多4步。真实角色规则移动/动作步长保持1/60，不把partial当完整tick重复推进。
- System只在真实连接身份匹配且Simulate启用时更新预测组件；不写CombatGhostState、服务端DotsCombatWorld或表现Transform。组件身份失配或预测tick落后权威时回退权威显示；过大回放差值不推进并等待后续快照恢复，不能跨Session/Generation借用状态。
- facade增加LocalPrediction/PredictionTick/HasPrediction，视图仅IsLocal时消费；PlayerSnapshot、HUD、输入ObservedTick、事件生命周期仍读权威State。远端Catmull-Rom原路径保持。
- 同一角色RPC兼容路径不参与本地预测；服务端在预测组件标记CommandDriven。断线、退场和新Generation由World/ghost生命周期清理，collector清旧队列。

## 任务

- [x] 定义CombatPredictedState与纯CombatActorPrediction；EditMode先stub RED，再GREEN覆盖移动/动作、重复tick、边界/回绕、恢复后不重复按键、死亡/Respawn屏蔽、无输入动作推进与原权威值不变。
- [x] prefab增加组件和OwnerPredicted模式，Publish复制真实resolver状态；分批验证并提交。已有权威/远端测试必须通过。
- [x] 新增真实UDP PlayMode先RED：本地有PredictedGhost、远端无预测；输入未确认前预测先移动，动作回放由纯规则测试覆盖；人为扰动预测位置后新快照恢复并重演收敛，原权威组件不被Client预测写入。再接System最小GREEN，记录完整/重复预测步计数。
- [x] facade与NetworkCombatController分别接入预测表现，先用场景回归RED/GREEN，保持HUD与事件权威隔离。
- [x] 相关EditMode、完整PlayMode、Release IL2CPP和三进程UDP新增PREDICTION证明，runner先拒绝旧日志；记录构建来源和hash。人工手感、弱网视觉对照、容量/性能不计为通过。
- [x] 更新AGENTS、各计划和development验证文档，保留真实失败；独立审查只在实际完成时记通过。

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode -Filter StarEra.Tests.CombatActorPredictionTests
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode PlayMode -Filter StarEra.Tests
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1 -Configuration Release -TimeoutSeconds 3600
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-NetworkSmoke.ps1 -TimeoutSeconds 60
```

代码路径前缀Assets/StarEra/Runtime/Networking或Tests。时间锚点和Command传输的功能证据可合并本轮构建验证；不能把隔离的算法或时间基础标为完整预测。

2026-10-30结果：纯预测7/7、完整EditMode557/557、完整PlayMode63/63、后补Command生命周期相关3/3，Release IL2CPP及真实UDP三独立进程通过。两Client均提供重复预测与20米误差恢复证明。具体来源、原始失败与未验收范围见docs/development/local-prediction-verification.md；未取得有效独立审查。
