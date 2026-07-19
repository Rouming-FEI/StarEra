# 并行姿态回写 Implementation Plan

> **For agentic workers:** 按 subagent-driven-development/TDD 执行，主代理串行管理 Unity、Git 与日期游标。API/质量审查可独立委派。

**Goal:** 为参考与 DOTS 世界接入同一个 IJobParallelForTransform 姿态后端，保留主线程参考路径，在 IL2CPP Player 验证三种对照组合。

**Architecture:** Client 独占 Persistent 姿态快照及 TransformAccessArray。参考世界在主线程复制状态，DOTS 调度 CopyActorsJob 复制状态；复制句柄登记模拟系统，姿态句柄由 Client 持有。Update 安排依赖链，LateUpdate 等待并发布；颜色、武器、HUD、镜头留在主线程。

**Tech Stack:** Unity6000.3.10f1、Entities1.4.4、Burst1.8.28、Collections2.6.4、Mathematics1.3.3。依据已批准的 2026-10-13-dots-combat-design.md；性能采样在姿态协议稳定后细化，当前不产生性能改善结论。

## 文件与接口

| 路径（相对 Assets/StarEra） | 职责 |
|---|---|
| Runtime/Client/ActorView.cs | ApplyPose、ApplyFeedback，Apply 保留兼容 |
| Runtime/Client/ActorViewVisibility.cs | owner停用时隐藏独立根，恢复原activeSelf |
| Runtime/Client/ActorPoseJob.cs | Burst TransformAccess 写位置/旋转 |
| Runtime/Client/ActorPoseBatch.cs | 根绑定、Native 状态数组、调度/完成/释放 |
| Runtime/Dots/CopyActorsJob.cs | After 到消费方数组的并行复制 |
| Runtime/Dots/CombatSimulationSystem.cs | 登记复制读者与销毁等待 |
| Runtime/Dots/DotsCombatWorld.cs | ScheduleActorCopy、readerPending 合同 |
| Runtime/Client/CombatSceneController.cs | 显式视图所有权、帧编排、--pose-jobs |
| Tests/PlayMode/ActorPoseTests.cs | 姿态插值、反馈隔离、绑定与释放 |
| Tests/EditMode/DotsPoseCopyTests.cs | 延后复制、零 tick、失败重试与 World 清理 |
| Tests/PlayMode/CombatSceneTests.cs | 使用所有权清单验证视图 |
| Tests/PlayMode/DotsSceneLifecycleTests.cs | 独立根视图的事件与停用 |

新增文件由 Unity 生成 meta；asmdef 添加实际使用的 Collections/Burst/Jobs 引用。Simulation 纯规则程序集不引入引擎或 Native 容器。

## 任务 1：拆分表现职责

- [x] 在 ActorPoseTests 中先验证 ApplyFeedback 不改根位置/旋转，保留受击闪白与武器摆动；以临时转发方法跑 RED。
- [x] 原 Apply 分为两个方法；Apply 顺序调用二者，已有调用行为不变。

```csharp
public void Apply(ActorState actor, ulong tick, float alpha)
{
    ApplyPose(actor, alpha);
    ApplyFeedback(actor, tick);
}
```

- [x] PlayMode GREEN 后，ActorView 与测试（含 meta）小批提交。

## 任务 2：DOTS 复制与读者所有权

- [x] 门面新增下列入口；先返回未写入结果的依赖跑行为 RED。目标数组长度必须 >= ActorCount；已释放/过小数组或已有 readerPending 均拒绝。

```csharp
public JobHandle ScheduleActorCopy(NativeArray<ActorState> destination, JobHandle dependency = default)
```

- [x] CopyActorsJob 按 index 复制 After[index]，仅处理 ActorCount；零实体不访问数组。成功调度后立即在系统保存组合依赖并设置 readerPending，失败保留上一可用状态。

```csharp
var copy = new CopyActorsJob { Source = system.After, Destination = destination }
    .Schedule(actors.Count, 64, JobHandle.CombineDependencies(system.PendingHandle, dependency));
system.RegisterReader(copy);
readerPending = true;
return copy;
```

- [x] Complete 在没有模拟帧时也等待 readerPending；只有 inFlight 才拷贝/发布状态和事件。Spawn/Queue/重复复制在 readerPending 时拒绝，Complete 后恢复；不公开 After 的长期借用。
- [x] 定向验证：零 tick 复制出生状态、模拟后复制最终状态、太小目标可重试、运行中拒绝修改、框架先销毁 World 时复制已完成、Dispose 等待复制。全 EditMode GREEN 后每1–2文件提交。

## 任务 3：Transform Job 与批次所有权

