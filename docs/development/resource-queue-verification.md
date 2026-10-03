# 资源异步队列与分帧工作验证

实际实施日期2026-11-03，Asia/Shanghai；工作树graybox-combat，分支feature/graybox-combat。Git时间为模拟日程。本批只交付M5的资源队列和真实加载验证入口，未接64块地图，不标记完整M5。

## 行为与职责

- Addressables锁定2.10.3，UPM要求Scriptable Build Pipeline从2.6.0升至2.6.2；其余直接核心依赖不变。已核对安装包package.json、Unity Companion License和LoadAssetAsync/Release签名，主工程编译通过。
- AssetLoadQueue在主线程Pump，默认并发2、每Pump最多启动2项、资源容量128/租约256。调用方应每帧Pump一次；上限不是任意多次调用后的全局帧限流。
- 相同地址共享一次操作，优先级取未释放消费者的最大值，可动态重排；同优先级按初次申请顺序。版本编码在不可变地址中，队列不执行catalog更新或对局内版本切换。
- Queued、Loading、Ready、Failed和Cancelled明确区分。最后消费者释放后，排队项立即移除；加载中操作继续占并发槽，完成后释放，无订阅时不重试。重入可共享仍在加载的地址，但旧租约保持Cancelled，无法读结果。
- 默认最多3次尝试，失败后间隔0.25/0.5秒重试；保留最后错误，Start抛异常同样计次。Ready资源保持至最后租约释放，失败操作立即释放；Dispose幂等并使所有租约失效。
- AddressablePrefabSource独占LoadAssetAsync<GameObject>句柄，记录启动/活动/释放计数；每个操作只调用一次Release，不借用或释放其他队列的句柄。
- FrameWorkScheduler默认64个可复用工作槽、5ms预算，Stopwatch实测耗时。每帧每槽最多MoveNext一次，轮转起点避免后部工作一直等待；不复用已结束迭代器。同一迭代器禁止同时进入多个槽，完成/取消/异常关闭迭代器；失败保留Error，调用方负责处理。
- 该调度器推进IEnumerator步骤，等待条件由工作代码轮询，不解释WaitForSeconds或嵌套协程等Unity YieldInstruction。单次MoveNext、Awake或激活不可中断，允许超预算并计数；不能宣称协程保证硬性5ms。
- --streaming-smoke显式接管普通灰盒入口，不与在线/benchmark模式混用。真实加载starera/v1/probe/player，取消一个共享租约，再逐帧创建16个实例。正常结束先销毁实例、等待下一帧，再释放共享资产；该入口是验证消费者，不是地图生命周期管理器。
- probe统计队列Pump加工作Pump的主线程耗时及资源Ready墙钟等待，包含等待帧；不覆盖Addressables独立更新、后台IO、反序列化、GPU上传和最终地图帧时间，不能用于加载5ms验收。中断probe时finally回收残余对象，未作为生产地图取消/传送生命周期验证。

## 内容构建

Tools/Unity/Build-StreamingContent.ps1调用StreamingContentBuild。资源地址清单由代码维护，包要求的持久化配置生成到Assets/StarEra/GeneratedAddressables并忽略，不存在被跟踪场景依赖其临时GUID的情况。catalog/bundle输出Library/com.unity.addressables/aa/Windows；可从干净检出重新运行构建。Player构建通过Addressables包的标准回调将本地内容加入StreamingAssets/aa。

首次尝试使用不持久化配置，streaming-content-20261103.log失败；增加DontUnloadUnusedAsset后的retry仍失败，包在后处理阶段找不到默认组并报空引用。两次尝试均保留日志，不改包源码。改为包支持的持久化配置后streaming-content-20261103-persisted.log退出0，生成实际catalog/bin、hash和bundle。该构建路径变化不记为性能优化。

Player构建后包会留下Assets/Addressables_Temp/link.xml，原先要等下次Editor启动才清理，导致源码指纹核验失败。WindowsBuild现在在构建finally中清理该包拥有的文件及空目录，保留其他文件；重建后sourceBefore/sourceAfter指纹一致，changedSources为空。没有通过排除Assets指纹检查来绕过问题。

