# 统一快照战斗基线 Implementation Plan

> **For agentic workers:** 按 executing-plans 顺序实施；稳定接口后的独立工作可以使用子代理，Git/Unity进程由主代理管理。

**Goal:** 把已确认的 tick 开始快照语义落实到 C# 参考世界，支持多个玩家同 tick 输入，并提供可由 Burst 使用的纯实体推进函数。

**Architecture:** CombatWorld 负责容器、校验、快照和有序伤害；ActorTick 只处理一个实体；CombatMath 提供数值限幅。旧单命令入口委托给复用的一元素列表，避免每 tick 新建数组。

**Tech Stack:** 现有 Unity 6000.3.10f1、Mathematics 1.3.3、Test Framework 1.6.0；本计划不安装 Entities，包接入属于下一段。

设计：docs/superpowers/specs/2026-10-13-dots-combat-design.md。用户已确认 A；不再次询问相同规则选择。保留 M1 人工输入检查待办。

## 文件与影响

| 文件（相对 Assets/StarEra） | 变更 |
|---|---|
| Tests/EditMode/SnapshotTickTests.cs | 新时序、多命令、原子校验和空输入测试 |
| Runtime/Simulation/CombatMath.cs | 从世界提取限幅/朝向纯函数 |
| Runtime/Simulation/ActorTick.cs | 单实体动作、AI意图、移动和复活 |
| Runtime/Simulation/CombatWorld.cs | 快照与命令表、多命令入口、调用ActorTick |
| Runtime/Simulation/CombatRules.cs、EnemyBrain.cs | 朝向函数调用改为CombatMath |
| docs/development/snapshot-combat-verification.md | 实际结果、规则变化与后续边界 |

当前 Step 调用方为 CombatSceneController 和 EditMode 测试；继续保留 Step(CombatCommand)，这些调用无需改签名。CombatRules/EnemyBrain 是 NormalizeDirection 的全部调用方，先搜索再替换。新资产/meta成对提交，数学提取及两个调用方拆开提交。

## 任务 1：锁住 tick 开始快照

- [ ] 新建下列测试，由 Unity 生成 meta；运行 EditMode，确认 playerFirst=true 因怪物提前移动失败，false 不依赖ID顺序。

```csharp
using System;
using NUnit.Framework;
using StarEra.Simulation;
using Unity.Mathematics;
namespace StarEra.Tests
{
    public class SnapshotTickTests
    {
        [TestCase(true)]
        [TestCase(false)]
        public void EnemyAcquisitionReadsTheBeginningOfTheTick(bool playerFirst)
        {
            var world = new CombatWorld();
            int player, enemy;
            if (playerFirst)
            {
                player = world.SpawnActor(ActorKind.Player, new float2(16));
                enemy = world.SpawnActor(ActorKind.Enemy, new float2(34.05f, 16));
            }
            else
            {
                enemy = world.SpawnActor(ActorKind.Enemy, new float2(34.05f, 16));
                player = world.SpawnActor(ActorKind.Player, new float2(16));
            }
            world.Step(new CombatCommand { ActorId = player, Tick = 1,
                Move = new float2(1, 0), Aim = new float2(1, 0) });
            Assert.That(world.GetActor(player).Position.x, Is.EqualTo(16.1f).Within(0.0001f));
            Assert.That(world.GetActor(enemy).Position.x, Is.EqualTo(34.05f).Within(0.0001f));
            world.Step(new CombatCommand { ActorId = player, Tick = 2 });
            Assert.That(world.GetActor(enemy).Position.x, Is.LessThan(34.05f));
        }
    }
}
```

- [ ] CombatWorld 增加复用的 snapshot 列表，SpawnActor 给 snapshot 同步添加状态槽；校验结束后复制 actors，再递增Tick；ClosestPlayer遍历snapshot。

```csharp
private readonly List<ActorState> snapshot = new List<ActorState>();
// SpawnActor 写入 actors 后加入同一份值。
snapshot.Add(actors[id - 1]);
// Step 完成全部输入校验后、修改任何实体前：
for (int index = 0; index < actors.Count; index++) snapshot[index] = actors[index];
// ClosestPlayer 中的遍历源：
foreach (var actor in snapshot)
```

