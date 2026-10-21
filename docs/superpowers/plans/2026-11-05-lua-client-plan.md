# Lua 客户端桥接实施计划

> 使用 writing-plans / executing-plans / test-driven-development。用户2026-11-05确认A，采用已验证xLua；在现有feature/graybox-combat工作树实施，不重复询问选型。

**目标：** 主工程用固定xLua实现有真实HUD消费者的Lua生命周期，验证生成桥接、实际IL2CPP及服务端隔离。启动签名更新、回滚和CI另批实现，不把内置脚本加载称为安全热更新完成。

**架构：** StarEra.Lua.Api为无Unity/网络/模拟依赖的表现ABI，定义只读文本接口及委托。GeneratedLua中xLua Core与生成桥接同程序集，只依赖该ABI；业务脚本会话位于独立StarEra.Lua.Client程序集，引用Client/ABI/Core，Client仅引用ABI，避免循环。代码生成配置位于Editor，明确限定类型，不扫描所有Unity类。

**固定依赖：** xLua源码161a6757af2ac30049e9c863534086430a12cb53、普通Lua5.3 Windows x64，与Tools/LuaProbe相同归档哈希。第三方源/原生库/桥接可重建，生成到忽略目录，保留许可与机器可读依赖清单；干净检出须运行准备脚本。

## 本批边界

- 内置Resources脚本为可信出包内容；不提供从任意外部目录执行Lua的游戏启动参数。后续由签名更新会话提供已验证脚本源。
- Lua只格式化本地HUD，传入Health/MaxHealth/Action等值；不暴露模拟World、连接、GameObject或伤害/奖励API。Lua执行不是恶意代码沙箱，后续仍须来源认证。
- LuaHudSession拥有LuaEnv、两个委托及缓存；无状态变化不重复跨语言调用。输出长度有界，脚本缺函数/异常明确失败；释放委托后再收集/关闭LuaEnv，Dispose幂等。
- CombatHud提供可替换IHudText，保留C#默认格式；会话owner负责挂载/释放。禁用、销毁、重新启用和脚本初始化失败须覆盖，不能留下已释放formatter或全局会话。
- 普通场景在Start前安装Lua HUD；Dedicated不安装且不打包xlua.dll。benchmark与旧验证模式不接管，Lua专用smoke验证真实HealthText和生命周期。
- 当前网络bootstrap仍提前连接，本批不宣称启动更新门禁完成；签名清单、下载、脚本/Addressables一致激活和回滚在下一批处理。

## 1. 依赖和ABI

- [x] 创建Runtime/LuaApi/StarEra.Lua.Api.asmdef及HudPresentationApi.cs，定义IHudText、委托和只读门面，配套meta。
- [x] Tools/Lua/Prepare-Lua.ps1复用已验证归档准备，校验版本/哈希，生成Core配置、Win64插件及依赖清单；.gitignore排除GeneratedLua。
- [x] 配置Editor生成入口和类型列表，核对本机PluginImporter签名后限定Win64/Editor，Dedicated排除插件；生成前拒绝无效依赖，桥接和注册类型明确保留。
- [x] 准备、主工程编译和代码生成通过后分批提交；不得把第三方例子或临时实验API混入游戏。

## 2. 会话行为

- [x] 新建Runtime/LuaClient/LuaHudSession.cs及PlayMode/LuaHudSessionTests.cs。可编译骨架先RED，覆盖真实Lua双向调用、缓存、两会话隔离、错误/缺函数、长度、重复释放和释放后访问。
- [x] 实现`LuaHudSession(string script)`及IHudText接口，记录活动会话数和执行次数供生命周期/缓存检查；错误初始化必须回到零会话。
- [x] 运行Run-Tests.ps1过滤LuaHudSessionTests，确认行为GREEN，按1–2逻辑文件含meta提交。

## 3. 真实HUD和场景

- [x] CombatHud接IHudText、Client asmdef引用ABI；脚本格式与C#默认一致。先对真实场景HUD接线和owner生命周期写RED。
- [x] 新建LuaHudPresenter，加载内置Resources/Lua/hud.lua.txt，普通客户端场景显式/自动安装。网络HUD即使组件Update禁用也能由ApplySnapshot使用formatter；Dedicated/其他入口保持原规则。
- [x] 验证真实场景HealthText、脚本切会话、disable/enable、初始化失败和场景退出释放；内置脚本不改变权威状态。

## 4. 实际构建与记录

- [x] 必要EditMode/PlayMode回归，普通Release IL2CPP、Lua专用smoke、Dedicated构建/插件排除检查；检查实际来源指纹。
- [x] 实际UI截图或说明视觉未验收；记录原始错误与修复、许可、局限，不将headless文本检查当作视觉手感。
- [x] AGENTS.md和docs/development/lua-client-verification.md更新本批及未完成启动更新/CI；核对meta、工作区、回溯日期和剩余时槽。

本批结果：完整EditMode606/606、PlayMode105/105、两端Release IL2CPP、原生HUD及Dedicated三进程UDP通过。headless未做图形/人工视觉验收，独立审查未取得有效报告；启动签名更新、回滚、任务/技能Lua与CI仍待后续。详见docs/development/lua-client-verification.md。
