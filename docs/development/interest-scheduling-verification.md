# Interest 分组同步调度验证

实际实施与验证日期：2026-11-03，Asia/Shanghai。工作树 graybox-combat，分支 feature/graybox-combat。Git 回溯日期是模拟日程，不代表实际开发时间。本批接入服务端分组优先级、降频和最新覆盖式状态复制；不代表32连接、带宽或完整M4验收。

## 实现与边界

- InterestPolicy 使用服务端权威位置、PreviousPosition、Forward、动作序号和生命变化计算活动档位。默认16米空间格、2米边界磁滞；移动保持30tick，战斗动作/健康变化提升12tick。身份换代重置缓存，tick倒退明确拒绝。
- CombatInterestGroup 是服务端 shared component，仅在空间格/活动档位实际变化时重分组；不是每个实体独占ECS chunk。CombatInterestSystem 在AOI之后、GhostSend之前更新，缓存上限1024，销毁/退场清理，不保存跨World Native引用。
- 默认近处24米和战斗档为每tick优先，远处移动/静止目标间隔3/12tick，朝向外再乘2；这些是稳定分组下的调度目标，不是独立逐实体逐观察者固定频率。
- 服务端朝向锥使用保守的分组包围范围，不代表相机视锥或遮挡测试。观察者自己的分组总与扩展空间格相交，保持近处优先；发布状态的Epoch、NetworkId和归属校验沿用AOI的真实连接规则。
- Burst BatchScaleImportanceFunction 按连接调整分组优先级。框架提供的age优先级已乘ImportanceScalingMultiplier，回调再乘60除以目标间隔；MinDistanceScaledSendImportance使用60乘相同倍率。正age持续增长，long中间计算避免溢出，最终int饱和。
- 相关集合仍由四叉树磁滞AOI决定；降频不反复取消订阅，也不写chunk.isRelevant。Ghost v5协议和客户端预测/插值未修改。
- 每连接NetworkStreamSnapshotTargetSize默认1200字节，可配置256–1400；它是快照目标包长，不是含Transport头、输入与可靠事件的硬带宽上限。Enabled=false时取消缩放阈值，可用于对照，包长仍按配置设置。
- 被调度时发送当前ghost状态，省略未发送的中间位置等覆盖式状态，不创建每实体状态消息队列。生成/销毁由Netcode生命周期控制，可靠动作/伤害等事件仍由原有outbox、RPC和Ack路径交付，不在此合并或过滤。
- 当前仅战斗ghost接入分组。共享分组结构变更会重置框架发送历史，持续过载也可能延迟更新；不能据此承诺任意负载下的最低刷新率。当前同步点和重分组成本未做性能验收。

## 自动化证据

下列XML/日志位于工作树Logs，未入Git；Unity运行/构建时冻结Assets、Packages和ProjectSettings。

| 检查 | XML或日志 | 结果 |
|---|---|---|
| 纯策略RED | editmode-20261103-140234-8751.xml | 6项因缺行为失败 |
| 纯策略GREEN | editmode-20261103-140655-7357.xml | 6/6通过 |
| 真实UDP降频RED | playmode-20261103-141007-2928.xml | 近远组均137次更新，预期失败 |
| 真实UDP降频GREEN | playmode-20261103-141922-4776.xml | 1/1通过，位置交换后关系反转 |
| 最新状态/禁用/断线 | playmode-20261103-143154-4395.xml | 1/1通过 |
| Interest组合回归 | playmode-20261103-143419-2435.xml | 3/3通过 |
| 最终完整PlayMode | playmode-20261103-143659-8646.xml | 71/71，0失败、0跳过 |
| 最终完整EditMode | editmode-20261103-143954-6948.xml | 574/574，0失败、0跳过 |

纯策略覆盖近处/远处、朝向近似、移动/战斗保持、空间边界、自己的分组、身份换代、非法配置、等待权重和int边界。初次GREEN尝试因int2/float运算缺显式转换编译失败；修正后通过。回调首次导入缺LowLevel.Unsafe命名空间，核对安装版公开TypeCast API后补齐，interest-priority-import-20261103-retry.log退出0；编译错误不记作行为RED。

真实UDP测试使用一个Server和两个Client World，初始均接收11角色。测试夹具停止权威桥后改变已发布快照，保留AOI与网络系统；两个目标分组分别在观察者附近/远处，统计Client SnapshotData.LatestIndex变化。180个渲染采样帧的首次GREEN计数：A为135/21、B为15/179；交换观察位置后A为12/134、B为179/28。低优先级组仍有更新，最终实体数均保持11。采样帧不是服务器tick，也不是实际收发字节，不能把次数比解释为带宽改善比例。

