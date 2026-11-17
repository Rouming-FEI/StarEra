# StarEra 项目工作约束

## 适用范围
- 本文件适用于整个仓库，补充用户的全局协议；系统、开发者及用户当前明确指令优先。
- 跟随用户语言，技术名称保留英文；先读取实际文件再判断，不把设想写成已实现能力。
- Windows 使用 PowerShell 7+；每条 shell 命令使用 `rtk` 前缀，复合命令中的外部命令同样遵守。
- 单次文件写入不超过 200 行或 6KB，超出分批；不擅自覆盖用户改动。
- 用户于2026-10-06批准整体设计；M1实现和自动验证已落地，人工手感仍待检查。M2的DOTS后端、姿态回写和压力基线可复用，性能专项未验收。用户2026-10-24要求先贯通整体功能；M5灰盒地图功能已接通，当前推进M6桥接核查与启动更新。M3弱网/传送/容量、M4带宽及M5性能专项仍保留，阶段验收不替代整项目验收。

## 已确认目标与范围
- 第一阶段交付可联机、可战斗、可压测的 Unity 3D MMOARPG 垂直切片。
- 必须贯通 DOTS/Jobs、磁滞四叉树 AOI、时间戳缓冲与 Catmull-Rom、Interest Management、异步资源调度、Addressables chunk 流式加载、IL2CPP + Lua 与自动化构建发布。
- 首阶段为一个战斗区域、近战剑士一个职业；动作包含普攻三连、闪避、突进与范围斩，敌人为近战小怪与一类精英。伤害、冷却与攻击时间窗等数值在实现时配置并验证。
- 先以占位角色、简化地形和基础表现制作灰盒原型，贯通战斗、联机与流式加载；接入真实模型和动画后必须重新测量性能，灰盒结果不能代表最终美术负载下的表现。
- 包含真实服务端与多个客户端连接；本地机器人测试不能替代真实网络测试。
- 首阶段客户端仅面向 Windows PC，采用键鼠操作；移动端不纳入本阶段验收。
- 战斗服务端采用 Unity Dedicated Server；主工程已锁定Netcode for Entities 1.14.3 + Unity Transport 2.6.0。2026-10-31已完成Windows Dedicated Server与两个独立普通IL2CPP Client的本机headless功能验证，覆盖真实UDP、握手、权威状态、Command/确认、可靠事件、预测纠偏及远端平滑；普通Player服务端模式回归也通过。弱网、容量和人工手感未验收，不标记完整M3。
- 同步降频接受按空间/移动状态分组，再按观察者调整优先级；不要求逐实体逐观察者独立固定频率。框架版本升级必须重跑快照适配与分组调度验证。
- 战斗采用第三人称视角、WASD 移动和鼠标控制镜头，包含普攻、技能及闪避，首阶段以 PVE 为主。
- 首阶段容量目标为同一区域 32 个玩家连接、200–500 个同屏总实体；总实体包括玩家、怪物及召唤物。这是待验证目标，不代表已经达到。
- 首阶段地图初始规模为 1024 × 1024 米，以 128 × 128 米划分为 8 × 8 共 64 个地图 chunk；参数可依据流式加载实测调整，地图 chunk 与 ECS 内存分组分别管理。
- 首轮客户端性能基准为 i7-13650HX、RTX 4060 Laptop GPU、约 16GB 内存，1080p、目标 60 FPS，使用独显运行 Windows IL2CPP Player。
- 上述设备仅作为首轮测试基准，不宣称最低配置；服务端与压力客户端的部署位置及资源占用另行记录，避免混淆客户端性能数据。
- 账号体系、经济系统、公会、跨服、完整持久化运营平台不自动纳入首阶段。
- 项目当前基线为 Unity 6000.3.10f1、HDRP 17.3.0；变更引擎版本或渲染管线须说明收益与迁移影响。
- Lua桥接已选定下述固定xLua组合；服务端远端部署及CI平台尚未最终选定，不能当作既定事实。

