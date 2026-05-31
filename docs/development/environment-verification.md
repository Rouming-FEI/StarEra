# 工程与构建环境验证

核验日期：2026-10-10。以下仅记录实际完成的检查；灰盒战斗和主工程 Player 尚在实现。

## 工程基线

- 原始 Assets、Packages、ProjectSettings 的 66 个文件分为 33 个提交入库。
- 入库前后原目录 SHA256 全部一致，缺失 meta=0、重复 GUID=0。
- 隔离工作区：`C:/Users/Rouming/.codex/worktrees/graybox-combat/StarEra`，分支 `feature/graybox-combat`。
- Unity 基线导入退出码 0，未发现编译错误或运行时异常。
- Mathematics 1.3.3、Test Framework 1.6.0 通过 Package Manager Client API 固定为直接依赖，manifest/lock 已提交。
- Simulation、Client、Editor、EditMode、PlayMode 五个程序集及导入工具已建立。Simulation 不引用 UnityEngine。

## 测试入口

`Tools/Unity/Run-Tests.ps1` 会检查退出码、实际测试数、失败/跳过明细与日志。验证记录：

```text
空测试过滤：Unity exit code=0, total=0；包装脚本拒绝零测试。
命中身份红灯：total=2 passed=1 failed=1；重复命中被错误接受。
命中身份绿灯：total=2 passed=2 failed=0 skipped=0。
出生状态红灯：total=6 passed=2 failed=4；生命值为0。
出生状态绿灯：total=6 passed=6 failed=0 skipped=0。
```

XML 与完整日志保存在工作区 Logs。测试结果来自实际 Unity EditMode 运行，不能代替 Player 操作与视觉验收。

## Windows IL2CPP

已安装 Unity 6000.3.10f1 对应的 Windows IL2CPP Build Support。安装包的官方 MD5 为 `22a3376227f4344d73b938d3a2645bdd`，本地匹配；Authenticode 状态 Valid，签名者 Unity Technologies SF。安装器退出码 0，x64 IL2CPP Player 变体存在。

独立最小场景完成 Windows x64 IL2CPP 编译、链接及启动：

```text
backend=IL2CPP target=StandaloneWindows64 result=Succeeded
errors=0 warnings=0 bytes=266784156
Build exit code: 0
STARERA_IL2CPP_SMOKE_RUNTIME backend=IL2CPP pointerBits=64 scene=Smoke passed=True
Player exit code: 0
```

启动校验通过 `ENABLE_IL2CPP` 编译条件、IntPtr.Size 与实际场景名称检查。该实验使用无图形设备，证明构建链及基础运行可用；主工程 HDRP、灰盒场景、Lua、输入与画面仍须分别验收。

原始证据位于 Git common dir 下的 `experiments/il2cpp-smoke/build-summary.txt`、`build-process.json`、`player-process.json`、`player.log`，未将大型构建产物入库。
