# 工程基线与灰盒战斗闭环 Implementation Plan

> **For agentic workers:** 按 `executing-plans` 逐项执行；接口稳定后的独立表现/UI 工作可使用 `subagent-driven-development`。Git 暂存、提交和回溯日程由主代理串行管理。所有勾选项初始未执行。

**Goal:** 建立可完整检出的工程，在一块 128 米灰盒场地中完成剑士战斗、敌人反馈、死亡和复活，并提供自动测试与 Windows Player 验证入口。

**Architecture:** 使用独立于 GameObject 的本地参考模拟保存权威状态，按 60Hz tick 推进。客户端驱动只负责输入命令、时钟、相机和表现；后续 DOTS 与网络以同一行为测试作为对照。M1 不创建虚假的网络层或空服务模块。

**Tech Stack:** Unity 6000.3.10f1、HDRP 17.3.0、Input System 1.18.0、uGUI 2.0.0、Mathematics 1.3.3、Test Framework 1.6.0。主工程当前已有这些直接或传递依赖。Netcode/Entities、Addressables 与 Lua 分别由后续里程碑接入。

设计依据：`docs/superpowers/specs/2026-10-06-starera-vertical-slice-design.md`。计划于 2026-10-06 开始编写，2026-10-07 完成自检，提交时间使用模拟日程。

## 实施前提与完成边界

- 主工程当前仅有模板场景和两个 Readme 脚本，没有角色控制器、运行时 UI 或测试程序集。
- 当前 66 个工程文件未纳入 Git；先保存基线，不能直接建立只有规则与研究文件的工作树后宣称获得完整工程。
- 首个场地为整体地图中的一个 128 米块；完整 64 块地图仍是 M5 目标。
- M1 使用平面、无台阶的场地，XZ 平面计算移动和攻击，Y 固定为角色展示高度；复杂地形、导航和垂直战斗另随大世界阶段扩展。
- 基础 HUD 使用现有 uGUI 和 TextMeshPro，暂用内置字体可覆盖的 HP、LMB、Dodge、Dash、Slash、Respawn 标签；后续中文字体与正式美术一起接入。
- M1 编辑器与本地测试可先运行；最终 Windows IL2CPP Player 验收前必须补齐对应构建支持及工具链。没有 IL2CPP 产物则该验收保持未完成。

## 文件职责

下列新增文件均位于 `Assets/StarEra/`，Unity 生成的 `.meta` 必须随资产维护。

| 路径 | 唯一职责 |
|---|---|
| `Runtime/Simulation/StarEra.Simulation.asmdef` | 数学/规则程序集，仅依赖 Unity.Mathematics，不引用 UnityEngine |
| `Runtime/Simulation/CombatTypes.cs` | 命令、实体状态、动作参数、命中键和事件数据 |
| `Runtime/Simulation/CombatRules.cs` | 只操作数据的动作启动/推进、受伤与复活规则，供参考驱动及后续 Jobs 复用 |
| `Runtime/Simulation/ActionTiming.cs` | tick 时间窗与冷却判断 |
| `Runtime/Simulation/HitMath.cs` | 扇形、圆形与扫掠线段命中几何 |
| `Runtime/Simulation/CombatWorld.cs` | 实体所有权、固定步长推进、伤害去重与死亡/复活 |
| `Runtime/Simulation/EnemyBrain.cs` | 小怪/精英的索敌、追击、攻击和返回出生点命令 |
| `Runtime/Client/StarEra.Client.asmdef` | 引用 Simulation、Input System、uGUI、TextMeshPro |
| `Runtime/Client/CombatInput.cs` | 帧输入转换为 tick 命令；一次性按键只消费一次 |
| `Runtime/Client/CombatSceneController.cs` | 创建参考世界、推进时钟、分发表现快照 |
| `Runtime/Client/ActorView.cs` | 模型位置、朝向、受击/死亡反馈及动作可视化 |
| `Runtime/Client/OrbitCamera.cs` | 键鼠第三人称相机，脱离战斗规则 |
| `Runtime/Client/CombatHud.cs` | 显示生命、动作、冷却与复活条件 |
| `Editor/StarEra.Editor.asmdef` | Editor-only 工具程序集 |
| `Editor/ProjectBootstrap.cs` | 导入、保存和环境报告，不执行游戏模拟 |
| `Editor/GrayboxSceneBuilder.cs` | 通过 Editor API 生成场地、材质、占位角色和 HUD |
| `Editor/WindowsBuild.cs` | 明确场景、后端、分辨率与画质的本地构建入口 |
| `Tests/EditMode/StarEra.EditMode.Tests.asmdef` | 引用 Simulation 与 TestAssemblies |
| `Tests/EditMode/CombatRulesTests.cs` | 时间窗、几何、伤害、冷却及复活测试 |
| `Tests/EditMode/CombatWorldTests.cs` | 出生、状态副本、移动限幅及命令校验 |
| `Tests/PlayMode/StarEra.PlayMode.Tests.asmdef` | 引用 Client 与 TestAssemblies |
| `Tests/PlayMode/CombatSceneTests.cs` | 真实灰盒场景的接线、时钟和生命周期测试 |
| `Scenes/GrayboxCombat.unity` | M1 可运行入口 |
| `Prefabs/Player.prefab`、`Enemy.prefab`、`Elite.prefab` | 无权威规则的占位表现 |
| `Materials/Player.mat`、`Enemy.mat`、`Elite.mat`、`Ground.mat` | 持久化 HDRP 材质，避免运行时 Shader.Find 被裁剪 |

