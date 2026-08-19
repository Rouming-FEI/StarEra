# 在线输入与角色表现 Implementation Plan

> **For agentic workers:** 沿已批准M3范围执行TDD；主代理独占Unity、Git和日期游标，Unity运行期间冻结源码。继续现有隔离工作树，不另建主工程。

**Goal:** 两个真实Client只能控制各自当前生命的Player，服务端执行移动/技能；在线场景复用键鼠、相机和角色表现。

**Architecture:** 首个功能闭环使用有界可靠RPC输入，服务端按实际SourceConnection映射角色，再送入固定tick模拟。Client只发送意图、读取权威ghost，不恢复离线模拟；此阶段本地玩家承受网络延迟，预测另接。

**Tech Stack:** Unity6000.3.10f1、NfE1.14.3、Transport2.6.0、Entities/Burst、现有Input System与ActorView。

## 约束与数据流

- 新`CombatInputRequest`带SessionId、Epoch、ActorId、Generation、Sequence、ObservedTick、Move/Aim、Buttons。上述echo身份只用于比较，权限来自SourceConnection的已Join/未断开连接及服务端绑定。
- 不使用客户端Tick驱动模拟。ObservedTick是已收到的权威ghost时间，仅作时效检查：非零、不超前、不老于120个server tick；当前Step时钟始终由Server网络tick决定。
- 每连接队列最多8条，严格递增非零ulong Sequence；全部校验通过才推进高水位。重复/旧序号、其他角色/生命、NaN/Infinity、轴分量绝对值大于1、未知按钮均拒绝并计数。
- 每模拟tick每角色最多消费一条，按键边沿只消费一次。移动最多延续最后已接收意图6tick，随后自动归零；不长期复用失联输入。队列满拒绝，不静默合并技能边沿；重复消息不重放技能。
- 入队和消费都校验当前Generation；复活换代清旧队列/移动，但连接Sequence不回退。断开先删除输入buffer，再退场。首版每Server更新最多处理256条RPC、每连接最多16条，所有收到消息均销毁，过量只拒绝，不让RPC驻留。
- Server/Client均消费错向输入RPC，Client直接拒绝并断开实际源连接。Client发送频率30Hz，单渲染帧最多发送一次，不补发卡顿期间的整批旧输入。
- 在线Client使用单独controller，动态views以ActorId/Generation管理，断线/停用回收；Server保持无输入/相机/HUD。HUD复用现有布局，只抽取只读快照入口，不新增视觉资产。
- 本批不宣称预测/校正、关键事件可靠交付、弱网性能或容量验收。可靠输入只是首个功能路径，后续预测接入时复核传输/确认与输入历史。

## 任务1：输入边界

- [ ] 新增`Runtime/Networking/CombatInputRequest.cs`、`CombatInputBuffer.cs`及`Tests/EditMode/CombatInputBufferTests.cs`。先stub运行RED，再实现身份、序号、时效、容量、按键单次与移动超时、换代清理的GREEN。
- [ ] Search实际调用方后在`CombatServerSystem`接收RPC，按SourceConnection绑定查buffer，受控tick消费；新增状态计数Accepted/Rejected，不让非法数据进入Step异常。
- [ ] 新增`Tests/PlayMode/NetworkCombatInputTests.cs`，先真实UDP RED再GREEN：自己移动、伪造他人/旧代/非法数值不移动、技能只执行一次、断线队列不落到新生命。
- [ ] 每1–2文件及meta及时提交，保留真实失败XML。

## 任务2：在线客户端表现

- [ ] 新增`NetworkCombatClient`只读session快照/发送意图接口，Client程序集不直接依赖Netcode；其发送入口从真实连接与自身ghost获取权限echo及递增序号。
- [ ] 新增`Client/NetworkCombatController.cs`，CombatSceneController在线Client分支初始化它，保留离线禁用与Server隔离；复用Player/Enemy/Elite prefab、CombatInput、OrbitCamera。
- [ ] `CombatHud`增加只读快照入口供在线controller调用，现有离线Controller序列化字段保持；更新测试覆盖动态视图/归属/断线、HUD与owner停用回收，不编写实现镜像测试。
- [ ] 运行相关EditMode与完整PlayMode，修复真实问题；视图视觉/键鼠手感若无人工验证，明确限制。

## 任务3：实际Player闭环

- [ ] 三进程smoke增加确定性输入/权威移动或动作证据，先拒绝缺少输入证明的旧日志，再构建普通Windows IL2CPP验证。Server仍不运行Lua，Client不裁决伤害。
- [ ] 检查构建来源、Player日志、Git日期与工作区；更新`docs/development/network-input-verification.md`和本计划，独立审查能执行才记作通过。

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode -Filter StarEra.Tests.CombatInputBufferTests
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode PlayMode -Filter StarEra.Tests
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1 -Configuration Release -TimeoutSeconds 3600
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-NetworkSmoke.ps1 -TimeoutSeconds 60
```

源码路径前缀Assets/StarEra/。原有离线/benchmark回归仍保留；性能专项按用户要求后置，不将功能通过写成性能达标。
