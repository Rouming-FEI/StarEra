# Windows Dedicated Server 验证

实际实施与验证日期：2026-10-31，Asia/Shanghai。工作树 graybox-combat，分支 feature/graybox-combat。Git 回溯日期仅为模拟日程。本批完成 M3 的本地 Dedicated 构建与联机功能验证，完整 M3、弱网和容量未验收。

## 入口与边界

- Unity 6000.3.10f1（e35f0c77bd8e），NfE 1.14.3、Transport 2.6.0，依赖未升级。
- 从 Unity 官方 release API 下载同版本 Windows Dedicated Server 模块，460505152 字节；MD5 与官方 integrity 一致，Authenticode 为 Valid、签发对象 Unity Technologies SF。静默安装退出 0，实际存在 win64_server_nondevelopment_il2cpp 目录。
- WindowsBuild.BuildServerRelease 使用 NamedBuildTarget.Server、IL2CPP、Release、OptimizeSpeed，显式 Server 子目标。普通构建显式 Player，目录各自独立。报告使用安装版 API BuildSummary.GetSubtarget<T>() 读取实际子目标。
- DedicatedServer.unity 由 Unity EmptyScene 生成，SceneRoots 为空，meta 一并提交。构建前检查 rootCount 为 0；不在服务端场景加载灰盒角色、相机或 HUD。
- Bootstrap 在 UNITY_SERVER 分支默认解析为 Server，可省略 --server；默认监听 127.0.0.1:7979。部署到远端时须显式配置 --listen，当前没有自动暴露公网监听。拒绝 --connect、--benchmark、--smoke；普通 Player 默认离线及显式网络入口保留。
- READY 之外增加 BUILD 日志，记录 UNITY_SERVER、真实 World 类型和图形设备。runner 分别核验两端 GUID、来源和二进制指纹，结束后再次检查指纹。

## 行为与脚本回归

| 检查 | 证据 | 结果 |
|---|---|---|
| Dedicated 启动 RED | Logs/editmode-20261031-170939-6658.xml | 17 项中 2 项失败：仍为 Offline、未拒绝 Client |
| 启动规则 GREEN | Logs/editmode-20261031-171125-6818.xml | 17/17，0 失败、0 跳过 |
| 真实 UDP 会话回归 | Logs/playmode-20261031-171445-4785.xml | 6/6，0 失败、0 跳过 |
| 构建证明 RED | Test-NetworkBuildProof.ps1 初次运行 | 缺少生产校验函数，预期失败 |
| 构建证明 GREEN | 同上 | 2 个有效样本、9 个拒绝样本通过 |
| 现有证明解析回归 | Test-NetworkInputProof / PredictionProof / SmoothingProof | 分别拒绝 11 / 11 / 9 个无效样本，通过 |

构建证明拒绝错误子目标、缺失报告子目标、错误平台、World、Dedicated 编译标识和非 Null 的服务端图形设备。初次场景生成因误用 BuildSummary.subtarget 而编译失败，核对安装版 UnityEditor.xml 后改为 GetSubtarget<T>()；Logs/dedicated-scene-20261031-retry.log 退出 0。此编译错误不记作产品行为 RED。

另直接调用生产 Assert-NetworkBuildProvenance：真实 Server 来源/报告通过；仅在内存副本把报告 GUID 改为全零后按预期拒绝，未修改产物或证据文件。此为既有 GUID 校验的实际产物回归，不记作新增逻辑 RED。

本批没有重跑完整性能矩阵或完整测试集；上述相关用例及下方原生运行覆盖本次改动。Editor 和运行日志保留既有 CS0108、asmref 及跨 World 排序属性警告，不宣称日志零警告。两类构建报告均为 0 错误、0 警告。

## 两端 Release IL2CPP 产物

| 项目 | Dedicated Server | 普通 Client |
|---|---|---|
| 构建目录 | Builds/WindowsServerRelease | Builds/WindowsRelease |
| 构建日志（Logs 下） | windows-server-build-20261031-171942-9453.log | windows-player-build-20261031-173523-4349.log |
| 来源提交 | 70b58bf6a03801e807e1cea64a4c1fe49d379a0b | e3559dc8c7ed179ba432c770f34b7dbbffd5d85f |
| 实际子目标 | Server | Player |
| 场景 | DedicatedServer.unity | GrayboxCombat.unity |
| 构建 GUID | 5b4d3e0fd5e44625814cdd67c0a9e505 | 018606e96467448baf4c826504b32050 |
| 构建耗时 | 00:10:58.2468752 | 00:10:02.4658688 |