辅助脚本创建于 `Tools/Unity/Run-Tests.ps1` 和 `Tools/Unity/Build-Windows.ps1`；复现说明创建于 `docs/development/graybox-runbook.md`。不得将 `.git/experiments` 的研究生命周期反射清理复制进游戏。

## 输入与初始玩法参数

WASD 移动，鼠标转相机，LMB 普攻，Space 闪避，Q 突进，E 范围斩，R 请求复活，Escape 释放/恢复鼠标。失焦清空未消费按键；无键鼠设备时输入为零。

下表是可调的灰盒初始数值，单位为 60Hz tick，不是最终平衡数据。

| 动作 | 前摇/生效/恢复 | 伤害 | 范围 | 冷却 |
|---|---|---:|---|---:|
| 普攻 1 | 6 / 4 / 10 | 20 | 半径 2.4m、正前方 120° | 动作完成后 |
| 普攻 2 | 6 / 4 / 12 | 25 | 同普攻 1 | 动作完成后 |
| 普攻 3 | 10 / 6 / 18 | 40 | 同普攻 1 | 动作完成后 |
| 闪避 | 0 / 12 / 6 | 0 | 生效期 12m/s，前 12 tick 无敌 | 45 |
| 突进 | 3 / 9 / 12 | 30 | 生效期 18m/s，扫掠半径 0.9m | 120 |
| 范围斩 | 12 / 6 / 18 | 35 | 半径 4m，360° | 180 |
| 敌人攻击 | 18 / 1 / 41 | 小怪 12、精英 25 | 半径 2m、正前方 120° | 完成后 |

玩家生命 100、移动 6m/s；小怪生命 60、移动 2.5m/s；精英生命 240、移动 2m/s。玩家出生点 (16,16)，场地可移动范围 XZ=[1,127]。死亡后 180 tick 才接受 R 复活，小怪/精英死亡后 600 tick 回到各自出生点复活。

## 数据合同与执行顺序

`CombatTypes.cs` 定义以下合同，表现层持有状态副本，不能改写世界内部数据：

```csharp
using System;
using Unity.Mathematics;
namespace StarEra.Simulation
{
    public enum ActorKind { Player, Enemy, Elite }
    public enum ActionKind { Idle, Attack1, Attack2, Attack3, Dodge, Dash, Slash, EnemyAttack, Dead }
    [Flags] public enum CommandButtons { None = 0, Attack = 1, Dodge = 2, Dash = 4, Slash = 8, Respawn = 16 }
    public struct CombatCommand
    {
        public ulong Tick;
        public int ActorId;
        public float2 Move;
        public float2 Aim;
        public CommandButtons Buttons;
    }
    public struct ActorState
    {
        public int Id, Health, MaxHealth, ComboIndex;
        public uint Generation, ActionSequence;
        public ActorKind Kind;
        public ActionKind Action;
        public float2 Position, PreviousPosition, Forward, MotionDirection, SpawnPosition;
        public ulong ActionStart, NextDodge, NextDash, NextSlash, DeathTick, ComboExpires;
        public bool BufferedAttack;
    }
    public struct ActionDefinition
    {
        public int Windup, Active, Recovery, Damage, Cooldown;
        public float Range, CosHalfAngle, MoveSpeed;
    }
    public struct HitKey
    {
        public int Attacker, Target;
        public uint AttackerGeneration, TargetGeneration, Sequence;
    }
    public enum CombatEventKind { ActionStarted, Hit, Died, Respawned }
    public enum EnemyMode { Idle, Chase, Return }
    public struct EnemyState { public int Target; public EnemyMode Mode; }
    public struct EnemyIntent
    {
        public int ActorId;
        public float2 Move, Aim;
        public bool Attack;
    }
    public struct CombatEvent
    {
        public ulong Tick;
        public int Source, Target, Amount;
        public CombatEventKind Kind;
    }
}
```

