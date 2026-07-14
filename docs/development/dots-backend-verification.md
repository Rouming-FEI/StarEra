# ECS 战斗后端验证

实际开发与验证日期：2026-10-13、2026-10-15（Asia/Shanghai）。Git 时间按用户要求使用模拟日程，不代表实际工作日期。本段属于 M2 后端接入；姿态 Jobs 与正式压力采样另行验收。

## 已落地合同

- 主工程固定 Entities 1.4.4、Burst 1.8.28、Collections 2.6.4、Mathematics 1.3.3；Collections 从 2.6.2 升级。manifest 与 lock 一同维护。
- DotsCombatWorld 独占 ECS World，真实创建 ActorComponent、LocalTransform；系统没有注册到默认 PlayerLoop。
- SnapshotJob → AdvanceActorsJob → 并行 FindHitsJob → 串行 ResolveHitsJob → CommitActorsJob 依次依赖。AI 读取 tick 开始快照；伤害按攻击者、目标稳定 ID 结算。
- 参考与 DOTS 共用 CombatSpawn、ActorTick、CombatRules、EnemyBrain、HitMath。输入批次完整校验后才预留 tick，无效命令可重试。
- Update 收集最多四个 tick 后调度；LateUpdate 才等待并发布状态、分发整帧事件。Controller 执行顺序为 -100，早于默认优先级 HUD 和 +100 镜头；同步 Step 保留给录制回放和显式测试。
- Native 缓冲由系统持有；每 tick 的 NativeStream 沿消费依赖释放，释放 handle 纳入最终链。停用时完成并分发待发布事件，销毁时释放 World。
- 调度异常可能已有作业写入 ECS，不能回滚成旧 tick。门面进入 faulted 状态，拒绝继续使用，只允许 Dispose 后重建；输入校验失败不触发该状态。

AdvanceActorsJob 使用 BurstDiscard 的 ref bool 模式写入单字节诊断，只有稳定 ID 1 写入；Complete 后才发布 BurstActive。它证明实体推进作业的实际执行路径，不代表逐个验证全部作业的 Burst 路径。Editor 同步编译用于稳定诊断，首帧编译时间不参与性能结论；Player 使用 AOT。

## 回放与边界

固定 seed=424242，各运行 1200 tick，32 个玩家命令。每 tick 精确比较全部 15 个离散字段及事件数量、顺序、值；五个姿态字段先检查有限数，再使用 0.0001 的距离容差。

| 总实体 | 玩家 | 小怪 | 精英 | 死亡事件 | 复活事件 |
|---:|---:|---:|---:|---:|---:|
| 200 | 32 | 160 | 8 | 351 | 194 |
| 500 | 32 | 448 | 20 | 658 | 452 |

| 回放 | 普攻1 | 普攻2 | 普攻3 | 闪避 | 突进 | 范围斩 |
|---|---:|---:|---:|---:|---:|---:|
| 200实体 | 139 | 133 | 128 | 138 | 141 | 142 |
| 500实体 | 128 | 120 | 115 | 136 | 131 | 126 |

这些数量来自实际事件计数，测试要求每类均非零。它们是规则对照，不是同屏性能或真实网络容量结果。

20 组定向用例覆盖非法批次原子性、队列重试、反序命令下低 ID 致死归属、闪避免伤最后/下一 tick、快照索敌、等距目标、索敌/普攻射程边界、地图夹取，以及四 tick 的 Hit/Died 顺序累积。

## 已复现并修复

| 问题 | RED | GREEN |
|---|---|---|
| 停用控制器漏掉待发布受击反馈 | playmode-20261013-205020-8249.xml：预期白色、实际蓝色 | playmode-20261013-205246-4315.xml：1/1 |
| NaN 姿态被距离比较放过 | editmode-20261013-205126-8513.xml：30组中10组失败 | editmode-20261013-205844-2323.xml：包含全部30组，117/117 |
| 没有实际 Burst 执行诊断 | editmode-20261013-205521-2247.xml：实际标记缺失 | editmode-20261013-205642-6047.xml：1/1 |
| 部分调度失败后仍可排队 | editmode-20261015-212415-4033.xml：预期拒绝、实际接受 | editmode-20261015-214023-7837.xml：1/1 |
| Unity 提前销毁 World 后重复释放 | editmode-20261015-215028-5988.xml：已销毁系统抛出异常 | editmode-20261015-215139-7715.xml：120/120 |

所有 XML 位于工程 Logs/。故障注入仅在测试内使自有 Hits 容器失效，让 ResolveHitsJob 调度在实体推进之后失败；确认原生位置已改变、已发布 tick 仍为零、继续排队/调度/发布均被拒绝，最终 World 已释放。

该故障会在 OnUpdate 展开异常清理前触发 Unity 原生 panic 回调，输出一条 ECS 依赖诊断。测试使用 LogAssert.Expect 精确接受此消息，其余错误继续失败；没有关闭泄漏检测、Job Debugger 或忽略任意失败日志。正常路径的依赖链并未因此改写。