## 架构与依赖
- 先确定模拟、网络、表现、资源、热更新的职责及数据流，再按独立可验证的小步骤实现。
- 使用 asmdef 明确依赖方向，避免循环依赖；纯算法与 Unity 场景、资源及网络传输解耦。
- 网络实体使用稳定 ID 与生命周期版本，区分逻辑实体、表现对象和 chunk；池中对象不能靠 Unity InstanceID 充当网络身份。
- 服务端裁决移动合法性、伤害及关键状态；客户端发送意图，表现插值不能回写权威状态。
- 关键计算使用明确的 tick/时间语义；不要混用服务器时间、本地时间、渲染时间与墙上时钟。
- 用户于 2026-10-13 确认统一快照时序：AI 读取 tick 开始状态，动作/移动独立更新，伤害按攻击者及目标稳定 ID 顺序结算。参考与 DOTS 后端共享该规则，不能让 AI 读到部分已更新状态。
- 使用 API 前核对当前安装版本及官方文档；依赖使用固定版本并维护 manifest 与 lock 文件。
- 主工程已锁定 Entities 1.4.4、Burst 1.8.28、Collections 2.6.4、Netcode for Entities 1.14.3与Transport 2.6.0；不能把DOTS后端验证或网络依赖安装当成权威联机或性能验收。
- 普通Player默认离线，由项目bootstrap关闭自动连接并回退到Entities原Game World初始化；--server/--connect显式创建网络World。Dedicated构建默认Server，不回退离线。在线灰盒场景停用旧本地战斗controller，Client用独立NetworkCombatController复用输入、相机及只读HUD，Server保持无本地输入/相机/HUD。保持离线灰盒、benchmark和既有DOTS World隔离；bootstrap显式标注Preserve，当前路径已通过普通与Dedicated IL2CPP，后续新路径仍须实际Player验证。
- 连接身份使用Server SessionId与单调ConnectionEpoch，NetworkId取自真实连接；这些都不能直接充当ActorId或恢复凭证。错向RPC必须消费并拒绝，同连接重复Join保持幂等；战斗接入另行建立所有权、Generation及退场槽位规则。
- 模拟层已支持RetireActor(id, generation)和退场槽位复用：Actors/ActorCount/EntityCount仍包含已分配的退场槽，不压缩Id-1索引；复用推进Generation并重置状态，耗尽代次不回绕。DOTS有排队tick、Job或复制读者时不能修改槽位。网络接入必须从实际SourceConnection读取该连接的Epoch，不能使用服务端全局最新Epoch代替；角色分配、输入校验与断线撤权已接通。
- M3权威状态子步骤已接通：Server独立DotsCombatWorld按60Hz网络batch逐tick推进，真实连接分配Player，断线通过独立cleanup退场；完整ActorState经ghost送到Client。当前v5采用OwnerPredicted，本地预测组件独立于权威State，其他玩家/NPC插值，NPC owner为-1。重连复用槽位并换Generation/Epoch。角色判断用world.IsServer()/IsClient()，WorldFlags含共享Live位，不能以非零按位结果判断。
- M3输入/灰盒表现已接通：用户2026-10-30确认A，生产门面从RPC迁为ICommandData。客户端30Hz提交意图，邮箱8条，GhostInputSystemGroup按InputTargetTick写64槽历史；Server显式CommandTarget绑定实际连接角色并逐子tick消费。原始OriginTick不刷新，移动保留不足6tick，首次按键最多120tick；Sequence归NetworkSession，换代不回退。兼容RPC仅保留安全/迁移回归，同一角色一旦选定来源则拒绝另一来源，断线重置。视图按Id/Generation回收，不写权威State；人工手感仍待验收，Dedicated验证见下方条目，不标记完整M3。
- M3事件子步骤已接通：事件在参考/DOTS产生时记录双方Generation，Server逐子tick收集，每连接Sequence配合SessionId/Epoch经可靠RPC交付并累计Ack。outbox/inbox容量512，发送窗口32；未确认超过600模拟tick或过载明确断开，不提供跨重连持久交付。表现保留最多128条、120tick，匹配目标生命与快照tick后交给视图，旧生命不影响新角色。2026-10-30完整EditMode485/485、PlayMode54/54及普通IL2CPP三独立进程事件/Ack闭环通过；Native直接覆盖动作事件，Hit/Died/Respawned由真实UDP PlayMode验证，弱网/容量仍未验收。
- M3输入确认已接通：CombatGhostState随权威State复制LastInputSequence/LastInputTick，当前ghost为v5，Client/Server需同步更新。确认表示实际消费及其tick，不是接收、技能成功或每条旧输入成功的累计证明；移动保持不重打时间，Publish在Step后读取并按当前Generation刷新，复活立即清零而连接highWater不回退。NetworkActorSnapshot仅给本地角色暴露确认，远端接口值归零但网络字段不保密。原确认验证见docs/development/input-acknowledgement-verification.md；当前回放使用真实Command历史与时间锚点，不能仅凭最后确认重演所有输入。
- M3本地预测功能已接通：CombatPredictedState由Netcode备份/快照恢复，Client在PredictedSimulationSystemGroup仅对本地Simulate实体复用ActorTick。完整tick回放最多4步，partial tick保持；resolver的HighWater参与恢复，不预测伤害或复活。视图/相机消费预测State，HUD、事件和ObservedTick读独立权威State。时间映射有256tick边界，按同份快照网络/战斗锚点换算，不能用墙钟或假设起点相同。2026-10-30完整EditMode557/557、PlayMode63/63、后补生命周期相关3/3及普通Release IL2CPP三进程预测/重演/20米误差恢复通过，证据见docs/development/local-prediction-verification.md。弱网、传送、手感和容量仍待验收，未取得有效独立审查。
- M3 Dedicated构建已接通：WindowsBuild.BuildServerRelease使用NamedBuildTarget.Server与显式Server子目标，输出Builds/WindowsServerRelease，场景DedicatedServer.unity为空；普通Player显式Player子目标，目录独立。UNITY_SERVER默认Server角色，拒绝Client/离线模式，默认loopback监听，远端部署须显式配置--listen。构建报告用GetSubtarget<T>()核验实际子目标；runner分别保存并复核两端GUID、来源和指纹，不要求GUID相同。2026-10-31启动规则17/17、会话PlayMode6/6及Dedicated/Ordinary各三进程闭环通过，证据见docs/development/dedicated-server-verification.md。服务端全局资源裁剪、远程部署、弱网、容量与人工手感未验收，未取得有效独立审查。下一步推进AOI/Interest。
- 引入依赖前检查平台、IL2CPP/AOT、许可、维护状态和打包可行性；不同时引入职责重叠的框架。
- 公共接口或数据协议变更前搜索全部调用方，列出影响与兼容策略；外部输入必须做边界检查。

