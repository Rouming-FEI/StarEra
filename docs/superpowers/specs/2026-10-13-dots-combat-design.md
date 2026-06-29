# DOTS 战斗更新与性能对照设计

依据 2026-10-06 已批准的垂直切片设计。2026-10-13 用户确认采用 A：AI 读取 tick 开始快照，实体动作/移动并行，伤害按稳定 ID 顺序结算。Git 日期沿用模拟开发日程。

## 目标与边界

- 交付真实 Entities + Burst + Job System 战斗后端、并行姿态回写和 200/500 实体压力入口。
- 保留 C# 参考后端，两个后端消费同一出生配置、命令流和规则函数，逐 tick 比较状态与事件。
- Unity 6000.3.10f1、HDRP 17.3.0；接入 Entities 1.4.4、Burst 1.8.28、Collections 2.6.4，固定依赖。当前 Collections 2.6.2 须随包解析升级。
- 本阶段不接入 Netcode、真实客户端连接、AOI、Addressables 或 Lua；压力入口中的玩家机器人不记为网络连接。
- M1 人工键鼠/手感检查继续保留，不写成已验收。本阶段的灰盒性能也不代表最终美术负载。

## tick 合同

| 阶段 | 输入与输出 | 顺序要求 |
|---|---|---|
| 校验 | tick 与本 tick 全部命令 | 全部合法才修改时钟/状态；同一实体重复命令拒绝 |
| 快照 | tick 开始时的 ActorState | AI 所有读者看到同一组状态，等距按稳定 ID 选目标 |
| 规则/移动 | 上一状态、命令、AI 意图 | 每实体独立推进动作、复活及移动，写自己的结果 |
| 候选 | 全部更新后姿态、动作时间窗 | 并行几何判断；不在此阶段扣血 |
| 伤害 | 候选、命中记录、更新后状态 | 按攻击者 ID、目标 ID 升序，死亡/免伤再校验 |
| 发布 | 本 tick 状态与有序事件 | 结果完成后才允许表现/UI读取；不得回写模拟 |

出生、移动速度、动作时间窗、技能伤害、免伤和复活数值沿用 M1。统一快照会改变少量 AI 距离边界的反应 tick，不能用旧序列更新结果直接当新合同的正确答案。参考后端先迁移，边界测试锁住新语义，再做 DOTS 等价测试。

继续支持 Step(CombatCommand)；增加 Step(ulong tick, IReadOnlyList<CombatCommand> commands)，允许同一 tick 多个玩家意图，空列表也能推进 AI。稳定 ID/Generation 与 ECS Entity 的 index/version 分开；逻辑死亡保留实体，场景销毁时才释放整个 World。

离散字段（生命、动作、代次、冷却 tick、命中与事件顺序）必须一致。位置/朝向采用明确的浮点容差，并单测攻击、索敌与地图边界；离散分歧不能靠位置容差豁免。Burst 使用 Strict + High，Windows IL2CPP 对照通过前不宣称位级确定性。

## ECS 与所有权

- 独立 World 包含 ActorComponent 和 LocalTransform，使用 DisableAutoCreation 的 CombatSimulationSystem；主驱动显式更新，不注册到默认 PlayerLoop。
- IJobEntity 调度位于 SystemBase.OnUpdate，由源生成器转换；普通 MonoBehaviour/Runner 不直接调用其占位入口。
- ActorComponent 包含 ActorState、EnemyState；tick 快照和更新结果以稳定 ID 为索引，保证每个写入槽只有一个实体拥有。
- 系统拥有持久化快照、命令、事件及命中集合。容量按场景上限预分配，默认上限 1024；超限或作业进行中增删实体必须拒绝或先显式完成，不能隐式越界。
- 并行候选使用 NativeStream，每攻击者独占一行；行内目标按 ID 升序。单个 Burst IJob 按行顺序结算，不依赖线程完成顺序。
- NativeHashSet 只由串行结算作业写，key 保留双方 ID/Generation 与攻击序号；过期键及时清理，数量受实体上限约束。
- NativeStream 按 tick 建立并沿消费依赖 Dispose，返回的释放 handle 纳入最终链；Persistent 容器在 World 销毁前等待全部依赖并释放。
- Update 收集最多四个连续 tick 后调度，LateUpdate 在表现读取前统一完成。单步测试/录制命令入口可以显式完成，但不能冒充常规异步路径的性能。
- 不使用反射释放 ECS、HDRP 或其他框架内部容器。重载、异常、退出及显式 Dispose 均覆盖泄漏检查。