- [ ] 全套 EditMode 通过后提交 CombatWorld；随后测试及meta一批提交。

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode
```

预期测试总数49、失败0、跳过0；如旧测试边界变化，先判断原因，不直接改期待值掩盖问题。每批暂存明确路径，用 .git/Commit-Backdated.ps1 提交。

## 任务 2：多命令输入与原子校验

- [ ] 增加同tick两个玩家移动的测试，先用临时转发 overload 编译，确认第二个玩家不移动而失败；临时实现不得提交。

```csharp
[Test]
public void OneTickCanMoveTwoPlayersIndependently()
{
    var world = new CombatWorld();
    int first = world.SpawnActor(ActorKind.Player, new float2(16));
    int second = world.SpawnActor(ActorKind.Player, new float2(32));
    world.Step(1, new[] {
        new CombatCommand { ActorId = first, Tick = 1, Move = new float2(1, 0) },
        new CombatCommand { ActorId = second, Tick = 1, Move = new float2(0, 1) } });
    Assert.That(world.GetActor(first).Position.x, Is.EqualTo(16.1f).Within(0.0001f));
    Assert.That(world.GetActor(second).Position.y, Is.EqualTo(32.1f).Within(0.0001f));
}
```

- [ ] 增加重复实体、第二条NaN、错误tick、未知ID拒绝后世界不变的具名测试；空列表推进AI；null列表拒绝。输入验证在 events.Clear/Tick++ 之前。
- [ ] World增加 commandSlots/present 列表，SpawnActor追加对应默认槽；另有复用single列表。单入口使用下列转发，不生成逐帧数组。

```csharp
public void Step(CombatCommand command)
{
    single.Clear();
    single.Add(command);
    Step(command.Tick, single);
}
```

- [ ] 新入口采用如下校验/表填充；原实体循环的 controlled、intent 改为按ID取表，随后保留快照和伤害路径。

```csharp
public void Step(ulong tick, IReadOnlyList<CombatCommand> commands)
{
    if (commands == null) throw new ArgumentNullException(nameof(commands));
    if (Tick == ulong.MaxValue) throw new InvalidOperationException("Simulation clock exhausted.");
    if (tick != Tick + 1) throw new ArgumentOutOfRangeException(nameof(tick));
    for (int index = 0; index < actors.Count; index++) present[index] = false;
    const CommandButtons valid = CommandButtons.Attack | CommandButtons.Dodge | CommandButtons.Dash
        | CommandButtons.Slash | CommandButtons.Respawn;
    foreach (var command in commands)
    {
        GetActor(command.ActorId);
        if (command.Tick != tick) throw new ArgumentOutOfRangeException(nameof(command.Tick));
        if (!math.all(math.isfinite(command.Move)) || !math.all(math.isfinite(command.Aim)))
            throw new ArgumentException("Movement and aim must be finite.", nameof(commands));
        if ((command.Buttons & ~valid) != 0 || present[command.ActorId - 1])
            throw new ArgumentException("Unknown buttons or duplicate actor command.", nameof(commands));
        commandSlots[command.ActorId - 1] = command;
        present[command.ActorId - 1] = true;
    }
        for (int index = 0; index < actors.Count; index++) snapshot[index] = actors[index];
        events.Clear();
        Tick++;
        for (int index = 0; index < actors.Count; index++)
        {
            var actor = actors[index];
            bool controlled = present[index];
            actor.PreviousPosition = actor.Position;
            if (actor.Action == ActionKind.Dead)
            {
                brains[index] = default;
                bool requested = actor.Kind != ActorKind.Player
                    || (controlled && (commandSlots[index].Buttons & CommandButtons.Respawn) != 0);
                if (requested && CombatRules.TryRespawn(ref actor, Tick))
                    events.Add(new CombatEvent { Tick = Tick, Target = actor.Id, Kind = CombatEventKind.Respawned });
                actors[index] = actor;
                continue;
            }
            uint sequence = actor.ActionSequence;
            CombatRules.AdvanceAction(ref actor, Tick);
            var intent = controlled ? commandSlots[index] : new CombatCommand { ActorId = actor.Id, Tick = Tick };
            bool hasIntent = controlled;
            if (!controlled && actor.Kind != ActorKind.Player)
            {
                var brain = brains[index];
                var ai = EnemyBrain.Resolve(ref brain, actor, ClosestPlayer(actor.Position));
                brains[index] = brain;
                intent.Move = ai.Move;
                intent.Aim = ai.Aim;
                intent.Buttons = ai.Attack ? CommandButtons.Attack : CommandButtons.None;
                hasIntent = true;
            }
            if (hasIntent)
            {
                if (actor.Action == ActionKind.Idle && math.any(intent.Aim != 0))
                    actor.Forward = NormalizeDirection(intent.Aim);
                CombatRules.TryStartAction(ref actor, intent, Tick);
            }
            float2 movement = float2.zero;
            if (actor.Action == ActionKind.Idle && hasIntent)
            {
                float speed = actor.Kind == ActorKind.Player ? 6 : actor.Kind == ActorKind.Enemy ? 2.5f : 2;
                movement = LimitMovement(intent.Move) * speed;
            }
            else if (actor.Action == ActionKind.Dodge || actor.Action == ActionKind.Dash)
            {
                var definition = CombatRules.GetDefinition(actor.Action);
                if (ActionTiming.IsActive(actor.ActionStart, Tick, (uint)definition.Windup, (uint)definition.Active))
                    movement = actor.MotionDirection * definition.MoveSpeed;
            }
            actor.Position = math.clamp(actor.Position + movement / 60f, new float2(1), new float2(127));
            if (actor.ActionSequence != sequence)
                events.Add(new CombatEvent { Tick = Tick, Source = actor.Id, Target = actor.Id,
                    Kind = CombatEventKind.ActionStarted });
            actors[index] = actor;
        }
        RemoveExpiredHits();
        ResolveHits();
    }
