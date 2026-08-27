# 可靠战斗事件验证

实际实施与验证：2026-10-29至2026-10-30。工作树graybox-combat，当前功能内容24ef64a；Git模拟日期不代表实际工作时间。本批完成M3事件生命期、连接内可靠交付和表现隔离，不等于完整M3或弱网验收。

## 行为与预算

- CombatEvent在参考与DOTS产生路径记录SourceGeneration/TargetGeneration。Respawned保留Source0/SourceGeneration0及新目标Generation；命中和死亡保留发生时的双方生命期，不从发送时最终状态猜测。
- Server每个子tick Step后立即收集，避免batch中间事件被后续Step清掉。每连接独立Sequence、SessionId/Epoch，晚加入只接收加入后的事件，当前完整状态仍由ghost恢复。
- outbox容量512、最多32条未确认发送窗口，可靠RPC发送一次。累计Ack只能确认本连接已发送的序号；伪造身份或未来确认触发断开，不清理其他连接。
- 未确认事件超过600模拟tick或容量耗尽时明确请求断开；不是无限持久队列。断线移除自有stream，重连从新Epoch/Sequence1开始，不承诺跨连接恢复。
- Client inbox容量512，接受下一序号，重复不重复交付；保存入内存队列后才Ack，缺号、身份/格式错误、容量满明确断开。Ack与事件错向消息均消费并断开来源。
- 在线表现最多保留128条，按目标Generation及快照tick匹配；更高Generation忽略旧生命事件，暂未生成或快照落后最多等待120tick，忽略计数独立记录。命中复用ActorView闪烁，死亡/复活仍由权威状态驱动，不回写模拟。

## TDD与自动化证据

XML/log均在工作树Logs，未入Git。使用Unity6000.3.10f1及Tools/Unity/Run-Tests.ps1，Unity运行期间冻结源码。

| 运行 | XML文件 | 结果 |
|---|---|---|
| 事件生命期RED | editmode-20261029-205619-4109.xml | 参考/DOTS两项因Generation0而失败 |
| 生命期及边界GREEN | editmode-20261029-210000-7264.xml | 36/36通过 |
| 可靠流RED/GREEN | editmode-20261029-210522-5390.xml / 211322-9644.xml | 9项先失败，再9/9通过 |
| UDP交付RED | playmode-20261029-211657-3782.xml | 缺少事件接线，1项失败 |
| 首轮接线 | playmode-20261030-095810-6222.xml | 测试临时NativeArray跨yield，Dispose失败 |
| 修正测试作用域后 | playmode-20261030-100323-3414.xml | 1/1通过 |
| UDP交付/确认/身份 | playmode-20261030-100635-0183.xml | 4/4通过 |
| 表现RED | editmode-20261030-101113-7306.xml | 2项预期失败 |
| 表现及相关GREEN | editmode-20261030-101655-9112.xml | 72/72通过 |
| 真实死亡复活事件 | playmode-20261030-102643-3791.xml | 1/1通过 |
| 最终完整EditMode | editmode-20261030-103103-2646.xml | 485/485通过，0失败、0跳过 |
| 最终完整PlayMode | playmode-20261030-103857-2846.xml | 54/54通过，0失败、0跳过 |

UDP测试确认同一攻击在双Client各交付一次，实际重发RPC不重复入队，Ack清空backlog；伪造Ack只断开发送者并保留另一连接未确认事件，旧Epoch和错向事件拒绝。真实AI战斗测试收到Hit/Died/Respawned，死亡Generation1、复活Generation2且事件序号不重复。

测试NativeArray异常来自重复RPC构造用的Allocator.Temp数组跨yield，已限定using作用域于等待之前；不能将该异常算作产品交付失败或有效RED。最终PlayMode日志包含Netcode Server Tick Batching警告及原生堆栈，XML全通过且退出0；不把警告称为崩溃，也不宣称运行日志零警告。完整EditMode包含200/500实体长回放，事件比较已纳入双方Generation。

## 普通IL2CPP三进程

构建日志Logs/windows-build-20261030-104159-5871.log：Release/OptimizeSpeed，0错误、0警告，耗时00:11:47.9753584。GUID为48fbc8966aa144bc97409dc961157021。

构建来源e0f4b23bf362e0027dc2b1ebcbb3c058a448f6d2；构建前有待提交NetworkSessionHost、NetworkEventSmoke及runner改动，实际文件hash保存在build-source.json，构建期间无源码变化。当前host/smoke与产物来源逐项匹配，不将后来提交SHA倒填为构建来源。

运行目录Builds/NetworkRuns/udp-20261030-105548-0275。runner-validation.json保存来源、参与进程和全运行时hash，指纹faaa609c89d3ac038df51cbcdbe799a779bc3fe7f9c3f58923f9ad542d94f68f。

- Server PID24044，Clients PID43808/41760，真实UDP端口59546，SessionId5256931422991431136，耗时29.6855861秒；三独立进程均退出0。
- 两Client分别NetworkId1/2、Epoch1/2、ActorId10/11，均接收11角色并完成移动/攻击输入。各接收2条事件、LastSequence2、Pending0；Server累计确认4条、发送4条、Pending0。
- Server最终Joined2、Left2、Active0、Peak2、Rejected0；生产校验函数先对旧输入日志得到缺少EVENTS证明的预期拒绝，再通过本轮日志。

Native直接证明角色/输入/动作事件及确认闭环；命中、死亡、复活的直接断言来自上述真实UDP PlayMode，不声称Native已覆盖全部事件。当前仍为headless普通Windows Player，非Dedicated Server构建、画面、弱网/容量或性能验收。本批由主代理复核与运行验证，未取得独立审查结果，不将此前不可用的代理记为通过。

后续继续预测/校正、远端Catmull-Rom与Dedicated模块；AOI/Interest、地图流式加载、Lua/CI及性能专项保留。可靠交付限定保持连接且容量/超时预算内，不提供跨重连持久消息保证。