## DOTS 与 Job System
- 大规模实体的高频计算使用 Entities、Burst 与 Job System；只给 MonoBehaviour 更新套一层 Job 不算完成 DOTS 目标。
- Jobs 内只操作适用的数据，禁止直接访问 GameObject、托管 Lua 对象或主线程专属 API。
- 明确 Native 容器所有权、分配器、读写依赖及 Dispose 时机；销毁和异常路径也必须回收。
- 避免调度后立刻 Complete 使并行退化；同步点、结构变更及表现回写需要预算与 Profiler 标记。
- 实体作业调度失败可能已经部分修改原生状态；门面必须禁止继续排队、调度或发布，只允许释放并重建，不能从旧 tick 重试。
- 并行姿态使用 Client 自有 Native 快照，显式串联模拟、复制与姿态依赖；World 销毁前等待其复制读者，Client 释放缓冲/TAA前等待姿态，不长期借用即将释放的 World 输出。
- 角色独立根必须显式归属 scene、跟随 owner 的可见性并回收；通过只读所有权清单查询，不能依赖控制器子层级发现或销毁。
- 保留等价基线用于对比；分别报告实体模拟、动画、渲染、物理和同步回写耗时。

## 四叉树 AOI 与缓存
- M4网络AOI已接通：AoiQuadtree定深四叉树查询、AoiObserver按ActorId/Generation缓存磁滞，CombatAoiSystem在权威发布后、GhostSend前生成逐连接SetIsRelevant。当前索引0–1024米、1024实体/32观察者，默认进入64米/退出80米/连续越界30tick/高度差12米；CombatAoiSettings可替换距离、延迟和高度。当前灰盒默认区域0/高度0，CombatAoiSpace提供服务端空间元数据，未接地图区域管理。
- AOI校验实际连接Entity/NetworkId/Epoch及发布角色归属；本地角色始终相关，发布状态先换代时不能用滞后连接Generation剔除自身。接纳新观察者前先清理断线缓存，避免满32缓存时替换误报超限。销毁/目标换代/区域或高度隔离立即清理，传送级观察者大位移重建；退出相关集合不退休权威实体。框架Ghost ID仅用于相关映射，不替代ActorId/Generation。
- 框架拥有并释放GhostRelevancy Native map，修改前CompleteAllTrackedJobs是当前明确同步点，性能尚未验收。2026-10-31完整EditMode568/568、PlayMode68/68及Dedicated加两个普通IL2CPP Client的原生闭环通过；越界/回入/空间隔离与缓存清理由真实UDP PlayMode验证，原生smoke仅验证11实体初始场地兼容。证据见docs/development/network-aoi-verification.md，未取得有效独立审查。后续Interest、威胁和视图缓存见当前条目；带宽、容量及弱网未验收，不标记完整M4。
- M4命中保留与视图池已接通：CombatThreatCache按双方Id/Generation保存每观察者最多32项，默认180个AOI tick、最大256米；区域/高度隔离、换代、销毁和观察者大位移立即清理。只由本批真实Hit刷新，批次只消费一次。空间磁滞与威胁集合分别维护，不能用威胁无限扩大订阅。
- ActorViewPool按模板复用并优先原生命，默认空闲64个/5秒超时/最早回收淘汰；活动视图由当前快照决定。退出隐藏，重入重绑/应用新姿态后显示，清理旧受击反馈；断线/禁用/销毁释放活动和空闲根对象及相机/HUD引用。场景反序列化的Awake中isLoaded可能为false，池延后至场景就绪后的LateUpdate创建；不能只用动态CreateScene测试替代实际LoadSceneAsync与原生启动。只缓存表现，不保留ghost、权威状态或插值历史；真实美术的动画/特效重置须另行扩展验证。
- 四叉树负责空间候选查询，AOI 状态机负责订阅关系与磁滞；不要将树节点直接等同于玩家视野。
- 进入半径小于退出半径，退出延迟可配置；先检查精确距离，再修改观察者集合。
- 服务端网络 AOI 与客户端表现/资源 AOI 分开维护，可共享算法，不能互相替代。
- 大世界按区域管理索引；XZ 查询之外显式处理高度、楼层或区域隔离，不能默认所有世界都是平面。
- 覆盖边界往返、高速移动、传送、实体销毁和观察者断线；订阅增删必须幂等。
- 缓存和对象池设置容量、超时及淘汰规则；磁滞不能成为无限保留实体或资源的理由。