`HitKey` 实现按全部五字段比较的 `IEquatable<HitKey>` 与一致哈希。M1 的 `CombatWorld` 管理 actor 集合、可复用的命中 HashSet 和每 tick 清空的事件列表；这些托管容器属于参考驱动，不被放入 Jobs。`CombatWorld` 对外提供 `Tick`、`SpawnActor(ActorKind,float2)`、`GetActor(int)`、`Step(CombatCommand)`、只读 `Actors`/`Events`；构造时世界为空，ID 从 1 开始。无效 ID、非有限坐标及非连续命令 tick 在修改世界前拒绝。

每 tick 顺序固定：校验命令 → 清空本 tick 事件 → 推进 tick → 死亡/复活处理 → 消费玩家输入与 AI 意图 → 更新动作/移动 → 生成命中候选 → 去重后结算伤害 → 输出快照/事件。伤害按稳定 actor ID 顺序处理，死亡状态禁止继续发起动作。

生效时间窗统一为左闭右开：`start + windup <= tick < start + windup + active`。动作结束时回到 Idle；连击只在恢复阶段最后 8 tick 接受一次 Attack 缓存，完成后进入下一段，三段之后回到第一段；空闲超过 30 tick 重置连击。其他技能仅 Idle 可接受，冲突输入按 Dodge、Dash、Slash、Attack 顺序选择，冷却仅在动作被接受时开始计算。

普通攻击/范围斩各阶段停步；闪避/突进仅在生效期按启动时锁定的方向移动，其他阶段停步。Idle 使用普通移动速度。有效 Aim 决定动作朝向，零 Aim 保留上一朝向；闪避/突进优先取非零 Move 方向，否则取当前朝向。初始朝向固定 +Z。Esc 只改变输入焦点，不暂停模拟。

Forward 保存攻击朝向，MotionDirection 单独保存闪避/突进方向。GetDefinition 返回 ActionDefinition，TryStartAction/TryRespawn 返回 bool，AdvanceAction 返回 void；ApplyDamage 返回实际扣除的生命整数。World 根据这些返回值及前后状态生成事件，规则函数不持有回调或托管事件集合。定义表通过 switch 返回值类型，避免把托管静态数组放进未来的 Burst 路径。

CombatWorld 只负责编排和容器所有权：动作定义与数据规则集中在 `CombatRules.GetDefinition(ActionKind)`、`TryStartAction(ref ActorState,in CombatCommand,ulong)`、`AdvanceAction(ref ActorState,ulong)`、`ApplyDamage(ref ActorState,int,ulong)`、`TryRespawn(ref ActorState,ulong)`。所有规则只依赖值类型；拒绝动作返回 false，不在 Jobs 可复用部分抛异常。对外参数异常在 CombatWorld 边界处理。EnemyBrain 的 `Resolve(ref EnemyState,in ActorState,in ActorState)` 返回 EnemyIntent，World 将敌人的 Attack 意图映射成 EnemyAttack；玩家 CommandButtons 不需要新增敌人专用键位。

## 任务 0：保全工程基线与执行隔离

- [x] 重新列出未跟踪文件，确认与当前模板相符；有用户新增资产时保留并重新核对引用，不删除它们。
- [x] 先提交 `Packages/manifest.json` 与 `packages-lock.json`；随后按每批 1–2 个文件提交 ProjectSettings；Assets 按资产与 meta 成对提交，目录 meta 单独成批保存。
- [x] 运行资产配对、GUID 重复和 HDRP 引用检查，再启动原场景确认导入/编译。基线捕获期间的中间提交不作为可交付工程，全部必要引用入库后才通过 M0 Git 检查。
- [x] 在工作区干净且用户原工程文件均被保全后，沿用当前功能分支历史；可将其本地重命名为 `feature/graybox-combat`。没有远端时不伪造 PR 或擅自合并 main。
- [x] 执行实现前使用 `using-git-worktrees`：先检查可复用附件；需要隔离时以当前完整基线创建工作树。若同一分支被主目录占用，主目录仅在干净状态转为当前 HEAD 的 detached checkout，再在工作树继续原功能分支；不得 reset、删除或覆盖原目录。
- [x] 回溯日程放在 Git common dir，由主代理串行消费。工作树中的 `.git` 是文件时，用 `rtk proxy git rev-parse --path-format=absolute --git-common-dir` 定位现有日程，不创建第二份时间游标。

