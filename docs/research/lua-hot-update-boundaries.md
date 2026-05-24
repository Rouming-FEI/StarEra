# 客户端 Lua 热更新边界核查

实际核查日期：2026-10-04。Git 提交时间为模拟开发日期。

## 已确认范围

用户选择 A：Lua 用于客户端 UI、任务流程和技能表现；权威战斗规则留在 C#。服务端首阶段不运行 Lua。

| 层次 | 职责 |
|---|---|
| 服务端 C# | 权威移动、伤害、冷却等规则与状态校验；任务结果等权威状态也不能由客户端 Lua 裁决 |
| 客户端 C# | DOTS/Jobs、网络协议与预测、AOI、异步资源调度、Addressables 句柄、Lua 生命周期与桥接 |
| 客户端 Lua | UI 交互、任务引导与展示流程、技能音效/特效/镜头表现编排 |

新增 C# 桥接能力、协议变化或原生库变化可能需要重新出包。Lua 脚本更新不意味着可以任意热替换 C# 或修改权威战斗结果。

## xLua 候选的已验证事实

- 官方发布接口返回标签 `2.1.16_android_16kb`，发布日期 2025-09-11；该名称不表示仅支持 Android。
- 标签指向提交 `cc2bfc0d79018c4a274b4fe2ff346c57586eefc1`。
- 下载并列出 `lua53_2.1.16_android_16kb.tgz`：包含 `Plugins/x86_64/xlua.dll`、`Plugins/x86/xlua.dll` 及 Linux x64 库。
- 本次下载文件 SHA256 为 `0f586c73fcb5e344502cbf95aa85e1458eab7d54e7809f3a8e7704415b70f747`。这是本地复现标识，不是上游独立签名认证。
- 同一发布页还提供 Lua 5.4 与 LuaJIT 原生包。当前没有锁定 Lua 虚拟机版本，也没有导入 xLua 到游戏工程。
- 已读取该标签对应的配置文档：`LuaCallCSharp` 用于生成 Lua 调 C# 的适配；`CSharpCallLua` 用于委托/接口适配；反射访问可能受 IL2CPP 裁剪影响，`ReflectionUse` 会生成保留配置。
- 代码生成清单只控制适配代码与裁剪保留，不应被描述为 Lua 安全沙箱或服务器权威边界。

Sources: [官方发布](https://github.com/Tencent/xLua/releases/tag/2.1.16_android_16kb)、[固定版本配置文档](https://github.com/Tencent/xLua/blob/cc2bfc0d79018c4a274b4fe2ff346c57586eefc1/Assets/XLua/Doc/configure.md)。

## 本机环境与尚未验证的内容

- Unity 版本为 6000.3.10f1。Windows Standalone 的 Variations 目录目前仅发现 Mono 播放器目录，未发现 IL2CPP 对应目录。
- vswhere 查询发现 Visual Studio 2022 Community 及 x86/x64 C++ 工具组件；本轮没有完整验证 Windows SDK 和 IL2CPP 编译链。
- 实施前需要确认并补齐 Windows IL2CPP Build Support；当前没有 IL2CPP 构建或 xLua 运行结果，不能据文档宣称 Unity 6.3 兼容性已经通过。
- 原生包仅下载到 `.git/research/xlua-2.1.16/lua53.tgz` 供检查，未执行原生库或修改主工程依赖。

## 建议的接入方向，尚未作为实现验收

1. 使用少量稳定 C# 接口暴露 UI、音效、特效及资源请求；Lua 不直接管理 Native 容器、Jobs 或 Addressables 句柄。
2. 在构建前生成所需的桥接代码、保留必要类型，并核对委托及泛型 AOT 场景。
3. 由 C# 持有 Lua 环境，统一注销回调、事件、计时器并释放引用，避免脚本更新后残留旧状态。
4. Lua 与资源使用一致的版本清单，下载到暂存目录，校验通过后激活；保留上一可用版本。
5. 在实际 IL2CPP Player 中验证脚本调用、资源版本匹配、更新失败恢复及回调释放。Editor/Mono 成功不能替代这一步。

## 已确认的生效时机

用户选择启动阶段生效：检查版本、下载到暂存目录、校验、激活一致的脚本与资源版本，完成后再进入游戏。对局中不切版本，首阶段不实现运行中的 Lua 状态迁移。

失败时保留上一可用版本；是否能继续登录由服务端版本兼容规则决定，不能因本地回滚成功就绕过最低版本要求。
