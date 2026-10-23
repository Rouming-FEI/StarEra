# 启动更新与剩余功能 Implementation Plan

**Goal:** 补齐非验收功能：启动事务、Lua表现消费者、资源版本选择、可重复构建和发布入口。
**Architecture:** 沿用2026-11-06已批准设计。纯C#更新事务负责文件锁、重验、暂存、pending/confirmed与回退；Unity入口负责真实Lua预检、资源就绪后联网与场景加载。服务端只校验兼容元数据。
**Tech Stack:** 当前已锁定Unity/NfE/Addressables/xLua；RSA-3072、PowerShell7。

执行采用writing-plans、executing-plans及TDD。性能/容量专项继续后置；功能检查仍必须执行。回溯日程只余一个槽，不改历史或截止日，本批暂留工作区供审查。

## 1. 有界启动事务

- [x] 新增Runtime/Updates/UpdateTransaction.cs、UpdateState.cs、UpdateFiles.cs；实际临时目录覆盖首次启动、升级、坏签名/脚本、降级、pending恢复、锁与原子写入失败。
- [x] 使用已验证LocalUpdatePackage读取，复制后重验；返回内存脚本，正式场景不重读incoming。
- [x] 用现有Run-Tests.ps1筛选StartupUpdate测试先确认RED，再实现并确认GREEN。

## 2. 可信构建与兼容协议

- [x] Tools/Updates生成仓库外公钥对应的可信配置与实际Addressables文件内容身份；缺少配置的正式构建失败。
- [x] 检索全部SessionJoinRequest/SessionConfiguration调用点；协议升级为2，新增ABI、脚本序号和资源SHA256，服务端在InGame前拒绝不兼容值。
- [x] 新增真实UDP兼容回归，保留旧测试的显式受控兼容身份。

## 3. Unity门禁与资源版本

- [x] 新增空Startup场景与启动协调器：选择并预检Lua、初始化Addressables/加载签名内容catalog、再连接和加载GrayboxCombat。
- [x] Dedicated与显式server不启动Lua；benchmark/旧smoke使用受控内置路径。
- [x] 增加签名完整内容包：固定根文件与content子目录，逐文件验证有界列表/哈希，拒绝链接与越界路径；版本在进入游戏前固定。
- [x] 启动失败回退上一个完整脚本/资源组合，正式HUD显式消费已选择脚本。

## 4. Lua剩余消费者

- [x] 任务引导根据只读战斗快照/权威事件推进展示，不增加奖励或权威任务裁决。
- [x] 技能表现由Lua返回有界表现参数，C#持有视图和计时；按事件/动作切换调用，避免每实体每帧跨语言。
- [x] 场景启停和错误释放真实Lua回调，错误回退C#表现。

## 5. 构建发布入口

- [x] 平台无关PowerShell入口依次准备依赖、测试、内容、可信配置、两端IL2CPP、产物哈希和制包，任一步失败停止。
- [x] 提供可选手动GitHub Actions适配（Windows自托管Unity runner）与Windows Dedicated部署启动脚本；外部平台/主机凭据不写入仓库。
- [x] 发布显式指定目的地并核对产物，保存版本和来源清单；本轮不宣称真实远端发布成功。

## 6. 回归与记录

- [x] 定向EditMode/PlayMode、完整回归、两端实际IL2CPP和更新/回退smoke，按实际环境记录结果。
- [x] 检查asmdef依赖、meta配对、git diff --check；保留未达标性能项。