验证命令与预期：`rtk proxy git ls-files Assets Packages ProjectSettings` 必须包含完整基线；`rtk git status --short` 无丢失的必要资产；导入日志无编译错误。每个提交使用中文 `chore:`，不得一条提交包含全部 66 个文件。

## 任务 1：程序集、测试和导入入口

- [x] 创建文件表中的 Simulation、Client、Editor、EditMode Tests、PlayMode Tests 五个 asmdef；Editor/测试限定合适平台，测试程序集使用 TestAssemblies，Simulation 设置 `noEngineReferences: true`。
- [x] 通过 Package Manager Client API 将 Mathematics 1.3.3 和 Test Framework 1.6.0 声明为直接依赖，保存 manifest/lock；不提前安装后续阶段的网络、流式加载和 Lua 包。
- [x] 创建 `ProjectBootstrap.ImportAndSave`，调用 AssetDatabase.Refresh 与 SaveAssets，使新增目录、源码和 asmdef 均有 Unity 生成的 meta。不要手造 GUID。
- [x] 在 `Tools/Unity/Run-Tests.ps1` 包装下方测试命令：参数仅接受 EditMode/PlayMode、过滤名、项目目录；隐藏启动，保留日志/XML，检查退出码、失败数与实际执行数，零测试必须报错。
- [x] 测试发现的首次有效验收使用任务 2 的出生健康值测试；空测试程序集或零测试不能作为本任务通过的证据。
- [x] 每个 asmdef/脚本与 meta 为一批提交，manifest/lock 为另一批；Editor 导入造成的相关设置变更单独检查。

## 任务 2：参考世界与移动

文件：`CombatTypes.cs`、`CombatWorld.cs`、`CombatWorldTests.cs` 及各自 meta。

- [x] 先定义数据合同并加入下列出生测试；执行失败时区分目标功能缺失与程序集/依赖错误，后者先修环境。
- [x] 实现 SpawnActor：校验位置有限且在场内，分配稳定 ID/Generation=1，按 ActorKind 设置生命和出生位置；GetActor 返回副本。
- [x] 实现 Step 的连续 tick 检查和基础移动：输入向量长度不超过 1，使用固定 dt=1/60，移动后限制到场地边界；无输入不会产生速度漂移。
- [x] 增加直行/斜行等速、60 tick 前进 6 米、边界限制、非法浮点和重复 tick 拒绝测试；失败→最小实现→通过后整理结构。
- [x] 提交 `feat: 建立战斗参考世界` 与独立的测试/元数据批次，不夹带表现代码。

```csharp
using NUnit.Framework;
using Unity.Mathematics;
using StarEra.Simulation;
namespace StarEra.Tests
{
    public class CombatRulesTests
    {
        [Test]
        public void PlayerSpawnsWithFullHealth()
        {
            var world = new CombatWorld();
            int player = world.SpawnActor(ActorKind.Player, new float2(16, 16));
            Assert.That(world.GetActor(player).Health, Is.EqualTo(100));
            Assert.That(world.GetActor(player).Generation, Is.EqualTo(1u));
        }
        [Test]
        public void PlayerMovesSixMetresInSixtyTicks()
        {
            var world = new CombatWorld();
            int player = world.SpawnActor(ActorKind.Player, new float2(16, 16));
            for (ulong tick = 1; tick <= 60; tick++)
                world.Step(new CombatCommand { Tick = tick, ActorId = player,
                    Move = new float2(1, 0), Aim = new float2(1, 0) });
            Assert.That(world.GetActor(player).Position.x, Is.EqualTo(22).Within(0.001));
        }
    }
}
```

## 任务 3：时间窗和命中几何

文件：`ActionTiming.cs`、`HitMath.cs`、现有 `CombatRulesTests.cs`。

