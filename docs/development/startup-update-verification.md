# 启动更新与剩余功能实现记录

实际实施与验证日期2026-11-09至2026-11-10，Asia/Shanghai，工作树feature/graybox-combat。基线HEAD为9cfa435；本批按用户授权统一提交，沿用固定回溯日程，未推送或合并。Git模拟日期不代表实施日期。

## 已接入的数据路径

普通Player先进入Startup空场景。启动事务验证本地incoming包、复制后重验、保留pending与previous，真实xLua预检成功且Addressables内容就绪后才确认版本、创建客户端网络World并加载GrayboxCombat。脚本使用不可变内存文本；不从incoming再次执行。Dedicated和显式server只读取可信构建身份，不启动Lua。

纯C#事务包含独占文件锁、同卷状态原子替换、故障边界、降级/重复包拒绝、坏包/坏Lua回退、pending恢复与有界包保留。异步资源激活期间保留锁，Confirm/Reject/Dispose释放，避免另一客户端把仍在启动的pending误当作崩溃残留。

脚本包沿用签名九行清单和固定三个文件。完整内容包额外包含content目录，resources字段绑定按ordinal相对路径与每文件SHA256形成的目录身份。限制512文件、单文件256MiB、总2GiB、路径长度/深度；拒绝链接。激活后的内容文件保持只读租约，catalog请求的bundle只能映射到已验证目录。本次进程固定同一资源版本。

构建配置来自仓库外RSA公钥与实际Addressables内容，缺配置则构建失败；普通Player打包后再次核对随包内容身份。协议默认升为2，握手携带表现ABI、脚本序号与资源身份；服务端在InGame前检查ABI/资源精确匹配和最低脚本版本。

Lua现在消费HUD、客户端训练引导和技能表现。引导只消费权威快照信号并组织提示，不裁决任务进度或奖励；技能返回有界颜色/挥剑参数，按动作缓存，C#持有视图。场景启停释放回调和环境，异常回退C#表现。

## 自动化结果

以下证据位于忽略目录Logs，不将失败、编译错误或Host结果当成原生通过。

| 范围 | 证据 | 结果 |
|---|---|---|
| 启动事务RED | editmode-20261109-222453-8796.xml | 11项失败，缺少实现 |
| 启动事务GREEN | editmode-20261109-222805-9447.xml | 11/11 |
| 兼容策略RED/GREEN | editmode-20261109-223118-5431 / 223436-8845.xml | 2失败 → 含启动参数19/19 |
| 内容校验RED/GREEN | editmode-20261109-223601-2707 / 223939-8997.xml | 4失败 → 含事务15/15 |
| Lua任务/技能RED | playmode-20261109-224638-6769.xml | 4失败 |
| Lua编译阻碍 | playmode-20261109-224946-7969.log | 缺Mathematics引用，零测试，不记通过 |
| Lua任务/技能GREEN | playmode-20261109-225108-9398.xml | 4/4 |
| 完整PlayMode | playmode-20261109-225422-8736.xml | 115/115，0失败/跳过 |
| 保留锁RED/GREEN | Tools/Updates/Test-ActivationLock.ps1 | 实际文件复现第二启动未阻塞 → PASS |
| 制包/可信配置 | Tools/Updates/Test-StartupTools.ps1 | 4个真实文件/临时RSA用例通过 |
| 发布工具 | Tools/Release/Test-ReleaseTools.ps1 | 8个真实文件用例通过 |

完整PlayMode包含真实UDP的脚本下限、ABI和内容拒绝，以及正常版本加入；只有本机功能证据，不代表弱网或容量验收。锁修复后的相关EditMode及原生构建/更新矩阵结果在本页后续记录。

## 原生证据与路径修复

第一轮两端Release IL2CPP均Succeeded，0错误/警告。Client日志windows-player-build-20261109-232635-8478.log，GUID841190b6240d4ba8be04f307c818d09e；Server日志windows-server-build-20261109-233900-0300.log，GUIDaf2095827bde43ffaf6a98f374fc6fd6。来源HEAD仍为9cfa435，build-source记录本批实际未提交文件与构建前后指纹，不能把这些功能归到基线提交。

Builds/NetworkRuns/startup-release-20261109实际Dedicated与两个普通Client三进程UDP通过，joined=2、left=2、事件pending=0；两端输入确认、预测恢复和远端Catmull保持通过。Dedicated实际无xlua.dll和Lua.Client，Core托管元数据仍可能存在。

同一Client二进制在C:/Users/Rouming/AppData/Local/Temp/se-matrix-20261109完成7个原生用例：内置0、合法脚本1、改脚本回退1、坏Lua回退1、脚本/完整内容4、改incoming内容仍用已封存4、pending恢复1。每轮实际加载chunk-0-0并检查HUD文本、二进制指纹及退出码；matrix-results.json与各轮runner-validation保留。Builds/Release-0.1.0-local-proof为该轮真实两端签名产物，验签/完整文件核对和Publish预览通过；没有执行外部发布。

