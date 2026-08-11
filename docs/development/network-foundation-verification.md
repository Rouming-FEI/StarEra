# M3 网络依赖与默认启动验证

实际验证日期：2026-10-24。Git回溯时间不代表实际运行日期。

本批完成主工程网络依赖和默认启动隔离，尚未完成权威联机。后续按[网络接入计划](../superpowers/plans/2026-10-24-network-foundation-plan.md)推进。
后续进展：同日已完成显式网络入口和普通IL2CPP三进程UDP连接/退出，见[会话验证记录](network-session-verification.md)。下文保留基础接入批次的实际边界，不将后续结果改写为当时已执行。
用户已要求整体功能优先：既有M2压力证据保留，10%目标和长时间性能矩阵后置，不再等待前台压测时段才开发下一模块。

## 安装与依赖

通过ProjectBootstrap.InstallNetworkingDependencies调用Unity Package Manager Client API；未手写manifest或lock。
实际解析结果及两个直接依赖已在Packages/manifest.json与packages-lock.json锁定：

| 包 | 实际版本 | 主工程状态 |
|---|---|---|
| com.unity.netcode | 1.14.3 | 新增直接依赖，depth=0 |
| com.unity.transport | 2.6.0 | 新增直接依赖，depth=0 |
| com.unity.entities | 1.4.4 | 原版本保持 |
| com.unity.burst | 1.8.28 | 原版本保持 |
| com.unity.collections | 2.6.4 | 原版本保持 |

安装器编译/保存日志：Logs/m3-ImportAndSave-20261024-185321-7712.log。
实际UPM日志：Logs/m3-InstallNetworkingDependencies-20261024-185413-8086.log。
两次Editor均退出0；安装器输出上述实际版本，后续PlayMode与EditMode编译及运行未发现编译错误。
Unity自动生成NetCodeClientAndServerSettings.asset与NetCodeServerSettings.asset，已连同依赖加入版本管理；没有手写其YAML或GUID。

## 默认启动回归与修复

新增黑盒PlayMode用例读取真实默认injection world及World.All，不直接调用项目bootstrap或创建替代World。
仅安装网络包后的RED确认为Expected Game / Actual GameServer，说明包默认bootstrap接管了原离线入口。

项目StarEraBootstrap派生ClientServerBootstrap，先设AutoConnectPort=0，再返回false且不调用base.Initialize；Entities继续执行原Game World初始化。
该组合入口位于Runtime根部的Assembly-CSharp，纯Simulation与Dots程序集没有新增Netcode依赖。
默认不自动创建Server、Client或ThinClient World；后续联网入口将显式创建网络World。

独立源码审查指出Player通过反射发现bootstrap；已给派生类直接标注UnityEngine.Scripting.Preserve，保留类型及默认构造器，并增加一次启动诊断日志。
此修正不等于IL2CPP运行证明；新增网络版本的实际Player构建/裁剪验证仍待完成。

```text
RED: PlayMode total=1 passed=0 failed=1
  Logs/playmode-20261024-192554-8619.xml
GREEN: 完整PlayMode total=33 passed=33 failed=0
  Logs/playmode-20261024-192958-3951.xml
补Preserve/启动日志后: PlayMode total=1 passed=1 failed=0
  Logs/playmode-20261024-193714-2971.xml
相关战斗/DOTS/压力入口EditMode: total=52 passed=52 failed=0
  Logs/editmode-20261024-194020-1777.xml
```

上述回归覆盖原灰盒、场景生命周期和新的默认World角色；没有重跑性能矩阵或将Editor帧时间解释成Player性能收益。
启动修复提交292d04a，黑盒回归c60a46a，包锁3ef8ff2；Unity生成的两份Netcode构建设置为f40b7e0。

## 后续功能与未覆盖项

- 增加显式服务端/客户端启动、真实UDP连接和两个独立客户端，复用DotsCombatWorld作为服务端权威核心。
- 服务端验证连接与ActorId所有权，客户端只发送意图；定义退场槽位、Generation及事件生命周期，避免仅销毁ghost而残留可战斗角色。
- 贯通输入、权威结果复制后，再接本地预测/校正、远端时间戳缓冲与Catmull-Rom、AOI/Interest。
- 本机未发现Dedicated Server构建模块，仍须补齐模块并实际出服务端包；普通Player的headless运行不能代替Dedicated Server验收。
- 本批未运行新网络版本的IL2CPP Player、独立进程连接、弱网、32连接容量、带宽或性能验收；已有隔离UDP实验也不能替代这些项目。
