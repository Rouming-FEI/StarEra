# ECS 战斗后端 Implementation Plan

> **For agentic workers:** 按 executing-plans/TDD 顺序实施；Native候选与串行结算可由独立子代理负责，主代理管理World、系统、Unity进程及Git。

**Goal:** 交付真实 Entities/Burst 战斗后端，支持异步排队并与统一快照参考世界逐tick对照，在IL2CPP Player中运行。

**Architecture:** 独立World仅含ActorComponent和LocalTransform；DisableAutoCreation SystemBase显式推进。系统持有原生缓冲区与依赖，输入先校验，主线程仅在发布结果或销毁时完成作业。

**Tech Stack:** Unity6000.3.10f1/HDRP17.3.0、Entities1.4.4、Burst1.8.28、Collections2.6.4、Mathematics1.3.3。

依据：docs/superpowers/specs/2026-10-13-dots-combat-design.md。参考基线55项EditMode与8项PlayMode已通过；人工手感待验收。当前段不产生200/500性能结论。

2026-10-15 实施补充：门面增加 IsCreated 与 BurstActive，作业实际执行标记只在结果完成后发布；调度失败后锁定世界，只允许释放重建。Unity 默认退出代理可能先销毁独立 World，门面与控制器都检查原生存活状态。Controller 使用 -100 的执行顺序，先于默认优先级 HUD 和 +100 镜头发布结果。完整结果见 docs/development/dots-backend-verification.md。

## 文件职责与合同

| 路径（相对Assets/StarEra） | 职责 |
|---|---|
| Editor/ProjectBootstrap.cs | 固定DOTS依赖安装入口 |
| Runtime/Dots/StarEra.Dots.asmdef | 依赖Simulation、Entities、Transforms、Collections、Burst、Mathematics |
| Runtime/Dots/CombatComponents.cs | ActorComponent(State/Brain)、CommandSlot(Value/Present) |
| Runtime/Dots/CombatEntityJobs.cs | 快照、共享ActorTick推进、状态与LocalTransform回写 |
| Runtime/Dots/CombatHitJobs.cs | 并行候选与串行命中/事件结算 |
| Runtime/Dots/CombatSimulationSystem.cs | 所有权、容量、OnUpdate调度、OnDestroy释放 |
| Runtime/Dots/DotsCombatWorld.cs | 逻辑ID映射、校验、排队/发布/同步Step/Dispose |
| Runtime/Simulation/CombatSpawn.cs | 共用出生状态，避免两个后端复制规则 |
| Tests/EditMode/DotsCombatTests.cs | 出生、移动、技能、事件、生命周期与回放对照 |
| Runtime/Simulation/ICombatWorld.cs | 只读逻辑世界合同，保留两个Step入口 |
| Runtime/Client/CombatSceneController.cs | 选择后端、帧调度与发布，单步测试入口 |

ActorComponent implements IComponentData，字段 ActorState State、EnemyState Brain。CommandSlot 为非托管结构，字段 CombatCommand Value、byte Present；命令缓冲长度capacity×4，以slot×capacity+actorId-1索引。实体ID由门面分配，不等同Entity.Index。

门面 DotsCombatWorld(int capacity=1024) 实现ICombatWorld与IDisposable：ActorCount/EntityCount、Tick（已发布）、ScheduledTick（已预留）、Actors/Events只读，SpawnActor/GetActor/Step沿用参考签名；新增QueueTick(ulong,IReadOnlyList<CombatCommand>)、ScheduleQueuedTicks()、Complete()。最多排四tick；运行中排新帧、超容量、重复命令或非连续tick均拒绝。无效输入不改变已发布Tick/状态/事件。

系统public Initialize(int capacity)、ActorCount、QueuedCount、FirstTick；公开Buffers中的Before/After/Results/Commands/Events供门面设置及发布，最终JobHandle通过PendingHandle只读获取。所有Native所有权仍在系统；门面不释放这些缓冲。事件列表每帧清一次，保存帧内所有tick。

