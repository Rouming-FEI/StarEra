# Command输入与本地预测验证

实际实施与验证日期：2026-10-30。用户确认A：使用按tick的Command和Netcode框架回滚。工作树graybox-combat，原生功能构建来源309b27e，后补生命周期测试546aa8d。Git模拟日期不代表实际工作时间。本批完成M3本地移动/动作预测与快照纠偏功能，不代表完整M3或弱网验收。

## 数据路径与边界

- CombatTickInput实现ICommandData。NetworkCombatClient.TrySend提交最多8条的邮箱，只有提交成功才推进连接Sequence；GhostInputSystemGroup只在InputTargetTick推进时取一条，写入框架64槽历史。重复/回退tick不消费新条目；断线/换代清邮箱与持有意图。
- 持有命令写当前Tick但保留OriginTick；移动在OriginTick起不足6tick内生效。最近过去槽最多6tick，首次按键允许OriginTick起120tick内消费，同Sequence只触发一次。ObservedTick、SessionId/Epoch/ActorId/Generation、数值和按键均校验；无效输入不推进HighWater。单次按键仍可能在历史/时效窗口外丢弃，不提供任意丢包下的交付保证。
- Client与Server连接的CommandTarget分别绑定同一逻辑角色。Server在batch中逐个网络子tick解析真实命令缓冲，再调用DotsCombatWorld.Step；接收方可能将迟到命令Tick改成当前tick，OriginTick仍保留，不混为客户端原始采样时间。
- 角色一旦选择Command或兼容RPC，另一来源拒绝；断线释放来源，新连接重新选择。生产门面使用Command，RPC保留既有安全/迁移回归。确认仍表示消费，而非动作成功。
- 角色ghost现为v5，使用OwnerPredicted；NPC owner为-1，其他玩家与NPC继续Interpolated。CombatPredictedState只在Server和预测Owner存在，包含独立State、战斗/网络锚点和可恢复的resolver状态（含HighWater）。CombatGhostState由Client预测逻辑保持只读。
- CombatPredictionSystem在PredictedSimulationSystemGroup内，只对连接身份匹配、Simulate启用的本地Player回放ActorTick.Advance。框架快照恢复和预测备份负责重置输入去重状态；不创建第二个托管预测World。完整tick最多推进4步，重复/倒退/超范围不推进；partial tick跳过，当前依赖框架默认每次1步的预测batch配置。
- Client不预测命中、伤害、奖励或复活；Respawn按键在预测中屏蔽，死亡与新Generation由权威快照纠正。预测位置/动作仅供本地视图和相机；HUD、PlayerSnapshot、事件与ObservedTick继续读权威State。远端Catmull-Rom路径独立。
- 缓冲/备份Native存储归各自Netcode World，系统不持有跨帧DynamicBuffer；collector只有有界托管队列。HasPrediction要求同Id/Generation、CommandDriven且预测tick不落后权威tick，未满足时视图回退到权威State。

时间映射算法与快照锚点的RED/GREEN见prediction-timeline-verification.md。以下日志/XML在工作树Logs，产物在Builds，未入Git；Unity运行及构建期间冻结源码。

## TDD与回归

| 检查 | XML文件 | 结果 |
|---|---|---|
| Command规则RED | editmode-20261030-214233-5650.xml | 17项中5项因stub缺行为失败 |
| Command规则GREEN | editmode-20261030-214721-6810.xml | 17/17通过 |
| 真实Command RED | playmode-20261030-215205-4408.xml | 服务端Command缓冲为空 |
| 传输及消费GREEN | playmode-20261030-215741-1241.xml | 1/1通过 |
| 来源互斥RED/GREEN | playmode-20261030-220102-5366.xml / 220221-9612.xml | 先拒绝RPC切换失败，再2/2通过 |
| Command完整回归 | playmode-20261030-220435-7048.xml | 62/62通过 |
| 纯预测RED/GREEN | editmode-20261030-220907-5197.xml / 221247-6008.xml | 先4项失败，再7/7通过 |
| OwnerPredicted接线 | playmode-20261030-221351-4437.xml / 221755-3256.xml | NPC owner0报错，改-1后3/3通过 |
| 真实预测RED/GREEN | playmode-20261030-222022-0317.xml / 222222-7986.xml | 先无确认前移动，再1/1通过 |
| 独立接口RED/GREEN | playmode-20261030-222829-8613.xml / 223014-4150.xml | 接口无预测结果失败，再1/1通过 |
| 本地视图RED/GREEN | playmode-20261030-223213-4156.xml / 223405-7184.xml | 仍显示权威位置失败，再1/1通过 |
| 最终完整PlayMode | playmode-20261030-223806-8100.xml | 63/63，0失败、0跳过 |
| 最终完整EditMode | editmode-20261030-224123-2846.xml | 557/557，0失败、0跳过 |
| 后补邮箱/复活回归 | playmode-20261030-230505-6148.xml | 相关3/3，0失败、0跳过 |

