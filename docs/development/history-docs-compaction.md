# 验证文档提交整理

实际操作日期2026-11-05，Asia/Shanghai。用户确认A，允许审核后将本地纯验证文档/清单提交合并到相邻实现提交，模拟截止日保持2026-10-23。

## 范围和结果

- 工作分支feature/graybox-combat，未配置远端，也没有远端跟踪引用；仅更新当前本地分支，其他worktree引用保持原值。
- 从31条docs候选中排除网络框架约束、灰盒runbook、统一快照规则和战斗订阅计划创建；最终合并27条验证记录或清单更新。
- 每个候选先检查实际变更路径，只允许AGENTS.md和docs下Markdown。将其最终树折叠到前一个保留提交，保留该实现提交的主题及身份；连续文档提交依次折入同一个保留提交。
- 功能、修复、测试、设计和计划创建提交均保留。所有验证证据文件及其中实际日期、旧SHA、未验收说明保持原文。
- 原提交数406，整理后379；原410个已抽样时槽逐项一致，按保留顺序重新分配前379槽，剩余31槽。后续新增提交继续正常消费日程。
- author/committer日期一致，Asia/Shanghai偏移+08:00，严格递增，每日最多5条，日期仍在2026-05-22至2026-10-23内；模拟日期不代表实际工作时间。

## 可恢复备份

本机备份目录：C:/Users/Rouming/Desktop/StarEra-history-backups/20261105-docs-155837。

| 文件 | 用途 |
|---|---|
| before.bundle | 完整引用及可达Git对象备份，git bundle verify已通过 |
| commit-calendar.before.json | 重排前时槽表、游标及HEAD |
| Commit-Backdated.before.ps1 | 原单次回溯提交工具 |
| history-candidates.csv | 审核后的27条完整SHA、主题和路径 |
| plan.json | 保留提交及其折入文档SHA清单 |
| sha-map.json | 406项旧新SHA对应关系，含folded标记 |
| commit-calendar.after.json | 重排后的原时槽表及新游标 |
| verification.json | 最终树、提交数、HEAD和校验摘要 |

恢复时同时考虑分支引用与日程游标，不能仅回退分支后继续消费新游标。备份不入仓库，跨设备使用前须另行保管；本次没有发布或推送。

## 核验

原HEAD为9f440e4f1dca504071a9f7c3523d9673cbbac8ee，重排后HEAD为f903e86c32e044e03122d225ce7192402f32cbf0。

两者最终tree均为1d4f0667df30b1d8f97b8e65ac71439d9eb618cd，`git diff --exit-code`退出0。SHA映射406项，其中27项folded；重排前后slots数组410项逐项相等。更新引用前校验HEAD及干净工作区，日程保存失败则恢复原分支与日程。

本记录是历史结构核验，不把历史树一致当作重新执行过游戏测试或IL2CPP构建的证明。原运行证据仍按其旧SHA和实际日期引用，使用SHA映射追踪对应实现。