## 网络平滑与 Interest Management
- M4分组调度已接通：InterestPolicy按服务端位置/Forward近似朝向、活动和生命变化分档；默认16米格/2米边界、移动保持30tick、战斗提升12tick，近处24米/战斗档优先，远处移动/静止目标间隔3/12tick，朝向外乘2。CombatInterestGroup为服务端shared组件，仅变化时重分组；CombatInterestPriority的Burst批量回调按连接调整age优先级，再通过MinDistanceScaledSendImportance筛选。自己的组始终近处优先；朝向近似不等于相机视锥或遮挡。
- 优先级保留正age并限制整数溢出；结构变化和过载可延迟刷新，不宣称任意负载下的最低固定频率。配置可禁用缩放阈值，每连接快照目标包长默认1200字节/范围256–1400，不等于Transport/可靠事件合计带宽硬上限。只在选中时复制当前覆盖式状态，不合并生成/销毁或可靠战斗事件，不通过频繁修改AOI实现降频；ghost v5协议与Client插值未改。
- 2026-11-03完整EditMode574/574、PlayMode71/71及两端Release IL2CPP构建/Dedicated三进程通过。真实UDP PlayMode验证两个观察者交换位置后频率关系反转、低优先级继续更新、实体不退订、最新状态覆盖、静止转移动/受伤提升、禁用与连接清理；原生smoke只验证11实体近处兼容。证据见docs/development/interest-scheduling-verification.md。实际字节、容量、过载及弱网仍未验收；未取得完整独立代码审查报告。
- M4事件路由已接通：权威桥保存最多512条逐子tick事件，AOI更新后由CombatEventRoutingSystem筛选，再分配每连接连续Sequence。自己的事件始终交付；其他事件任一端当前生命相关才交付，不合并可靠事件。捕获批次与AOI的NetworkTick必须一致，溢出或未交付批次被覆盖明确断开，不静默丢失。2026-11-03完整EditMode583/583、场景启动修复后完整PlayMode82/82，两端Release IL2CPP构建及Dedicated三进程smoke通过；首次原生失败和修复证据见docs/development/combat-relevance-verification.md。原生仅近场11实体兼容，容量/带宽/弱网及完整独立审查仍未验收。
- M3远端平滑已接通：读取NfE1.14.3既有有界快照历史，复用InterpolationTick/Fraction，不叠加第二层延迟；槽头4字节tick的版本耦合适配集中在Netcode143SnapshotHistory，升级包必须复验。RemoteSmoothingSystem在Client Presentation主线程串行解码，按SessionId/ActorId/Generation筛选，姿态只给远端视图，不回写ghost或本地输入/HUD。四点非均匀时间Catmull-Rom限制过冲，缺样线性/保持，外推最多3tick和0.5米。2026-10-30完整EditMode515/515、完整PlayMode55/55、后补断线重入2/2及普通Release IL2CPP三进程通过；具体证据见docs/development/remote-smoothing-verification.md。随后本地预测验证仍覆盖远端平滑；弱网视觉与容量未验收，未取得有效独立审查。
- 快照带服务器时间戳、序列及实体生命周期标识；处理时钟偏移、乱序、重复、过期包与重连。
- Jitter Buffer 容量有上限；插值延迟、欠载和溢出策略可配置并记录指标。
- Catmull-Rom 按时间戳选择样本和归一化时间；不等间隔快照不能一律当成固定 tick。
- 限制急转弯过冲；不足四个样本时明确降级，外推有时间/距离上限，传送时清空不连续历史。
- 位置插值与旋转插值分开处理；本地玩家预测/校正与远端实体插值使用独立路径。
- 服务端逐观察者维护 Interest 集合，距离、运动、可见性及战斗相关性共同决定优先级。
- 可见性不能只依赖客户端声明；屏幕外攻击者、威胁及关键事件仍可能必须同步。
- 同步档位、每连接带宽预算和最低刷新频率可配置，低优先级实体不能永久饥饿。
- 可合并位置等覆盖式状态；生成/销毁、伤害、技能及交易等事件不可被状态合并静默丢弃。
- 新进入 AOI 先发送完整基线；增量依赖须可恢复，退出、重入和丢包后不能沿用失效基线。

