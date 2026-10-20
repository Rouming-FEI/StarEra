# Lua 客户端桥接与HUD验证

实际实施日期2026-11-05，Asia/Shanghai；feature/graybox-combat工作树。用户选择A，主工程采用已验证的xLua。Git日期为模拟日程，本批仅交付内置Lua界面消费者及桥接生命周期，不标记完整M6。

## 依赖与职责

- 固定源码161a6757af2ac30049e9c863534086430a12cb53、普通Lua5.3 Windows x64，沿用Tools/LuaProbe归档哈希。Prepare-Lua生成到忽略目录GeneratedLua，保留许可和dependency-source.json，不复制实验API或示例；没有新增UPM包。
- StarEra.Lua.Api无Unity/模拟/网络依赖，定义IHudText、HealthLabel、StateLabel及只读HudPresentationApi。Core只引用该ABI；生成代码与Core同程序集，Lua.Client引用Core/ABI/Client，Client仅引用ABI，避免循环。生成配置只导出这几个类型，不扫描所有Unity API。
- LuaHudSession独占LuaEnv和生成委托，不把委托转交其他消费者。相同输入命中缓存；脚本/输出长度有界，缺函数和执行错误明确失败。Dispose幂等，先显式释放两个委托Target对应的LuaBase桥接，再关闭LuaEnv。
- LuaHudPresenter挂在战斗owner，加载内置Resources/Lua/hud.lua.txt。角色生命/动作作为值传入，不修改权威快照；错误后移除formatter、释放会话并回退C#文本，完整原因保存在Failure，日志输出简明故障提示。
- 普通Player在场景Start前自动安装，Editor测试显式安装；网络HUD组件即使禁用自身LateUpdate，ApplySnapshot仍消费formatter。禁用释放、重新启用重建、场景卸载回收；不保留全局Lua会话。
- Lua.Client和PlayMode测试程序集排除UNITY_SERVER；Dedicated的插件过滤排除xlua.dll。服务端仍可能列出Core托管程序集名称，不能宣称所有Lua类型已从元数据删除；本批验证不创建服务端LuaEnv，且实际原生插件缺席。

## 发现与修复

首次会话实现运行时错误路径仍有活动会话，单独复现确认LuaEnv.Dispose拒绝仍存活的C# callback。GC不能保证异常栈退出前桥接被回收；核对LuaBase.Dispose与ObjectTranslator.ReleaseLuaBase后，改为释放会话独占的桥接引用，未修改上游源码。

实际HUD测试最初在场景Start完成前卸载，触发Destination scene is being unloaded；测试等待启动后通过。内置脚本hud.lua.txt的Resources地址须为Lua/hud.lua，首轮地址错误已修正。预期脚本错误的完整堆栈曾被runner按Exception:误判；完整错误保留于Failure，捕获日志改为简明错误，测试仍明确预期该日志及回退行为，没有屏蔽未捕获异常。

Dedicated首次编译失败是测试程序集引用已排除的客户端类型；测试程序集同样限制!UNITY_SERVER后重建通过。两轮构建日志均保留。PlayMode完整日志有Unity堆栈输出，但实际退出0且105项通过，不将普通堆栈误记为崩溃。

## 自动化证据

以下XML和log位于工作树Logs，未入Git。Unity运行时冻结Assets/Packages/ProjectSettings。

