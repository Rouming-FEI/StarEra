# 远端时间戳快照平滑验证

实际实施与验证日期：2026-10-30。工作树graybox-combat，功能构建来源1a39bcd，后补生命期回归f8bfe34。Git模拟日期不代表实际开发日期。本批完成M3远端平滑子步骤，未完成整项M3验收。

## 数据路径与边界

- 复用Netcode for Entities 1.14.3接收的SnapshotDataBuffer和NetworkTime.InterpolationTick/Fraction。渲染时间为tick-1+fraction；以最新有效NetworkTick为相对原点，TicksSince处理31位回绕，不使用本地墙钟、Transform重采样或第二层延迟队列。
- Netcode143SnapshotHistory只读小端槽头的4字节tick，检查槽大小、索引、缓冲整除与最多64槽。该头部是版本耦合的私有布局；组件解码使用公开SnapshotDataLookupHelper/Lookup，包升级必须重新核对安装包源码和适配测试。
- RemoteSmoothingSystem仅在Client Presentation主线程串行读取当帧历史，先完成相关依赖。lookup有共享可写offset缓存与同步点，不跨Job共享，不持有跨帧DynamicBuffer；Native存储由Netcode World管理，系统仅保存托管样本列表及当帧姿态。
- 样本按SessionId、ActorId、Generation筛选，再按相对tick排序去重。最多64点；不跨生命混合，Entity销毁后当帧缓存清除，重连槽位复用必须匹配新Generation。
- 四点连续且时间严格递增时使用非均匀时间Catmull-Rom，位置约束在中间两点包围盒内。朝向独立走最短角插值并归一化；不足四点线性，单点保持。
- 最新点之后最多外推3个网络tick、0.5米，超限保持最新点。相邻位移超过4米，或超过每tick0.4米加0.5米容差时视作不连续，区间内保持前点，到后点才切换，不跨跳变插值或外推。
- NetworkActorSnapshot保留原State及独立Presentation；NetworkCombatController只给远端视图的临时State赋姿态。本地玩家、输入、HUD及事件仍读原State，未实现本地预测/校正。
- 状态统计为逐角色逐帧累计的Catmull/Linear/Hold/Extrapolated/Discontinuity次数，以及历史拒绝次数、最大样本数和当前可用历史数。拒绝计数包含无可用历史，不代表网络丢包数，也不能据此推导全部画面的平滑占比。

## 自动化证据

Unity6000.3.10f1，Entities1.4.4，NfE1.14.3，Transport2.6.0。XML/log均保留在工作树Logs，未入Git；Unity运行与构建期间冻结源码。

| 检查 | XML文件 | 结果 |
|---|---|---|
| 插值算法RED | editmode-20261030-112404-6740.xml | 15项中9项因stub缺少行为而失败 |
| 插值算法GREEN | editmode-20261030-112646-5526.xml | 15/15通过 |
| 槽头适配RED | editmode-20261030-112903-4927.xml | 15项中5项预期失败 |
| 算法及适配GREEN | editmode-20261030-113134-1734.xml | 30/30通过 |
| 真实UDP历史RED/GREEN | playmode-20261030-113436-9882.xml / 113741-5232.xml | 先缺少四点姿态失败，再1/1通过 |
| 在线视图RED/GREEN | playmode-20261030-114803-3481.xml / 115018-5391.xml | 先位置未消费平滑而失败，再1/1通过 |
| 完整PlayMode | playmode-20261030-115535-3283.xml | 55/55通过，0失败、0跳过 |
| 完整EditMode | editmode-20261030-115901-4351.xml | 515/515通过，0失败、0跳过 |
| 后补断线重入回归 | playmode-20261030-122120-4472.xml | 2/2通过，0失败、0跳过 |

算法覆盖不等间距、恒速、端点、急转过冲、缺样、外推上限、朝向、位置跳变、生命期、重复/逆序时间、非有限数据及容量；适配覆盖异常布局、fraction语义和回绕。真实UDP断言四点有限姿态、本地玩家不平滑、原State保持、断线清空及新生命隔离。场景断言远端视图消费独立姿态，本地相机目标继续匹配原状态。

视图测试首次使用SendMessage误触同物体上的离线控制器，产生空引用；改为只调用在线控制器。另一次在既有等待点超时，随后加入阶段说明；这些不作为功能缺失的有效RED。完整PlayMode仍有框架的Tick Batching警告，不宣称日志零警告。

## 普通IL2CPP三进程

构建日志Logs/windows-build-20261030-120811-5586.log：Release/OptimizeSpeed，0错误、0警告，耗时00:06:02.4374079；GUID为5fed769eaaa8418992fce6251f83a005。来源1a39bcda81757b571851aaac7e5c8ed4e00bb318，构建前工作区干净，build-source.json记录构建期间changedSources为空。后续仅新增测试与文档，没有修改这批Player的运行代码。

运行目录Builds/NetworkRuns/udp-20261030-121833-5352。runner-validation.json保存完整二进制hash与来源，指纹af00503a82100cda0bf7c4dbf6d83503c9fa9aa099a08d7c97a017755c754306。

- Server PID26232，Client PID28200/30788；端口60638，SessionId5451750155461175240，运行24.8442678秒，三进程退出码均为0。
- 两Client各收到11个角色并执行移动/攻击；各收到2条事件、Pending0，Server累计确认4条、Pending0。最终Joined2、Left2、Active0、Peak2、Rejected0。
- 两Client各有1个远端Player和9个敌人的有效姿态，本地Player不使用远端平滑。日志记录时最大样本数均为13，Catmull累计次数分别4170/4250，Linear分别50/0，Hold均10，Extrapolated/Discontinuity/Rejected均0。这是功能证据，不是整段运行或弱网质量的统计结论。
- 先用相同runner运行旧构建，目录smoothing-old-build-red-20261030，得到Missing timestamped remote smoothing proof的预期拒绝；新构建通过。Test-NetworkSmoothingProof.ps1另验证1个有效样本和9个缺失/错误样本，均按预期处理。

本次主代理核对了安装包的SnapshotData、SnapshotDataLookupHelper、SnapshotDataBufferComponentLookup及依赖/所有权，并执行上述运行验证。独立审查代理未收到任务正文，未产生有效审查报告，不能记为独立审查通过。

仍待本地输入确认与预测/校正、Dedicated Server构建、人工画面/键鼠检查、弱网对照及容量/性能专项；AOI/Interest、地图流式加载、Lua与CI仍按整体计划继续。当前headless普通Windows Player和Editor测试不代表上述验收完成。