## 异步资源与地图流式加载
- M5资源基础已接通：Addressables2.10.3、Scriptable Build Pipeline2.6.2锁定。AssetLoadQueue默认并发2/每Pump启动2/容量128资源和256租约，同版本地址去重、按有效消费者最高优先级重排、引用计数释放；默认3次尝试，0.25/0.5秒退避。每帧由单一主线程owner调用一次Pump，不能多次Pump后仍宣称全局每帧启动上限。
- 加载中最后消费者取消仍占槽，完成后释放，无订阅不重试；重入可共享旧操作但旧租约不复活。AddressablePrefabSource独占句柄并只Release一次；关闭队列使租约失效。资源版本编码在地址中，本模块不切catalog或对局内容版本。
- FrameWorkScheduler复用有界工作槽而不是已结束的IEnumerator；禁止同迭代器占多个槽。默认5ms Stopwatch预算，轮转且每工作每帧最多一步；取消/完成/异常关闭迭代器，失败保留Error供调用方处理。它推进轮询型IEnumerator步骤，不解释Unity YieldInstruction，单次操作可超限并记录。
- StreamingContentBuild从代码清单生成包要求的配置到忽略目录GeneratedAddressables，再构建Library中的catalog/bundle；干净检出需先运行Build-StreamingContent.ps1，再构建Player。WindowsBuild在构建finally清理包拥有的临时link.xml及空目录，保持源码指纹核验。2026-11-03完整EditMode599/599、PlayMode86/86、内容构建和普通Release IL2CPP构建通过；两次--streaming-smoke真实bundle加载、共享取消、16个分帧实例及回收通过，结束活动句柄0。未接64块地图或生产chunk生命周期，未取得有效独立审查；详见docs/development/resource-queue-verification.md，不把pump计时视作IO/GPU或5ms验收。
- M5地图功能已接通：WorldChunkPlan规划8×8个128米chunk，默认加载144米/保留192米/越界2秒卸载，速度投影2秒最多128米，位移超过256米重规划；版本固定在地址中。64个独立灰盒prefab及共享材质由代码生成到忽略目录，内容构建后再打Player，不直接引用临时GUID。
- WorldChunkStreamer每帧各Pump一次队列和工作，实例化/激活分帧；取消旧工作不得再激活，失败不绕过队列重试上限。隐藏/Destroy后确认对象已销毁才释放租约；禁用/销毁由独立回收守卫接管，重新启用重建会话，断线主动释放旧地图。普通Player自动接入，Editor测试显式安装，Dedicated及已有验证模式保持独立入口。
- 用户2026-11-03确认的地图未就绪策略A已实现：显示加载提示并隐藏对应区域角色，输入/网络/权威模拟继续；角色按最终显示位置判断就绪。离线tick及真实UDP移动由PlayMode验证，人工视觉/键鼠体验仍待检查。服务端解析平面仍权威，不因客户端未加载而冻结模拟或改变移动规则。
- 2026-11-03完整EditMode606/606、PlayMode96/96、内容构建与普通Release IL2CPP构建通过。原生地图smoke遍历64块、传送/边界通过，66次加载/释放、活动句柄0；managed Pump最大14.3249ms，有1帧超过5ms，5ms目标未达标。计时不含全部IO/GPU/整帧，缓存未受控；长时内存、最终美术/导航/光照接缝与独立审查仍未验收，详见docs/development/world-streaming-verification.md。
- Addressables 统一管理资源句柄与释放；明确共享资源引用，避免重复加载及提前释放。
- 请求队列支持去重、优先级重排、取消、失败重试上限和并发限流；按位置、速度及方向预取。
- 明确区分下载/IO、反序列化、主线程实例化/激活、GPU 上传与卸载，分别记录耗时。
- 分帧实例化和协程调度统一管理；复用请求/工作项与容器，不能假设已完成的任意 IEnumerator 可安全复用。
- 每帧主线程加载工作预算目标为 5ms，使用实际耗时控制，不能只按固定对象数量限流。
- 单次不可中断操作可能超过预算，必须通过资源拆分、简化 Awake、预热和测量治理，不能宣称协程天然保证硬上限。
- 验收须指定设备、构建类型、资源规模和缓存状态；报告 P95/P99、最大值与超过 5ms 的帧数，不暗中改写为平均值达标。
- chunk 使用显式加载状态机，处理加载期间离开、取消后回调、失败、重复请求及跨版本完成结果。
- 加载范围与卸载范围采用磁滞，传送重新规划队列；资源 AOI 和网络 AOI 的范围可以不同。
- chunk 设计包含共享依赖、碰撞/导航就绪、光照及接缝处理；内容未就绪时必须有明确的移动或表现策略。

