# 三模式压力采样 Implementation Plan

> **For agentic workers:** 用 subagent-driven-development/TDD 按任务实施；主代理独占 Unity、Git 和回溯游标。场景负载、纯采样算法可以独立委派，运行期间冻结所有源码写入。

**Goal:** 交付200/500实体压力入口，先通过普通IL2CPP短预检，再运行三模式各3次共18轮，输出可复核的主线程/帧时间与CPU/GPU原始数据。

**Architecture:** 专用 BenchmarkSession 使用现有世界、角色资产和姿态批次。Bootstrap在sceneLoaded后禁用普通控制器及HUD，复用相机/场地，避免额外10个灰盒实体进入负载。单调QPC时钟采集；完整FTM原生帧时间区间映射到managed帧，导出时计算统计。

**Tech Stack:** Unity6000.3.10f1/HDRP17.3.0、Entities1.4.4、Burst1.8.28、Collections2.6.4；Windows x64 IL2CPP。沿用已批准的M2设计，不接网络，不产生32连接容量结论。

**2026-10-24 检查点：** AvailabilityOnlyV1的定向EditMode42/42、完整PlayMode32/32及六组Release短预检已通过。修复启动窗口恢复后，2026-10-23正式矩阵matrix-a-20261023-190521-7480固定18轮全部通过；337642个Sampling帧的CPU/Main及源帧完整，各轮3599tick且工作量可比。逐轮统计、三次范围和独立原始CSV复核均已完成，旧失焦失败保持原状。DOTS的managedWork P95仍高于ReferenceMain，总帧/Main范围重叠，性能目标尚未达成；继续定位依赖链与调度成本。详见 [验证记录](../../development/pressure-benchmark-verification.md)。

**优化版本进展：** 命中清理已改为活动key索引；完整EditMode397/397、PlayMode32/32及两档长回放通过。新普通IL2CPP构建0 errors/warnings，六组新包短预检及准备图通过。2026-10-24用户确认500实体完整managedWork P95相对ReferenceMain至少下降10%，200实体无稳定回退，报告三轮范围与整帧P99。两次新矩阵分别在首轮和第2轮因失焦停止；最新成功首轮保留，未完成其余组合，等待连续前台运行时段，不作优化收益结论。

**最新推进决定（2026-10-24）：** 用户随后要求适当降低性能优化权重、优先完成整体。剩余性能矩阵、10%降幅和Development长窗口等未勾选项目后置为专项验收，不再等待前台时段或将本计划全部完成作为M3开发前置条件。原始成功/失败产物和目标均保留；继续开发权威联机，核心正确性及生命周期回归不后置。

**独立诊断进展：** DJ500 Development短轮raw可实际载入，首次载入2000帧811–2810、重读1184帧1627–2810，逐次以实际范围为准。观察到Burst模拟/姿态Jobs及有效GC/内存计数器；首次导出保留的678帧Sampling中GC记录为0 bytes。部分早期历史未载入，退出内存汇总待核查，不等于完整诊断或M2验收。

## 固定合同

- 模式：ReferenceMain、ReferenceJobs、DotsJobs；资产、反馈、布局、命令、相机与渲染设置一致。
- 200=32玩家+160小怪+8精英；500=32玩家+448小怪+20精英。seed424242，网络连接0。
- 新负载将32玩家分散为8×4组，敌人在组周围出生；命令仅依赖seed/tick/id，活着时忽略的Respawn标记恒发送，避免DOTS批次读取未来生命。保留原1200tick紧密回放。
- Preparing预热世界/Jobs/材质/相机并截一次准备图，随后至少10秒且推进到tick600暖机；三模式从相同tick600状态开始连续60秒采样，完整保留跨截止点的最后一帧。
- max4tick补帧，债务、累计tick、落后量与任何丢弃墙钟显式记录；不能用较少模拟工作伪造更快结果。采样期不扩容、写盘、截图或逐帧格式化。
- 正式构建为普通IL2CPP，1080p/Balanced/VSync0/targetFrameRate=-1/固定D3D11；Development诊断独立输出，不混用分位数。
- 用户于2026-10-22确认GPU规则A（AvailabilityOnlyV1）：全部采样CPU/Main及源帧必须完整；GPU仅统计有效数、缺失数/比例，全部缺失时分位数N/A。有任何缺失均不得计算GPU改善百分比。Drain至少8帧，CPU/source不齐最长等待5秒，GPU不单独延长等待；旧失败产物不补发成功收据，重建后重跑六组预检。
- 每帧记录alive/dead、视图、eligible Body、frustum与完整AABB入屏数量。仅声明视锥/入屏计数，不伪称所有Body均有未遮挡像素；布局必须经Player图像复核。

