# 压力采样入口验证记录

实际验证日期：2026-10-20 至 2026-10-22。Git 模拟开发日期不代表实际运行日期。

本记录覆盖 M2 的 200/500 实体采样入口，尚不构成 M2 验收或网络容量结论。
实现计划见 [三模式压力采样](../superpowers/plans/2026-10-20-pressure-benchmark-plan.md)。

## 已固定的比较条件

- ReferenceMain、ReferenceJobs、DotsJobs 使用相同资产、布局、命令和反馈。
- 200 实体为 32 玩家、160 小怪、8 精英；500 为 32 玩家、448 小怪、20 精英。
- seed=424242，layoutVersion=1；网络连接数为 0。
- 正式协议为普通 Windows IL2CPP、1920×1080、Balanced、D3D11、VSync=0、targetFrameRate=-1。
- 至少 10 秒暖机并精确停在 tick 600，再采样 60 秒；短预检独立标记为 2 秒/tick 120 和 3 秒采样。
- 每帧最多补 4 tick，保留未完成的时间债务；结果必须同时给出实际 tick 数，不能用较少模拟工作证明提升。
- 相机计数分别报告 eligible Body、视锥与完整 AABB 入屏，不表示每个 Body 均有未遮挡像素。
- QPC 为主时钟；FTM 必须通过固定停顿探针及完整源帧区间验证，禁止按接收帧减常量猜源帧。

## 当前运行证据

| 运行 | 实际输出 | 说明 |
|---|---|---|
| 新增算法 RED | 101 total / 101 failed | 缺失实现导致失败；编译成功 |
| 参数校验 | 18 / 18 passed | 三模式、数量、重复/缺失参数与预检隔离 |
| 计时算法 | 57 / 57 passed | 分位数、重复补全、晚到、大整数时间戳和区间歧义 |
| 原生 QPC | 8 / 8 passed | Editor 中实际调用 Windows QPC；不替代 IL2CPP 证据 |
| 固定缓冲 | 7 / 7 passed | 容量、边界与粘滞溢出 |
| 指定相机计数 | 2 / 2 passed | 完整/部分入屏、背面、layer 与 Renderer 状态 |
| Scene 接管 RED | 1 failed | 缺失 Bootstrap 行为导致失败 |
| 全量 EditMode | 315 / 315 passed | 新旧算法、两档完整回放与采样基础设施 |
| 审查修复后全量 EditMode | 373 / 373 passed | observation、排空、零值补全和工作量守恒 |
| 2026-10-21 完整 PlayMode | 32 / 32 passed | 包含场景隔离及未激活会话显式释放 |
| heapsort 后定向 EditMode | 104 / 104 passed | Timing75 与 Drain29，包含新增11项排序回归 |

200 实体新布局的 4200 tick 对照已通过，包含六类玩家动作、2848 次命中、794 次死亡和 710 次复活。
500 实体回放输出 6064 次命中、1829 次死亡、1604 次复活及全部六类动作；首次约 245 秒，超过 NUnit 默认 180 秒上限而记为失败。
仅为长回放指定 600 秒超时后，完整重跑通过：200 实体约 32.76 秒，500 约 212.00 秒。
这些是 Editor 正确性测试用时，不能用作 Player 性能结果；负载未缩短。

快速组合测试曾输出 79 total / 69 passed / 10 failed。
10 个失败均定位到 EditMode 夹具的 SendMessage 调用触发 ShouldRunBehaviour 断言，已改为夹具内受控调用 Awake。
真正的 Unity 生命周期另由 PlayMode 与 Player 验证，不修改 ActorView 的生产生命周期。

首轮全量 PlayMode 为 31 total / 30 passed / 1 failed。
新测试留下同名空场景，导致后续灰盒用例取错场景；已改为独立 Additive 加载并卸载，后续完整重跑通过。
隔离修复后的组合 PlayMode 为 12 total / 11 passed / 1 failed，唯一失败是新增的未激活释放 RED。
已补显式 ReleaseResources 与初始化回滚；2026-10-21 恢复许可证后完整 PlayMode32/32通过。

交叉审查后的行为修复包括：