## IL2CPP、Lua 与发布
- 2026-11-05完成xLua隔离核查：固定源码161a6757af2ac30049e9c863534086430a12cb53、发布v2.1.16_ndkr21b_with_win中的普通Lua5.3 Windows x64库。生成桥接、Release IL2CPP/High裁剪及同一程序启动间替换两版外部Lua通过，LuaEnv释放通过。须保留按名称反射发现的DelegateBridge_Wrap和InternalGlobals_Gen，否则原生运行可失败；首次失败和修复证据见docs/research/xlua-feasibility.md。
- 用户2026-11-05确认A，采用上述固定xLua组合。主工程通过Tools/Lua/Prepare-Lua.ps1校验归档后生成到忽略目录GeneratedLua，保留许可和依赖清单；干净检出先准备依赖、Generate-Lua生成桥接，再运行测试或打包。未新增UPM包，不把准备脚本写成manifest已锁定xLua。
- M6客户端桥接/HUD已接通：无引擎依赖的StarEra.Lua.Api定义只读表现接口；Core与生成代码同程序集，仅依赖ABI，Lua.Client依赖Core/ABI/Client，Client仅依赖ABI。LuaHudSession缓存不变输入，输出最多512字符，委托不外借；先显式Dispose独占LuaBase桥接再关LuaEnv，覆盖错误和重复释放。
- LuaHudPresenter在普通Player场景Start前安装，Editor测试显式安装。内置Resources脚本地址Lua/hud.lua，对应hud.lua.txt；只格式化本地HUD，不改权威快照。禁用/卸载释放、重新启用重建；脚本错误撤下formatter并回退C#文本，完整原因保存在Failure。没有任意外部目录执行入口，不能当作恶意脚本沙箱。
- Lua.Client及PlayMode测试程序集排除UNITY_SERVER，实际Dedicated输出无xlua.dll和Lua.Client程序集，不启动LuaEnv；Core托管程序集名称仍可能存在，不能宣称所有Lua元数据均已裁剪。普通Player检查插件固定哈希，两类产物附带ThirdPartyLicenses/xLua.txt。
- 2026-11-05完整EditMode606/606、PlayMode105/105、两端Release IL2CPP及普通原生HUD/专用服务端三进程UDP回归通过，HUD启停后activeSessions=0。首轮服务端测试程序集编译失败及字体CRLF/LF来源核验差异已保留并修正；详见docs/development/lua-client-verification.md。未取得有效独立审查，本轮headless未做图形/人工手感验收。
- 用户2026-11-06批准本地签名包方案与启动更新设计。StarEra.Updates现提供严格九行清单、RSA-3072/SHA-256/PKCS#1验签、客户端/协议/ABI/资源身份匹配及有界本地三文件读取；返回不可变脚本快照，拒绝未知项、目录、reparse路径及并发写者，异常路径释放流。原始清单先验签后解释；哈希不替代签名。
- Tools/Updates/New-SignedPackage.ps1使用仓库外私钥制作manifest.txt/manifest.sig/hud.lua，要求PowerShell7.4+、输出目录不存在，临时目录封存后移动；Test-SignedPackage.ps1用同一C#实现验证互通与篡改拒绝，临时生成密钥。没有仓库默认私钥或游戏任意脚本目录入口。
- 清单23/23、验签9/9、本地读取10/10、Lua会话PlayMode4/4及制包互通已通过。Unity Mono中RSA.Create后设置KeySize仍得到1024位，测试改为显式3072位provider；保持运行时拒绝短钥。首次本地测试meta GUID错误导致零测试，已修正重跑，零测试不记通过；文件symlink夹具因权限未建立，目录/祖先junction实测通过。
- 2026-11-06完整EditMode重跑648/648通过，0失败/跳过；测试执行553.02秒，500实体压力回放单项276.57秒。首次600秒总时限超时未产出XML，保留日志；改为1800秒总时限重跑，没有修改测试断言。Lua会话PlayMode4/4通过；独立审查派发两次失败，未取得有效审查，不标记原生启动更新验证通过。
- 2026-11-09至2026-11-10补齐启动门禁、可信构建公钥/内容身份、事务激活/回退、服务器兼容、签名Addressables内容切换及Lua训练引导/技能表现消费者；Startup场景完成选择与真实Lua/资源预检后再加载战斗和创建Client网络World。协议默认升为2，握手校验ABI、内容身份和最低脚本序号；旧二进制须配套重建。训练引导只组织客户端提示，不裁决任务奖励或进度。
- 更新事务在异步资源激活期间保留独占锁，Confirm/Reject/Dispose释放；状态保持完整SHA256，磁盘包目录使用无损Base64url缩短，不能截断身份。内容保持有界文件数/大小/路径及只读租约；每次启动重验签名/哈希，失败保留可用版本。实现与原始失败、回归和原生结果见docs/development/startup-update-verification.md，不将局部功能证据写成完整M6验收。
- Tools/Release提供依赖准备、测试、内容、两端IL2CPP、签名制包/验证、显式目录发布及Windows Dedicated启动入口；GitHub Actions仅为可选手动自托管适配。仓库无remote，未配置真实CI runner或远端主机，本地制包不等于云端流水线或远端发布成功。发行私钥保存在仓库外，正式构建须导入发行公钥；本轮使用临时本地验证公钥。
- 首阶段 Lua 范围已确认：客户端 UI、任务流程和技能表现；权威战斗规则使用 C#，服务端首阶段不引入 Lua 运行时。
- 客户端任务流程只组织交互与表现，不能自行裁决任务进度、奖励或其他权威状态；相关结果由服务端校验。
- C# 承担模拟、网络协议和性能核心；Lua 用于已明确的玩法编排/UI/配置逻辑，避免每实体每帧跨语言调用。
- Lua 热更新不等同于任意 C# 热更新；新增原生能力、桥接接口和 AOT 类型可能需要重新出包。
- 验证桥接代码生成、泛型/AOT、代码裁剪及目标平台原生库，至少在实际 IL2CPP Player 中运行一次热更新闭环。
- 更新清单包含客户端最低版本、协议/脚本/资源版本与完整性校验；可信清单配合签名验证，哈希本身不提供来源认证。
- 更新采用暂存、校验、激活和回滚流程；脚本与资源版本保持一致，断网或更新失败可回到已验证版本。
- 首阶段更新仅在启动阶段、进入游戏前生效；对局中不切换脚本或资源版本。失败时保留上一可用版本，只有服务端兼容规则允许时才可继续登录。
- CI 分离代码检查、测试、IL2CPP 构建、Addressables 内容构建、产物校验和发布；失败不得继续发布。
- 保留构建版本、依赖锁、内容清单及可追踪日志；许可证、签名密钥、凭据通过 CI secret 注入，不入库。
- CI 工作流文件存在不代表打包成功；必须区分本地验证、CI 实际运行和真实发布状态。