Command规则覆盖身份、数值、序号、时效、移动超时、回绕和生命期；UDP检查真实Server缓冲、消费确认、重复动作、来源互斥与重连。后补测试直接填满8条邮箱并拒绝第9条，确认Sequence不增加；再经AI实际死亡和Command复活，旧生命排队攻击不影响新Generation，连接Sequence继续到17，预测生命与权威一致。

真实预测测试对Server的GhostSendSystem临时停发，权威模拟继续运行，制造可复现的未确认窗口：Client预测先移动，随后恢复快照并收到输入确认。人为给预测副本增加20米位置误差后，后续快照恢复与重演将其收敛到权威位置附近（断言距离小于1米），没有把误差写入CombatGhostState。远端角色不含CombatPredictedState，门面和场景分别断言预测/权威隔离。

初版未绑定Server CommandTarget，215422-6192.xml仍失败；核对安装包接收代码后补齐Server绑定，再得到传输GREEN。214539-6268.xml有一项把枚举None和数字0比较的测试错误，修正断言后通过。222539-0392.xml在确认前移动的观测窗口错过；改用受控停发快照后稳定执行到接口RED。这些不额外记作产品功能缺失RED。先前若干初始连接超时及其根因未知的状态保留于时间基础记录；PlayMode含框架Tick Batching等警告，不宣称日志零警告。

## 普通IL2CPP三进程

构建日志Logs/windows-build-20261030-225041-2433.log：Release/OptimizeSpeed，0错误、0警告，耗时00:09:09.1834181，GUID为eb6cea56e8a3409c9d4228be7be1a160。来源309b27e75aa126db54110d91023c5f2163faf86b，构建前工作区干净，build-source.json的changedSources为空。构建后仅补CommandInputTests和文档；运行代码与构建源码hash一致。

运行目录Builds/NetworkRuns/udp-20261030-230136-2498，runner-validation.json保存来源和完整二进制hash，指纹03780d063e748304e90f9b2df9051cfecb419bcc3b3cc94a9aabf88cdf8151ec。

- Server PID30212，Clients PID17576/26808；端口55955，SessionId5323063277405293667，运行25.4940778秒。三进程退出0，Server最终Joined2、Left2、Active0、Peak2、Rejected0。
- 两Client各发送移动和攻击，Sequence2、Ack2，消费/快照tick分别60/60和61/61；Server累计接收4条。两个Client各收2条可靠事件、Pending0，Server确认4条、Pending0。
- 预测日志记录时，steps分别124/136，repeated为88/100，Command历史槽数均21，恢复成功。预测/权威战斗tick分别73/71与74/72；对应权威SnapshotNetworkTick原始序列化值为143/145。网络原始值不是战斗tick，不能直接相减求时间差。
- smoke只在显式模式给本地预测副本加入20米误差；等待至少10个新权威tick，并检查同Generation、有限姿态、距离小于等于1米及实际重复预测计数后才输出PREDICTION。计数是系统更新累计次数，不是性能改善或整段运行质量指标。
- 远端平滑各有1名远端Player和9个敌人，Catmull累计4080/4250，历史拒绝0。保持事件与平滑的既有回归，不将普通本机UDP证明等同于弱网对照。
- Test-NetworkPredictionProof.ps1的1个有效样本和11个拒绝样本通过，既有Input/Smoothing解析测试也通过。直接将旧运行udp-20261030-180159-7678/client-a.log传入生产解析函数，得到缺少本地预测/重演/纠偏证明的预期拒绝；未声称重新运行旧Player。

本批由主代理核对安装包的InputTargetTick、Command发送/接收/历史上限、GhostField默认Clamp、OwnerPredicted分型和Simulate过滤，并执行上述运行验证。未取得有效独立审查报告，仍不记为独立审查通过。

## 尚待验收

当前是完整tick的本地移动/动作预测功能，partial tick保持上一结果，画面手感尚未人工验证。回放窗口、输入时效和短时快照恢复不能保证任意长断网或时钟突跳下连续预测；超出单次4步时不推进，等待框架后续快照恢复。新增碰撞、地图约束或控制规则后必须同步复用并重跑回放测试。

Dedicated Server构建、弱网丢包/抖动/长恢复、传送和人工键鼠/画面、32连接与200–500实体容量/性能仍未验收；本批不标记完整M3。AOI/Interest、Addressables流式地图、Lua启动热更新及CI/CD继续按整体优先推进。