- 相同 FTM raw payload 合并为出现次数和末次 receipt；新 key、无效值及每次位模式变化仍保留原行。每次查询的返回/重复/变化数单独记录。
- Drain 至少经过 8 个渲染帧，再检查全部采样行的封闭唯一来源及必需 CPU/Main/GPU 字段；未齐继续原工作路径，最长等待 5 秒。
- Ledger 的 CPU/Main/Render 零值允许补齐，Present 零值合法。
- 输出实际 tick、模拟秒数、墙钟秒数、债务及 workloadComparable。债务守恒异常使数据失败；慢轮保留，但不能用于较少工作量的收益比较。
- 预检和矩阵锁定完整 runtime 指纹与 build GUID，只有进程、日志、图像及产物全部通过后才生成成功收据；拒绝重复 runId 和错误轮次。

排序核查发现 BCL Array.Sort 的 IComparer 路径每次分配委托；Host 1000 次预热后 Map 调用产生 64000 bytes。
已转为原地 heapsort。主代理复跑 Host 证据：11 个排序案例、1000 个随机前缀、15 个参数检查、12 个边界检查全部通过；1000 次预热后 Map8 调用分配 0 bytes。
此分配结果仅代表 Host .NET，不把 Host 计数当作 IL2CPP 实测。随后 Unity 定向 Timing75/75 与 Drain29/29通过，覆盖新增11项排序用例。
本机 IL2CPP 的 GC.GetAllocatedBytesForCurrentThread 未实现，不能把其返回 0 当作无分配证明。

## 数据分析脚本

使用合成 CSV 验证，不能当作游戏性能数据：

```text
Analyzer fixture: PASS (18 rows, 6 ranges, P95=40ms)
Analyzer negative fixture: PASS (rejects reported P95=41ms when raw P95=40ms)
```

分析器从逐帧 QPC 重新计算墙钟分位数，再输出每轮结果及三次范围；不只给池化均值。
单轮门禁已在真实 Player 拒绝 GPU 缺失轮次；成功收据路径及矩阵仍待实际运行验证。

审查修复后的脚本合成回归由主代理重跑，24 项通过，包含完整构建/来源指纹、成功收据、重复轮次、GUID、原生 Assertion、图像及慢轮保留。

## 2026-10-21 环境阻碍

完整 PlayMode 重跑在 Editor 启动时退出，未进入测试：

```text
Unity exit code: 198
Error: Access token is unavailable
No valid Unity Editor license found. Please activate your license.
```

日志：Logs/playmode-20261021-164834-8279.log。已请求用户在 Unity Hub 恢复原有登录与许可证。
此问题阻止 PlayMode、IL2CPP 构建及新 Player 采样，不将其记作代码测试失败或通过。
已启动 Hub 并重试一次，Logs/playmode-20261021-165839-1767.log 再次退出 198；停止重复启动，等待许可证恢复。

用户重新登录后许可证已恢复。Logs/playmode-20261021-222630-8993.xml 为32/32通过；Logs/editmode-20261021-222822-2084.xml 为104/104通过。
普通 Release IL2CPP 构建随后成功，详情见下一节；上述历史许可证阻碍不再是当前阻碍。

## 普通 IL2CPP 构建与真实短预检

两次普通 Release 构建均成功，errors=0、warnings=0，使用 Release/OptimizeSpeed、Frame Timing Stats。
当时 buildGuid=e48a2cdecc594e16a064ccbcbcdd2a35；构建摘要和源码/产物指纹保留于对应日志及原始轮次。
首次 Player 因入口把本次 player.log 误认为旧产物而退出2；新增回归捕捉后修复，完整 PlayMode32/32再次通过，再重建出当前版本。

实际设备确认：i7-13650HX、RTX4060 Laptop GPU、16068MB RAM、1920×1080、Balanced、D3D11、VSync0、targetFrameRate=-1，非Development IL2CPP。

| 真实短预检 | CPU源帧 | GPU有效/缺失 | 时钟探针 | 当前门禁 |
|---|---|---|---|---|
| ReferenceMain/200 | 984/984 | 900/84 | 6/6，最小边界33.6us | 失败：5s后仍缺GPU |
| DotsJobs/500 | 776/776 | 524/252 | 6/6，最小边界48.9us | 失败：5s后仍缺GPU |

两轮均在真实Player完成4200tick双世界对照，六动作mask126，命中/死亡/复活计数与Editor相同；500实体轮的simulationBurst与poseBurst均true。
两轮从精确tick120开始采样，推进179tick，暖机至少2s；源帧映射无Missing/Ambiguous/NoSuccessor、无缓冲溢出。准备图已人工查看，200/500实体布局完整在画面内。