## 文件分工

除纯负载外，新增运行代码置于 Assets/StarEra/Runtime/Client/Benchmark（沿用Client asmdef）。

| 文件 | 职责 |
|---|---|
| Simulation/BenchmarkScenario.cs | 纯出生布局、按tick命令及可重放工作负载 |
| Benchmark/BenchmarkOptions.cs | 三模式、数量、阶段时长、容量与参数校验 |
| Benchmark/BenchmarkData.cs | 原始frame/phase/FTM结构、固定容量缓冲 |
| Benchmark/BenchmarkClock.cs | Windows QPC单调时钟与频率 |
| Benchmark/BenchmarkTiming.cs | nearest-rank分位数、窗口与FTM去重/映射 |
| Benchmark/BenchmarkVisibility.cs | 缓存Body、指定相机的完整入屏计数 |
| Benchmark/BenchmarkBattle.cs | 世界、输入、视图/姿态、区段计时与释放 |
| Benchmark/BenchmarkSession.cs | Preparing/Warming/Sampling/Draining/Exporting状态机 |
| Benchmark/BenchmarkBootstrap.cs | --benchmark入口、场景接管 |
| Benchmark/BenchmarkExporter.cs | 配置/环境、CSV、availability与summary导出 |
| Benchmark/BenchmarkPreflight.cs | 双世界逐tick正确性和FTM时钟/停顿探针 |
| Editor/WindowsBuild.cs | Release独立输出、FTM开关与构建证据 |
| Editor/BenchmarkProfileExport.cs | Development raw离线线程/Jobs/同步范围与GC/内存证据 |
| Tools/Unity/Run-Benchmark.ps1 | 单轮执行、配置/退出/日志/产物校验 |
| Tools/Unity/Run-BenchmarkMatrix.ps1 | 固定18轮manifest与失败保留 |
| Tools/Unity/Analyze-Benchmarks.ps1 | 按轮统计、三次范围与原始产物索引 |

测试放现有EditMode/PlayMode程序集，添加实际Client依赖。Unity生成新资产meta，每1–2个文件的逻辑变更提交，禁止提交采样缓存/Player产物。

## 任务1：确定性负载

- [x] BenchmarkScenario.ValidateCount只接受200/500；KindAt、PositionAt、FillCommands有明确ID/长度/tick边界。先添加失败用例，确认错误来自缺失行为。

```csharp
public static void Spawn(ICombatWorld world, int actorCount);
public static void FillCommands(uint seed, ulong tick, CombatCommand[] destination);
```

- [x] 32个命令使用稳定ID1..32，tick相位1/16/36普攻、90闪避、150突进、200范围斩，叠加Respawn。方向用无状态hash生成，不能读world.Health；按不同0..4tick帧分组仍逐tick相同。
- [x] 对新布局运行4200tick双世界对照；离散字段/事件精确，有限姿态容差0.0001。六类动作、死亡/复活计数必须实际非零，分批用例不能用帧末Action误分类早期事件。
- [x] 所有原有135 EditMode与30 PlayMode继续通过，记录新用例RED/GREEN后小批提交。

## 任务2：采样结构与时钟

