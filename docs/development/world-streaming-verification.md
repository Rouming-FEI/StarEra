# 地图分块加载验证

实际实施日期2026-11-03，Asia/Shanghai；工作树graybox-combat、分支feature/graybox-combat。Git时间为模拟日程。本批贯通灰盒地图功能，未完成M5性能和最终美术验收。

## 功能与生命周期

- WorldChunkPlan规划8×8块、每块128米、共1024米地图。最外1024边界归最后格；版本编码在地址中，运行会话不切catalog。默认加载144米、保留192米、连续越界2秒退出；按格AABB计算距离，当前位置最高优先。速度投影2秒、最多128米预取，单次位移超过256米立即重规划远处需求。
- WorldChunkStreamer独占队列和工作调度，每帧各Pump一次；保留Queued/Loading/Creating/Ready/Failed。实例化与激活分帧，取消关闭工作，旧完成结果不能激活。终态失败不重复申请以绕过重试上限，离开后才允许新需求。
- 地图实例先隐藏并Destroy，确认Unity对象已销毁后释放租约。owner禁用/销毁时独立ChunkReleaseGuard接管延迟释放；重新启用创建新会话。断线由已有玩家变为无玩家时释放旧地图，保留空会话等待后续角色。
- WorldStreamingController在角色姿态更新后，根据实际显示位置隐藏未就绪区域角色；显示加载中、失败或等待玩家提示。角色输入、镜头目标、网络和服务端权威模拟继续，不冻结移动。离线tick及真实UDP移动由PlayMode验证。
- 普通Player自动安装到GrayboxCombat，Dedicated、benchmark、原smoke和资源probe不接管。Editor用显式WorldStreamingEntry.InstallForScene验证入口；自动安装只在非Editor普通Player启用。禁用时恢复旧ArenaGround。
- WorldChunkContent在已忽略GeneratedAddressables目录生成64个独立prefab，地址为starera/v1/world/chunk-X-Z；共享Ground材质单独bundle。每块连续平面BoxCollider和无碰撞标记，不含导航障碍或烘焙光照。服务端仍用解析平面，不代表实际碰撞/导航系统已迁移。

## 复现入口

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-StreamingContent.ps1
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode PlayMode
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1 -Configuration Release
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-WorldStreamingSmoke.ps1
```

生成内容、日志和Builds不入Git。场景没有直接依赖生成资源GUID，干净检出须先构建内容。Unity运行期间冻结Assets、Packages和ProjectSettings。

## 测试证据

下表XML/log位于工作树Logs；RED均使用可编译骨架或明确回归行为。

| 范围 | RED → GREEN证据 | 结果 |
|---|---|---|
| 格子、预取、磁滞、传送 | editmode-20261103-224025-4221 / 224157-9387.xml | 7失败 → 7/7 |
| 实例、取消、延迟释放、失败上限 | playmode-20261103-224355-1121 / 224555-6217.xml | 4失败 → 4/4 |
| 64块真实bundle及平面边界 | playmode-20261103-224755-0208 / 225107-4241.xml | 缺地址失败 → 1/1 |
| 未就绪隐藏、离线tick、真实UDP | playmode-20261103-225320-0660 / 225502-6128.xml | 2失败 → 2/2 |
| 重新启用 | playmode-20261103-225653-7819 / 225833-6028.xml | Stream为空失败 → 组合2/2 |
| 普通场景入口 | playmode-20261103-230028-9092 / 230249-9581.xml | 2失败 → 2/2 |
| 地图smoke | playmode-20261103-230448-2735 / 230700-1553.xml | 无报告失败 → 1/1 |
| 断线释放 | playmode-20261103-231409-6762 / 231542-4233.xml | 残留4句柄失败 → 组合2/2 |
| 完整EditMode | editmode-20261103-230852-4126.xml | 606/606，0失败/跳过 |
| 完整PlayMode | playmode-20261103-231738-9843.xml | 96/96，0失败/跳过 |

入口第一次实现230206-7177.log有CS1529，两个using误放文件末尾；按日志修正后通过，不记为行为RED。EditMode完整回归在断线修复前执行，最终完整PlayMode覆盖修复后的全部动态行为。

## 原生结果与限制

windows-player-build-20261103-232044-0436.log与Builds/WindowsRelease的报告确认退出0、Unity6000.3.10f1、IL2CPP Release/OptimizeSpeed、非Development、Player子目标、0错误/警告。来源HEAD为1d4e0b7ff603de8498afa997f35c129da7e6d8dc，changedSources为空。

buildGuid为8d592f77ccaa4da78dbc066aa0a71f5f，产物指纹b33987f65d1d69f5eb7fc23333cfc94cd37b002c518dafd0a3d375136f12c2c3。runner核对当前游戏源码、构建来源和运行前后指纹，结果保存在Builds/WorldStreamingRuns/world-streaming-20261103/player.log及runner-validation.json。

原生headless退出0：visited=64、teleport/boundary/bundlesLoaded=true；2537个Pump帧，启动66次、释放66次、活动句柄0。managed Pump P95=0.0189ms、P99=0.138ms、最大14.3249ms，超5ms有1帧，**5ms目标未达标**。计时只覆盖规划后队列、工作和回收Pump，不含Addressables独立更新、后台IO、GPU或整帧；缓存未受控，不能替代冷/热缓存及目标设备验收。

人工视觉/键鼠体验、GPU/整帧、长时内存、最终模型动画与地图光照/导航接缝仍待验收。只读审查代理返回任务Payload为空，未产生有效报告；只有主代理自查与运行证据，不记为独立审查通过。下一阶段按既定优先级推进Lua启动更新与自动构建，保留性能专项。
