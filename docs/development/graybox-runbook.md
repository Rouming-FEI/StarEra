# 灰盒战斗运行说明

本阶段建立本地战斗参考实现。当前入口包含一个玩家、八个近战小怪和一个精英；网络、DOTS 并行更新、大世界流式加载与 Lua 热更新仍由后续里程碑实现。

## 工程与入口

- Unity：6000.3.10f1；HDRP：17.3.0。
- 场景：`Assets/StarEra/Scenes/GrayboxCombat.unity`。
- 场地：128 × 128 米平面，逻辑移动边界 XZ=[1,127]。
- 模拟：60Hz；画质：启动时选择 Balanced。
- Windows Player：`Builds/Windows/StarEra.exe`，IL2CPP x64 Development，1920×1080 窗口模式。
- 实施工作树：`C:/Users/Rouming/.codex/worktrees/graybox-combat/StarEra`，分支 `feature/graybox-combat`。桌面的原目录保留工程基线。

使用当前工作树打开 Unity，再打开上述场景进入 Play。生成工具位于菜单 `StarEra/Create Graybox Scene`；已有场景不会被静默覆盖。场景、预制体、材质和 GUID 都通过 Unity Editor API 保存。

## 操作

| 输入 | 行为 |
|---|---|
| WASD | 相机朝向下的平面移动 |
| 鼠标 | 转动第三人称相机 |
| LMB | 普攻；恢复期最后 8 tick 可缓存下一段 |
| Space | 闪避；生效期前 12 tick 免伤 |
| Q | 突进；扫掠线段结算伤害 |
| E | 360° 范围斩 |
| R | 死亡满 180 tick 后请求复活 |
| Esc | 释放或恢复鼠标，模拟继续运行 |

失焦清空移动与待消费按键。按键只消费一次，持续移动保留到后续 tick。三连击空闲超过 30 tick 后从第一段开始。闪避、突进与范围斩只在 Idle 接受；冷却从接受动作时开始。

玩家 HP=100、小怪 HP=60、精英 HP=240。小怪索敌半径 18 米、保留追击半径 24 米、出生区约束 32 米；怪物死亡满 600 tick 后自动在出生点复活。玩家复活恢复出生位置与生命，Generation 自增。数值为灰盒初始参数。

## 测试、构建与自动运行

在当前工作树目录执行，先关闭同工程的 Unity Editor。脚本使用明确绝对路径、隐藏进程、超时与退出码；测试同时检查 NUnit XML，零测试、失败或跳过均不算通过。

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode PlayMode
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Smoke.ps1
```

测试 XML 和原始日志保存在 `Logs/`；构建报告为 `Builds/Windows/build-summary.json`。目录被 Git 忽略，不提交缓存、安装器或构建产物。

Smoke 使用可见的交互式 Player，以录制命令执行移动、三连击、闪避、突进、范围斩与死亡复活，并检查实际动作、伤害、10 个逻辑实体和 10 个表现对象。脚本检查 IL2CPP、分辨率、Balanced、运行异常、退出码与截图的新鲜度，并拒绝单色空图。截图位于 `Builds/Windows/SmokeArtifacts/`。此路径验证自动命令和渲染，不代表人工键鼠手感已经验收。

## 验收记录

实际验证日期：2026-10-10（Asia/Shanghai）。设备：i7-13650HX、RTX 4060 Laptop GPU、16GiB 物理内存；1080p、Balanced、Windows x64 IL2CPP Development。没有据此推导最终性能或最低配置。

| 验证 | 实际结果 | 原始记录 |
|---|---|---|
| EditMode 规则/AI | 47/47，失败 0、跳过 0 | Logs/editmode-20261010-220831-0859.xml |
| PlayMode 场景/时钟 | 8/8，失败 0、跳过 0 | Logs/playmode-20261010-223822-9303.xml |
| 主工程 IL2CPP | Succeeded，错误 0、警告 0 | Builds/Windows/build-summary.json |
| Player 退出事件 | PASS，进程返回 0，无异常或泄漏报告 | Logs/player-smoke-20261010-224225-1503.log |
| 失败注入 | passed=False、注入标记存在、进程返回 2 | Logs/player-smoke-20261010-223434-2866.log |
| 画面 | 1920×1080 真实截图，已检查角色、场地与 HUD | Builds/Windows/SmokeArtifacts/*.png |

最终场景的构建日志：Logs/windows-build-20261010-224013-1179.log，Succeeded、错误 0、警告 0。上表 Player 记录对应此次构建。

完整自动战斗记录：10 个逻辑实体、10 个视图，Generation=2，tick=496；actions=126 表示三段普攻及 Dodge/Dash/Slash 均已启动，造成伤害 140，并完成普通移动。渲染截图不含手工输入验收；物理键鼠、Esc/失焦行为与手感仍需人工检查。

独立审查复现并修复了两项 World 边界缺陷：斜向正后方范围斩漏伤、怪物复活沿用旧追击状态；对应回归先失败再通过。时钟测试同样保留红/绿日志。第三项退出码问题通过失败注入验证。

隐藏 Player 窗口时截图曾全黑；当前视觉验证固定使用可见 Player 并等待开屏和曝光稳定。直接退出曾报告 HDRP 灯光数据库的 10 条 Persistent 分配；只有停用光源仍不能解决。GameExit 在退出时停用光源和相机，通过公开 API 清空运行时管线并等待一帧，随后退出。配置仅在将要结束的 Player 中改变；Editor 不安装此退出处理。后续主动退出与 wantsToQuit 两条路径均保持调用栈检测并通过。

显式错误退出使用 GameExit.Request(code)，确保错误码不经过默认成功退出事件路径。复查退出和失败注入：

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Smoke.ps1 -TraceLeaks
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Smoke.ps1 -TraceLeaks -NativeQuit
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Smoke.ps1 -TraceLeaks -NativeQuit -ExpectFailure
```

公开 API 依据：[Application.wantsToQuit](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/Application-wantsToQuit.html)、[GraphicsSettings.defaultRenderPipeline](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/Rendering.GraphicsSettings-defaultRenderPipeline.html)、[QualitySettings.renderPipeline](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/QualitySettings-renderPipeline.html)。退出效果依据上述实际日志，不以 API 文档代替运行验证。

## 已知限制

- 当前是本地参考模拟，尚无真实服务端连接；怪物数量不能作为多人容量结果。
- 托管列表与命中集合保留为后续 DOTS 的行为对照，当前不宣称降低主线程负载。
- 灰盒角色仅有胶囊体、方块武器、受击变色和死亡倒伏；没有正式动画与美术负载。
- 场地无台阶、复杂地形、NavMesh 或角色碰撞分离；近战怪物可能重叠。
- 每帧最多补算 4 tick，过长帧丢弃的墙上时间由 `DiscardedWallTime` 记录；此本地保护不能直接作为联机时钟策略。
- 英文 HUD 使用随 TMP 导入的 LiberationSans SDF；中文字体与正式 UI 后续接入。
- Development 构建用于功能检查，本阶段尚未进行 200+ 实体、弱网、32 连接或 5ms 加载预算验收。
- 当前所有 Git 日期为用户指定的模拟开发日期，实际验证日期单独记录。
