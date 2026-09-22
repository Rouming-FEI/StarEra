# 四叉树磁滞网络 AOI 验证

实际实施与验证日期：2026-10-31，Asia/Shanghai。工作树 graybox-combat，分支 feature/graybox-combat。运行源码提交 d5661701a7c98238e6c75e91087327ef9c8c2790；Git 回溯日期仅为模拟日程。本批完成 M4 的网络 AOI 订阅功能，不标记完整 M4 或同步带宽优化验收。

## 数据路径与限制

- AoiQuadtree 使用固定深度四叉树，预分配节点/条目并重建快照；节点裁剪后做精确圆距离查询。ID 查找与范围查询分开，重复 ID、无效身份/坐标、越界和超容量明确失败。
- AoiObserver 使用 ActorId/Generation 缓存；首次进入使用较小半径，已订阅使用较大半径，连续越界按 tick 延迟退出，返回边界取消计时。删除、目标换代、区域或高度不匹配立即清除；观察者换代、跨区域或大位移重建缓存。结果按稳定 ID 排序。
- CombatAoiSystem 仅运行于 Server，位于 CombatServerSystem 和 EndSimulation ECB 之后、GhostSendSystem 之前。读取已发布权威状态，不改战斗规则、权威位置、输入协议或客户端插值。
- 当前区域索引范围 0–1024 米，深度5、上限1024实体/32观察者；默认进入64米、退出80米、延迟30个60Hz tick、高度差12米。CombatAoiSettings 可配置距离/延迟/高度，变更会重建缓存；超容量不会静默退回全量广播。
- 当前灰盒为平面区域0/高度0。服务端可通过 CombatAoiSpace 明确设置区域/高度，测试覆盖其隔离；尚未接地图区域元数据，也没有声称跨区域大世界调度已完成。
- 逐连接缓存校验实际连接 Entity、NetworkId、Epoch 和发布角色归属，再使用发布状态的 Generation。退出只修改 Ghost 相关性，不退休权威角色；本地归属角色保持相关。
- 相关集合使用 NfE 1.14.3 已安装源码中的 GhostRelevancy.SetIsRelevant，按真实 NetworkId/GhostInstance.ghostId 写入。未分配 Ghost ID 的新实体等下一轮纳入。每轮重新生成 map，旧连接配对不保留；框架拥有并释放 Native map，系统不自行 Dispose。
- 修改 Native map 前调用 CompleteAllTrackedJobs，当前是明确主线程同步点；本批没有证明其性能收益。AOI 使用独立网络 tick 累计时钟并处理 batch，不依赖墙钟；Native map 预留32768对。

## TDD 与回归

以下 XML/日志位于工作树 Logs，未入 Git；Unity 运行和构建期间冻结 Assets/Packages/ProjectSettings。

| 检查 | 证据 | 结果 |
|---|---|---|
| 四叉树 RED | editmode-20261031-210000-8935.xml | 4/4预期失败 |
| 四叉树 GREEN | editmode-20261031-210209-5908.xml | 4/4通过 |
| 磁滞 RED | editmode-20261031-210504-9558.xml | 5/5预期失败 |
| 两算法 GREEN | editmode-20261031-210709-8050.xml | 9/9通过 |
| 真实UDP订阅 RED | playmode-20261031-210948-7706.xml | 远处角色仍全量复制，预期失败 |
| 订阅 GREEN | playmode-20261031-211222-0737.xml | 1/1通过 |
| 换代 RED/GREEN | playmode-20261031-211628-1231.xml / 211828-6508.xml | 先观察者归零失败，再2/2通过 |
| 缓存替换 RED/GREEN | playmode-20261031-212302-5853.xml / 212354-0879.xml | 先容量异常，再1/1通过 |
| UDP边界/空间/断线 | playmode-20261031-212616-6832.xml | 1/1通过 |
| 最终完整EditMode | editmode-20261031-212803-0704.xml | 568/568，0失败、0跳过 |
| 最终完整PlayMode | playmode-20261031-213421-7404.xml | 68/68，0失败、0跳过 |

四叉树覆盖500点、50组查询与精确扫描对照，以及圆边界、正方形角、空树、清除、ID复用和容量检查。这是算法正确性验证，不是500实体网络或性能验收。

真实UDP夹具初始接收11实体，随后仅在测试中停用权威桥并移动已发布快照：两个观察者分别收到10和1个实体；移回后双方恢复11实体，并核对当前位置、身份和Session基线。这个受控修改不构成生产传送接口或预测传送验收。