Server 指纹：056fd4726d7d52e156bf0359f82f5564c3f28be8863aae6235e42ba617b8eea5。

Client 指纹：779839e901a6b8eb47691b95f5b040e545655f71b060a743cf5d6d13029d8ac3。

两次构建开始时工作区均干净。Server 构建仅自动增加 ProjectSettings.asset 的 Server 后端/优化三项，随后单独提交为 e3559dc；Assets/Packages 无变化。Client changedSources 为空。两个 build-source.json 的 sourceAfter 指纹一致，运行代码一致；各自产物和来源证据分别保留，不要求两端 GUID 相同。

## Dedicated 加两个普通 Client

运行目录：Builds/NetworkRuns/dedicated-20261031-1750。runner-validation.json 保存两端 GUID、完整运行产物哈希、进程、会话及各项证明。

- Server PID 16820，Client PID 50940 / 57440；本机 UDP 端口 61932，SessionId 5389755170090875903，运行 28.8319844 秒。
- Server 不传 --server，实际日志为 BUILD dedicated=True world=Server graphics=Null。Client 为 dedicated=False、world=Client。三进程退出 0；Server 最终 Joined2、Left2、Active0、Peak2、Rejected0。
- 各 Client 收到 11 个角色（2 Player、9 敌人），各自拥有 ActorId 10 / 11、Generation1；NetworkId 1 / 2、Epoch 1 / 2 均独立。Server 状态 tick77，Client 首次完整证明 tick78。
- 两 Client 的 Sequence / Ack 均为 2 / 2，消费 tick 与快照 tick 均为 91；Server 累计接收 4 条输入。
- 两 Client 各收 2 条可靠事件、Pending0，Server 确认 4 条、Pending0。原生 smoke 直接覆盖移动和动作事件，不把它扩写为全部伤害/死亡/复活事件验收。
- 两 Client 的预测 steps137、repeated101、Command 槽21，restored=True；预测/权威战斗 tick104/102，网络原始 tick205。沿用 smoke 注入 20 米预测副本误差并等待后续快照恢复的检查；没有写权威 State。计数是运行累计值，不是性能指标。
- 远端平滑各有 1 名远端 Player、9 敌人、13 个历史样本，Catmull 累计4330/4340，Rejected0。没有进行弱网视觉对照。

同一普通 Player 产物的兼容服务端模式也已运行：Builds/NetworkRuns/ordinary-20261031-1751，28.1340275 秒，Server PID14684、Clients PID51660/55216。runner 同样通过全部连接、状态、输入确认、事件、预测恢复、平滑和退出检查；此模式单独标为 Ordinary。

## 复现

在工作树根目录执行，先关闭当前项目 Editor 和其他 StarEra Player：

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1 -Target Server -Configuration Release
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1 -Target Player -Configuration Release
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-NetworkSmoke.ps1 -ServerTarget Dedicated
```

已有 DedicatedServer.unity 随仓库提交，无需重新生成。没有模块时构建脚本明确失败；安装匹配版本模块后再构建。当前默认监听 loopback，仅用于本机功能验证，远程部署参数与资源配置另行确定。

## 未覆盖项

本批没有验证云端/跨机器部署、Linux Server、32 连接与 200–500 实体容量、弱网、长时间恢复、传送或人工键鼠/画面手感，不标记完整 M3。原生进程均使用 headless，不代表 1080p GPU/帧率验收。Dedicated 构建报告总大小 2587907256 字节，尚未进行服务端全局资源和原生程序集裁剪专项，不能凭空场景声称包体或内存已精简。

尝试独立只读审查两次，代理均报告收到空任务，未生成有效报告。本批仅记录主代理源码/API 核对及以上实际运行证据，不记为独立审查通过。下一步按整体优先顺序推进四叉树 AOI 与 Interest Management，性能和容量专项保留。