原始产物保留，不覆盖、不视为正式预检通过：

- Builds/BenchmarkRuns/ReferenceMain-200-preflight-20261021-224913-2745
- Builds/BenchmarkRuns/DotsJobs-500-preflight-20261021-225306-3514

Unity官方说明四帧延迟不保证GPU资源可用或返回结果正确；见 [6000.3 FTM 数据可用性](https://docs.unity3d.com/6000.3/Documentation/Manual/frame-timing-manager.html)。
用户于2026-10-22确认规则A：CPU/Main及源帧完整性继续硬校验，GPU有效数、缺失数与比例分开报告；不补0，全部缺失时分位数N/A，有缺失时不计算GPU改善百分比。实施协议标记AvailabilityOnlyV1，重建后重新执行六组预检，旧失败产物不补发成功收据。18轮尚未启动。

## 独立 Development Profiler 诊断

2026-10-21 构建 Development IL2CPP 成功，0 errors / 0 warnings，耗时8分32秒。
buildGuid=f44fc3440a174da2adb58448814a3b2f，输出为 Builds/Windows，与 Release 分开。
直接启动 DotsJobs/500 短预检并使用 Profiler binary log；未启用 Deep Profiling，未生成正式成功收据。
进程退出2，summary仅列出 Development 正式配置拒绝及103/678帧GPU缺失；两项失败均保留。

产物：Builds/Diagnostics/DotsJobs-500-profile-20261021-230611-1407。
timeline.raw 为657582287 bytes，SHA256为 EB7B072D0BCE7A74D1C41D7D58E84309F14A2FE8FDE8BB9FB70BF095F1053B2B。

新增 Editor/BenchmarkProfileExport.cs 离线读取实际线程、Jobs/同步范围及内存计数器，输出CSV与summary。
执行入口为 StarEra.Editor.BenchmarkProfileExport.Export；--profile-input要求raw绝对路径，--profile-output要求尚不存在的绝对目录，拒绝覆盖。
首次实际编译发现 ProfilerUserSettings 类型不可访问；此前仅核查属性public，遗漏声明类型可见性。
已删除内部类型调用，不反射修改历史容量。同版本 Editor 随后编译及 LoadProfile 成功，exit0。
默认历史首次实际载入811–2810共2000帧，后续重读同一raw时仅载入1627–2810共1184帧；未修改内部容量设置，逐次记录真实范围，不能宣称覆盖完整启动过程。

```text
LoadProfile: true; validFrames: 2000; invalidFrames: 0
foundSimulatorJobs: true; foundPoseJobs: true
GC Allocated In Frame: available=2000; missing=0; positive=3; recordedZero=1997
```

原始线程样本包含 Snapshot/AdvanceActors/FindHits/ResolveHits/CommitActors/ClearEvents、CopyActors与ActorPose的Burst执行；既有Worker执行，也有主线程协助执行。
保存JobHandle.Complete、WaitForJobGroupID、Semaphore.WaitForSignal和StarEra.Pose.Wait范围及子样本数量，不把它们相加冒充纯等待或CPU cycles。
审查发现Cleanup和Schedule包装标记也会被token匹配计为执行证据；新增Host RED实际复现后，拆为JobCleanup/RelatedJobMarker，只有当前版本已核对的具体Burst样本设置执行标志。26项Host参数/目录/分类回归通过。
修复后的实际导出再次exit0，载入1447–2810共1364帧，两个执行标志均true、cleanupRows=1362、relatedJobRows=0。日志明确记录内存压力下丢弃Profiler历史；这次范围不覆盖完整Sampling，完整678帧结论仅来自保留的首次2000帧导出。

2026-10-22复核：在1998个重叠帧逐帧比较 ResolveHitsJob与ClearEventsJob的执行次数和运行记录tickCount，两个单次tick作业均完全一致；候选偏移-8至8中只有0满足全部匹配。
此为当前raw的帧编号经验核对，不是Profiler时间戳与QPC同钟证明。
由此确认首次导出保留的3秒Sampling窗口1059–1736的678帧均有GC计数器，分配字节数为0 bytes。
另有Drain第1989帧1568 bytes，以及会话结束后的两帧30159363/4248 bytes；不将其混入采样，也不据短窗口宣称完整60秒或Release零分配。

七项GC/内存计数器均2000帧有效，无冲突。载入范围内GC Used为87437312–87592960 bytes，Total Used为997338922–1294882268 bytes；包含Profiler和导出阶段开销，不用作Release内存基线。
导出器遇到同帧不同线程counter冲突时记N/A及conflicting，不选大或相加；逐线程冲突值未单独导出，需保留原raw回查。本次七项均无冲突。
退出日志另有Unity ##utp MemoryLeaks全引擎分类汇总，尚未定位归属；不作无泄漏结论。
这些证据只证明当前短诊断可读及部分指标可用，Development完整诊断验收仍未完成。

## AvailabilityOnlyV1 实施与新预检

2026-10-22按用户选定的A规则实施。Drain仍至少8个渲染帧，CPU/Main及源帧完整后可以导出；GPU不单独延长等待，不齐的CPU/source仍受5秒失败上限约束。
config、availability、成功收据和矩阵均标记AvailabilityOnlyV1；旧协议不被复用。
GPU有效数、缺失数、比例与完整性布尔值互相核对，零有效样本只允许N/A；CPU/Main及帧时间必须完整。
分析器按frames.ftmIndex连接ftm.csv，重算CPU/Main/GPU的有效数与分位数，GPU有缺失时comparisonEligible=false，不计算改善百分比。

```text
Drain RED: 28 total / 24 passed / 4 failed -> GREEN 28/28
Exporter RED: 14 total / 9 passed / 5 failed -> 合并GREEN 42/42
完整PlayMode: 32/32
脚本合成回归: 全部通过，含21项可用性正反用例及raw FTM/旧协议/慢轮检查
缺失gpuMs整列 RED -> 格式校验GREEN；合法0/NaN/Infinity仍保留为缺失
```

普通Release IL2CPP重新构建成功，0 errors / 0 warnings，耗时6分31秒。
当前buildGuid=1b5a0345747e4c9a9a8c08f4f20e6967；构建日志为Logs/windows-build-20261022-162225-0734.log，完整指纹及源码记录在Builds/WindowsRelease/build-source.json。
六组独立短预检均退出0并生成成功收据；均实际完成4200tick双世界对照、六个时钟探针、精确tick120起点和179个采样tick。
所有准备图已逐一查看，200/500实体布局完整入屏；Jobs模式均有实际所需的Burst执行标志。网络连接数仍为0。

| 新预检 | CPU完整样本 | GPU有效/缺失 | GPU缺失率 | 结果 |
|---|---:|---:|---:|---|
| ReferenceMain/200 | 956/956 | 879/77 | 8.05% | 通过 |
| ReferenceMain/500 | 828/828 | 594/234 | 28.26% | 通过 |
| ReferenceJobs/200 | 965/965 | 920/45 | 4.66% | 通过 |
| ReferenceJobs/500 | 826/826 | 541/285 | 34.50% | 通过 |
| DotsJobs/200 | 987/987 | 937/50 | 5.07% | 通过 |
| DotsJobs/500 | 826/826 | 574/252 | 30.51% | 通过 |

这些短轮不是正式60秒比较，不根据表中GPU子集计算收益。原严格协议失败产物保持原状，未补发收据。

## 首次正式矩阵的中止记录

矩阵Builds/BenchmarkRuns/matrix-a-20261022-163844-6398.json按原定18轮顺序启动。
第1轮RM200通过；第2轮RJ200退出2后队列自动停止，后续16轮未运行，不拼接成完整18轮或三次比较。
RJ200的18473帧CPU/Main及源帧完整，3599tick，六个时钟探针通过；GPU16869有效、1604缺失，缺失率8.68%。
唯一失败原因是采样失焦：10165帧、累计32.7191203秒；配置变化帧为0。失败轮和首轮成功产物全部保留，不删除失焦帧或改写passed。
后续需要约25分钟让Player持续保持前台，使用新matrixId重新执行完整18轮。当前等待用户提供该运行时段，不继续启动新矩阵。

## 待验证

- 新矩阵18个独立进程的完整采样、原始产物复核及三次范围；首次矩阵的失焦失败保持原状。
- Development 稳定长窗口与退出内存汇总核查；普通 Player 不可用的 worker CPU 指标明确记 N/A。

未采集上述证据前，不宣称主线程负载降低、60 FPS 达标、200+ 实体性能达标或完成 M2。