状态合并夹具暂停GhostSend，依次覆盖84.1、84.2、84.5米位置，Client保持旧值；恢复后收到84.5米当前值。另验证设置禁用时阈值归零、目标包长900字节仍生效、复制继续且断线连接统计归零。移动与健康变化测试检查实际shared分组从Stationary到Moving再到Combat。

早期状态夹具142505运行失败，原因是修改了SystemState副本而未暂停真实系统，且无Client时未满足GhostCollection初始化条件；142758补接线后仍存在按渲染帧等待不足的问题。改为等待60个实际服务端tick后活动测试通过。143019记录另一次初始连接超时：双方Active0、服务器仅推进16tick；该短时超时根因未完全定位，保留原始失败，不声称已修复。启动等待改45秒并保留诊断，143154单项连接2.310秒/tick71完成，后续组合及完整回归通过；不是重试掩盖已知产品状态错误。

冻结权威桥的夹具只验证连接清理，不把停用的角色退场系统当作生产退场证明。真实服务端持续运行的断线/重连、输入、事件与预测路径由完整PlayMode保留验证。

## 原生 IL2CPP 验证

两端来源均为6379b68250701bacccdf897b3d3f0ba720ec098f。构建期间Assets/Packages/ProjectSettings指纹无变化，两个sourceAfter指纹一致。Server构建前工作区干净；Client构建时仅有未跟踪的本验证文档，不影响运行源码。

| 项目 | Dedicated Server | 普通 Client |
|---|---|---|
| 构建目录 | Builds/WindowsServerRelease | Builds/WindowsRelease |
| 构建日志（Logs下） | windows-server-build-20261103-144726-7661.log | windows-player-build-20261103-150437-3856.log |
| GUID | af618af26aa74a99b0d57c9f0b3714e8 | ee2c15b83f8d44038dbe3c3a96df75c8 |
| 子目标 | Server | Player |
| 配置 | IL2CPP Release / OptimizeSpeed | IL2CPP Release / OptimizeSpeed |
| 构建耗时 | 00:11:58.0857819 | 00:09:16.7003808 |
| 报告结果 | Succeeded，0错误、0警告 | Succeeded，0错误、0警告 |

Server二进制指纹：10da5bbcf3b94db8abae95d97b193e657e6e1129d7aee8e51edb003b3d0a616f。

Client二进制指纹：e288faf115c2220f65066122fc67ba24d1630d7ff94df3a7d6e2ae3943669072。

运行目录Builds/NetworkRuns/interest-dedicated-20261103-1518，runner-validation.json为passed=true。Server PID49680，Client PID70812/55428；本机UDP端口51066，SessionId5750153591445531211，运行28.6684332秒。三进程退出0；Server最终Joined2、Left2、Active0、Peak2、Rejected0，结束后再次复核两端指纹未变。

两Client各接收11角色，NetworkId/Epoch分别2/2及1/1，ActorId分别11/10。两Client输入Sequence/Ack均2/2，消费与快照tick均99/99；Server累计接收4条输入。两Client各收到2条可靠事件、Pending0，Server确认4条、Pending0。预测steps均124、repeated88、restored=True，远端Catmull累计3590/3600、历史拒绝0；沿用既有20米误差恢复和正常退出检查。

该原生smoke覆盖已启用shared分组与Burst回调的执行、AOT构建及小场地联机兼容；全部11角色初始距离较近，不能冒充远距离原生降频或弱网视觉验收。远距离频率反转和最新状态覆盖由上述真实UDP PlayMode验证。

复现：运行Tools/Unity/Run-Tests.ps1的EditMode/PlayMode；筛选InterestPolicyTests或NetworkInterest可执行相关用例。两端构建沿用Build-Windows.ps1的-Target Server/Player -Configuration Release，再运行Run-NetworkSmoke.ps1 -ServerTarget Dedicated。每条shell命令使用rtk前缀。

## 尚待验收

未测实际每连接收发字节、快照目标包长之外的总带宽、长期最大更新间隔、预算饱和、32真实连接与200–500实体、弱网和人工画面。战斗威胁跨AOI保留、按相关集合路由可靠事件、客户端表现对象池、资源AOI和Addressables地图仍待后续接入，不标记完整M4。当前功能优先，性能专项按既定安排后置。

只读审查反馈核对了NfE1.14.3的分组回调、MaxSendRate/age/阈值和结构变化边界；未取得覆盖本批产品代码的完整独立审查报告，不记为独立审查通过。Editor/运行日志保留既有Tick Batching、CS0108和asmref等警告，不宣称所有日志零警告。
