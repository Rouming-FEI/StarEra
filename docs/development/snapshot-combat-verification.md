# 统一快照参考基线验证

实际验证日期：2026-10-13（Asia/Shanghai）。本记录覆盖 M2 第一段；Git 日期仍为用户指定的模拟开发日程。

## 已落地行为

- AI读取tick开始时的全部实体快照，玩家本tick进入索敌半径时，怪物下一tick响应；两种出生顺序行为一致。
- Step(ulong tick, IReadOnlyList<CombatCommand>) 支持同tick多个玩家；Step(CombatCommand) 通过复用列表保持兼容，空批次也能推进AI。
- 整批命令先校验 tick、ID、有限坐标、按钮和重复实体；失败不改变已发布状态/事件，下一次重试不执行残留命令。
- ActorTick.Advance 只读值输入并返回单实体状态、AI状态及事件标记。CombatWorld继续管理容器、选目标和稳定ID伤害顺序。
- CombatMath共用稳健方向归一化和移动限幅；动作、速度、伤害、无敌窗口及复活数值保持M1定义。

单命令及批量校验使用索引循环，避免接口foreach的枚举器分配。此实现仍是C#参考后端，没有Entity/Job调度；共享函数为下一段准备，不能写成已完成DOTS加速。

## 实际运行结果

| 检查 | 实际结果 | 原始记录 |
|---|---|---|
| 原基线EditMode | 47/47通过 | Logs/editmode-20261013-133144-7242.xml |
| 快照红灯 | 49项中1失败；玩家先出生触发提前移动 | Logs/editmode-20261013-133421-9280.xml |
| 快照绿灯 | 49/49通过 | Logs/editmode-20261013-133624-5645.xml |
| 多玩家红灯 | 第二玩家位置32.0，预期32.1 | Logs/editmode-20261013-133808-8339.xml |
| 重复命令回归有效性 | 移除重复校验后4项中1失败 | Logs/editmode-20261013-134155-3531.xml |
| 完整EditMode | 55/55，失败0、跳过0 | Logs/editmode-20261013-134821-1461.xml |
| PlayMode | 8/8，失败0、跳过0 | Logs/playmode-20261013-135006-7973.xml |
| Windows IL2CPP | Succeeded，错误0、警告0 | Logs/windows-build-20261013-135236-7006.log |
| 显式退出 | PASS，进程返回0 | Logs/player-smoke-20261013-135733-1661.log |
| Unity退出事件 | PASS，进程返回0 | Logs/player-smoke-20261013-135949-6867.log |
| 失败注入 | passed=False，注入标记存在，进程返回2 | Logs/player-smoke-20261013-135959-1781.log |

Player配置：Unity6000.3.10f1、IL2CPP x64 Development、1920×1080、Balanced、RTX4060 Laptop GPU。自动战斗记录为10实体/10视图，Generation=2，tick=496，动作掩码126、伤害140、moved=True；三个退出用例均保持EnabledWithStackTrace检测，未报告异常或泄漏。截图保存在Builds/Windows/SmokeArtifacts，文件、尺寸和非单色检查通过。

TDD中用于编译红灯的临时批量转发没有提交；最终新入口消费整批输入。重构后的全部回归均重跑，没有按新实现改写旧伤害数值或用浮点容差豁免离散状态变化。

## 独立审查

规格审查和代码质量审查未发现确定的阻塞缺陷。源码核对包括快照时序、事件/状态原子保留、复活清理和ID结算；审查没有代替上表运行结果。

审查代理另用已编译Simulation.dll做补充探针，确认7类非法批次保留先前事件/状态；.NET10宿主的热身idle路径，单入口和复用批量各10000tick分配0字节。该探针未运行Unity/IL2CPP，不是战斗全路径或整个客户端的零GC结论。

后续DOTS等价测试还须专门锁住等距目标选择、多个攻击者同tick致死时的事件顺序、先前非空事件在拒绝批次后的保留，以及长命令回放。这里的原始模型仍可作为对照，但对照合同已经采用用户确认的新时序。

## 复现与后续

在 C:/Users/Rouming/.codex/worktrees/graybox-combat/StarEra 运行：

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode PlayMode
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Smoke.ps1 -TraceLeaks
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Smoke.ps1 -TraceLeaks -NativeQuit
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Smoke.ps1 -TraceLeaks -NativeQuit -ExpectFailure
```

下一段接入已核查的Entities1.4.4/Burst1.8.28/Collections2.6.4，构建独立ECS World/System及并行候选/姿态作业链。当前主工程尚未安装Entities，也没有200/500实体性能结果；不能宣称M2验收完成。

M1物理键鼠、Esc/失焦和手感的人工验收继续待完成。本段没有真实网络连接；本地多玩家命令能力不等于32连接容量。
