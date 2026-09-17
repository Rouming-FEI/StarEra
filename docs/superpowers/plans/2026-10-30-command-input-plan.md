# 按tick输入迁移 Implementation Plan

> **For agentic workers:** 使用executing-plans和TDD。主代理独占Unity、Git和模拟日期；源码在Unity运行期间冻结。

**Goal:** 按2026-10-30用户确认的A，将在线Client输入从RPC迁到Netcode ICommandData，为框架回滚提供实际按tick的输入历史。

**Architecture:** CombatTickInput含目标Tick、原始采样OriginTick、连接/生命身份和递增Sequence。GhostInputSystemGroup中的收集器写入框架命令缓冲，显式CommandTarget只指向该连接角色。Server按batch内各子tick读命令，经纯resolver校验后调用共享战斗模拟；RPC仅保留迁移测试，单角色输入来源互斥。

**Tech Stack:** Unity6000.3.10f1、NfE1.14.3、Entities1.4.4、Windows IL2CPP。

## 固定语义

- 用户已确认Command与框架回滚路线，不采用RPC估算时间预演。时间锚点先按prediction-timeline-plan实现，预测本身另有明确验收，不以传输完成冒充回滚完成。
- ICommandData.Tick使用NetworkTime.InputTargetTick，持有的旧输入每tick写入当前槽；OriginTick不刷新，移动仅在原始tick起不足6tick保留。GetDataAtTick允许取最近过去命令，最多过旧6tick。
- 同一Sequence的按键只消费一次；重复命令可保留移动/朝向。新序号在OriginTick起120tick内可首次执行，超过窗口丢弃；这是有界命令流，不能承诺所有单次按键在任意丢包下都交付，状态以服务端为准。
- 身份使用实际Server连接的SessionId/Epoch/ActorId/Generation，ObservedTick不得超前或落后超过120；非有限值、越界向量、非法按键和倒退序号拒绝。换代清确认但保留连接HighWater。
- Client输入提交队列最多8条；只在InputTargetTick推进时取一条。重复tick不消耗更多按键，时钟回退保留已有槽，不用墙钟猜目标tick。断线/换代清队列与持有意图。
- 一旦某角色选择RPC或Command，另一来源拒绝；断线清来源，新连接重新选择。旧RPC测试保留，正式NetworkCombatClient.TrySend使用Command；不同时驱动同一角色。
- 命令缓冲由Netcode有界历史管理，使用AddCommandData/GetDataAtTick；原生存储归World，不借用跨帧DynamicBuffer。schema新增缓冲推进ghost名称版本。

## 任务

- [x] CombatTickInput.cs集中定义命令、纯状态与resolver；EditMode先stub RED，再GREEN覆盖时效、身份、去重、移动超时、回绕、确认和换代。
- [x] prefab加入命令缓冲，先编译与已有UDP测试；每1–2文件及meta提交。
- [x] CombatTickInputSystem.cs在GhostInputSystemGroup收集并设置本地CommandTarget；NetworkCombatClient.TrySend提交邮箱。真实UDP先RED证明服务端没有消费，再接Server最小消费者GREEN。
- [x] CombatServerTickInput.cs绑定实际连接与ghost，在每个模拟子tick解析输入；Publish同时复制resolver确认，保留既有RPC源互斥与清理。覆盖伪造、重复、断线/换代和实际按tick历史。
- [x] 完整PlayMode、相关EditMode、IL2CPP构建与三独立进程验证；UDP PlayMode校验网络tick映射，原生PREDICTION证明保留有效网络锚点与真实Command历史。构建期间冻结源码，记录来源和hash。
- [x] 更新本计划、AGENTS及development证据；链接后续本地预测验证，Dedicated、弱网容量继续保留未验收状态。

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode -Filter StarEra.Tests.CombatTickInputTests
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode PlayMode -Filter StarEra.Tests
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1 -Configuration Release -TimeoutSeconds 3600
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-NetworkSmoke.ps1 -TimeoutSeconds 60
```

代码位于Assets/StarEra/Runtime/Networking和Tests；本批按tick传输是预测接线的前置阶段，后续OwnerPredicted组件必须进入PredictedSimulationSystemGroup并实测纠偏才可声明本地预测通过。

2026-10-30验证：Command规则17/17、完整EditMode557/557、完整PlayMode63/63、后补邮箱/复活相关3/3，Release IL2CPP及三独立进程UDP通过。本地预测已按独立计划接通，具体来源、失败记录与限制见docs/development/local-prediction-verification.md。