- [x] ActorPoseBatch(int capacity) 预分配 States、索引数组、执行标记与 TransformAccessArray；只接受1..1024容量和唯一合法 actorId。绑定必须是独立根，运行中 Bind/再次 Schedule 拒绝。
- [x] Bind(int actorId, Transform target) 存 actorId-1 映射；Schedule(int actorCount, float alpha, JobHandle dependency=default) 读取自有 States，返回 JobHandle。alpha 必须有限且在0..1，所有映射落在 actorCount 内。
- [x] 先加入 alpha=0/0.5/1、非连续视图ID、完成依赖后读取根姿态的失败测试，再实现作业核心：

```csharp
public void Execute(int index, TransformAccess target)
{
    var state = States[ActorIndices[index]];
    var position = math.lerp(state.PreviousPosition, state.Position, Alpha);
    target.position = new float3(position.x, 1, position.y);
    target.rotation = quaternion.LookRotationSafe(new float3(state.Forward.x, 0, state.Forward.y), math.up());
}
```

- [x] 作业使用 Strict/High；index0 写独占 BurstDiscard 诊断，Complete 后读取。Batch 首先保存传入 copy 依赖，再安排 pose；即使 pose 调度失败，Dispose 仍须等 copy 后释放目标数组。
- [x] Complete 等最终句柄，Dispose 幂等并回收所有 Native/TAA；CopyReference(IReadOnlyList<ActorState>) 在没有运行批次时按索引复制，禁止复用正在被写/读的 States。
- [x] 定向验证绑定重复/父节点/容量、非法alpha与映射、Dispose等待、零视图、只回写根姿态不覆盖受击反馈。PlayMode GREEN 后按文件小批提交。

## 任务 4：帧编排与独立根

- [x] Controller 增加 PoseMode(MainThread/Jobs)、只读 Views 清单，--pose-jobs 选择 Jobs，--dots 继续仅选择模拟后端。
- [x] Instantiate(prefab) 后将根 MoveGameObjectToScene 到控制器所属 scene，维护 List 与字典；所有模式采用同一根布局，销毁时遍历所有权清单 Destroy，不能依赖子层级。
- [x] Update 的 AdvanceFrame 末尾：参考模式复制 world.Actors；DOTS 调度 ScheduleActorCopy；然后调用 batch.Schedule。LateUpdate 先 batch.Complete，再 Complete/发布模拟事件，最后只调用 ApplyFeedback；MainThread 仍调用 Apply。
- [x] OnDisable 与同步 AdvanceOneTick 先完成当前姿态批次；OnDestroy 先 Dispose 批次，再 Dispose 世界，再销毁独立根。框架已销毁 World 时，批次依然负责等待自身姿态句柄。
- [x] 更新原先 GetComponentsInChildren<ActorView> 的测试，改查 Views；在真实 scene 卸载、控制器单独销毁、停用/启用与同帧多tick事件中覆盖三种组合。
- [x] 保留无视图与 AutomaticTicks=false 测试入口；没有 Start 创建批次时 AdvanceFrame/AdvanceOneTick 仍可用。使用 ProfilerMarker 分开标记姿态复制、调度、等待与反馈；Release 正式采样随后使用单调时钟。

## 任务 5：Player 与交付

- [x] Smoke 记录 pose 模式、根数量、Burst 实际标记；Jobs 模式必须10个独立有效根且标记为True。Run-Smoke 增加 Poses 选项，并保留后端/退出码/异常/泄漏/有效截图门槛。
- [x] 全 EditMode/PlayMode GREEN 后构建 Windows IL2CPP；运行 Reference+MainThread、Reference+Jobs、Dots+Jobs，以及 Jobs 退出与失败码验证。

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode PlayMode
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Smoke.ps1 -TraceLeaks -Simulation Reference -Poses Jobs
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Smoke.ps1 -TraceLeaks -Simulation Dots -Poses Jobs
```

- [x] 规格/质量审查检查跨 World 清理、copy/pose 调度失败、根对象所有权、零tick、Camera/HUD读取时序。发现问题先复现再修复。
- [x] docs/development/pose-jobs-verification.md 留存实际 RED/GREEN、Player结果和限制，核对meta/Git/回溯日程后提交。

本段的复制、调度、等待成本全部计入后续对照；Job跑通不代表已降低主线程耗时。压力采样仍采用已批准的三模式、200/500、18轮与10s暖机+60s记录，先完成本段再确定测量接口，避免混淆 Complete 与纯等待时间。

2026-10-18实施补充：ActorViewVisibility保持启用，以覆盖控制器组件已禁用时再停用owner的情况；先完成批次，再记录/恢复各根activeSelf。旧场景使用运行时GetComponent/AddComponent兜底。alpha在AdvanceFrame捕获；测试只在完成依赖后读Transform，不要求未完成作业期间根保持旧值。