## 任务 1：依赖安装与基线

- [x] ProjectBootstrap新增InstallDotsDependencies，使用现有异步Poll，精确添加三包。Poll记录math/tests与三包解析版本。无-quit启动Editor，完成后自动退出。

```csharp
public static void InstallDotsDependencies()
{
    deadline = EditorApplication.timeSinceStartup + 600;
    request = UnityEditor.PackageManager.Client.AddAndRemove(new[] {
        "com.unity.entities@1.4.4", "com.unity.burst@1.8.28", "com.unity.collections@2.6.4" });
    EditorApplication.update += Poll;
}
```

- [x] 读取实际manifest/lock，确认版本及Collections升级；导入/编译与55项EditMode通过后分别提交工具、manifest/lock。

## 任务 2：出生与独立ECS所有权

- [x] 新建Dots asmdef、给EditMode测试添加Dots引用，Unity生成meta。新增下列出生测试；用临时默认门面编译红灯，不提交占位实现。

```csharp
[Test]
public void SpawnCreatesAnEcsEntityAndPublishedState()
{
    using var world = new DotsCombatWorld(8);
    int player = world.SpawnActor(ActorKind.Player, new float2(16));
    Assert.That(world.EntityCount, Is.EqualTo(1));
    Assert.That(world.GetActor(player).Health, Is.EqualTo(100));
    Assert.That(world.GetActor(player).Generation, Is.EqualTo(1u));
}
```

- [x] CombatSpawn.Create(id,kind,position)提取参考世界出生函数体；GetActor、命令异常语义保持原样。Dots门面用new World、GetOrCreateSystemManaged<CombatSimulationSystem>、CreateEntity/SetComponentData创建ActorComponent与LocalTransform，不登记默认PlayerLoop。
- [x] 系统Initialize预分配capacity状态、capacity×4命令、命中集合、过期键与事件列表；容量范围1..1024。异常初始化释放已创建资源；Dispose幂等，销毁前完成依赖。
- [x] 添加非法出生不消费ID、容量上限、重复Dispose/Dispose后拒绝、多个World彼此隔离测试，红→绿后小批提交。

## 任务 3：移动/AI与异步发布

- [x] 先加60tick移动与同tick多玩家/快照边界测试，确认门面尚未推进而红灯。系统OnUpdate中实现下列依赖链；IJobEntity须partial并在System内调用。

```csharp
var handle = new ClearEventsJob { Events = Events }.Schedule(Dependency);
for (int slot = 0; slot < QueuedCount; slot++)
{
    ulong tick = FirstTick + (ulong)slot;
    handle = new SnapshotJob { Before = Before }.ScheduleParallel(actorQuery, handle);
    handle = new AdvanceActorsJob { Before = Before, After = After, Results = Results,
        Commands = Commands, CommandOffset = slot * Capacity, Count = ActorCount, Tick = tick }
        .ScheduleParallel(actorQuery, handle);
    // 任务4接入候选/伤害，回写必须位于其消费依赖之后。
    handle = new CommitActorsJob { After = After }.ScheduleParallel(actorQuery, handle);
}
Dependency = handle;
```

SnapshotJob.Execute(in ActorComponent) 写Before[State.Id-1]；AdvanceActorsJob.Execute(ref ActorComponent) 只读Before选最近存活玩家，调用共享ActorTick.Advance，写自己组件Brain、After和Results。以逻辑ID写数组的并行安全限制仅在唯一ID校验成立时解除。

CommitActorsJob.Execute(ref ActorComponent,ref LocalTransform) 写最终ActorState以及(X,1,Z)/LookRotationSafe朝向，保留Scale=1。全部作业标注BurstCompile(Strict,High)，没有托管字段或GameObject访问。