- [x] 在测试类增加时间边界用例：start=100、windup=6、active=4，tick=105/106/109/110 分别为 false/true/true/false。
- [x] 增加前方/后方/范围外、零距离、非单位朝向，以及线段跨过目标而终点不在目标内的几何测试。
- [x] 实现纯函数，当前定义表只提供非负常量；世界拒绝非有限坐标。完整圆形通过距离检查后直接命中，避免点积舍入造成漏伤。
- [x] 时间/几何及完整 Simulation 测试通过；实现与 meta 分批提交。相关测试独立放在 TimeGeometryTests.cs。

```csharp
namespace StarEra.Simulation
{
    public static class ActionTiming
    {
        public static bool IsActive(ulong start, ulong now, uint windup, uint active)
        {
            if (now < start) return false;
            ulong elapsed = now - start;
            return elapsed >= windup && elapsed < (ulong)windup + active;
        }
    }
}
```

```csharp
using Unity.Mathematics;
namespace StarEra.Simulation
{
    public static class HitMath
    {
        public static bool InArc(float2 origin, float2 forward, float2 target,
            float range, float cosHalfAngle)
        {
            float2 delta = target - origin;
            float distanceSq = math.lengthsq(delta);
            if (distanceSq > range * range) return false;
            if (distanceSq < 0.000001f) return true;
            return math.dot(math.normalizesafe(forward, new float2(0, 1)),
                delta * math.rsqrt(distanceSq)) >= cosHalfAngle;
        }
        public static bool InSweep(float2 from, float2 to, float2 target, float radius)
        {
            float2 segment = to - from;
            float denominator = math.lengthsq(segment);
            float t = denominator > 0.000001f
                ? math.saturate(math.dot(target - from, segment) / denominator) : 0;
            return math.distancesq(from + segment * t, target) <= radius * radius;
        }
    }
}
```

## 任务 4：普攻、闪避与技能

文件：`CombatRules.cs`、现有 `CombatWorld.cs`、`CombatRulesTests.cs`。动作参数由 CombatRules 返回值类型定义，供驱动、测试与 HUD 查询，不分散硬编码到视图。

- [x] 普攻红灯：目标位于 (16,17)，玩家 (16,16) 朝 +Z；tick=1 仅按一次 Attack，推进到 tick=20，目标生命应为 40，而不是每生效帧扣一次伤害。
- [x] 实现动作启动、表驱动时间窗、ActionSequence 自增；攻击使用启动时锁定的 Forward。按 HitKey 去重，动作结束清理该动作的命中记录，不永久累积。
- [x] 连击红灯：分别在每段恢复末尾输入一次 Attack，应依次得到 Attack1/2/3；同一帧重复消费不得跳段；超过空闲 30 tick 回到 Attack1。
- [x] 闪避红灯：tick=1 启动时，tick=1..12 免伤，tick=13 恢复可受伤；移动加速只发生在生效期。tick=45 不可再次启动，tick=46 可启动。
- [x] 突进扫掠和范围斩的行为测试通过；覆盖后方及斜向正后方目标，冷却拒绝不改写已接受动作。见 CombatActionTests.cs。
- [x] 规则、世界命中结算和行为测试按独立变更提交，保留红灯与绿灯日志。

## 任务 5：伤害、死亡与复活

文件：现有 `CombatRules.cs`、`CombatWorld.cs`、`CombatRulesTests.cs`。

- [x] 先测生命不会低于 0，死亡事件只出现一次，死亡后不能移动、攻击或继续输出伤害。
- [x] 在命中结算中检查目标存活、敌我阵营和闪避时间窗；扣血与 Died 事件在同一个 tick 内完成。
- [x] 先测玩家死亡后 179 tick 的复活请求被拒绝，180 tick 可复活；复活恢复生命、出生位置、Idle 和冷却，同时 Generation 自增。
- [x] 测试旧 HitKey 不能污染新 Generation；死亡者已有未结算的动作在结算阶段被剔除。小怪与精英按 600 tick 自动复活。
- [x] 伤害、死亡与复活验证通过，规则、世界结算及测试分别提交。

## 任务 6：小怪与精英意图

文件：`EnemyBrain.cs`、现有 `CombatWorld.cs` 和 `CombatRulesTests.cs`。

