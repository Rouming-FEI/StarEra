# Dedicated Server 本地构建与联机计划

> 执行方式：使用 executing-plans，主代理串行管理源码、Unity 和提交日程。

**目标：** 将既有权威联机路径构建为真正的 Windows Dedicated Server，连接两个普通 Release IL2CPP Client，保留可复核的双端来源证据。

**设计：** 沿用已批准的 Unity Dedicated Server 技术栈。Server 使用独立空场景、Server 子目标和构建目录，编译时默认服务端角色；普通 Player 保持现有离线与显式网络入口。测试继续复用 Command、事件、预测、远端平滑和退出证明，不引入协议变更。

**基线：** Unity 6000.3.10f1 / Windows x64 / IL2CPP Release / NfE 1.14.3 / Transport 2.6.0。仅本机 UDP 功能闭环，部署平台、弱网、容量与性能不在本批验收内。

## 1. 同版本构建模块

- [x] 从 Unity 官方 release API 读取 windows-server 模块 URL、大小和完整性值，下载并核对摘要与签名。
- [x] 安装到现有 Editor 根目录，验证 win64_server_nondevelopment_il2cpp 等实际目录；安装不改系统时间。

## 2. 专用服务端启动行为

文件：`NetworkLaunchOptions.cs`、`NetworkLaunchOptionsTests.cs`，随后 `StarEraBootstrap.cs`、`NetworkSessionHost.cs`。

- [x] 在 Parse 增加默认 false 的 dedicatedServer 参数，仅保留签名骨架；添加测试并观察行为 RED。
- [x] 测试默认 Server/loopback/7979、无 --server 的配置、显式 Server、拒绝 Client/离线 benchmark/smoke、普通 Player 不受影响。
- [x] 实现 `bool server = dedicatedServer || values.ContainsKey("--server");`，保留原来的互斥和参数校验，运行相关 EditMode 至 GREEN，先提交两文件。
- [x] Bootstrap 在 UNITY_SERVER 编译分支传 true；Host 输出编译类型、World 与图形设备标识供原生产物核验。编译验证后提交这两个文件。

## 3. 独立服务端构建

文件：`Assets/StarEra/Editor/WindowsBuild.cs`、`Tools/Unity/Build-Windows.ps1`，生成 `Assets/StarEra/Scenes/DedicatedServer.unity` 及 meta。

- [x] 构建入口添加 BuildServerRelease，使用 `NamedBuildTarget.Server` 设置 IL2CPP/Release/OptimizeSpeed。
- [x] 用 EditorSceneManager 的 EmptyScene 生成并校验空场景，不携带客户端相机、HUD 和灰盒资源；Unity 生成 meta。
- [x] BuildPlayerOptions 显式 `subtarget = (int)StandaloneBuildSubtarget.Server`，普通构建显式 Player，目录 `Builds/WindowsServerRelease`。
- [x] 摘要记录实际 subtarget 和 scenes；脚本支持 `-Target Server`，传 `-standaloneBuildSubtarget Server`，核对摘要及来源哈希。保留普通构建接口与产物目录。
- [x] 先导入生成资产并验证，再按每批 1–2 个逻辑文件提交。

## 4. 双端产物联机证明

文件：`Tools/Unity/Run-NetworkSmoke.ps1`、`Tools/Unity/Test-NetworkBuildProof.ps1`。

- [x] 先写拒绝错误子目标、缺失 Dedicated 运行证明的行为测试，观察 RED 后接入 runner 校验；沿用 GUID 校验，并以实际来源对象验证错误 GUID 被拒绝。
- [x] runner 默认保留 Ordinary，添加 Dedicated 模式；单独计算并保存 Server/Client 的报告、来源与二进制指纹，不能拿 Client GUID 要求 Server 相同。
- [x] Dedicated 测试启动不传 --server，验证编译时默认角色；Client 仍显式 --connect。
- [x] 三进程退出 0，保留原有两个不同连接、完整状态、Command/确认、事件/Ack、预测/恢复、平滑及退出检查；运行后复查两端产物指纹。

## 5. 验证与记录

- [x] 运行相关 EditMode、必要 PlayMode、现有 PowerShell 证明解析回归；源码修改期间不运行 Unity。
- [x] 分别构建普通 Client 与 Dedicated Server，构建时冻结源码，核对源码指纹与构建前后变化。
- [x] 运行 Dedicated + 两 Client 原生联机脚本，读取真实日志和 runner-validation.json。
- [x] 在 `docs/development/dedicated-server-verification.md` 与 AGENTS.md 记录来源、结果和未覆盖项，按回溯日程提交并检查干净工作区。不宣称完整 M3。