较深Builds/StartupRuns/matrix-20261109目录中的联合资源包最初失败并正确回退1：目录归档时加入64字符hex ID后超过Windows常见路径长度。短目录同二进制成功，进一步计算默认persistentDataPath也可能到260字符，不能仅把问题归为测试路径。新增Tools/Updates/Test-PackagePaths.ps1先观察路径测试失败，再改为43字符无损Base64url目录名；状态/签名/网络仍保留完整SHA256，不截断身份。默认样本归档路径由260缩为239字符，重新读取须匹配完整包ID。任意更长的用户自定义根路径仍可能受平台限制，失败时保留旧版本。

路径修改前的完整EditMode日志editmode-20261110-000017-9825由主代理主动停止以避免继续验证旧布局，无XML，不记通过。路径修复后完整editmode-20261110-000323-1737.xml为668/668、0失败/跳过；定向editmode-20261109-230054-2810.xml为79/79；后补启动/Lua场景/握手PlayMode为playmode-20261109-230909-8935.xml，10/10。测试生成的TMP字距缓存已核对并清理，不混入交付。

路径修复后的原生重建与矩阵结果另记，不把上述旧GUID的通过冒充最终源码重建。所有性能、容量、人工视觉/手感、长时内存与有效独立审查仍保持未验收。

## 最终源码重建与复核

路径修复后的普通Player构建windows-player-build-20261110-001635-7023.log成功，GUID1668da8faef84adfb44d954058b41b0c，Release IL2CPP/OptimizeSpeed，0错误/警告。最终Dedicated构建windows-server-build-20261110-003350-5937.log成功，GUIDe777bea7a8c54c71b89d3edbfbfd8bc7，同为0错误/警告。两端build-source记录实际未提交源码和独立指纹。

C:/Users/Rouming/AppData/Local/Temp/starera-default-path-20261110复跑最终Player的全部7个更新/回退用例通过，包含真实catalog和地图chunk加载。目录位于更长的用户临时根下；完整内容归档使用43字符Base64url，签名与状态保留64字符hex身份。原失败目录和旧矩阵均保留，不拼接成通过。

Builds/NetworkRuns/startup-final-20261110最终Dedicated+两个普通Client真实UDP回归通过，3进程、joined=2、left=2。完整EditMode668/668、完整PlayMode115/115与后补启动/握手10/10均为零失败/跳过；PlayMode完整运行早于纯更新文件路径修复，后者由完整EditMode与最终原生矩阵覆盖。

所有新增Unity资产meta齐全、GUID无重复，10个项目程序集依赖无环；PowerShell解析及git diff --check通过。启动工具4项、发布工具8项、异步激活锁和无损短路径实际文件回归均通过。CI流水线先生成桥接及Addressables内容再运行测试，干净检出不依赖预先存在的内容目录；云端runner仍未实际配置或执行。

最终两端实际产物已制作为Builds/Release-0.1.0-final-proof，RSA签名、完整文件集合、长度/哈希和两端运行源码身份核对通过。Publish-Release只执行验签与目的地预览，没有复制到外部发布目录。此为临时local-proof公钥的本地构建产物，正式发行须重新导入发行公钥及对应签名配置。

原生headless退出日志保留Addressables在途加载退出提示，未开展长时间资源/内存专项，不宣称全局无泄漏。正式视觉/手感、性能目标、32连接容量、远端部署与真实发布仍不在本轮完成结论中。用户于2026-11-10授权将本批成果统一提交，使用固定模拟日程最后1槽2026-10-23T20:59:25+08:00；不压缩历史或延长截止日，后续新增提交须先解决日程已耗尽的约束。

## 使用入口

- Tools/Updates/Prepare-StartupTrust.ps1：公钥、key ID、内容身份与服务器脚本下限。
- Tools/Updates/New-SignedPackage.ps1：HUD包；New-ContentUpdate.ps1：完整脚本/内容包。
- Tools/Updates/Run-StartupSmoke.ps1与Run-StartupMatrix.ps1：同一IL2CPP二进制的更新、篡改拒绝与恢复。
- Tools/Release/Invoke-Release.ps1：依赖、测试、内容、两端构建、签名制包、产物验证；发布和部署步骤见release-runbook.md。

本批沿用已选定的本地签名目录分发，不引入HTTP下载/对局中切版。GitHub Actions为可选手动适配，仓库尚无remote或已配置runner，未宣称云端运行或真实远端发布。子代理通道连续返回空任务，已弃用；本批为主代理自查和运行证据，没有有效独立代码审查报告。