- [x] 为 EnemyBrain 的纯数据输入写红灯：18 米内发现活玩家，24 米外放弃追击，离出生点超过 32 米返回；无玩家时静止。
- [x] EnemyBrain 输出 EnemyIntent，World 保留每个敌人的 EnemyState；意图不直接修改生命，伤害由 CombatRules 统一处理。
- [x] 距离超过攻击半径时追击，进入 2 米后停下并启动敌人攻击；前摇期间锁定攻击朝向，目标移出范围可以躲开。
- [x] 用两组参数实例化小怪/精英，复用同一状态逻辑；初始遭遇为 8 个小怪、1 个精英，避免第一闭环混入大规模性能承诺。
- [x] AI 与 World 行为测试通过；补充死亡→复活→18米外玩家回归，确保新生命不继承旧追击状态。

## 任务 7：帧输入与固定时钟

文件：`CombatInput.cs`、`CombatSceneController.cs`、`CombatSceneTests.cs`。

- [x] CombatInput 的 `ReadFrame` 读取当前键鼠并缓存 Move/Aim 和单次按键；`ConsumeForTick(actorId,tick)` 组装 CombatCommand，随即清空一次性按钮，保留连续移动方向。
- [x] 鼠标 delta 是帧增量，镜头旋转不再乘一次 deltaTime；将相机的水平前向/右向转换为 XZ 移动意图，规则层归一化。
- [x] Controller 在 Update 累积时间，每次最多推进 4 个 1/60 秒 tick；溢出的时间单独计数，模拟 tick 不跳号。输入在有 tick 时消费。
- [x] Controller 提供统一 AdvanceOneTick 和 AdvanceFrame 路径，帧驱动与测试使用同一实现；对外状态只读，ActorView 不持有世界容器。
- [x] PlayMode 的 120/60/30FPS 分组均得到相同的 60 tick 位移；30FPS 单击只启动一次普攻，不缓存下一段；长帧补算和丢弃时间也通过测试。
- [ ] 测试失焦、Esc 释放鼠标、重载场景时旧输入清空；没有键鼠设备时不抛异常。通过后提交输入、驱动和测试对应的小批次。

Controller 持有 `double accumulator`、`double discardedWallTime`、`CombatWorld world`、`CombatInput input` 和 `int playerId`。下面是其 Update 内的时钟核心；`pendingButtons` 和 ReadFrame/ConsumeForTick 的状态位于 CombatInput。鼠标 delta 只读取一次并交给相机，不能由两个组件重复累加：

```csharp
accumulator += UnityEngine.Time.deltaTime;
const double fixedStep = 1.0 / 60.0;
const double maxBacklog = 4 * fixedStep;
if (accumulator > maxBacklog)
{
    discardedWallTime += accumulator - maxBacklog;
    accumulator = maxBacklog;
}
while (accumulator >= fixedStep)
{
    AdvanceOneTick(input.ConsumeForTick(playerId, world.Tick + 1));
    accumulator -= fixedStep;
}
```

## 任务 8：角色表现、相机与 HUD

文件：`ActorView.cs`、`OrbitCamera.cs`、`CombatHud.cs`、相关 PlayMode 测试。稳定的数据合同形成后，可由一个子代理负责这些文件，主代理继续规则/场景集成。

- [x] ActorView 只消费 ActorState 与 CombatEvent：位置映射为 (X,1,Z)，死亡倒伏/变暗，受击短暂变色；各动作通过武器方块的摆动/颜色区分。一个场景驱动统一调用视图。
- [x] 共享持久化材质，受击色使用 MaterialPropertyBlock；不调用 renderer.material 为每个实体复制材质，不把 Collider 回调当作伤害来源。
- [x] OrbitCamera 在 LateUpdate 跟随玩家，距离 6m、高度偏移 1.5m，输入俯仰限制 -20° 到 60°；真实场景死亡、复活及重载测试通过。
- [x] HUD 为 Screen Space Overlay Canvas，CanvasScaler 参考 1920×1080、Match=0.5；显示 HP、三段普攻状态、Dodge/Dash/Slash 剩余冷却及 R 复活提示。非交互图形关闭 Raycast Target。
- [x] TMP Essentials 从安装包导入，等待 importPackageCompleted 后生成 HUD；使用 LiberationSans SDF，资源与 meta 成对保存。
- [ ] 布局测试检查非零尺寸及关键引用；真实 Player 人工检查画面、鼠标锁定、技能反馈与 1080p HUD。无图形批处理不能替代这项视觉验收。
- [x] 脚本、目录标识、字体/着色器和场景资源分批提交；完整场景测试及 Player 截图作为集成验证。

