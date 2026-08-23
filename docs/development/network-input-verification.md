# 在线输入与表现验证

实际验证日期：2026-10-29。工作树graybox-combat，当前功能源码内容ab04443。Git使用模拟日程，不代表实际工作日期。本批接通M3的连接输入、服务端执行和客户端灰盒表现；预测校正、远端平滑与关键事件可靠交付仍未完成。

## 实现与边界

- CombatInputRequest经可靠RPC发送意图；服务端从实际SourceConnection及独立角色绑定确定权限，逐项比较SessionId/Epoch/ActorId/Generation。客户端时间只作为已观察快照的时效依据，不驱动服务端Step。
- CombatInputBuffer每连接最多8条，Sequence非零严格递增，完整校验成功才推进高水位；拒绝其他角色/生命、超前或超过120tick的快照、非有限或轴分量超出[-1,1]的向量、未知按钮。移动由既有规则归一化，按键每条只消费一次。
- 每Server更新最多处理256条、每连接16条输入，消息均销毁，过量计拒绝。每模拟tick每角色最多消费一条；移动距接收达到6tick后归零。复活换代清旧队列/移动，连接Sequence不回退；断线撤销队列并退场。
- NetworkCombatClient只读权威ghost并从当前真实连接发送；Sequence归NetworkSession，多个门面共享，断线/释放后清空快照并拒绝发送。Client侧错向输入RPC被消费并断开实际源连接。
- 在线Client使用NetworkCombatController复用现有prefab、CombatInput、OrbitCamera与HUD；动态视图按ActorId/Generation重建，独立根归属场景，owner停用或断线回收，相机只跟本地角色。HUD保持现有布局，通过只读快照更新。
- 正常键鼠输入30Hz发送，单渲染帧最多一次；smoke使用确定性输入，避免键鼠覆盖。客户端没有权威战斗World，目前本地玩家仍展示服务器状态并承受延迟，不能记作预测已完成。

## 自动化结果

下列XML/log均位于工作树Logs，未入Git；使用Tools/Unity/Run-Tests.ps1，Unity6000.3.10f1，运行期间冻结源码。

| 运行 | XML文件 | 结果 |
|---|---|---|
| buffer RED | editmode-20261029-173035-8900.xml | 19项均预期失败 |
| buffer GREEN | editmode-20261029-173320-1710.xml | 19/19通过 |
| 真实UDP输入RED | playmode-20261029-173609-8711.xml | 2项因缺少输入执行而失败 |
| 真实UDP输入GREEN | playmode-20261029-173958-7839.xml | 2/2通过 |
| Client门面RED/GREEN | playmode-20261029-174342-8292.xml / 174730-1823.xml | 先缺快照失败，再1/1通过 |
| 在线场景RED/GREEN | playmode-20261029-175218-9024.xml / 175558-5596.xml | 先缺在线controller失败，再1/1通过 |
| 共享序号RED | playmode-20261029-175806-3732.xml | 新门面序号重置导致攻击未执行 |
| 共享序号与场景GREEN | playmode-20261029-180026-0942.xml | 2/2通过 |
| 最终完整PlayMode | playmode-20261029-180857-1201.xml | 49/49通过，0失败、0跳过 |
| 最终相关EditMode | editmode-20261029-181257-6817.xml | 73/73通过，0失败、0跳过 |

playmode-20261029-173855-7325未产生XML，原因是using声明的Native容器索引器不能写入（CS1654）；改为复用托管计数字典后编译通过，不将该编译失败记为行为RED。

共享序号问题由补充测试复现：第二个门面从1开始发送，被服务端当重复包拒绝；e5c7c7e将序号移至会话，随后测试及完整回归通过。最终PlayMode还覆盖伪造他人/旧代/非法数值、重复攻击、断线后旧输入不落到复用槽、新生命可继续输入、错向RPC及视图回收。

## 普通IL2CPP三进程证据

构建日志Logs/windows-build-20261029-181531-7206.log：Release/OptimizeSpeed，0错误、0警告，耗时00:11:44.4772150；GUID c8fdf9ab60a441be987352e887fc0188。长耗时期间Burst进程持续执行，未修改源码或中断重试。

构建来源deeb9284efc4b492045b161dd16cc292cbf848e4，构建前存在待提交smoke/补充测试改动，逐文件hash已保存于build-source.json，构建期间源码无变化。当前host、NetworkInputSmoke和在线controller哈希与产物来源逐项匹配；不把后续提交SHA倒填为构建来源。

运行目录Builds/NetworkRuns/udp-20261029-182913-8693，runner-validation.json保存来源与全运行时哈希。指纹5a1d62fd245a9f3ea30cebfc8691ae3319cbc7299bc483ce2abfe136367fec1e。

- Server PID648，Client PID30468/46560；真实UDP端口60805，SessionId5071795436586117214，耗时25.2501621秒，三个独立进程均退出0。
- 两个Client均收到11角色，分别ActorId11/10、NetworkId2/1、Epoch2/1、Generation1；各自发送移动和普攻，观察到权威位置及ActionSequence变化，输入序号均到2。
- Server记录接纳4条输入，确认两个玩家都移动并开始动作；最终Joined2、Left2、Active0、Peak2、Rejected0。
- runner的生产输入证明函数先对旧状态复制日志得到缺少INPUT证明的预期拒绝，再通过本轮真实日志；不是把握手或旧构建当输入证明。

本轮是headless普通Windows Player及完整Client Worlds，不是Dedicated构建、画面/人工键鼠手感、伤害事件交付或性能验收。既有跨角色系统排序警告仍存在，日志不宣称零警告。独立审查工具此前不可用，本批完成主代理源码复核与运行验证，不记作独立审查通过。

后续继续关键事件生命周期与交付、本地预测/校正、远端Catmull-Rom和Dedicated模块；AOI/Interest、流式地图、Lua/CI及性能专项保留。可靠RPC输入的队头阻塞与弱网响应仍需后续实测，不能将本轮功能通过写成弱网达标。
