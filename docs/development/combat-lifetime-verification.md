# 战斗角色生命周期验证

实际验证日期：2026-10-26。工作树为graybox-combat，功能源码内容对应3557bc7；该提交在完整EditMode通过后创建。Git模拟日期不代表实际工作时间。

本批完成M3权威模拟的生命周期前置：参考World与DOTS World可退场、复用角色槽位。尚未把真实网络连接绑定到战斗角色，不能标记为断线退场产品闭环或完整权威联机。

## 行为与接口

- `ICombatWorld.RetireActor(id, generation)`首次成功返回true；旧Generation、零Generation或重复退场返回false，不存在ID抛参数异常。DOTS在排队tick、在途Job或复制读者存在时拒绝生命周期写入。
- `ActorState.Retired`默认false。退场保留ID、Generation、位置和生命值，停止动作并清空移动方向/缓冲攻击；它区别于死亡，不产生死亡或复活事件。
- 退场槽不移动、不受伤、不造成伤害、不成为AI目标、不自动复活；发给退场槽的内部命令在推进tick前拒绝。网络接收方仍须先验证输入，不能让外部非法消息的异常穿透服务器循环。
- Spawn按稳定ID优先复用可用退场槽，Generation递增并通过Create重新初始化全部状态。Generation达到uint.MaxValue的退场槽永久退役，不回绕。
- Actors/ActorCount/EntityCount仍表示已分配槽位，包含退场槽；不压缩Id-1索引。DOTS复用原Entity并重置brain、Native快照、命令槽、Transform及托管视图。非法Spawn参数不改旧槽。
- 命中候选、结算和缓存清理显式识别退场与Generation；新生命仍可被尚在有效窗口内的旧攻击命中，不会错误沿用旧生命的命中去重。

## TDD与回归证据

日志与XML位于工作树Logs，未入Git。所有命令使用Tools/Unity/Run-Tests.ps1，Editor为Unity6000.3.10f1；测试期间冻结源码，未并行启动第二个Editor。

| 运行 | XML文件 | 结果 |
|---|---|---|
| 共享规则RED | editmode-20261026-153623-4377.xml | 10项，2通过、8预期失败 |
| 共享规则及原规则/AI GREEN | editmode-20261026-153823-0998.xml | 20/20通过 |
| World接口RED | editmode-20261026-154131-1709.xml | 18项失败，其中reader测试另暴露测试清理顺序错误 |
| 修正清理后的DOTS边界RED | editmode-20261026-154322-6808.xml | 4项均因缺少退场拒绝行为而失败 |
| World及既有边界GREEN | editmode-20261026-154512-9525.xml | 53/53通过 |
| 状态比较器RED | editmode-20261026-154740-2880.xml | 2项均未识别Retired差异，预期失败 |
| 完整EditMode GREEN | editmode-20261026-161334-0452.xml | 442/442通过，0失败、0跳过 |
| 完整PlayMode回归 | playmode-20261026-162349-3707.xml | 40/40通过，0失败、0跳过 |

reader测试原先在断言失败时先Dispose输出数组，遮蔽了预期断言；已在finally中Complete依赖，再释放数组。修正后的RED仅报告预期异常未抛出，GREEN通过。该测试问题与产品中的退场安全检查分别记录。

新增30项测试覆盖规则隔离、两个后端反复100次退场/复用、AI选择、命中前退场、新生命命中、死亡敌人不复活、非法复用/命令不改变已发布状态，以及排队/Job/reader/Dispose边界。完整回归还覆盖200/500实体长回放、场景/姿态生命周期和现有真实UDP会话；这些是正确性检查，不是性能验收。

完整回归命令与输出摘要：

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode -Filter StarEra.Tests -TimeoutSeconds 1200
# Tests: mode=EditMode total=442 passed=442 failed=0 skipped=0
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode PlayMode -Filter StarEra.Tests -TimeoutSeconds 1200
# Tests: mode=PlayMode total=40 passed=40 failed=0 skipped=0
```

两次完整运行均退出0，wrapper日志检查通过。独立审查分共享规则与World/Jobs两次，未发现P0–P2问题；审查未代替运行测试。已有退场槽在三种锁态下拒绝Spawn的直接断言是非阻塞覆盖建议，当前实现与Retire共用同一前置检查，既有测试覆盖新增槽Spawn的在途/reader拒绝。

## 剩余接线

- SessionId/Epoch仍是连接身份，不是ActorId。下一批从实际SourceConnection取得可信身份，在受控tick边界建立所有权、分配Player并在失效时撤销队列、调用RetireActor；复活还需刷新绑定Generation。
- CombatCommand没有网络所有权或Generation，CombatEvent没有双方生命期/唯一交付序号；网络边界与关键事件复制仍须补齐。
- 本批没有重新构建IL2CPP或启动独立Player，不把2026-10-24的三进程构建当成本次源码验证。Dedicated Server模块、ghost复制、预测/校正、远端平滑与弱网验证尚未完成。
- 按用户最新优先级继续整体功能；10%性能改善、容量与完整性能矩阵仍为后续验收项。
