# 预测时间映射验证

实际实施与验证日期：2026-10-30。用户已确认A：迁移按tick的Command输入并使用Netcode回滚。本文件仅记录时间基础，后续Command与本地预测闭环见local-prediction-verification.md。Git时间使用模拟日程，不代表实际开发日期。

- CombatGhostState的SimulationTick与SnapshotNetworkTick在同一次Publish写入。网络字段保存ServerTick.SerializedData，战斗时钟从独立起点逐子tick计数；不能把两个数值直接相等或用墙钟映射。
- CombatTickMapping用NetworkTick.TicksSince处理31位回绕，仅接受相对距离不超过256tick；拒绝无效锚点、目标、零战斗tick和ulong上溢/下溢。失败输出零且不修改时钟。
- 纯映射RED：Logs/editmode-20261030-211725-8916.xml，13项中8项因stub返回false而失败；GREEN为211944-1671.xml，13/13通过。
- 真实UDP锚点RED：playmode-20261030-212847-7520.xml，3项中1项因无有效锚点失败；接线后213034-8046.xml锚点断言通过，但既有重入测试初始连接超时。相同源码213143-0516.xml完整3/3通过，超时根因尚未确定，保留失败记录。
- Client门面RED：playmode-20261030-213539-8482.xml，连接后未复制锚点，1项失败；GREEN为213731-0701.xml，1/1通过。此前213400-5103.xml在初始连接超时，不计作有效RED。
- UDP断言同Session两份快照的网络tick差等于战斗tick差，并通过TryMap精确得到后续SimulationTick。Client只复制同份快照的锚点，不混用不同生命或Session的缓存。
- Schema在锚点阶段推进至v3，Command和OwnerPredicted接入后为v5。纯映射是离散tick换算，不替代fraction插值或决定输入目标tick。

最终共享验证：完整EditMode557/557、PlayMode63/63，随后Command生命周期相关3/3。普通Release IL2CPP来源309b27e，三进程UDP目录Builds/NetworkRuns/udp-20261030-230136-2498，具体构建hash、预测重演和纠偏数据见本地预测验证文档。不将本时间基础单独当作完整M3验收。
