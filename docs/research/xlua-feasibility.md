# xLua 桥接可行性核查

实际核查及实验日期2026-11-05，Asia/Shanghai；Git日期沿用模拟日程。当前仅完成隔离验证，主工程尚未安装xLua，选型确认问题已发出，不能记作完整M6。

## 固定来源

- 源码：Tencent/xLua提交161a6757af2ac30049e9c863534086430a12cb53，对应v2.1.16_ndkr21b_with_win发布；固定此实验基线，不宣称是最新版本。
- Windows x64普通Lua5.3原生库：lua53_v2.1.16_ndkr21b_with_win.tgz中的Plugins/x86_64/xlua.dll。本次不使用LuaJIT。
- 源码归档SHA256：3961D7112CEFEFEDE895762D4AB8B0C2130047974F4E5AB476C551BADD387EA3。
- 原生库归档SHA256：96990FC724239C53837E83F01E27F12F922B6F62A5EF97B4C4FE8286602FD542。
- xlua.dll SHA256：4D7426D6211131F28AE5373A3401EDB1A5BE6C968C44B1353591595DB80FC471。
- 读取源码LICENSE.TXT：xLua为MIT，源码声明的其他组件许可须随实际分发内容保留；探针把许可原文复制到Evidence/XLua-LICENSE.TXT。主工程引入时仍需维护第三方声明和插件平台筛选。

官方来源：

- https://github.com/Tencent/xLua/releases/tag/v2.1.16_ndkr21b_with_win
- https://github.com/Tencent/xLua/tree/161a6757af2ac30049e9c863534086430a12cb53

## API和程序集边界

核对Src/LuaEnv.cs的构造、AddLoader、DoString、Tick和Dispose，以及LuaTable.Get<T>、CSharpCallLua/LuaCallCSharp属性和CSObjectWrapEditor.Generator.GenAll。自定义Loader从外部目录读ui.lua，Lua调用ProbeApi.Describe，C#通过生成LabelBuilder委托读取Lua函数。

本实验将ProbeApi和生成文件放在Xlua.Core程序集内，只为独立检验原生桥接与裁剪。主工程应另行明确业务门面、第三方Core和生成桥接程序集依赖，不能直接把此实验目录当作生产架构。没有添加HOTFIX_ENABLE，也没有进行C#方法替换。

## 失败与修复

首轮Builds/XluaProbe-20261105/Evidence/editor-before-generation.log退出2：未生成委托桥接时，LuaTable.Get抛InvalidCastException，提示LabelBuilder需要CSharpCallLua。类型已有属性，执行GenAll后Editor双向调用通过，说明只标注属性不足以完成桥接生成。

第一次Release IL2CPP、High裁剪构建成功，但native-v1-stripped-failed.log退出2，出现MissingMethodException：XLua.DelegateBridge构造器缺失。源码ObjectTranslator通过Activator创建桥接，InternalGlobals.Init按名称查找DelegateBridge_Wrap和InternalGlobals_Gen，再反射调用后者私有Init；生成器的link.xml只覆盖配置的业务类型，未保留这两个发现入口。

添加BridgePreserve.xml保留两个生成类型及成员，不修改上游源码，不降低High裁剪。重建后原生双向调用、生成标志和LuaEnv释放均通过。首个失败日志及build-result-before-preserve.json保留，不把失败构建冒充可运行结果。

## 实际验证

| 检查 | 结果 |
|---|---|
| Unity版本和平台 | 6000.3.10f1，StandaloneWindows64 |
| Editor生成桥接后 | Mono，wrapper/delegate=true，v1:HP 73，释放通过 |
| 修复后原生构建 | Release IL2CPP、OptimizeSpeed、High裁剪，0错误/警告 |
| 第一次原生运行 | 退出0，Lua5.3，v1:HP 73，释放通过 |
| 只改Lua后重启同一程序 | 退出0，v2:HP 73，释放通过 |
| 四份二进制哈希 | exe、GameAssembly、xlua.dll、global-metadata.dat运行前后一致 |
| 干净独立目录一键复现 | reproduce-20261105全部阶段通过 |

首次修复构建GUID为3e882d91554946509ed1b9945d8a5703；完整一键复现构建GUID为a1197691d3f74199a04e4cf0dbe532f2。独立工程分别位于Builds/XluaProbe-20261105与Builds/XluaProbes/reproduce-20261105，Evidence含完整日志、依赖哈希、构建结果和native-validation.json，均未入Git。

复现命令：`rtk proxy pwsh -NoProfile -File Tools/LuaProbe/Run-Probe.ps1`。固定下载及验证工具入Git；第三方源码、原生库和产物位于忽略目录。已有运行目录拒绝覆盖。详见Tools/LuaProbe/README.md。

## 结论与下一步

该组合具备在当前引擎上使用生成桥接和High裁剪IL2CPP的实验依据，建议首阶段选它继续验证主工程；正式选型仍待用户确认。覆盖的是启动间脚本替换，没有声称实现安全热更新。

主工程仍需：启动门禁（现有StarEraBootstrap会提前建网络会话）、签名清单与版本兼容、下载暂存/校验/一致激活、脚本与Addressables共同回滚、Lua UI/任务及技能表现消费者、关闭及异常路径、实际Player回归。服务端继续C#权威规则，不启动Lua运行时。CI平台、远端托管及发布环境未确认，本次没有CI或发布成功结论。