## 表现与调度

位置/朝向由 IJobParallelForTransform 批量回写，消费模拟结果和插值 alpha；只使用 TransformAccess 的线程安全接口，不访问 GameObject 或 Renderer。角色视图采用独立根节点并显式放入所属 scene，主驱动持有所有权清单，不能依赖父子层级隐式销毁。

颜色、武器摆动、相机和 HUD 保留在主线程；ActorView 的姿态与反馈方法分开。模拟、姿态回写、反馈及渲染分别计时。Update 串起模拟→姿态依赖，LateUpdate 在镜头读取前完成，不调度后立刻等待。

测试/Smoke 的同步单步入口继续可用。帧调度累积所有 tick 的事件，不能在 30FPS 的第二个 tick 覆盖第一个 tick 的受击事件；发布的最终状态与逐 tick 事件各有清晰时间语义。

## 压力与采样

| 总实体 | 本地玩家机器人 | 小怪 | 精英 |
|---:|---:|---:|---:|
| 200 | 32 | 160 | 8 |
| 500 | 32 | 448 | 20 |

场景使用同一 seed=424242、固定出生与命令生成规则，覆盖移动、连击、技能、死亡/复活。压力相机与布局确保目标实体在视锥内，记录实际可见计数；不能把场外逻辑实体当同屏负载。没有服务端连接，不产生网络容量结果。

正式对照为普通 Windows x64 IL2CPP Player、1080p、Balanced、同一设备/渲染/编译设置。每轮独立进程，场景/作业/材质预热后再暖机10秒，采样60秒，重复3次；按轮次交替次序，保留所有原始数据与尖峰。

三种模式分别运行：参考模拟+主线程姿态、参考模拟+Job姿态、DOTS模拟+Job姿态。两种实体规模共18轮，区分模拟与姿态收益，不能同时更换渲染资产。测量配置 VSync=0、targetFrameRate=-1；60FPS体验配置另测，不混入无上限对照。

采样数组预分配，期间不截图、写盘或逐帧格式化。记录逐帧墙钟、逐tick模拟/调度/等待/回写区段及 FrameTiming CPU/GPU 样本，报告 P50/P95/P99/最大值、有效数、缺失数与单位。FTM启用 Frame Timing Stats，按时间戳去重并排空晚到数据；无效GPU计时记不可用。

普通 Player 用显式单调时钟计区段，不能依靠被裁剪的 ProfilerMarker 输出0。GC/worker Timeline 用单独 Development IL2CPP 诊断轮；计数器缺失记 N/A，不用堆净变化冒充每帧分配。不混用不同构建的性能分位数。

降低百分比先由参考基线测量，再与用户约定；没有数据时不写“显著降低”。Jobs调度、等待、结构变更、Native分配和反馈成本全部保留。发现状态差异、泄漏或无效采样时整轮失败，不删掉异常帧制造达标。

## 实施分段

1. 统一快照参考基线：新时序回归、多命令原子校验、可共享实体推进函数，重跑 M1。
2. DOTS 后端与表现：依赖固定、独立 World/System、Burst作业链、生命周期及逐tick对照、批量姿态回写。
3. 压力入口与测量：真实 Player、200/500负载、三模式对照、诊断与报告。只有这些验收完成才结束M2。

第一段的实施计划可独立执行；后两段在基础合同固定后写具体计划，避免引用尚未验证的接口。每段沿用整体设计授权，新增实质性规则分歧再讨论。M1原分支尚未合并，沿用附着的功能工作树，不擅自合并main或推送。

## 已核查与待运行

已读取实验包的 package.json、SystemGenerator、BurstCompileAttribute 和 NativeHashSet 源码，核实版本及源生成/并行写限制。API来源：[IJobEntity](https://docs.unity3d.com/Packages/com.unity.entities@1.4/manual/iterating-data-ijobentity.html)、[IJobParallelForTransform](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/Jobs.IJobParallelForTransform.html)。安装、编译、Burst AOT、IL2CPP、泄漏、等价性和性能均须实际运行，源码核查不能替代。

采样依据：[ProfilerRecorder](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/Unity.Profiling.ProfilerRecorder.html)、[计数器可用性](https://docs.unity3d.com/6000.3/Documentation/Manual/profiler-counters-reference.html)、[Frame Timing Manager](https://docs.unity3d.com/6000.3/Documentation/Manual/frame-timing-manager.html)。FTM double时间字段按毫秒处理，Recorder按实际UnitType换算；两类来源不混用单位。
