# 签名包验证与制作实施计划

> 使用 executing-plans 在现有 feature/graybox-combat 工作树串行执行，按 test-driven-development 保留 RED/GREEN；完成前使用 verification-before-completion。用户于2026-11-06回复“继续”，批准本地启动更新设计。

**目标：** 先提供可独立验证的本地签名包读写基础，签名工具是实际消费者；随后接启动激活。当前8个固定回溯槽不足以交付完整启动事务，不以合并大提交规避限制。

**架构：** 新建无 Unity/Lua/网络依赖的 StarEra.Updates 程序集。严格清单值对象、RSA签名验证、文件包读取分别负责格式、来源及文件边界；成功结果只暴露不可变字符串和数字。制作工具输出同一格式，真实RSA密钥/文件系统测试覆盖跨语言互通。

**技术：** Unity 6000.3.10f1、C# / .NET Standard 2.1、RSA-3072/SHA-256/PKCS#1、PowerShell7、NUnit。仅使用已核对的 .NET 加密及IO API；运行时IL2CPP适配在启动集成批实际验证。

## 执行边界

- 本计划交付设计中的可信包格式和本地读取，保留现有游戏入口；不提前改协议默认值或宣称联网门禁/回退已完成。
- 原始签名验证先于清单解释；清单恰好9行ASCII/LF，脚本严格UTF-8。所有字节边界在分配/执行前检查。
- 路径只允许固定三个文件，拒绝未知项、子目录、包及祖先reparse point。不提供任意Lua启动参数。
- 分发方不得在读取时改写文件；跨文件变化须由长度/哈希/签名检出。校验结果持有内存快照，不保留开放流或延迟重读文件。
- 私钥只由操作者在仓库外保存，工具不生成仓库默认密钥、不打印私钥；测试临时生成并清理。

## 1. 程序集与清单

文件：`Assets/StarEra/Runtime/Updates/StarEra.Updates.asmdef`、配套目录/meta；修改`Assets/StarEra/Tests/EditMode/StarEra.EditMode.Tests.asmdef`增加引用。先解析JSON、核对依赖无环，和现有启动选项测试一起编译后提交程序集批次。

新增`Runtime/Updates/UpdateManifest.cs`及`Tests/EditMode/UpdateManifestTests.cs`与meta，API：

```csharp
UpdateManifest.Parse(byte[] bytes);
manifest.KeyId; manifest.Sequence; manifest.MinimumClient;
manifest.Protocol; manifest.Presentation; manifest.Resources;
manifest.HudBytes; manifest.HudSha256;
manifest.RequireCompatible(string client, int protocol, int presentation, string resources);
```

- [x] 写可编译骨架及失败行为测试；有效清单应返回所有值，当前骨架拒绝有效输入形成RED。
- [x] 测试字段缺失/重复/换序、BOM/CRLF/无尾LF、非ASCII、整数符号/前导零/溢出、哈希大小写、版本三分量和边界、空/超长输入。
- [x] 实现固定字段解析和不可变属性，验证最低客户端逐分量比较，协议/ABI/内容精确匹配。
- [x] 用下列命令确认RED/GREEN；通过后显式暂存源码、测试和meta，使用既有回溯脚本提交。

```powershell
rtk proxy pwsh -NoProfile -File Tools/Unity/Run-Tests.ps1 -Mode EditMode -Filter StarEra.Tests.UpdateManifestTests
```

## 2. 验签与内存快照

新增`Runtime/Updates/SignedUpdatePackage.cs`、`Tests/EditMode/SignedUpdatePackageTests.cs`及meta，API：

```csharp
SignedUpdatePackage.Verify(byte[] manifest, byte[] signature, byte[] hud,
    string keyId, RSAParameters publicKey, string client,
    int protocol, int presentation, string resources);
package.Manifest; package.Id; package.Script;
```

- [x] 测试动态生成3072位RSA，真实签名最小HUD；骨架拒绝合法包，先观察RED。
- [x] 覆盖错钥/错key ID、改清单/签名/脚本、签名长度、文件长度、严格UTF-8与上限、签名有效但清单不兼容、修改调用方数组不影响已返回结果。
- [x] 先检查有界长度，固定RSA密钥位数和公开参数，再验证原始字节签名，之后解析清单、比较兼容与哈希并严格解码。包ID为清单SHA-256小写hex。
- [x] 运行过滤`StarEra.Tests.SignedUpdatePackageTests`确认GREEN，再按源码/测试一批提交；不开放绕过签名的public构造器。

## 3. 本地文件读取

新增`Runtime/Updates/LocalUpdatePackage.cs`、`Tests/EditMode/LocalUpdatePackageTests.cs`及meta：

```csharp
LocalUpdatePackage.Read(string directory, string keyId, RSAParameters publicKey,
    string client, int protocol, int presentation, string resources);
```

- [x] 先用真实临时目录及RSA包写RED。覆盖合法包、缺项/额外项/子目录、空/超大文件、目录及祖先junction、删文件后保持快照；文件symlink夹具另行探测因权限未建立，不能记为实际通过。
- [x] 实现逐层路径验证，枚举项限定固定名称，按固定上限读取；使用FileShare.Read拒绝并发写入/删除，所有流在异常路径Dispose。验证完成后返回同一内存快照。
- [x] Windows junction测试实际通过，文件symlink权限限制保留。
- [x] 运行过滤`StarEra.Tests.LocalUpdatePackageTests`，确认GREEN、临时目录清理和Git差异后提交。