```

```csharp
private readonly List<CombatCommand> commandSlots = new List<CombatCommand>();
private readonly List<bool> present = new List<bool>();
private readonly List<CombatCommand> single = new List<CombatCommand>(1);
// SpawnActor 添加 actor/snapshot/brain 后：
commandSlots.Add(default);
present.Add(false);
```

无命令玩家不移动，无命令怪物使用AI；事件仍按实体ID输出，保留原伤害去重与死亡/复活规则。

原子校验测试的输入构造与断言：

```csharp
[TestCase(0)]
[TestCase(1)]
[TestCase(2)]
[TestCase(3)]
public void InvalidBatchDoesNotPartlyApplyItsFirstCommand(int failure)
{
    var world = new CombatWorld();
    int player = world.SpawnActor(ActorKind.Player, new float2(16));
    var first = new CombatCommand { ActorId = player, Tick = 1, Move = new float2(1, 0) };
    var bad = new CombatCommand { ActorId = player, Tick = 1 };
    if (failure == 1) bad.Move = new float2(float.NaN, 0);
    if (failure == 2) bad.Tick = 2;
    if (failure == 3) bad.ActorId = 999;
    Assert.Catch<ArgumentException>(() => world.Step(1, new[] { first, bad }));
    Assert.That(world.Tick, Is.EqualTo(0ul));
    Assert.That(world.GetActor(player).Position, Is.EqualTo(new float2(16)));
    Assert.That(world.Events.Count, Is.EqualTo(0));
}