## 测试与验收
- 先记录可复现的基线，再优化；指标是验收目标，未经实测不得写成已达到的结果。
- 算法及状态机优先使用有行为意义的自动化测试，覆盖 AOI 边界、快照乱序/丢失、优先级调度和资源生命周期。
- 保留本地实体压力场景与真实连接压力场景；分别统计玩家、怪物、其他实体及机器人数量。
- 至少覆盖 200+ 实体同屏、视野边界往返、高速跨 chunk、传送、网络抖动/丢包及更新失败恢复。
- 固定设备、分辨率、画质、构建模式、脚本后端、运行时长和随机种子；冷/热缓存分开测试。
- 报告主线程/工作线程/GPU 时间、帧时间分位数、GC 分配、内存、每连接收发字节、AOI 抖动次数及加载超预算帧。
- Editor 数据用于调试，性能验收使用目标平台 Player；Jobs 调度开销与等待时间必须纳入比较。
- “显著降低”“减少抖动”等结论必须附对照数据；性能改善百分比在基线采集后约定。
- 用户于2026-10-24确认M2门槛：500总实体下，完整managedWork P95相对ReferenceMain下降至少10%；200实体不出现稳定回退，同时报告三轮范围与整帧P99。使用同一普通IL2CPP构建的完整负载比较，不能改用剔除探针或仅排队耗时替代该指标；此门槛不等于网络容量或最终美术负载验收。
- 用户随后于2026-10-24明确降低性能优化权重、优先完成整体。上述10%目标、完整性能矩阵、容量与加载耗时专项留在后续验收清单，不作为M3–M6功能开发的前置阻塞项；不再等待连续前台压测时段才推进下一模块。保留原始证据和未达标状态，不将后置记作通过。
- 功能优先仍须完成相关编译、核心行为与生命周期回归；崩溃、权威状态错误、已定位的原生资源泄漏和失效引用必须修复。每次变更运行必要检查，避免没有新证据需要时反复扩大测试与优化范围。
- 声称完成前运行与改动相关的检查并给出输出；不能运行时说明具体阻碍，不以静态检查代替运行结果。
- 当前文档改动只需内容、格式及 Git 验证；不要为文档编造游戏运行测试。

