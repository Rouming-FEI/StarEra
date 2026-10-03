# 异步资源队列与分帧工作实施计划

> 使用 writing-plans / executing-plans；沿用已批准M5范围、现有独立工作树和固定回溯日程。

**目标：** 先提供有真实Addressables消费者的共享加载与分帧实例化入口，随后供64块地图使用。本批不将队列验证视为完整M5验收。

**架构：** Client/Streaming中纯C#有界队列管理资源Key、消费者租约与状态，适配器独占Addressables句柄。实例化使用独立分帧工作调度，加载和实例生命周期分开；主线程计时预算默认5ms，单次不可中断操作超限必须统计。

**技术栈：** Unity6000.3.10f1、Addressables2.10.3；其Scriptable Build Pipeline依赖由UPM解析并锁定。模块不依赖Networking，不修改权威状态或ghost Schema。

## 确认边界

- 用户2026-11-03选择A：地图未就绪显示提示、隐藏该区域角色，网络与权威模拟继续；服务端移动限制不在此接线。
- 资源内容版本包含于Key，启动更新后整体替换队列；不在对局中切内容版本。
- 默认并发2、每Pump最多启动2个、最多128个资源项/256个租约，较高优先级先执行，同级按申请顺序。
- 同Key去重并引用计数，各租约可重排优先级；最后租约释放才释放加载结果。加载中取消不立即归还并发槽；重新请求可共享仍在进行的同Key操作，不复活已取消租约。
- 失败最多3次尝试，延迟0.25/0.5秒重试；保留明确失败状态。无订阅项不重试，操作失败/抛异常也清句柄。Dispose幂等并使所有租约失效。
- 分帧调度只复用工作槽，不复用已结束IEnumerator；取消/失败/Dispose关闭迭代器。每帧每工作最多一步，计时达到预算停止继续执行并记录超限。
- 本批真实消费者加载既有Player预制体、分帧创建小批实例并释放；不新增没有调用方的抽象。64块规划、预取、区域提示和角色隐藏在后续地图接线实现。

## 1. 依赖和计划

- [x] 修改Assets/StarEra/Editor/ProjectBootstrap.cs增加InstallStreamingDependencies，用UPM锁定2.10.3，不升级其他直接依赖。
- [x] Unity安装完成后检查manifest/lock与包license、IL2CPP支持、LoadAssetAsync/Release源码，提交两份依赖文件。
- [x] Client asmdef增加Unity.Addressables与Unity.ResourceManager引用；Editor只在内容构建需要时增加Editor程序集。

## 2. 有界共享加载

文件：Assets/StarEra/Runtime/Client/Streaming/AssetLoadQueue.cs（包含Lease）；Tests/EditMode/AssetLoadQueueTests.cs。

- [x] 先写可编译骨架与行为测试，运行Run-Tests.ps1 -Mode EditMode -Filter StarEra.Tests.AssetLoadQueueTests，确认优先级/去重/引用计数RED。
- [x] Acquire(key, priority)、lease.State/Result/Error、Reprioritize、Dispose构成公共API；Start/Pump由调用方在主线程执行。
- [x] Fake后端仅模拟外部IO完成，不mock队列本身；验证同Key一次加载、多个租约、最后释放、不同版本隔离、并发和启动限流、取消/重入竞态。
- [x] 覆盖失败重试、Start抛异常、无订阅不重试、容量、NaN/时间倒退、Dispose及单次释放；GREEN后每1–2逻辑文件提交。

## 3. 分帧调度与真实适配

文件：Client/Streaming/FrameWorkScheduler.cs、AddressablePrefabSource.cs；对应EditMode/PlayMode测试。

- [x] 先测试RED，实现有界工作槽、取消/异常关闭、真实Stopwatch计时；测试可注入单调计时源以验证停止边界，无sleep测试。
- [x] AddressablePrefabSource通过Addressables.LoadAssetAsync<GameObject>，适配器持有原始handle；Dispose只调用一次Release，失败结果保留错误，后端抛错时不泄漏。
- [x] 使用真实Addressables资源测试引用计数和取消竞态；保留原始后端错误，不把失败当成功空资源。
- [x] 内容准备仅将既有Player.prefab加入本地组并构建catalog/bundle；记录内容指纹，缓存/产物不入库。

## 4. 可运行消费者和验证

- [x] 提供--streaming-smoke入口，真实加载本地bundle，分帧实例化/销毁，验证取消、共享加载与句柄释放；普通游戏入口不自动进入资源实验。
- [x] 执行必要EditMode/PlayMode回归、普通Release IL2CPP构建和真实Player smoke，记录退出码、版本与产物来源。
- [x] docs/development/resource-queue-verification.md与AGENTS.md记录功能和未验收项。5ms只作为工作预算，不能用调度器自身计时冒充全部IO/GPU或不可中断操作硬上限。
- [x] 主代理自查并请求只读审查；若代理通信不可用如实记录，不将无报告视为通过。
- [x] 核对资产meta、显式暂存、模拟日期和干净工作区，不推送或合并。

实施核对：本批资源基础检查已执行，独立审查请求未返回有效报告，详见docs/development/resource-queue-verification.md。64块地图及其预取、提示和区域角色隐藏仍属于后续地图接线；未将M5或5ms专项标记完成。