[Test]
public void EmptyBatchStillAdvancesEnemyAi()
{
    var world = new CombatWorld();
    world.SpawnActor(ActorKind.Player, new float2(16));
    int enemy = world.SpawnActor(ActorKind.Enemy, new float2(26, 16));
    world.Step(1, Array.Empty<CombatCommand>());
    Assert.That(world.Tick, Is.EqualTo(1ul));
    Assert.That(world.GetActor(enemy).Position.x, Is.LessThan(26));
    Assert.Throws<ArgumentNullException>(() => world.Step(2, null));
    Assert.That(world.Tick, Is.EqualTo(1ul));
}
```

- [ ] 全套EditMode通过后，World和测试分别提交；预期总数55。单/多入口须使用同一实现。

## 任务 3：数学与实体推进提取

- [ ] 创建 CombatMath.cs，保持现有47项数学/战斗回归；先提取函数，再逐文件替换调用，删除World中已无调用的私有实现。

```csharp
using Unity.Mathematics;
namespace StarEra.Simulation
{
    public static class CombatMath
    {
        public static float2 LimitMovement(float2 value)
        {
            float maximum = math.cmax(math.abs(value));
            if (maximum > 1) value /= maximum;
            float squared = math.lengthsq(value);
            return squared > 1 ? value * math.rsqrt(squared) : value;
        }
        public static float2 NormalizeDirection(float2 value)
        {
            float maximum = math.cmax(math.abs(value));
            if (maximum == 0) return new float2(0, 1);
            value /= maximum;
            return value * math.rsqrt(math.lengthsq(value));
        }
    }
}
```

- [ ] 新建 ActorTick.cs，将 World 中单实体更新提取成下列值输入/结果；现有行为测试和快照测试作为重构保护，不增加只镜像内部字段的测试。复制后World立即调用新函数，不保留两份独立规则。

```csharp
using Unity.Mathematics;
namespace StarEra.Simulation
{
    public struct ActorTickResult
    {
        public ActorState Actor;
        public EnemyState Brain;
        public bool ActionStarted, Respawned;
    }
    public static class ActorTick
    {
        public static ActorTickResult Advance(ActorState actor, EnemyState brain,
            CombatCommand command, bool controlled, ActorState target, ulong tick)
        {
            actor.PreviousPosition = actor.Position;
            if (actor.Action == ActionKind.Dead)
            {
                bool requested = actor.Kind != ActorKind.Player
                    || (controlled && (command.Buttons & CommandButtons.Respawn) != 0);
                bool respawned = requested && CombatRules.TryRespawn(ref actor, tick);
                return new ActorTickResult { Actor = actor, Brain = default, Respawned = respawned };
            }
            uint sequence = actor.ActionSequence;
            CombatRules.AdvanceAction(ref actor, tick);
            var intent = controlled ? command : new CombatCommand { ActorId = actor.Id, Tick = tick };
            bool hasIntent = controlled;
            if (!controlled && actor.Kind != ActorKind.Player)
            {
                var ai = EnemyBrain.Resolve(ref brain, actor, target);
                intent.Move = ai.Move;
                intent.Aim = ai.Aim;
                intent.Buttons = ai.Attack ? CommandButtons.Attack : CommandButtons.None;
                hasIntent = true;
            }
            if (hasIntent)
            {
                if (actor.Action == ActionKind.Idle && math.any(intent.Aim != 0))
                    actor.Forward = CombatMath.NormalizeDirection(intent.Aim);
                CombatRules.TryStartAction(ref actor, intent, tick);
            }
            float2 movement = float2.zero;
            if (actor.Action == ActionKind.Idle && hasIntent)
            {
                float speed = actor.Kind == ActorKind.Player ? 6 : actor.Kind == ActorKind.Enemy ? 2.5f : 2;
                movement = CombatMath.LimitMovement(intent.Move) * speed;
            }
            else if (actor.Action == ActionKind.Dodge || actor.Action == ActionKind.Dash)
            {
                var definition = CombatRules.GetDefinition(actor.Action);
                if (ActionTiming.IsActive(actor.ActionStart, tick, (uint)definition.Windup, (uint)definition.Active))
                    movement = actor.MotionDirection * definition.MoveSpeed;
            }
            actor.Position = math.clamp(actor.Position + movement / 60f, new float2(1), new float2(127));
            return new ActorTickResult { Actor = actor, Brain = brain,
                ActionStarted = actor.ActionSequence != sequence };
        }
    }
}
```

World 的实体循环完整替换如下，ClosestPlayer仍读取snapshot；伤害方法不变。

```csharp
for (int index = 0; index < actors.Count; index++)
{
    var result = ActorTick.Advance(snapshot[index], brains[index], commandSlots[index],
        present[index], ClosestPlayer(snapshot[index].Position), Tick);
    actors[index] = result.Actor;
    brains[index] = result.Brain;
    if (result.Respawned) events.Add(new CombatEvent { Tick = Tick, Target = result.Actor.Id,
        Kind = CombatEventKind.Respawned });
    if (result.ActionStarted) events.Add(new CombatEvent { Tick = Tick, Source = result.Actor.Id,
        Target = result.Actor.Id, Kind = CombatEventKind.ActionStarted });
}
```

- [ ] 替换两个朝向调用方为 CombatMath.NormalizeDirection，搜索确保 World 中不再有同名规则实现。数学资产/meta、两个调用方、ActorTick资产/meta、World每批独立提交。
- [ ] 在 World 调用 ActorTick 后重跑55项EditMode，确认伤害/动作/AI离散行为未退化；再跑8项PlayMode。不要把目标数写成实际通过数。

## 任务 4：真实 Player 与交付记录

- [ ] 用当前灰盒构建入口运行 IL2CPP，两个成功退出入口和失败注入保持检测；移动、完整动作集、伤害、死亡/复活均须实际通过。

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Smoke.ps1 -TraceLeaks
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Smoke.ps1 -TraceLeaks -NativeQuit
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Smoke.ps1 -TraceLeaks -NativeQuit -ExpectFailure
```

- [ ] 记录实际测试数、日志、构建和退出结果到 snapshot-combat-verification.md，说明新时序与旧基线的区别；更新计划复核勾选。
- [ ] 检查差异、meta/GUID及回溯游标，必要文件提交后工作树应干净。没有推送/合并授权，继续保留当前附着工作树。

## 自检与下一段

快照语义由任务1覆盖，批量命令及原子拒绝由任务2覆盖，复用规则由任务3覆盖，运行门槛由任务4覆盖。新类型和函数都在本计划定义；字段名以 ActorTickResult.Actor/Brain/ActionStarted/Respawned 为准。

下一段在该合同通过后实现独立 ECS World/System 与逐tick对照；本计划完成不代表已接入 DOTS 或完成性能目标。具体包/作业限制见已批准的M2设计，遇到新规则差异先讨论。