- [x] BenchmarkOptions解析 --benchmark、--benchmark-mode、--benchmark-count、--benchmark-id、--benchmark-output、--benchmark-preflight。正式模式固定10s/60s；preflight独立标记，不混入正式18轮。
- [x] BenchmarkData预分配131072帧、FTM记录与有限phase/tick记录；追加失败标Overflow且整轮失败。原始observation只为新key/位模式变化留行，相同payload累计次数与receipt，每次查询保留返回/重复/变化数。起止原始ticks/frequency保留，phase不可重叠相加冒充CPU总耗时。
- [x] BenchmarkClock使用QueryPerformanceCounter/QueryPerformanceFrequency；启动验证非零频率与单调性，记录包含循环/检查的摊销读取成本。不要默认Stopwatch原始ticks与QPC同单位。
- [x] Timing实现nearest-rank与时钟窗口、FTM ledger和完整区间唯一归属，先写纯函数RED，再GREEN；覆盖空/单样本、溢出、逆序/晚到、重复补全、非有限CPU/GPU、零频率/时间戳和边界歧义。

```csharp
// FTM源时间换到QPC量纲，仅在短Player验证比例/原点后允许映射。
double ftmStartQpc = rawFrameStart * ((double)qpcFrequency / ftmFrequency);
// managed EarlyEntry唯一处于相邻原生frameStart区间，才标为对应源frame。
bool contains = ftmStartQpc <= earlyEntry && earlyEntry < nextFtmStartQpc;
```

- [x] 按原始frameStartTimestamp去重，GPU晚到可更新原行，重复/补全/无效分别计数。原生区间内0或多条managed entry不猜选；采样首帧须有前驱、末帧须Drain取得后继，否则窗口不通过。

## 任务3：世界与可见性

- [x] BenchmarkBattle使用现有CombatWorld/DotsCombatWorld、ActorView与ActorPoseBatch；三模式仅切换模拟/姿态后端，全部独立根同scene，沿用ActorViewVisibility清理协议。
- [x] 每tick分开记录命令、同步Step或Queue；每帧分别记录模拟调度、copy准备、pose调度、pose完成、CompleteAndPublish、事件/反馈、可见性。普通Player无法得到的worker CPU记N/A，不能把CompleteAndPublish叫纯等待。
- [x] Update安排依赖，LateUpdate统一等待并处理反馈；零tick帧也插值。所有Native/copy/pose销毁路径保留已验证协议。
- [x] 缓存Body Renderer，用固定Plane[6]与bounds角点计算layer/active/enabled/forceRenderingOff、frustum与fullViewport；指定固定压力相机，不用Renderer.isVisible。EditMode几何案例及实际Player入屏检查已验证。
- [x] Bootstrap关闭普通控制器/HUD/Orbit，接管已加载场地/相机和三个prefab引用。普通控制器不得Start生成额外视图；Benchmark实体/视图须严格等于200或500。
- [x] Session固定启动配置、缓存计数器，Preparing预热并记录准备图；暖机tick600后启用60s窗口。停止主采样后继续相同渲染/工作查询路径Drain，至少8个渲染帧且有采样末帧后继，CPU/source不齐5秒超时保留失败原因。

## 任务4：导出与普通Player预检

- [x] Exporter在采样/Drain之后输出config/environment、frames.csv、phases.csv、ftm.csv、availability.json、summary.json。保存所有尖峰、实际窗口边界、首尾tick、可见数范围、缺失与重复；N=0为N/A。
- [x] WindowsBuild增加BuildRelease入口，输出Builds/WindowsRelease；开启enableFrameTimingStats并记录development/FTM/配置。原Development路径和Smoke入口保留。
- [x] 独立短Player运行三模式与200/500，确认Burst AOT、真实实体/视图/入屏、无采样期IO/扩容、计时非零。六组新协议预检均通过，GPU缺失单独报告。
- [x] preflight中加入少量已知、不规则主线程60/100ms停顿（只在Preparing），用CPU FrameTiming与区间归属确认源帧身份和时钟比例/原点；频率相同不算证明。六组采样managed帧唯一映射且首尾完整，时钟探针均通过。
- [x] 独立Player正确性模式对新负载逐tick验证两世界，测试数据不混入正式采样；任何状态/事件差异直接失败。RM200与DJ500各4200tick实际通过。

