# 并行姿态回写验证

实际实施日期：2026-10-15、2026-10-18（Asia/Shanghai）；Git 使用模拟开发日期。依据已批准的 DOTS 设计及 2026-10-15-pose-jobs-plan。本段覆盖姿态链路，不代替200/500同屏性能验收。

## 实现与所有权

- ActorView 分开 ApplyPose 与 ApplyFeedback；颜色、武器表现留在主线程。Body 或 Weapon 配置为根时，不允许反馈覆盖根旋转。
- ActorPoseJob 为 Burst Strict/High 的 IJobParallelForTransform，按稳定 ID 映射读取快照，插值位置并写世界旋转，保留缩放。角色根彼此独立且属于控制器所属 scene。
- ActorPoseBatch 独占 Persistent 状态、索引、执行标记和 TransformAccessArray。绑定唯一 ID/根，拒绝父节点目标、越界及非有限 alpha；运行期间禁止重绑或覆盖输入。
- 参考模式按索引复制 managed 状态；DOTS 使用 CopyActorsJob 复制 After 到 Client 自有数组，并把 copy 句柄登记模拟系统。系统销毁前必须显式 Complete 该依赖，不能把 OnUpdate 外登记误认为自动全局跟踪。
- PoseBatch 在验证或调度姿态前先保存传入依赖，失败时也能等待已有 copy。World 只需等待 copy；Client 等 pose 后才释放目标数组/TAA，不长期借用 After。
- AdvanceFrame 捕获 alpha，Update 调度模拟→copy→pose；LateUpdate 先完成姿态，再发布逻辑快照和整帧事件，最后处理反馈。主线程模式使用同一个捕获值。
- 显式单步与首帧缺少 Update 批次时，LateUpdate 有同步补齐路径；该路径用于测试/Smoke，不作为常规异步性能证据。
- Views 是缓存的只读所有权清单，销毁时显式回收独立根。ActorViewVisibility 在 owner 对象停用时完成作业并隐藏根，恢复时保留各根原 activeSelf；只禁用控制器组件会保留冻结表现。

普通 C# 快照是只读发布接口，表现不会回写模拟。NativeArray 副本不构成所有权转移；TAA 仅有同步 Dispose，释放前必须等待依赖。

## 行为验证

| 行为 | RED 原始记录（Logs/） | GREEN 原始记录（Logs/） |
|---|---|---|
| 反馈不覆盖根姿态 | playmode-20261015-230559-3682.xml：位置被改写 | playmode-20261015-230647-2115.xml：14/14 |
| 姿态批次插值、映射与重入 | playmode-20261018-071956-1401.xml：6组失败 | playmode-20261018-072240-8180.xml：9/9 |
| DOTS快照复制与读者锁 | editmode-20261018-072037-9411.xml：15组失败 | editmode-20261018-072347-4716.xml：135/135 |
| 根Weapon也不能改根旋转 | playmode-20261018-072652-0724.xml：旋转误差62.95度 | playmode-20261018-072805-8384.xml：24/24 |
| 三模式独立根/帧编排 | playmode-20261018-072933-9159.xml：误计模板为视图 | playmode-20261018-073044-2715.xml：6/6 |
| 停用owner隐藏独立根 | playmode-20261018-073520-3299.xml：3组失败 | playmode-20261018-073710-5780.xml：30/30 |

另覆盖完整模拟→copy→pose后原生World先销毁、Client随后释放；未发布状态不变而根最终姿态正确。参数拒绝时保存调用方copy依赖、零根、单独控制器销毁、真实scene卸载和重建均有实际用例。测试不在未完成时读取 Native 数据或 Transform。

旧的 GetComponentsInChildren 查询已改用 Views，避免依赖不再存在的父子结构。旧场景可能没有显式序列化新 Visibility 组件，Awake 提供 GetComponent/AddComponent 兼容入口；实际 Editor 旧场景加载回归通过，没有复现空引用。

## 运行方式与边界

默认 Reference+MainThread；--pose-jobs 选择 Job 姿态，--dots 选择 DOTS 模拟。正式性能对照只使用 Reference+MainThread、Reference+Jobs、Dots+Jobs。

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode PlayMode
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Smoke.ps1 -TraceLeaks -Simulation Reference -Poses Jobs
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Smoke.ps1 -TraceLeaks -Simulation Dots -Poses Jobs
```

Jobs Smoke 要求10个独立根、同一scene、位置/旋转与模拟快照相符，以及作业内 BurstDiscard 标记为True。Reference+MainThread 则要求该姿态标记False。仍保留 IL2CPP、GPU/分辨率、退出码、异常/泄漏日志与截图门槛。

复制、调度、等待和反馈均有独立 Profiler 区段或具名作业；它们不提供普通Player的准确worker执行时长。后续正式采样使用单调时钟，区分等待与managed发布，FTM窗口与缺失值单独报告。当前不宣称速度提升、零GC、200/500同屏容量或32个网络连接达标。

## 最终运行结果（2026-10-18）

| 检查 | 实际结果 | Logs/ 原始记录 |
|---|---|---|
| 全量 EditMode | 135/135，失败0、跳过0 | editmode-20261018-074109-1777.xml |
| 全量 PlayMode | 30/30，失败0、跳过0 | playmode-20261018-074203-6535.xml |
| 保存旧场景依赖 | Editor保存成功 | upgrade-graybox-dependencies-20261018.log |
| 保存后真实场景回归 | 1/1 | playmode-20261018-074819-0814.xml |
| Windows IL2CPP Development | Succeeded，错误0、警告0 | windows-build-20261018-074907-0133.log |
| Reference+MainThread | PASS，返回0，姿态Burst=False | player-smoke-20261018-075021-0057.log |
| Reference+Jobs | PASS，返回0，姿态Burst=True | player-smoke-20261018-075030-0895.log |
| Dots+Jobs | PASS，返回0，两种作业Burst=True | player-smoke-20261018-075039-1051.log |
| Reference+Jobs退出事件 | PASS，返回0 | player-smoke-20261018-075048-1700.log |
| Dots+Jobs退出事件 | PASS，返回0 | player-smoke-20261018-075057-2235.log |
| Dots+Jobs失败注入 | PASS，独立标记存在、返回2 | player-smoke-20261018-075106-3802.log |

最终构建对应运行时代码及场景提交 b5b39ba。配置为 Unity6000.3.10f1、1080p、Balanced、RTX4060 Laptop GPU。各轮10实体/10视图，Generation=2、动作掩码126、伤害140、moved=True；参考 tick496，DOTS 含异步发布探针额外两tick，最终498。

六轮均记录 independent=True、valid=True，保持 EnabledWithStackTrace 检测，未报告运行异常或 Leak Detected；AOT库及有效截图检查通过。Jobs的同步单步冒烟不能当作无上限正式采样；手感与物理键鼠检查仍待人工验收。

首轮构建曾有1条自动补齐组件警告（windows-build-20261018-074314-6360.log）。日志实际记录 Creating missing ActorViewVisibility；Editor加载/构建自动修复，没有复现空引用。随后用 GrayboxSceneBuilder.UpgradeDependencies 经 EditorSceneManager 保存依赖，场景只增加组件及显式模式字段，最终构建警告为0。

规格与安全审查确认copy/pose所有权及退出等待，发现的根Weapon覆盖和owner停用回归均先复现再修复。公开API参数失败及完整跨World链已覆盖；没有把真实原生调度器/OOM的全部失败时序宣称为已验证。
