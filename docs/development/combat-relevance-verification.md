# 战斗相关订阅与视图缓存验证

实际实施日期：2026-11-03，Asia/Shanghai。工作树 graybox-combat，分支 feature/graybox-combat；Git 日期来自模拟日程。本批补齐 M4 功能，不代表带宽、容量或完整项目验收。

## 实现与边界

- CombatThreatCache 为每观察者保存最多32个命中相关实体。真实 Hit 同时校验双方 ActorId/Generation；默认180个 AOI tick、最大256米，区域和高度规则沿用空间 AOI。容量满时淘汰最早命中，时间相同按较小 ID 淘汰。
- 威胁集合与四叉树磁滞集合分别维护后取并集。死亡未退场实体可以保留；删除、换代、区域/高度隔离和观察者大位移立即清理。超出最大威胁距离也立即移除。
- CombatServerSystem 按逐子tick顺序保存本批事件，上限512条；未交付批次被覆盖或溢出时明确断开事件连接，不静默丢失。捕获批次带 NetworkTick，AOI只消费一次；不会在权威桥暂停后用旧命中无限刷新。
- CombatEventRoutingSystem 在本次 AOI 计算后、GhostSend前交付。自己的事件始终交付；其他事件至少一端的当前生命相关才交付。筛选后才分配每连接连续序号，既有可靠RPC、Ack、发送窗口和超时保持独立，不合并事件。
- 威胁的180tick使用 AOI 自有网络时钟，本批命中统一锚定本次 AOI tick；没有把事件模拟tick直接当成另一时钟。当前只实现实际命中关系，未接额外仇恨或任务关键对象来源。
- ActorViewPool 按模板复用，优先匹配原 ActorId/Generation；默认最多64个空闲对象、5秒超时，满额淘汰最早回收对象。只缓存表现对象，不保留ghost或插值历史；活动对象数量由实际快照决定。
- 在线视图离开 AOI 后隐藏回收，重入先重绑/应用当前姿态再显示；Bind 清理旧受击闪白和材质覆盖。重复 Return、外部对象及倒退时间明确拒绝。根对象显式归属 owner scene，断线/禁用/销毁时释放活动和空闲对象，相机/HUD/表现事件历史同步清理。
- 本批不修改 ghost v5、网络输入或快照平滑协议；未证明模型、动画、粒子和声音等未来表现资源的完整重置，接入真实美术时须扩展并复验。

## 自动化证据

Unity 6000.3.10f1、Entities1.4.4、Netcode for Entities1.14.3、Transport2.6.0。原始XML/log位于工作树 Logs，未入Git；Unity运行期间冻结 Assets/Packages/ProjectSettings。

| 检查 | Logs下证据 | 结果 |
|---|---|---|
| 表现池RED | playmode-20261103-153454-3676.xml | 5项缺行为失败 |
| 表现池GREEN | playmode-20261103-153700-1918.xml | 5/5 |
| 旧受击反馈RED | playmode-20261103-153912-4060.xml | 重绑后仍闪白，1项失败 |
| 旧受击反馈GREEN | playmode-20261103-154040-3148.xml | 6/6 |
| 在线视图RED | playmode-20261103-154254-8443.xml | AOI退出销毁对象，1项失败 |
| 在线视图GREEN及回归 | playmode-20261103-154453-4845.xml | 8/8 |
| 威胁算法RED/GREEN | editmode-20261103-154852-5630.xml / 155048-1010.xml | 先7项失败，再9/9 |
| 路由RED | playmode-20261103-155646-6868.xml | 远处连接收到无关事件，1项失败 |
| 威胁接线RED | playmode-20261103-160046-9769.xml | 攻击者离开空间范围被剔除，2项失败 |
| 威胁接线GREEN及AOI回归 | playmode-20261103-160239-9625.xml | 5/5 |
| 路由GREEN及事件回归 | playmode-20261103-160756-3175.xml | 6/6 |
| 完整EditMode | editmode-20261103-161229-6681.xml | 583/583，0失败、0跳过 |
| 完整PlayMode | playmode-20261103-162129-6155.xml | 81/81，0失败、0跳过 |
| 实际场景加载RED | playmode-20261103-171219-6982.xml | 复现场景Awake中创建池的异常，1项失败 |
| 实际场景加载GREEN | playmode-20261103-171457-3224.xml | 1/1 |
| 修复后表现组合回归 | playmode-20261103-171651-1730.xml | 9/9 |
| 修复后完整PlayMode | playmode-20261103-171914-7688.xml | 82/82，0失败、0跳过 |

真实UDP路由测试使用一个Server和两个Client World。测试夹具仅通过真实模拟槽设置远处玩家初始位置，此后权威tick、Command和事件交付持续运行；远处连接跳过无关攻击，自己的下一事件序号连续，回入后恢复相关攻击交付。既有真实命中、死亡和复活测试继续通过。