干净检出先构建内容，再构建Player，最后运行原生入口：

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-StreamingContent.ps1
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1 -Configuration Release
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-StreamingSmoke.ps1
```

## 自动化证据

下列XML/log位于工作树Logs，未入Git；Unity运行时冻结Assets、Packages和ProjectSettings。

| 检查 | 证据 | 结果 |
|---|---|---|
| 依赖安装 | streaming-dependencies-20261103.log | 退出0，固定版本解析成功 |
| 队列RED | editmode-20261103-201431-6349.xml | 8项缺行为失败 |
| 队列GREEN | editmode-20261103-201959-5103.xml | 10/10 |
| 分帧RED | editmode-20261103-202233-6093.xml | 5项缺行为失败 |
| 队列/分帧GREEN | editmode-20261103-202423-4726.xml | 15/15 |
| 真实适配器RED/GREEN | playmode-20261103-203848-6185.xml / 204117-0625.xml | 先2项失败，再2/2 |
| 消费者RED/GREEN | playmode-20261103-204420-0034.xml / 204732-6118.xml | 先1项失败，再组合3/3 |
| 入口RED/GREEN | playmode-20261103-205114-3968.xml / 205314-5698.xml | 先1项失败，再组合4/4 |
| 重复迭代器RED/GREEN | editmode-20261103-205523-9387.xml / 205709-8909.xml | 先1项失败，再组合16/16 |
| 完整EditMode | editmode-20261103-205904-1933.xml | 599/599，0失败、0跳过 |
| 完整PlayMode | playmode-20261103-210630-0251.xml | 86/86，0失败、0跳过 |
| 内容构建脚本 | streaming-content-20261103-211108-7784.log | 退出0，实际生成catalog和bundle |
| 普通Player重建 | windows-player-build-20261103-212646-4179.log | 退出0，IL2CPP Release、Player子目标、0错误/警告、来源指纹一致 |

队列首次实现201655因嵌套Lease构造器访问级别CS0122编译失败，修正后201812通过8/8；编译错误不作为行为RED。纯算法测试使用可控IO完成源验证调度和所有权，真实PlayMode额外确认AssetBundle确已加载，未以AssetDatabase模拟取代bundle。两份新增PowerShell脚本语法解析均0错误，内容构建和原生验证脚本实际执行均通过。

## 原生Player证据

Builds/WindowsRelease/build-summary.json确认Unity6000.3.10f1、IL2CPP Release、OptimizeSpeed、非Development、Player子目标。build-source.json保留当时HEAD bfb48fc4d5f8b730237a6725fd9152c3c6bef260及包含构建清理修复的未提交状态，不将后续文档提交冒充重建来源。buildGuid为3a944b9419024d719a33a3a5fe905c32，产物指纹为b8298e479e20e28df5856b380dd061a1d835e3af3ec0287f5c9ef1808329f8eb；运行脚本验证运行前后指纹未变。

两个独立smoke运行均退出0，真实bundle已加载、创建16个实例、只启动1次共享资源操作、释放1次，结束活动句柄0。结果在Builds/StreamingRuns下，未入Git：

| RunId | Pump帧数 | Pump P95/P99/最大值(ms) | Ready等待(s) | 超5ms帧 |
|---|---:|---|---:|---:|
| resource-queue-20261103-2129 | 379 | 0.0034 / 0.022 / 0.1371 | 0.0197704 | 0 |
| resource-queue-final-20261103 | 382 | 0.0014 / 0.0255 / 0.093 | 0.0182193 | 0 |

每份目录包含player.log和runner-validation.json。此次为本地headless小资源功能检查，缓存状态未受控，未采样GPU和整帧耗时；上述统计只覆盖managed队列/工作Pump，不形成冷/热缓存、地图或5ms性能验收结论。

## 后续边界

用户2026-11-03选择A：地图未就绪显示加载提示、隐藏对应区域角色，保持网络与权威模拟运行。此处只记录已确认策略，尚未接入界面或角色可见性。

64块地图、按位置/速度/方向预取、卸载磁滞、传送竞态、chunk版本状态、碰撞/导航/光照接缝、长时内存、冷/热缓存和5ms专项仍待地图阶段；Lua启动更新和CI尚未完成。本批没有带宽、32连接容量或最终美术性能结论。

独立审查代理多次返回任务payload为空，并误读其他检出未发现实现；最后补发绝对工作树与文件清单仍无有效报告。当前只有主代理源码审查和实际运行证据，不记为独立审查通过。