## Git 提交纪律
- 从 main 建立 `feature/<short-kebab>` 或 `fix/<short-kebab>` 分支，不直接在 main/master 开发。
- 每完成 1–2 个文件的逻辑改动及时提交；bug 修复立即提交，重构拆为多个独立变更，不积攒大提交。
- Unity 资产及其 `.meta` 必须一起维护和提交，不为满足文件数限制留下缺失 GUID 的提交；通常一个资产及其 meta 即一批。
- 使用明确文件路径暂存，禁止 `git add .` / `git add -A`；不得混入无关修改、缓存、构建产物或密钥。
- 提交采用 Conventional Commits，冒号后写简洁中文，例如 `feat: 增加视野退出延迟`、`fix: 丢弃过期位置快照`。
- 遵循现有 Git 身份与签名设置，不跳过 hooks，不擅自修改已推送提交或强推。
- 提交前运行相关验证、检查暂存差异；提交后检查实际 author/committer 时间、提交内容和工作区状态。
- 推送、PR 和合并按用户当前授权执行；本地提交授权不自动代表发布授权。

## 回溯提交日程
- 本项目使用模拟开发日期；不要把回溯的 Git 时间描述成实际工作发生时间。
- author date 与 committer date 都从 2026-05-22 起安排，使用 Asia/Shanghai 的 ISO 8601 时间，不能晚于提交时的当前时间。
- 用户于 2026-10-23 要求重排历史并为后续阶段预留空间；模拟日程截止日固定为 2026-10-23，不随系统日期自动后移。
- 按日独立抽样：周一至周五有 75% 概率安排提交，周六日为 30%；选中的 7–8 月日期随机安排 4–5 个时间槽，其余月份在 1–5 个槽中加权抽样，每日仍不得超过 5 条。
- 日内时、分、秒随机生成且去重后排序；跨提交严格递增，不使用固定间隔或固定时段制造规律。
- 创建提交前在 Git 本地元数据目录保存已抽样日程及游标，后续沿用，不能为选中某天反复重抽；不要改操作系统时间。
- 完整时槽表已一次性保存于 Git 共同元数据目录的 commit-calendar.json；使用 Commit-Backdated.ps1 消费下一槽，禁止恢复按实际当天临时追加日期的旧逻辑。
- 提交成功后推进游标，失败保留原槽位；用历史记录复核已用时间，保证后续会话与并行工作不重复消费槽位。
- Git 索引、提交及日程游标由主代理串行管理；子代理不得自行提交或修改游标。
- 日期空间耗尽时说明约束冲突，不挤入超过每日 5 条的提交、不使用未来时间，也不重写已推送历史。
- 后续阶段在剩余时槽预算内推进；不足时先审查可整合的本地低价值记录，不得静默延长截止日或放宽每日上限。
- 2026-10-23的首次重排只合并连续Unity/TMP导入；用户2026-11-05追加批准将本地纯验证文档/清单并入相邻实现提交。已审核合并27条，406条变379条，最终文件树一致；功能、修复、测试、设计及证据文件保留，日常每1–2逻辑文件提交规则继续执行。
- 2026-11-05重排复用原410个已抽样时槽，没有修改截止日或重新抽样；备份bundle、原日程和406项SHA映射位于C:/Users/Rouming/Desktop/StarEra-history-backups/20261105-docs-155837，核验见docs/development/history-docs-compaction.md。后续日期仍由Commit-Backdated.ps1消费，不从旧提交日期另起日程。
- 历史重排须保留可恢复备份与旧新 SHA 映射。已有构建/测试证据中的旧 SHA 和实际验证日期保留原值，不改写成在新提交重新执行过的证明。
- 使用进程级日期环境变量执行单次提交并恢复原值；不永久污染用户的 Git 日期环境。

## 后续实施顺序
- 按“战斗闭环 → DOTS 压测 → 权威联机与平滑 → AOI 与同步降频 → 地图流式加载 → Lua 热更新与 CI/CD”逐步验证；遇到真实依赖可调整并说明原因。
- 当前以“权威服务端与真实客户端闭环 → AOI/Interest → 地图流式加载 → Lua启动更新与自动构建”优先贯通；沿用已确认技术栈，不因单项性能收益未验收而长期停留在M2，整体闭环后再集中做性能与容量专项。
- 未选定的关键平台/框架在相关实现前确认；用户已经确认的范围和授权不要重复询问。
- 每个阶段保留可运行入口、验证方法和已知限制；不为凑技术名词加入没有消费者的空框架。