- [x] QueueTick先完成整批校验，再写独占命令槽和预留tick；ScheduleQueuedTicks只调用system.Update并保存handle，不Complete。Complete等待最终链，复制有序状态与帧事件到复用managed列表，更新已发布Tick。没有结果时GetActor读取上一次发布状态。
- [x] 逐tick比较参考后端的离散字段和事件，位置/朝向误差<=0.0001；比较不能跳过死亡、免伤或碰撞边界。
- [x] 添加“Queue→Schedule后状态仍旧→Complete后发布”、运行中排队/出生拒绝、四tick上限、空世界空命令推进和Dispose等待作业的行为测试。全回归通过后提交。

## 任务 4：并行候选与有序伤害

- [x] 加普攻、突进、范围斩、双方生命周期及多攻击者致死的对照红灯；Native候选作业每源独占一行、目标递增写入。

```csharp
var candidates = new NativeStream(ActorCount, Allocator.TempJob);
var producer = new FindHitsJob { States = After, Count = ActorCount, Tick = tick,
    Writer = candidates.AsWriter() }.Schedule(ActorCount, 32, handle);
var resolver = new ResolveHitsJob { States = After, Results = Results, Count = ActorCount,
    Tick = tick, Reader = candidates.AsReader(), Hits = Hits, Expired = Expired, Events = Events }
    .Schedule(producer);
var commit = new CommitActorsJob { After = After }.ScheduleParallel(actorQuery, resolver);
handle = JobHandle.CombineDependencies(commit, candidates.Dispose(resolver));
```

零实体跳过stream与所有按entity遍历作业。FindHitsJob(IJobParallelFor) 仅按时间窗/阵营/存活/几何筛选，Write<int>(targetIndex)。ResolveHitsJob(IJob)先按ID输出ActorTick事件，再清理过期HitKey，逐源/目标消费候选；重新检查存活/免伤，ApplyDamage写After，生成Hit/Died事件。相同key在有效动作中只扣一次，新Generation不沿用旧命中。

- [x] 每帧Events只清一次；每tick结果标记与伤害事件追加，四tick期间不覆盖。Events/Expired/Hits初始容量可增长，但条目受capacity平方与帧tick上限约束；异常/销毁释放。
- [x] 200与500实体、32玩家命令各回放1200tick；每tick比状态/事件，记录seed与首个分歧。性能目标留给后续采样，不把回放速度当容量结论。

## 任务 5：灰盒接入与Player门槛

- [x] ICombatWorld定义两个Step/Spawn/GetActor/Tick/Actors/Events；CombatWorld实现它。Controller字段改接口，--dots选择DotsCombatWorld，默认参考保留。Controller OnDestroy对IDisposable后端Dispose，关闭时等待依赖。
- [x] 普通Update将最多四tick输入QueueTick，再Schedule，LateUpdate先Complete和分发全部事件，再让视图/UI/相机读状态。同步AdvanceOneTick保留给测试/Smoke；不能用它证明异步帧性能。
- [x] 增加Dots场景/重载与30FPS多tick事件发布测试，保留M1八项PlayMode。Run-Smoke增加Simulation选项，核验Runtime simulation=Dots标记。
- [x] Windows IL2CPP构建后检查Burst AOT产物，参考和Dots分别跑完整技能/死亡复活及退出失败码。保持泄漏检测，记录所有结果。

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode PlayMode
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Smoke.ps1 -TraceLeaks -Simulation Dots
```

## 任务 6：审查、记录与下一段

- [x] 规格/质量审查重点读依赖链、结果发布、ID映射、帧事件、超限与异常Dispose；具体发现先复现再修复。
- [x] docs/development/dots-backend-verification.md记录锁包、实际数量、等价回放、IL2CPP/Burst/泄漏与限制；Git/meta/回溯日程检查后小批提交，不推送/合并。

本段完成不代表M2验收结束：下一段实施IJobParallelForTransform与三模式压力采样，按已经批准的M2设计执行。当前方案已有实际API核查；运行前不能把包签名/源码或Job安装视为Burst/IL2CPP成功。