威胁测试先等真实权威Hit，再仅在夹具停用权威桥、移动发布快照，保留AOI/网络运行。验证攻击者离开空间范围仍保留，随后180tick到期退出；另一用例验证区域隔离立即优先。该夹具同时检查旧事件批次不能无限刷新威胁，不把暂停权威桥当成生产传送或退场证明。

视图测试使用真实UDP和场景控制器，检查退出隐藏、重入同一对象、断线回收。池测试覆盖模板隔离、新生命重绑、容量、过期、场景归属、活动与空闲清理及旧闪白重置。

最初路由夹具155328在成功后再次调用会清空事件队列的判断函数，造成误报超时；改为单次保存判断结果后，155646才得到有效功能RED。该夹具错误不计作产品缺陷。表中GREEN和完整测试均返回Unity退出0；既有框架排序、CS0108、asmref及Tick Batching等警告不等于零警告日志。

首次原生smoke（relevance-dedicated-20261103-1711）失败：Client在场景反序列化的Awake阶段创建池，此时scene.isLoaded仍可能为false，抛出ArgumentException。Initialize中断导致表现不消费事件，事件Pending无法归零，最终Client退出2。Dedicated仍收到4条确认并退出0，不据此把整次smoke记为通过。

补充通过LoadSceneAsync加载实际GrayboxCombat的联机测试，先复现相同异常，再把池创建移至场景就绪后的LateUpdate；有效RED/GREEN及9项组合回归见上表。171333组合首次尝试另有初始角色等待超时，其后用例受残留会话影响；未定位该短时等待超时根因，保留失败记录，不将重跑通过解释成已修复它。

## 原生验证

最终Dedicated来自65b606ecf82ff51c3e191f0f800b41f51742b024；Client来自修复提交ff857102c08ad9b60d1195208becb75d207c3d0a。后者只调整客户端场景启动时序并增加场景测试，网络协议与服务端规则未改，故复用前者的Dedicated产物。不能把两个不同来源记录为同一源码指纹。

| 项目 | Dedicated Server | 修复后普通Client |
|---|---|---|
| 构建日志（Logs下） | windows-server-build-20261103-162524-0975.log | windows-player-build-20261103-172308-5759.log |
| GUID | ce8b2729d72441e786ec3de6c5825a25 | fbf3a6689c7244c092459a3af03c0116 |
| 子目标/配置 | Server / IL2CPP Release / OptimizeSpeed | Player / IL2CPP Release / OptimizeSpeed |
| 构建报告耗时 | 00:12:09.8783585 | 00:03:28.6627902 |
| 结果 | Succeeded，退出0，0错误/0警告 | Succeeded，退出0，0错误/0警告 |

Server二进制指纹：e1128fd0c87fbbac472cb03e53c6bdf891d64aea7862092e0a73154dc17a44d7。

Client二进制指纹：6041e01d7b1f57aa3cece8b60a8de9fb579d35672bdf96b001349c9214ad4621。

构建期间两端changedSources均为空。Server构建开始时工作区干净；修复后Client构建开始时仅文档及实际场景测试生成的TMP字体字距缓存有改动，sourceStatus/sourceAfter已保留真实内容指纹。测试后的字体缓存不作为产品修改提交；构建产物及其原始来源记录仍保留，不冒称对应清理后的逐文件相同工作区。

最终运行目录Builds/NetworkRuns/relevance-fixed-20261103-1728，runner-validation.json为passed=true。Server PID70324，Client PID55248/62300；本机UDP58907，SessionId4844534634858380696，运行27.2356053秒。三进程退出0；Server最终Joined2、Left2、Active0、Peak2、Rejected0，运行后再次复核两端指纹未变。

两Client各接收11实体，NetworkId/Epoch为1/1及2/2；输入Sequence/Ack均2/2、消费/快照tick均78/78。Client各收2条可靠事件且Pending0；Server确认4条且Pending0。预测steps136/123、repeated100/87、restored=True；Catmull累计4520/4430，历史拒绝0，保留20米误差恢复检查。场景初始化异常已消失，Client能消费事件并正常退出。

原生smoke证明已开启的AOI/Interest/事件路径和实际场景启动兼容；初始11实体均在近场，不冒充原生远距筛选、长时对象复用或弱网视觉验收。远距事件筛选、威胁过期与视图身份复用由上述真实UDP PlayMode测试覆盖。

复现：Tools/Unity/Run-Tests.ps1运行EditMode/PlayMode；Build-Windows.ps1分别使用-Target Server/Player -Configuration Release；Run-NetworkSmoke.ps1 -ServerTarget Dedicated。shell命令均加rtk前缀。

## 未验收项

未测32真实连接、200–500同屏实体网络容量、实际每连接字节/总带宽、预算饱和、弱网视觉与人工手感；未测威胁与池的生产长时性能，也不据对象复用测试宣称帧率改善。资源AOI、Addressables地图、Lua热更新和发布流程仍待后续阶段。

独立只读审查两次均返回任务正文为空，未产出报告。本批仅有主代理源码/更新顺序自查和上述运行证据，不记为独立审查通过。
