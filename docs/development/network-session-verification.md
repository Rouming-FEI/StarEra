# 显式会话与真实UDP连接验证

实际验证日期：2026-10-24。Git日期仍是模拟开发时间。
本批完成M3的连接子步骤，继续沿用[整体功能优先](../superpowers/specs/2026-10-06-starera-vertical-slice-design.md)；没有重跑性能矩阵或宣称完整战斗联机完成。

## 已实现入口与生命周期

- 默认Offline；--server监听loopback:7979，--listen可指定地址，--port 0仅Server分配实际端口；Client用--connect IPv4或localhost。
- --protocol-version默认1；双方匹配并校验nonce、真实SourceConnection的NetworkId后才进入InGame。
- Server生成非零SessionId，接纳时分配单调ConnectionEpoch；这些是连接标识，不是ActorId、账号或恢复凭证。
- 同连接重复Join幂等，不消耗新接纳配额；最多32个已接纳连接，每tick新Join配额64。这个限制不是32连接容量实测。
- 错向Join/Ack显式消费并拒绝来源；断线后cleanup仅计一次Leave。RequestDisconnect、Dispose幂等，只销毁自有World并恢复临时全局设置。
- 在线入口启用后台推进，在场景Awake中禁用旧本地战斗、输入、HUD和离线镜头控制；当前没有在线角色表现或战斗复制。

## RED/GREEN与回归

| 检查 | 实际结果 | 日志/结果 |
|---|---|---|
| 参数Host RED→GREEN | 2通过/13失败→15/15 | .git/research/network-options-host，引用真实生产文件与NUnit用例 |
| Unity参数EditMode | 15/15 | Logs/editmode-20261024-204329-7917.xml |
| 初次RPC编译 | 缺Burst/Math引用，未进入测试 | Logs/playmode-20261024-203457-0625.log；修复程序集引用，不记作行为RED |
| Join行为RED | UDP传输握手先通过，缺应用Join导致1失败 | Logs/playmode-20261024-203758-1406.xml |
| 基础连接GREEN | 3/3 | Logs/playmode-20261024-205118-7523.xml |
| 协议边界RED→GREEN | 6项中3失败→6/6 | Logs/playmode-20261024-211226-7557.xml；211637-6088.xml |
| 在线隔离RED | 旧控制器仍enabled，1失败 | Logs/playmode-20261024-212759-2255.xml |
| 完整PlayMode | 40/40 | Logs/playmode-20261024-213304-0957.xml |
| 相关EditMode | 67/67 | Logs/editmode-20261024-213810-3739.xml |
| 来源校验合成RED→GREEN | 1通过/4失败→5/5 | .git/research/Test-NetworkProvenance.ps1，仅合成元数据 |

协议边界覆盖双向错向RPC销毁，以及真实UDP收齐65条相同Join后在一个consumer tick内处理；修复前误断线，修复后身份、计数与连接保持。测试暂停的只是应用consumer，未模拟UDP或手动推进World。
版本不兼容、双客户端身份区分、重复断线、重新加入Epoch递增和默认World保持均有实际PlayMode用例。

## 普通IL2CPP三进程证据

首次Release构建0 errors/warnings，耗时4分34秒，GUID=3d8abac8917849d6b0d1053e32889960；日志Logs/windows-build-20261024-214531-6720.log。
首次运行Builds/NetworkRuns/udp-20261024-215834-6630通过：Server PID29724、Client PID38076/21764，端口55095，SessionId=5167596938859244477，NetworkId/Epoch均为1/2。
此二进制已归档Builds/Baselines/Release-network-first-20261024，指纹24c4516bdc7115fae0dc494fe1f0602562dab61e91bdc0b3dc7be7e6768bfb70。

构建清理复测仍0 errors/warnings，GUID=e43c9561a3d84a05b13ef400f65e599f；日志Logs/windows-build-20261024-221150-2858.log。
当前运行Builds/NetworkRuns/udp-20261024-221835-0464通过：Server PID28772、Client PID29784/35660，端口65063，SessionId=4922565603602115080，两个Client的NetworkId=1/2、Epoch=1/2。
Server确曾同时active=2，最终joined=2/left=2/active=0/rejected=0；两Client均Join1/Leave1，三进程退出0，耗时约23.02秒。
当前完整运行指纹8ccca65606b49d18029edc7ff0c08208c8a9830994e118f36816cb7d2c69c96d。

三进程均为普通Windows IL2CPP，以-batchmode -nographics运行；Client使用完整Client World而非ThinClient。实际UDP跨进程验证不依赖前台焦点，但不证明画面、键鼠、帧率或Dedicated Server构建。
成功收据同时核验退出码、三方READY/SMOKE日志、GUID、端口、相同SessionId、不同且非零Epoch/NetworkId及运行前后完整指纹；拒绝旧provenance的GUID/指纹/哈希或无效源码修订，不能只凭退出0认定联网。
互斥--server/--connect的实际IL2CPP进程已按预期退出2，日志Builds/NetworkRuns/invalid-options-20261024-222836-0304/player.log；这是预期拒绝，不是成功连接收据。

## 构建来源与临时资产清理

首包记录源码bca6e57，构建时仅runner尚未提交；清理复测包记录dc34fb7，WindowsBuild.cs为验证中的工作区修改。保留原build-source.json的完整状态与前后源码指纹，不将这些记录改成在后续提交重新构建过。
Netcode回调会临时预加载GhostBehaviour排序资产并删除它；首轮在ProjectSettings留下了已不存在的GUID。仅恢复本次构建改动，WindowsBuild现用try/finally恢复构建前预加载列表并SaveAssets。
复测后preloadedAssets为空；ProjectSettings仅换行格式字节差异，Git内容差异为0。编辑器修复为e014c48，未修改包源码；首轮成功证据保留。

## 可复现入口与未完成项

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Build-Windows.ps1 -Configuration Release
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-NetworkSmoke.ps1 -TimeoutSeconds 60
```

后续优先接服务端玩家槽位/Generation、输入所有权、60Hz战斗裁决、ghost状态与关键事件复制，再接预测/校正、时间戳平滑、AOI/Interest。Dedicated模块、可见客户端战斗、弱网、32连接容量及性能专项均未验收；连接成功不能替代这些项目。
