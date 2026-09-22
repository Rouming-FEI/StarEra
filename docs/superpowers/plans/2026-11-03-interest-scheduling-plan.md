# Interest 分组调度与最新状态合并计划

> 使用 executing-plans；沿用已批准的空间/移动分组和逐观察者优先级方案，主代理串行管理 Unity、Git 与回溯日程。

**目标：** 保持 AOI 订阅不变的情况下，根据服务端位置、朝向和活动分组降低远处快照更新频率，验证最新覆盖式状态与可靠事件独立交付。

**架构：** Simulation 中实现纯规则与分组磁滞；Networking 用服务端 shared component 将空间/活动相近实体放到同组，Burst 批量回调根据每连接位置/朝向调整 age 优先级，交给 GhostSend 阈值和包长目标调度。不添加每实体消息队列或修改包源码。

**基线：** Unity 6000.3.10f1、Entities 1.4.4、NfE 1.14.3。已核对安装版 GhostImportance、GhostSendSystem 与原隔离实验，实际优先级输入已乘 ImportanceScalingMultiplier；阈值与回调必须使用相同单位。

## 设计边界

- 默认空间格16米、格边界磁滞2米；移动保留30tick，动作/健康变化保留战斗档12tick，ID/Generation变化重置缓存。
- 默认近处24米优先、远处移动/静止目标间隔3/12tick；服务端权威Forward产生保守朝向锥，背向目标间隔再乘2，最大24tick。朝向仅代表服务端朝向近似，不宣称相机遮挡或真实屏幕可见性。
- 分组空间使用包含边界余量的包围范围；观察者自己的空间组始终视为近处，保持本地确认和预测路径。
- 正的age权重持续增长并限制整数溢出。结构变化可能重置框架age，不能宣称任意过载下的最低刷新率；记录重分组次数，验证稳定窗口下低优先级仍更新。
- 每连接默认快照目标包长1200字节，可配置256–1400；它不是包含Transport/可靠事件的硬带宽上限。
- 只发送被选中时的当前ghost状态，省略中间覆盖式状态；生成/销毁仍由框架生命周期控制，可靠伤害/动作等事件沿用现有通道，不在此合并或过滤。
- 不修改ghost v5协议或Client插值；服务端新增的分组/连接组件不进入快照Schema。配置可禁用调度做对照；禁用时清除缩放阈值。

## 任务1：纯策略与有界分组

文件：Assets/StarEra/Runtime/Simulation/InterestPolicy.cs、Assets/StarEra/Tests/EditMode/InterestPolicyTests.cs。

- [ ] 先添加可编译骨架和行为测试，观察距离/朝向/状态/优先级行为RED。
- [ ] 实现参数验证、分组边界/移动/战斗磁滞、身份换代与tick拒绝倒退。
- [ ] 使用当前actor的Position/PreviousPosition/Action/Health/ActionSequence；不从渲染姿态或客户端声明推断权威可见性。
- [ ] 测试近处、远处移动/静止、背向、战斗提升、自己的组、age最终跨阈值、int边界和生命周期；GREEN后提交两逻辑文件与Unity meta。

## 任务2：Burst优先级与服务端接线

文件：Networking/CombatInterestPriority.cs、Networking/CombatInterestSystem.cs、Networking/StarEra.Networking.asmdef。

- [ ] 配置、shared分组、逐连接数据和批量函数集中适配；只为适配器程序集开启unsafe，不更改包源码。
- [ ] 先写真实UDP计数测试：AOI内两个位置分组，两个观察者交换位置后更新次数优势互换；保持相关实体数。
- [ ] 系统在AOI后/GhostSend前更新，配置MinDistanceScaledSendImportance并保留框架age；配置禁用或断线时清理缓存。
- [ ] 只有分组变化时才SetSharedComponent，缓存不超过1024，连接数据取实际归属发布状态与Epoch；Native容器不跨World借用。
- [ ] 分批编译验证并提交；验证实际Burst函数与IL2CPP裁剪路径。

## 任务3：真实快照与回归

文件：Tests/PlayMode/NetworkInterestTests.cs（必要辅助测试同目录）。

- [ ] 先确认无接线时降频测试失败，再实现至GREEN。
- [ ] 测量真实Client SnapshotData历史推进；近处更新多于远处，交换后反转，低优先级非零且实体不反复销毁。
- [ ] 受控停用权威桥，仅测试夹具覆盖已发布状态：位置多次覆盖后降频快照包含当前最新值，可靠事件路径不变。
- [ ] 测试静止转移动、活动组变化、身份/断线清理、禁用策略对照，运行相关回归；无新证据时不扩大性能矩阵。
- [ ] 构建Server与Client Release IL2CPP，冻结源码，运行Dedicated三进程既有smoke。

## 任务4：记录

- [ ] docs/development/interest-scheduling-verification.md记录RED/GREEN、真实快照计数、构建来源和未测项，AGENTS.md更新稳定约束。
- [ ] 不将快照次数比解释为带宽节省比；32连接/200–500实体、字节对照、预算过载及弱网专项仍待总验收。
- [ ] 每批1–2逻辑文件及时提交，核对模拟日期递增、剩余时槽和干净工作区；不推送或合并。