边界测试以120tick退出延迟检查70米保留区、81米短暂越界、79米返回取消计时、持续越界后客户端实体移除、70米不重新进入、63米完整回入。随后检查区域/高度隔离、恢复和平面默认值，最后断线时 Observers/RelevantPairs 归零。

回归定位并修复两项问题：复活tick发布状态先换代而连接元数据未同步，导致本地观察者被跳过；旧连接缓存晚于新连接接纳清理，导致32观察者满额时替换误报容量异常。缓存替换用隔离的服务端组件状态验证，不冒充32真实客户端连接。

初次容量夹具 playmode-20261031-212116-9870.xml 除预期容量失败外，因模拟连接未获取Transport driver，退出时触发DriverId0错误和Persistent泄漏提示。夹具补finally移除模拟连接标记后，212302仅剩预期容量失败；产品修复后的212354及完整回归均未检出此异常/泄漏。不把夹具错误隐去或归因于产品运行路径。

## 原生 Dedicated 加两个 Client

两端均来自 d566170，构建前工作区干净，changedSources 为空，最终源码指纹一致。构建日志位于 Logs；产物保存各自 build-summary.json 和 build-source.json。

| 项目 | Dedicated Server | 普通 Client |
|---|---|---|
| 构建目录 | Builds/WindowsServerRelease | Builds/WindowsRelease |
| 构建日志 | windows-server-build-20261031-213653-4956.log | windows-player-build-20261031-215338-3768.log |
| GUID | 0bbc33b57c534a298285436cbc1cdd48 | e679adb431594f46a660c22803e91cc3 |
| 子目标 | Server | Player |
| 耗时 | 00:11:47.2667520 | 00:09:55.4640275 |
| 配置 | IL2CPP Release / OptimizeSpeed | IL2CPP Release / OptimizeSpeed |
| 报告结果 | Succeeded，0错误、0警告 | Succeeded，0错误、0警告 |

Server指纹：d64a94aa2a785031bd4865340c828378e2fb407a08528680e678d22be8fb313b。

Client指纹：30a5ba89463f5128088f603a786d573e78a9b9f0cf126fdd8d1b32079de2c813。

运行目录 Builds/NetworkRuns/aoi-dedicated-20261031-2207，runner-validation.json 为 passed=true。Server PID58692，Client PID53424/59388，本机UDP端口59479，SessionId5747648243211346754，运行27.9425059秒。三进程退出0，Server最终Joined2、Left2、Active0、Peak2、Rejected0；两端二进制指纹结束后复核未变。

两Client各接收11角色，NetworkId/Epoch为1/1和2/2。输入Sequence/Ack均为2/2，消费与快照tick为83/83及86/86；Server收到4条输入。两Client各收2条可靠事件、Pending0，Server确认4条、Pending0。预测steps145/135、repeated102/99、restored=True；远端Catmull累计7863/4200，历史拒绝0。保留既有20米预测误差恢复、远端平滑与正常退出检查。

原生smoke只证明启用AOI后的现有小场地闭环，11角色初始都在进入半径内；原生运行没有主动制造AOI越界。真正的退出/回入和不同观察者集合由上述真实UDP PlayMode夹具验证，不能互换两种证据或宣称原生视觉已验收。

复现使用 `Tools/Unity/Run-Tests.ps1 -Mode EditMode/PlayMode`，或以NetworkAoiTests、NetworkAoiBoundaryTests、AoiConnectionCapacityTests筛选相关用例。原生构建沿用 `Tools/Unity/Build-Windows.ps1 -Target Server/Player -Configuration Release`，联机使用 `Tools/Unity/Run-NetworkSmoke.ps1 -ServerTarget Dedicated`；所有shell命令加rtk前缀。

## 后续范围

本批只完成网络AOI，未实现距离/移动/可见性分组降频、逐连接优先级与带宽预算、低优先级状态合并、战斗威胁保留策略或客户端表现对象池；可靠事件仍保留现有可靠通道，不由AOI过滤或丢弃。资源AOI、Addressables地图流式加载尚待接入。

尚未进行32真实连接、200–500网络实体、实际收发字节对照、主线程同步点成本、弱网、长时间/传送、人工画面或键鼠手感验收。日志保留既有Tick Batching、CS0108及asmref等警告，不宣称日志零警告。

尝试只读独立审查，但代理报告空任务与不匹配工作树，未取得有效报告。本批不记为独立审查通过。下一批继续Interest分组调度与状态合并，再按整体优先安排资源和Lua/CI闭环；性能专项保持后置。
