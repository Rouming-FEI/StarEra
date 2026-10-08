# 地图 chunk 接线实施计划

> 使用 executing-plans 和 test-driven-development，在现有 feature/graybox-combat 工作树执行；沿用已批准 M5 和用户选择的未就绪策略 A。

**目标：** 生成 8×8 个独立 Addressables 灰盒地图块，按玩家移动加载、保留和卸载；未就绪区域角色隐藏并提示，网络和模拟继续。

**架构：** WorldChunkPlan 只计算 128 米格子的需求、优先级与磁滞。WorldChunkStreamer 独占 AssetLoadQueue 和 FrameWorkScheduler，持有实例及租约，先销毁实例再释放资源。WorldStreamingController 在角色姿态更新后驱动流式加载并处理显示。内容构建由代码生成临时 prefab，运行场景不直接引用生成 GUID。

**技术栈：** Unity6000.3.10f1、Addressables2.10.3；不改网络协议和权威战斗规则。

## 已确认设计与边界

- 现有整体设计已批准 64 块、优先队列、移动预取和卸载磁滞。本次继续实现，不重新选择框架。
- 格子范围 [0,1024]，最外边界归最后一格；非法坐标拒绝。版本编码入不可变资源地址，替换版本需销毁旧会话，不在对局切 catalog。
- 默认加载半径144米、保留半径192米、连续越界2秒卸载。距离按格子 AABB；当前位置所在格最高优先，速度投影2秒且预取距离最多128米。位移超过256米视为传送，立即撤销远处需求。
- 每帧队列 Pump 一次、分帧工作 Pump 一次。实例化与激活分两步，取消后旧工作不可激活；加载失败有明确状态和错误，不反复新建租约绕过队列重试上限。
- 卸载立即隐藏并 Destroy，至少确认实例已销毁后才释放租约。销毁/禁用 owner 时独立回收守卫接管延迟释放，避免协程停止导致泄漏。
- 自动入口只接 GrayboxCombat 普通游戏和真实 Client；Dedicated、旧 benchmark/smoke、--streaming-smoke 保持各自入口。测试显式安装，不靠测试进程启动参数。
- 当前客户端角色所在块未就绪时隐藏该角色；提示显示本地块加载中/失败，输入、镜头目标、网络和权威模拟仍工作。
- 灰盒块提供连续平面碰撞和少量视觉标记，共享材质独立 bundle。没有导航障碍或烘焙光照，服务端仍用解析平面，不宣称导航/最终美术接缝验收。

## 1. 需求规划

- [x] 新建 Client/Streaming/WorldChunkPlan.cs 及 EditMode/WorldChunkPlanTests.cs（路径均在 Assets/StarEra/Runtime 或 Tests 下，配套 meta）。
- [x] 先以可编译骨架得到 RED，再实现当前位置、边界、预测优先、连续越界计时、传送、时间倒退和非法输入校验。
- [x] 运行 `rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode -Filter StarEra.Tests.WorldChunkPlanTests`，预期全部通过，按两逻辑文件提交。

## 2. 实例与租约生命周期

- [x] 新建 Runtime/Client/Streaming/WorldChunkStreamer.cs 和 Tests/PlayMode/WorldChunkStreamerTests.cs。
- [x] 用可控异步完成源测试真实 GameObject：未完成不可见，分帧激活、边界保留、传送取消后不激活旧结果、失败保留和 owner 销毁后资源归零。确认 RED，再实现到 GREEN。
- [x] public `Pump(float2 position, float2 velocity, double now)` 更新规划和状态；`IsReady(float2)` 只对已激活实例返回 true。取消和回收不修改权威角色。
- [x] 运行过滤 PlayMode，检查实例销毁先于资产释放；记录 managed Pump 指标，禁止将其视为 IO/GPU 或整帧验收。

## 3. 内容与游戏入口

- [x] 扩展 Editor/StreamingContentBuild.cs，新增 Editor/WorldChunkContent.cs：生成64个小型独立 prefab 到已忽略的 GeneratedAddressables 下；共享材质单独组，保留原资源 probe。
- [x] 新建 Runtime/Client/Streaming/WorldStreamingController.cs 与 Tests/PlayMode/WorldStreamingControllerTests.cs。先验证未就绪显示策略 RED，再接线，测试 tick 继续和资源回收。
- [x] 新建真实 bundle 地图测试，验证角块、接缝边界、跨块、传送和 unload；重建内容后运行 GREEN，不用 AssetDatabase 模式替代真实 bundle。
- [x] 自动安装保持可复用场景入口，记录状态和失败原因；场景退出回收并恢复旧场地。

## 4. 验证与收尾

- [x] 必要完整 EditMode/PlayMode 回归，Release IL2CPP 构建；新增 `--world-streaming-smoke` 及对应 runner，运行原生地图遍历/传送/回收验证，保留产物指纹。
- [x] 只读审查或如实记录无有效报告。更新 AGENTS.md 和 docs/development/world-streaming-verification.md，保留 5ms、内存长测、冷/热缓存和最终美术专项。
- [x] 每1–2逻辑文件含 meta 验证后立即提交，复用固定日程；核对剩余时槽，不延长截止日、不推送或合并。

实施记录：地图功能验证已完成，独立审查未取得报告。原生managed Pump有1帧14.3249ms，5ms目标未达标；性能、冷/热缓存、长时内存与最终美术验收继续保留。详见docs/development/world-streaming-verification.md。