managed fallback 测试暂时关闭 Editor Burst、确认 BurstActive=False，再恢复原设置；实际 Burst 测试确认发布前保持旧标记，发布后为 True。

退出问题最先由真实 Player 检出：player-smoke-20261015-214814-2929.log 虽返回0，仍包含已销毁 SystemBase 的 InvalidOperationException，包装脚本因此正确判失败。Unity 默认退出代理会 DisposeAllWorlds，包括独立 World；门面现在用 World.IsCreated 防止重复操作，控制器不再向已释放 World 发布结果。回归包含仍有待发布作业时由框架先销毁 World，验证随后门面释放无异常。

## 复现与验收边界

在功能工作树 C:/Users/Rouming/.codex/worktrees/graybox-combat/StarEra 中执行：

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode PlayMode
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Smoke.ps1 -TraceLeaks -Simulation Reference
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Smoke.ps1 -TraceLeaks -Simulation Dots
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Smoke.ps1 -TraceLeaks -NativeQuit -Simulation Dots
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Smoke.ps1 -TraceLeaks -NativeQuit -ExpectFailure -Simulation Dots
```

Player 为 Windows x64 IL2CPP Development、1920×1080、Balanced，实际使用 RTX4060 Laptop GPU。Reference 为默认后端，--dots 启用 DOTS。冒烟仍以同步单步覆盖完整技能与死亡复活，末尾单独调用正常帧排队入口，检查发布前 tick 不变、LateUpdate 后前进两个 tick；这项行为证明不作为异步性能采样。

Run-Smoke 核验模拟后端、实际实体数、作业 Burst 标记、异步发布和 AOT DLL，并检查退出码、异常/泄漏日志、截图尺寸/新鲜度/非单色。失败注入必须带独立标记并返回2，进程返回0仍不能豁免异常。截图已人工读取确认角色、场地及 HUD 有效，不代表物理键鼠与手感验收。

ActorView 根姿态目前仍由主线程逐个回写；下一段按已批准设计加入 IJobParallelForTransform，再做 200/500 同屏、三模式、普通 IL2CPP Player 的正式采样。当前没有帧时间、主线程降幅或网络带宽结论，没有宣称 M2 完成。真实模型/动画负载、32连接、AOI、地图流式加载及 Lua 热更新仍按后续里程碑推进。

## 最终运行记录（2026-10-15）

| 检查 | 结果 | Logs/ 下的原始记录 |
|---|---|---|
| 全量 EditMode | 120/120，失败0、跳过0 | editmode-20261015-215139-7715.xml |
| 全量 PlayMode | 13/13，失败0、跳过0 | playmode-20261015-220521-6660.xml |
| Windows IL2CPP Development | Succeeded，错误0、警告0 | windows-build-20261015-220651-1638.log |
| DOTS 正常退出，第1轮 | PASS，返回0 | player-smoke-20261015-220913-4575.log |
| DOTS 正常退出，第2轮 | PASS，返回0 | player-smoke-20261015-220947-3752.log |
| DOTS 正常退出，第3轮 | PASS，返回0 | player-smoke-20261015-221013-1069.log |
| DOTS 失败注入 | PASS，独立标记存在、返回2 | player-smoke-20261015-221106-8043.log |
| Reference 显式退出 | PASS，返回0 | player-smoke-20261015-221134-4954.log |
| Reference 失败注入 | PASS，独立标记存在、返回2 | player-smoke-20261015-221203-7714.log |
| DOTS 显式退出 | PASS，返回0 | player-smoke-20261015-221232-2874.log |

最终构建运行时代码对应提交 a37b1d6，构建耗时1分2.00秒。两个后端均为10实体/10视图、Generation=2、动作掩码126、累计伤害140、moved=True；参考 tick=496，DOTS 因末尾异步发布探针额外推进两个 tick，最终为498。

所有 DOTS 轮次均记录 burst=True、entities=10、deferred=True、published=True。三轮正常退出用于复核曾出现的退出顺序问题，未据此宣称覆盖所有退出时序。最终七轮均保持 EnabledWithStackTrace，日志没有报告运行异常或 Leak Detected；AOT 库与有效1080p截图检查通过。完整回放仍在 Editor 中运行，尚未把200/500回放迁移为独立Player对照，更没有用它替代性能采样。

PlayMode 包含真实 SceneManager 场景卸载及重建，验证旧控制器销毁、新世界从 tick0、初始位置/生命/Generation 开始；30FPS 双 tick 受击反馈在发布后显示，并在超时后恢复，后续帧不会重播。

规格与安全审查分别核对了快照、ID顺序、Native所有权、事件发布和异常路径。审查发现的 NaN 漏洞、停用漏事件、调度失败复用均已用行为回归处理；退出顺序问题由实际Player补充检出并修复。静态审查不另计为测试次数。
