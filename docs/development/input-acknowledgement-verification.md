# 权威输入确认验证

实际实施与验证日期：2026-10-30。工作树graybox-combat，原生构建来源95d9cb2。Git模拟日期不代表实际开发日期。本批完成M3输入确认子步骤，本地预测/校正仍待实现。

## 行为与接口

- CombatInputBuffer仅在有效输入出队、生成模拟命令时记录序号及实际消费tick。接收、拒绝、排队及过期丢弃不推进确认；移动保持沿用原确认tick。确认不证明动作被战斗规则接受、命中或造成伤害。
- ReadAcknowledgement读取时先刷新ActorId/Kind/Retired/Generation，生命变化立即清队列、保持输入和确认；连接highWater保留。这样即使复活发生于batch最后一步，Publish也不会给新生命附上旧确认。
- CombatServerSystem在所有子tick的combat.Step完成后，给同一CombatGhostState写入State、SimulationTick、LastInputSequence和LastInputTick。NPC确认字段保持零，已退休ghost仍走销毁路径。
- 角色ghost命名从v1推进到v2，新增两个ulong GhostField，客户端和服务端需一起更新。已核对安装包GhostFieldAttribute默认Clamp，字段不会被数值插值；未运行旧/新二进制互连试验，不把框架布局校验当作该试验的运行证据。
- NetworkActorSnapshot只给匹配真实连接NetworkId和Epoch的本地玩家暴露确认；远端接口值归零，网络组件上的字段并非保密。原State、事件、HUD和远端Presentation保持原有职责。
- 更大确认序号可能越过过期丢弃的旧输入，因此不能将它当作每条输入成功的累计证明，也不能仅凭最后序号推导全部逐tick回放。本批没有新增确认RPC、输入历史窗口或本地预测World。

## 自动化与TDD证据

Unity6000.3.10f1，Entities1.4.4，NfE1.14.3，Transport2.6.0。XML/log保留于工作树Logs，未入Git。Unity测试和构建期间冻结源码。

| 检查 | XML文件 | 结果 |
|---|---|---|
| 确认语义RED | editmode-20261030-173453-0206.xml | 24项中4项因stub未记录确认而失败 |
| 确认语义GREEN | editmode-20261030-173625-3059.xml | 24/24通过，0失败、0跳过 |
| ghost Schema回归 | playmode-20261030-173901-1186.xml | 3/3通过 |
| UDP确认RED | playmode-20261030-174218-1021.xml | 消费确认缺失，另有一项初始连接超时 |
| UDP确认GREEN | playmode-20261030-174400-1067.xml | 2/2通过 |
| Client接口RED | playmode-20261030-174634-6666.xml | 本地确认仍为零；另有复活测试时机错误 |
| Client及生命期GREEN | playmode-20261030-174920-7969.xml | 4/4通过 |
| 完整PlayMode | playmode-20261030-175316-8839.xml | 60/60通过，0失败、0跳过 |

EditMode验证接收不确认、消费tick、保持不推进、8条batch逐tick、拒绝/过期、退休/换代清零及highWater不回退。真实UDP验证State与消费确认共同到达、tick不晚于快照、旧代输入不推进、重连隔离及本地接口隔离。

复活测试最初在死亡后立即只发一次请求，未满足CombatRules的180tick延迟，故等待复活超时；这是测试时机错误，不作为有效RED。修正后先断言过早请求已确认但Generation未变，再等待冷却后重试，确认新生命清零、后续序号继续递增。首轮初始连接超时没有足够证据确定原因；后续相关及完整回归通过，保留原始失败，不记作功能缺失RED。PlayMode含框架Tick Batching警告，不宣称日志零警告。

## 普通IL2CPP三进程

构建日志Logs/windows-build-20261030-175600-1763.log：Release/OptimizeSpeed，0错误、0警告，耗时00:04:41.0991798，GUID为3413de05bb3c40d2933342cc9a58c350。构建来源95d9cb23920c2641fcb9e120b372f21a3a7d74dc，构建前工作区干净；build-source.json保存源码hash和构建期间变化清单。

运行目录Builds/NetworkRuns/udp-20261030-180159-7678，runner-validation.json保存完整运行时hash及来源，指纹4d38a008fb2be901b63ba14ac52bedb0268b9c4f09e0d0c6f66447e45c99541c。

- Server PID40908，Clients PID40004/21860；端口58573，SessionId4643434331145569771，运行25.6459814秒。三进程均退出0，最终Joined2、Left2、Active0、Peak2、Rejected0。
- 两Client分别ActorId10/11、Epoch1/2，均发送两条输入并收到ack2；消费tick分别61/62，同快照tick分别61/62。各完成移动及攻击，Server累计接收4条；确认规则不依赖这些动作成功的额外证明。
- 事件各接收2条、Pending0，Server确认4条、Pending0；远端平滑各有1名远端Player和9个敌人，Catmull累计4290/4090、历史拒绝0。保留这些既有功能回归，不把短时样本当作弱网质量结论。
- Test-NetworkInputProof.ps1覆盖有效Client/Server及11个非法或缺失确认样本，全部按预期处理；既有Smoothing校验的1个有效样本及9个拒绝样本保持通过。直接把旧Player日志udp-20261030-121833-5352/client-a.log传入生产解析函数，得到缺少输入证明的预期拒绝；未声称本批重新运行旧Player。

本批主代理核对了所有权/生命期、发布顺序、安装包GhostField与组件布局校验路径，并完成上述运行验证。独立审查工具未收到任务正文，未取得有效报告，不记作独立审查通过。

仍待本地输入历史、tick映射、预测与校正；当前本地玩家继续显示权威快照。Dedicated Server构建、弱网/传送、人工画面与键鼠检查、容量及性能也未因本批通过而完成。继续按整体优先推进，后续AOI/Interest、流式地图与Lua/CI范围保持。