## 4. 制作工具与互通

新增`Tools/Updates/New-SignedPackage.ps1`及`Test-SignedPackage.ps1`。制作工具参数为ScriptPath、PrivateKeyPath、OutputPath、KeyId、Sequence、MinimumClient、Protocol、Presentation、Resources，输出目录必须不存在；错误时不留下可投递半包。

- [x] 测试脚本先准备临时RSA PEM与脚本，调用尚不存在的制作工具观察RED。
- [x] 制作工具使用仓库外私钥，验证参数和有界脚本后生成原始清单，签名后输出固定三文件，私钥不落输出目录。
- [x] 测试工具用实际C#源码`Add-Type -Path`加载验证器，与Unity运行时共享实现；读取输出，断言文本/身份，再篡改脚本确认拒绝。拒绝输出覆盖、仓库内私钥、无效参数/UTF-8及public-only/短私钥。
- [x] 跑`rtk proxy pwsh -NoProfile -File Tools/Updates/Test-SignedPackage.ps1`，确认实际互通通过后提交两脚本，实际PowerShell7.6.9，工具最低7.4。

## 5. 回归和后续接线

- [x] 完整EditMode648/648及Lua会话PlayMode4/4通过；原始XML/log见下表，不将Editor密码算法结果当作IL2CPP证明。
- [x] 更新本计划勾选和AGENTS.md实际状态，按两文档一批提交；`rtk git diff --check`通过，日期由既有脚本串行消费。提交后复核游标，后续日程选择仍待回复。
- 后续实施顺序固定为：构建可信公钥与内容身份 → 事务状态/文件锁/原子替换及故障注入 → 真实Lua预检 → bootstrap门禁和HUD内存源 → 服务器握手兼容 → 两端IL2CPP原生更新/回退矩阵。启动门禁接线完成前不能允许游戏读取incoming。
- 完整事务需要更多原子提交。用尽日程之前列出可审核的本地低价值记录候选；只在已有授权范围内整理，保留备份、SHA映射及最终树一致证明；无可整理范围则明确报告约束冲突。

## 实际验证记录

实际日期2026-11-06，来源工作树feature/graybox-combat。文件位于忽略目录Logs；提交日期为模拟日程，不代表实际工作日期。

| 范围 | XML/log | 结果 |
|---|---|---|
| 清单RED/GREEN | editmode-20261106-155530-7672 / 155743-7903 | 4失败 → 23/23 |
| 验签RED | editmode-20261106-160006-5490 | 5失败，骨架拒绝合法包 |
| Mono测试密钥错误 | editmode-20261106-160216-3788 | 9失败，生成了1024位密钥 |
| 验签GREEN | editmode-20261106-160621-3644 | 9/9 |
| 本地读取首次导入 | editmode-20261106-161024-0617 | 0测试，meta GUID长度错误，不记通过 |
| 本地读取RED/GREEN | editmode-20261106-161239-3221 / 161632-3674 | 10失败 → 10/10 |
| 完整EditMode首次 | editmode-20261106-162036-4141.log | 600秒总时限超时，无有效XML |
| Lua会话PlayMode | playmode-20261106-163226-7913 | 4/4 |
| 完整EditMode重跑 | editmode-20261106-163445-2108 | 648/648，0失败/跳过 |

完整重跑指定`-TimeoutSeconds 1800`，实际测试执行553.0199393秒；500实体4200tick回放单项276.572841秒。首次超时不能仅凭最后一条日志归因；最后DOTS依赖日志由现有故障注入测试显式预期，重跑原断言全部通过。

Mono独立探针Logs/RsaSizingProbe.cs/.exe复现：`RSA.Create(); KeySize=3072`实际模数128字节/签名128字节；`new RSACryptoServiceProvider(3072)`为384/384。测试改显式构造并检查模数，关闭持久化；运行时从公钥参数导入，不生成密钥且仍限定3072位。

Tools/Updates/Test-SignedPackage.ps1实际退出0，输出`Signed package interoperability: PASS`，包含合法包、改脚本/签名、拒绝覆盖、仓库内私钥、public-only和短私钥、版本和UTF-8/长度错误。测试用临时密钥并清理，不保存私钥夹具。文件symlink夹具未获权限；目录和祖先junction测试实际通过。独立审查派发两次失败，没有有效审查报告。

制作入口示例（私钥和HUD由操作者准备，输出的父目录必须已经存在，输出目录必须不存在）：

```powershell
rtk proxy pwsh -NoProfile -File Tools/Updates/New-SignedPackage.ps1 `
  -ScriptPath "C:/StarEraRelease/hud.lua" -PrivateKeyPath "C:/StarEraKeys/release.pem" `
  -OutputPath "C:/StarEraRelease/package-1" -KeyId release-1 -Sequence 1 `
  -MinimumClient 0.1.0 -Protocol 2 -Presentation 1 -Resources <实际内容SHA256>
rtk proxy pwsh -NoProfile -File Tools/Updates/Test-SignedPackage.ps1
```

协议2和内容SHA256目前只作为包字段/测试输入；游戏默认协议仍为1，未接可信构建配置或启动消费者。不得把示例包直接当作已在游戏激活的版本。下一步先解决回溯日程容量，再按设计接事务与原生验证。
