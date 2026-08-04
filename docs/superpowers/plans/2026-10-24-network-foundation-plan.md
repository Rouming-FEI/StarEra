# M3 网络依赖与启动隔离 Implementation Plan

> **For agentic workers:** 使用 executing-plans/TDD 按任务执行；主代理独占Unity、Git及回溯游标。基于已批准整体网络设计，不重新选型；运行Editor期间冻结源码。

**Goal:** 主工程安装已选定的Netcode/Transport，保留离线灰盒、DOTS测试和压力入口的原有启动行为，为显式服务端/客户端入口提供依赖基础。

**Architecture:** 通过现有ProjectBootstrap的UPM Client API安装固定版本。项目唯一bootstrap派生ClientServerBootstrap，默认关闭自动连接并返回false，让Entities继续创建原有Game World；后续在线入口再显式创建网络World。现有DotsCombatWorld保持独立，由后续服务端网络tick驱动，向ghost复制只读权威结果。

**Tech Stack:** Unity6000.3.10f1、Netcode for Entities1.14.3、Transport2.6.0、Entities1.4.4、Burst1.8.28、Collections2.6.4。

## 范围与证据

- 用户于2026-10-24要求先贯通整体，性能专项后置；本批不重跑18轮性能矩阵。
- 现有隔离UDP实验继续保留，本批仅证明主工程依赖和默认启动隔离，不冒充完整权威联机、预测/平滑、独立进程或Dedicated Server验收。
- 本机尚未发现Dedicated Server构建模块；后续补模块并实际构建，普通Player的headless模式不能代替该验收。
- 官方1.14.3源码已核对：ClientServerBootstrap.Initialize为virtual；Entities1.4.4的custom bootstrap返回false时执行原默认Game World初始化；AutoConnectPort=0同时关闭Editor覆盖路径的自动连接。
- bootstrap放在Runtime根部的默认Assembly-CSharp作为组合入口；不把Netcode依赖塞入纯Simulation或Dots程序集，不修改包源码或复制实验的私有反射清理。

## 任务1：固定网络依赖

文件：`Assets/StarEra/Editor/ProjectBootstrap.cs`、`Packages/manifest.json`、`Packages/packages-lock.json`。

- [x] 在现有Editor安装器增加InstallNetworkingDependencies，复用已有Poll/超时/退出逻辑，安装下列两个精确版本，并扩展成功日志筛选：

```csharp
request = UnityEditor.PackageManager.Client.AddAndRemove(new[]
{
    "com.unity.netcode@1.14.3", "com.unity.transport@2.6.0"
});
```

- [x] 先执行ProjectBootstrap.ImportAndSave验证安装器编译，明确暂存该文件并提交；不为可逆依赖配置编造行为测试。
- [x] 关闭Editor后，以batchmode执行ProjectBootstrap.InstallNetworkingDependencies；不传-quit，让异步请求通过EditorApplication.update完成。
- [x] 读取UPM实际结果、manifest及lock，确认两个直接依赖和既有Entities/Burst/Collections版本；检查编译错误与退出码后，将两个自动生成包文件一起提交。禁止手写lock。

## 任务2：默认离线启动的行为回归

文件：`Assets/StarEra/Tests/PlayMode/CombatSceneTests.cs`、`Assets/StarEra/Runtime/StarEraBootstrap.cs`及Unity生成的meta。

- [x] 先在已有PlayMode夹具加入黑盒断言：默认injection world存在且为普通Game World，World.All无GameServer/GameClient角色；不直接测试bootstrap返回值。

```csharp
Assert.That(World.DefaultGameObjectInjectionWorld, Is.Not.Null);
foreach (var world in World.All)
{
    Assert.That(world.Flags.HasFlag(WorldFlags.GameServer), Is.False);
    Assert.That(world.Flags.HasFlag(WorldFlags.GameClient), Is.False);
}
```

- [x] 运行该用例确认新包默认bootstrap创建网络World导致RED；实际失败为Expected Game / Actual GameServer。
- [x] 添加以下组合入口，默认不调用base.Initialize，也不手工替代Entities初始化流程；独立审查后另加Preserve与一次启动日志：

```csharp
using Unity.NetCode;
namespace StarEra
{
    public sealed class StarEraBootstrap : ClientServerBootstrap
    {
        public override bool Initialize(string defaultWorldName)
        {
            AutoConnectPort = 0;
            return false;
        }
    }
}
```

- [x] 让Unity生成meta，运行新用例与现有PlayMode验证GREEN；完整PlayMode33/33，补Preserve后启动用例1/1，相关EditMode52/52。检查资产/meta并提交；Player裁剪仍待后续实际构建验证。

## 任务3：记录主工程接入状态

- [x] 更新`docs/development/network-foundation-verification.md`：实际安装版本、日志、RED/GREEN、现有离线回归和明确未覆盖项。
- [x] 更新AGENTS中的“主工程未安装网络包”陈述；复核依赖方向、暂存差异、回溯时间与工作区，不在本批宣称完成M3。

## 后续功能顺序

完成本批后，显式服务端/客户端入口采用真实UDP，先验证两个独立客户端的连接、意图所有权和权威状态复制，再接预测/校正与远端时间戳平滑。
连接退出必须撤销输入并停用权威角色，不能仅销毁ghost；稳定ID/Generation、槽位生命周期与事件幂等在对应实现前定义和测试。保持同tick快照规则，不因接网络改变战斗结算。
之后推进AOI/Interest、地图流式加载与Lua/CI；性能收益、32连接容量及5ms预算在整体闭环后统一专项验收。