## 任务 9：生成可重复的灰盒场景

文件：`GrayboxSceneBuilder.cs`、场景/预制体/材质，修改 `ProjectSettings/EditorBuildSettings.asset`。

- [x] 使用 Unity Editor API 创建并保存对象、资产和 meta；没有手写场景/预制体 YAML 或 GUID。
- [x] 沿用 OutdoorsScene 环境另存 GrayboxCombat；已有场景只验证，不重建覆盖。再次调用生成工具的引用验证已实际通过。
- [x] 平地中心 (64,0,64)、边长 128m，胶囊体和方块武器使用三个表现 prefab 与共享 HDRP 材质。
- [x] Controller、CombatInput、相机、HUD 和指定的十个角色均已接线。
- [x] Unity 保存资产及 meta；只启用灰盒构建入口，原场景保留并禁用，资源分批提交。
- [x] PlayMode 覆盖十个表现对象、材质/武器引用、HUD 非零尺寸、死亡复活及卸载后重载，无重复驱动。
- [ ] 手工完成“移动→普攻三连→闪避→突进→范围斩→被击杀→等待→R 复活”的完整操作后，保存验证记录。

## 任务 10：Windows 构建与环境门槛

文件：`WindowsBuild.cs`、`Tools/Unity/Build-Windows.ps1`，按实际变更提交 ProjectSettings。

- [x] 核对已安装的 Windows IL2CPP Build Support、MSVC 和 Windows SDK；独立 x64 IL2CPP 构建与程序启动通过，详见 environment-verification.md。
- [x] 缺模块时使用 Unity 的正式安装入口补齐当前 6000.3.10f1 所需支持，避免升级引擎；无法安装则保留可运行的编辑器成果并报告该门槛未通过。
- [x] 真实 Player 日志确认 IL2CPP、1920×1080、Balanced、6000.3.10f1 和 RTX 4060 Laptop GPU。
- [x] WindowsBuild 和包装脚本已实现并实际构建，报告 Succeeded、错误/警告均为 0；产物及日志均校验。
- [x] 有图形设备的 IL2CPP Player 完成录制命令战斗、死亡复活及退出清理；两个退出入口、失败注入返回码 2 均通过。手工键鼠验收仍单列为未完成。

```csharp
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
namespace StarEra.Editor
{
    public static class WindowsBuild
    {
        public static void Build()
        {
            const string scene = "Assets/StarEra/Scenes/GrayboxCombat.unity";
            if (!File.Exists(scene)) throw new FileNotFoundException("Graybox scene missing", scene);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.IL2CPP);
            PlayerSettings.defaultScreenWidth = 1920;
            PlayerSettings.defaultScreenHeight = 1080;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            Directory.CreateDirectory("Builds/Windows");
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { scene },
                locationPathName = "Builds/Windows/StarEra.exe",
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.Development
            });
            Debug.Log($"[StarEra.Build] result={report.summary.result}; errors={report.summary.totalErrors}");
            EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
```

API 已核对 Unity 6.3 官方签名：[SetScriptingBackend](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/PlayerSettings.SetScriptingBackend.html)、[BuildPlayer](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/BuildPipeline.BuildPlayer.html)。实际 WindowsBuild 已在主工程运行，并增加 JSON 构建报告与异常退出处理。

## 验证命令

从实际执行工作树运行。先创建 Logs 目录；测试命令不附 `-quit`。图形/操作验收保留图形设备，不能使用 `-nographics` 的结果替代。

```powershell
rtk proxy pwsh -NoProfile -Command 'New-Item -ItemType Directory -Path Logs -Force | Out-Null'
rtk proxy 'C:/Program Files/Unity 6000.3.10f1/Editor/Unity.exe' `
    -batchmode -projectPath . -runTests -testPlatform EditMode `
    -testFilter StarEra.Tests -testResults Logs/editmode-results.xml `
    -logFile Logs/editmode.log
rtk proxy 'C:/Program Files/Unity 6000.3.10f1/Editor/Unity.exe' `
    -batchmode -projectPath . -runTests -testPlatform PlayMode `
    -testFilter StarEra.Tests -testResults Logs/playmode-results.xml `
    -logFile Logs/playmode.log
rtk proxy 'C:/Program Files/Unity 6000.3.10f1/Editor/Unity.exe' `
    -batchmode -projectPath . -executeMethod StarEra.Editor.WindowsBuild.Build `
    -logFile Logs/windows-build.log
```

