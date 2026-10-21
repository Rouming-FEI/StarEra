# 主工程 Lua 客户端

固定xLua源码161a6757af2ac30049e9c863534086430a12cb53和普通Lua5.3 Windows x64库，与Tools/LuaProbe使用同一归档哈希。主工程ABI独立，生成桥接与Core同程序集，不包含隔离实验的ProbeApi。

干净检出关闭该项目Unity后依次运行：

```powershell
rtk proxy pwsh -NoProfile -File Tools/Lua/Prepare-Lua.ps1
rtk proxy pwsh -NoProfile -File Tools/Lua/Generate-Lua.ps1
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-StreamingContent.ps1
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode PlayMode
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1 -Configuration Release
rtk proxy pwsh -NoProfile -File Tools/Lua/Run-HudSmoke.ps1
```

Prepare只新建Assets/StarEra/GeneratedLua，不覆盖既有目录；已准备的检出直接生成桥接即可，升级须先审查依赖记录。第三方源、插件、许可和dependency-source.json位于忽略目录，归档缓存和准备证据在Builds下。不要删除Library来代替重新准备依赖，GeneratedLua不依赖Library作为持久来源。

Generator导出类型仅为HudPresentationApi、HealthLabel、StateLabel，输出到GeneratedLua/Src/Gen。Core只引用StarEra.Lua.Api；StarEra.Lua.Client引用Core、ABI及Client，Client仅引用ABI，没有Core→Client循环。生成桥接的按名称反射发现入口沿用已验证link.xml保留。

普通Player自动为GrayboxCombat安装Lua HUD，Editor测试显式安装。内置脚本地址为Resources中的Lua/hud.lua，出包内容为hud.lua.txt。Lua仅格式化本地HUD，不接权威伤害/任务奖励；脚本不是恶意代码沙箱，也不接受任意外部脚本目录启动参数。

会话缓存不变输入，持有的生成委托不向外转交；关闭时先显式Dispose委托桥接，再关闭LuaEnv。脚本异常移除formatter、回退C#文字，完整原因保存在LuaHudPresenter.Failure，日志记录简明错误。组件禁用释放，重新启用创建新会话，场景销毁不保留全局Lua状态。

Dedicated不编译Lua客户端程序集，插件构建过滤排除xlua.dll。PlayMode测试程序集同样排除UNITY_SERVER。构建前检查生成状态及原生库哈希，两类产物都附带ThirdPartyLicenses/xLua.txt；服务端构建后应额外检查输出中不存在xlua.dll。

--lua-hud-smoke检查实际HealthText、禁用/重启会话及归零；runner保留构建GUID、源码和运行前后产物指纹。headless结果不等于视觉布局或手感验收。

当前仅内置脚本与客户端桥接；启动前网络门禁、签名清单、下载校验、Lua/Addressables一致激活及回滚、任务/技能表现脚本和CI仍待后续批次，不能据此标记完整M6。
