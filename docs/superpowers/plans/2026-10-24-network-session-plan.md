# 显式网络会话与UDP连接 Implementation Plan

> **For agentic workers:** 沿已批准M3设计使用TDD执行；主代理管理Unity/Git/日程，参数与测试可独立委派。Unity运行期间全部源码冻结。

**Goal:** 默认离线行为保持；显式启动Server/Client，经真实UDP完成双客户端版本握手、会话身份、幂等断线和资源回收，提供独立进程功能smoke。

**Architecture:** 新增StarEra.Networking程序集集中持有Netcode/Transport依赖。NetworkSession只拥有一个网络World及其连接；项目bootstrap按参数进入在线入口，正常PlayerLoop推进。可靠RPC进行应用版本握手，通过后进入NetworkStreamInGame；状态按World保存，生命周期组件记录离开，断线不依赖客户端自报。

**Tech Stack:** Unity6000.3.10f1、NfE1.14.3、Transport2.6.0、Entities1.4.4、Windows IL2CPP。

## 固定边界

- 不重选网络框架，不改战斗规则，不接预测/ghost战斗状态；本批是M3连接子步骤，不能标记完整战斗联机。
- 默认Offline；--server监听loopback:7979，--connect指定IPv4客户端；--listen可改服务端地址，--port 0仅Server用于动态端口。
- 版本默认1，必须相等才Join。每个Server生成非零SessionId，每次接纳分配单调ConnectionEpoch；NetworkId由框架生成，均不是ActorId或账号凭证。
- 同连接重复Join幂等，不重复计数；最多32个已接纳连接，单tick处理握手有上限；无兼容性或身份恢复承诺。
- NetworkSession恢复临时driver constructor，Dispose只移除/销毁自有World；不反射或清空全局World。
- 正式Server/Client启用runInBackground；在线时禁用原离线战斗控制器/HUD/镜头，不生成本地权威角色。离线与benchmark路径继续保留。
- 当前缺Dedicated Server模块，可先用普通Windows IL2CPP的server模式做真实多进程连接；这不等同Dedicated Server构建验收。

## 任务1：启动参数与模块

文件：Runtime/Networking下NetworkLaunchOptions.cs、StarEra.Networking.asmdef；Tests/EditMode/NetworkLaunchOptionsTests.cs及测试asmdef。

- [ ] Parse支持--server、--connect、--listen、--port、--protocol-version、--network-smoke、--network-timeout；重复、缺值、互斥、无效IPv4/端口/版本及在线与--benchmark/--smoke冲突均拒绝，未知Unity参数忽略。
- [ ] 先用引用真实生产文件的纯C# host做RED/GREEN，再由Unity运行NUnit；不把host当Unity/IL2CPP证明。
- [ ] 程序集只引用Entities/Netcode/Transport/Collections；不反向依赖Client/Dots/Simulation。Unity生成meta，按资产/meta成批提交。

```csharp
public enum NetworkRole { Offline, Server, Client }
public sealed class NetworkLaunchOptions
{
    // 只读Role、Address、Port、ProtocolVersion、Smoke、TimeoutSeconds。
    public static NetworkLaunchOptions Parse(string[] args);
}
```

## 任务2：World工厂与握手

文件：Networking/NetworkSession.cs、SessionComponents.cs、SessionHandshakeSystems.cs；PlayMode/NetworkSessionTests.cs及asmdef。

- [ ] 使用公开CreateServerWorld/CreateClientWorld和UDP driver constructor；直接Listen/Connect并写回NetworkStreamDriver单例，记录实际BoundPort。关闭AutoConnectPort，不复用probe手工时钟或私有清理。
- [ ] 先运行真实UDP三World测试，确认尚无握手时不能进入InGame，再实现可靠Join/Ack RPC及版本拒绝。
- [ ] Server从真实SourceConnection取得NetworkId，建立独立SessionId/Epoch；Client核对nonce、自己的NetworkId及Ack身份，通过后才进入InGame。
- [ ] 连接生命周期cleanup在NetworkId消失后计一次Leave并移除自有标记；RequestDisconnect/Dispose均幂等，重连取得新Epoch。
- [ ] PlayMode覆盖双Client身份隔离、版本拒绝、重复断线与重新加入、自有World回收及原默认World保持；超时显式失败，不能静默pass。

```csharp
public sealed class NetworkSession : System.IDisposable
{
    public static NetworkSession Start(NetworkLaunchOptions options);
    public Unity.Entities.World World { get; }
    public ushort BoundPort { get; }
    public SessionStatus Status { get; }
    public void RequestDisconnect();
    public void Dispose();
}
// SessionStatus: JoinedTotal/LeftTotal/ActiveConnections/RejectedTotal/NetworkId(int)，
// SessionId/ConnectionEpoch(ulong)。连接身份不提供战斗权限。
```

## 任务3：产品入口与多进程smoke

文件：Runtime/StarEraBootstrap.cs、Networking/NetworkEntry.cs、NetworkSessionHost.cs；Client/CombatSceneController.cs及Client asmdef；Tools/Unity/Run-NetworkSmoke.ps1。

- [ ] bootstrap默认返回false保留Game World；在线显式创建一个网络World，注册持久host并启用后台推进。参数错误清楚退出，不混入离线smoke/benchmark。
- [ ] 在线控制器在Awake之前置分支禁用本地模拟、HUD和镜头；销毁时空资源路径仍安全。维持现有离线接口与场景GUID。
- [ ] --network-smoke用实际Join/Leave状态判定：Client确认Join后请求断线再退出；Server须接纳两个不同连接并看到两次离开，超时失败。普通会话不自动退出。
- [ ] 独立目录运行一个headless Server及两个Client进程，读取READY/Join/Leave日志、实际端口、GUID和源码证据；任何异常/超时均失败并保留日志，不靠退出码单独证明联网。
- [ ] 相关EditMode/PlayMode、普通IL2CPP构建与三进程功能验证后记录边界。性能矩阵后置；Dedicated模块、战斗权威复制、预测/平滑、弱网仍须后续完成。