| 范围 | 证据 | 结果 |
|---|---|---|
| 主工程桥接生成 | lua-generate-20261105.log | 退出0，GENERATED |
| 会话RED | playmode-20261105-171539-1477.xml | 4失败 |
| 会话错误复现 | playmode-20261105-171658-2623 / 171919-5781.xml | 3/4及单项失败，确认存活callback |
| 会话GREEN | playmode-20261105-172243-6781.xml | 4/4 |
| 真实HUD RED/GREEN | playmode-20261105-172437-4234 / 172918-3040.xml | 缺接口失败 → 1/1 |
| 场景生命周期RED | playmode-20261105-173317-7262.xml | 2失败 |
| 场景生命周期GREEN | playmode-20261105-175506-1557.xml | 2/2，runner通过 |
| 自动入口RED/GREEN | playmode-20261105-175721-7184 / 175848-4115.xml | 2失败 → 2/2 |
| 完整EditMode | editmode-20261105-175959-4909.xml | 606/606，0失败/跳过 |
| 完整PlayMode | playmode-20261105-180351-4147.xml | 105/105，0失败/跳过 |
| 首次普通Player构建 | windows-player-build-20261105-180611-1879.log | Release IL2CPP，退出0，0错误/警告 |
| Dedicated首次/修复构建 | windows-server-build-20261105-181244-2529 / 181413-6563.log | 测试程序集编译失败 → Release IL2CPP退出0 |

完整PlayMode在服务端测试程序集约束修复前执行；修复只限制UNITY_SERVER。普通Player重建核对普通平台编译，Dedicated实际编译验证排除分支。测试产生的TMP字距缓存已清理，不混入功能提交。

清理后182025-8528构建编译成功，但来源核验发现字体文件从CRLF变LF。计算两种换行SHA256分别匹配sourceBefore/sourceAfter，且git diff退出0，确认只含换行变化。保留Logs/lua-player-source-line-ending-failure.json，使用现有稳定LF字节再重建；没有排除Assets校验或修改Git换行策略。

## 原生结果与局限

普通Player首次buildGuid=092d781f9e3f4d4a9a1faf682a217fa7，指纹f794517900ed0e82a280153a6287ea72725987ebfa80e2a260de7ccff2a6c664。来源HEAD为41b4ba079671af28947cfc132a0cbda18c4776ea，build-source.json同时记录构建校验/许可输出等未提交状态，changedSources为空。

Builds/LuaHudRuns/lua-main-20261105原生headless退出0，实际HealthText为HP 73 / 100，formatter为Lua场景owner，禁用/重新启用/再禁用后activeSessions=0。runner核对来源及运行前后指纹；不从该结果推断图形布局或最终美术性能。

Dedicated buildGuid=6c6fcc0b97c248f28b4c115e7dd15edc，指纹e2466797b478a37a194df93755f0f7693c709f9257604b1442a94f9dd2bdacd1。实际检查输出无xlua.dll、无Lua.Client程序集，两类构建均输出ThirdPartyLicenses/xLua.txt。普通Player插件SHA256与固定库4D7426D6211131F28AE5373A3401EDB1A5BE6C968C44B1353591595DB80FC471一致。

Builds/NetworkRuns/lua-client-network-20261105的Dedicated+两普通客户端三进程真实UDP回归通过，participants=3、joined=2、left=2；保留两端GUID、指纹及网络预测/事件/平滑证明。

最终普通Player重建windows-player-build-20261105-182555-5698.log通过，changedSources为空，来源HEAD=306fc94142260bf0e6634d23ba5b00497bfdb57b；GUID=de6cab278b084d9b88fe5d4e801ee210，指纹8e02717ae879231ea89a56f8a39c0f034df80b04b2d791a9a473b0c337fd3f1b。lua-main-final-20261105原生HUD再次通过、活动会话0；lua-client-network-final-20261105三进程UDP再次通过。两者分别位于Builds/LuaHudRuns和Builds/NetworkRuns，均保存runner-validation.json，不以之后文档提交冒充重建来源。

复现步骤见Tools/Lua/README.md。独立审查代理任务Payload为空且误读旧检出，未产生有效报告；不记为审查通过。本轮为headless文本和生命周期检查，未完成图形截图及人工视觉/键鼠验收。

启动网络门禁、签名清单、下载校验、Lua/Addressables一致激活和回滚、任务/技能表现脚本、CI平台及真实发布均待后续实施。当前内置脚本属于出包可信内容，不支持从任意外部目录执行脚本，不把内置Lua加载称为安全热更新已完成。