测试脚本先把项目、日志和 XML 路径转换为绝对路径再传递给 Editor，避免工作目录变化导致结果落错位置。当前命令展示调用参数；执行时如果工程已被 Editor 占用，使用已有实例或等待其关闭，不能并开同一个工程造成锁冲突。

## 任务 11：总验收与交付记录

- [x] 全套 EditMode 47/47、PlayMode 8/8；失败和跳过均为 0，保留 XML 和日志。
- [x] Windows IL2CPP 构建及实际运行通过，1080p、Balanced、设备、版本、后端与命令均记录。
- [x] 保存真实 Player 画面及录制命令完整战斗循环，已检查截图；人工操作与手感明确标为未完成。
- [x] graybox-runbook.md 包含入口、按键、命令、产物、实际记录和限制；大日志及构建缓存不入库。
- [x] 规则、输入、固定时钟和场景行为测试保留为 M2 对照；后续 Jobs 必须比较同一初始状态和命令流。
- [x] 最终检查资产/meta 配对及 GUID：199 个文件、缺失 0、重复 0；差异检查通过。回溯日期严格递增、每日最多 5 条，日程与 HEAD 一致；必要文件分批提交，不推送或合并。

最低覆盖矩阵（每行均需有具名测试或明确的 Player 验收记录）：

| 层次 | 条件 | 预期 |
|---|---|---|
| 规则 | Player/Enemy/Elite 出生 | 生命 100/60/240，Generation=1，位置有效 |
| 规则 | 直行与斜行各 60 tick | 位移模长相同，直行 6m |
| 规则 | 重复 tick、未知 actor、NaN 输入 | 拒绝且不改变世界 |
| 规则 | 生效窗口前/首/末/后 tick | false/true/true/false |
| 规则 | 普攻前方、后方、超距目标 | 仅前方且范围内命中 |
| 规则 | 生效期四帧覆盖同一目标 | 一次伤害，不扣四次 |
| 规则 | 突进线段穿过目标 | 终点已越过仍只命中一次 |
| 规则 | 三段输入缓存与超时 | 1→2→3，超时回 1，不跳段 |
| 规则 | 闪避开始后第 11/12 个偏移 tick | 前者免伤，后者可受伤 |
| 规则 | 冷却边界前/到期 | 拒绝/接受，拒绝不重置冷却 |
| 规则 | 伤害超过剩余生命 | HP=0，只发一次 Died |
| 规则 | 死亡后输入和未结算攻击 | 不移动、不发动、不结算旧伤害 |
| 规则 | 复活等待不足/到期 | 拒绝/恢复，Generation 自增 |
| 规则 | 新代次遇到旧命中键 | 不被旧记录误判为已命中 |
| AI | 发现/丢失/超出出生区 | 索敌/放弃/返回，死亡目标不被追击 |
| 输入 | 30/60/120FPS 分组同一命令流 | 固定 tick 位移相同，单击只消费一次 |
| 场景 | 首次加载及重载 | 1 玩家+8 小怪+1 精英，无重复驱动/订阅 |
| Player | 完整键鼠战斗与复活 | 画面、相机、HUD、技能反馈正确 |
| Player | 退出并再次启动 | 无遗留状态或原生分配异常 |

## 执行依赖与检查点

任务 0 → 1 → 2 → 3 → 4 → 5 → 6 形成规则基线；任务 7 消费稳定的数据合同。任务 8 可由独立代理在接口确定后并行完成，任务 9 负责最终接线。任务 10 的环境核查可与规则工作并行，构建必须等待场景完成。任务 11 汇总验收。

检查点 A：工程基线完整且测试真实发现；检查点 B：纯规则/AI 测试通过；检查点 C：真实灰盒场景可操作；检查点 D：IL2CPP Player 与交付记录齐全。缺少任一检查点，保留相应未完成项，不把本地闭环称为 MMO 已完成。

## 计划自检说明

2026-10-10：工程基线、参考规则/AI、输入与时钟、灰盒场景及 IL2CPP 自动运行验证已落地；47 项 EditMode 与 8 项 PlayMode 通过。独立审查发现的范围斩、复活追击和退出码问题已修复并验证。保留人工键鼠、Esc/失焦与手感检查为未完成项，未把自动验证写成完整 M1 人工验收，更未宣称 MMO 已完成。详细证据见 graybox-runbook.md。
