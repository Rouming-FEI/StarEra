# 预测时间线基础 Implementation Plan

> **For agentic workers:** 使用executing-plans与TDD。主代理独占Unity、Git和模拟日期游标；复用graybox-combat工作树，Unity运行期间冻结源码。

**Goal:** 为已批准的M3本地预测建立可验证的战斗tick与Netcode网络tick映射，先完成Command迁移与RPC预演两条路线共用的基础。

**Architecture:** 同一CombatGhostState携带SimulationTick及其对应的SnapshotNetworkTick。纯函数以31位NetworkTick差映射到64位战斗tick；消费者必须验证Session/Actor/Generation后使用，同一快照的成对锚点不可拆用。

**Tech Stack:** Unity6000.3.10f1、NfE1.14.3、Entities1.4.4、Windows IL2CPP。

## 边界与待定路线

- 2026-10-30已向用户提出A：迁移按tick的Command输入与框架回滚（推荐），B：保留RPC进行有界预演。依赖该选择的输入协议与预测系统等待回答；本批锚点对两者均必要，不更改现有输入消费和角色表现。
- 现有CombatNetworkClock在任意网络起点创建独立的战斗tick；不能假设两者数值相等或使用本地墙钟补齐。
- `SnapshotNetworkTick`为NetworkTick.SerializedData，记录Publish所对应的ServerTick。一个batch有1–4个子tick，锚定最后一个，SimulationTick是该次Publish的战斗终点。
- `CombatTickMapping.TryMap`仅接受有效网络锚点/目标、正战斗锚点及相对距离绝对值不超过256的输入；支持过去、未来、31位回绕，拒绝64位上溢/零tick/下溢。失败时输出零，不修改锚点或时钟。
- 新Schema推进角色ghost到v3，Client/Server同步更新；新增字段不把确认、模拟时间或表现时间混为一谈。
- `NetworkActorSnapshot`只复制同份快照的锚点，消费者据此映射；映射API返回离散tick，不替代fraction插值，也不决定输入应发往哪个tick。
- 影响范围已搜索：CombatGhostState/Factory、CombatServerSystem.Publish、NetworkCombatClient及全部快照测试；RemoteSmoothingSystem继续用真实槽头历史，新增字段不改变其时间来源。

## 任务1：纯映射

- [ ] 新建Runtime/Networking/CombatTickMapping.cs及Tests/EditMode/CombatTickMappingTests.cs。先stub返回false验证RED，再覆盖相对偏移、回绕、距离界限、无效tick和ulong边界GREEN。
- [ ] 使用实际安装NetworkTick.TicksSince和SerializedData；测试含new NetworkTick(0x7ffffffe)后Add(3)的正向跨回绕，反向也覆盖。256边界可接受、257拒绝。
- [ ] 验证并按1–2逻辑文件提交（含Unity生成meta）。

## 任务2：真实快照锚点

- [ ] CombatGhostComponents增加`[GhostField] public uint SnapshotNetworkTick`；CombatGhostFactory命名v3，先编译/既有联机回归，再提交两文件。
- [ ] PlayMode新增或扩展真实UDP测试，先RED：同Session的不同快照，网络tick差必须等于战斗tick差；锚点非零，batch不丢子tick。再Publish最小接线GREEN。
- [ ] NetworkActorSnapshot复制SnapshotNetworkTick并以真实UDP断言与ghost原值一致。映射相邻历史tick应精确得到对应SimulationTick，跨生命不得用旧缓存。

## 任务3：证据

- [ ] 相关EditMode及完整PlayMode通过后，普通Release IL2CPP构建和三进程UDP验证新增锚点；构建期间冻结源码，记录来源及hash。
- [ ] 更新AGENTS和docs/development/prediction-timeline-verification.md，标明只完成时间基础、尚未本地预测；用户路线回答后再接Command或预演计划，不把本批标记完整M3。

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode -Filter StarEra.Tests.CombatTickMappingTests
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode PlayMode -Filter StarEra.Tests
```

代码路径前缀Assets/StarEra/Runtime或Tests。预测路线待答不影响本批共用基础；主代理只读复核与测试不替代有效独立审查。