## 任务5：正式18轮与诊断

- [x] 单轮脚本使用可见Player、1920×1080/D3D11、独立runId目录；检查Release/IL2CPP、模式、计时有效性、真实数量、退出码及日志。产物已存在时拒绝覆盖，失败产物保留；实际成功与失焦失败路径均已运行。
- [x] 启动前固化下列顺序，每项独立进程，所有组合各3次；预检不得计入这18项：

```text
1: RM200 RJ200 DJ200 RM500 RJ500 DJ500
2: RJ500 DJ500 RM500 RJ200 DJ200 RM200
3: DJ200 RM200 RJ200 DJ500 RM500 RJ500
```

- [x] 每轮Preparing后至少10s暖机与60s采样；记录电源、CPU/GPU/内存、渲染配置、依赖与构建hash。失焦、分辨率/配置改变、异常/泄漏、缺视图、未完整入屏、数组溢出或FTM窗口失效均标失败；不删帧或重排结果。
- [x] 分析每轮P50/P95/P99/max/N/缺失，再列三次范围，不只池化均值。保留模式间tick/工作量差异，不使用较少模拟工作宣称提升。
- [ ] 单独Development IL2CPP诊断轮检查GC分配/内存与worker/等待Timeline；缺计数器写N/A。正式Release指标不与诊断数据混合。
- [ ] docs/development/pressure-benchmark-verification.md记录实际预检/18轮/诊断结果、失败与限制；完成规格/质量复核、meta/Git/回溯检查后提交。未经这些证据，不结束M2。
- [ ] 根据已完成基线定位额外开销；一次只改变一个调度/批次参数，同负载重测。优化后重新构建、运行六组预检及正式矩阵，保留失败或无改善结果；不得通过减少tick/实体/反馈/探针工作量宣称收益。

### 首个优化实验：命中过期清理

2026-10-24源码与既有Development Timeline交叉定位：当前Hits枚举按capacity²哈希桶全扫描，500实体对应524288桶；ResolveHits串行落在模拟→copy→pose依赖上。尚未证明它解释Release差值，先隔离这一因素。

- [x] 仅调整CombatHitJobs.cs与CombatSimulationSystem.cs的命中键缓冲；全部调用点仅在两文件，先统一为HitKeys命名并验证，避免混入调度/TAA/AI改动。
- [x] 先在DotsCombatTests.cs覆盖活动key与set成员一致、重复命中、中间/连续过期、动作及双方generation切换、批量tick；确认旧清理逻辑不能维持活动索引。9项RED→GREEN，定向57/57；既有四tick精确事件用例继续通过。
- [x] 复用现有预分配列表记录活动key，成功新增命中时追加一次；倒序检查同一过期谓词，删除set成员并RemoveAtSwapBack。保持capacity²上限与稳定伤害/事件顺序，不通过缩容引入战斗期扩容。完整EditMode397/397、PlayMode32/32及两档长回放通过；实现提交e782eac，尚无新Player性能结论。
- [ ] 定向缓存测试、完整EditMode/PlayMode及200/500长回放通过后，才运行新IL2CPP构建与上述预检/矩阵；比较原始分位数和工作量，不预报改善幅度。

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1 -Configuration Release
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Benchmark.ps1 -Mode DotsJobs -ActorCount 200 -Preflight
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-BenchmarkMatrix.ps1
```

降低百分比仅在基线采集后计算并讨论门槛；未有数据时不写“显著降低”。灰盒、无网络、当前设备与缓存状态的限制必须随报告保留。若QPC/FTM桥接未通过，保留原始样本并明确阻碍，不用猜测映射继续正式18轮。
