# 本地构建、签名制包与部署入口

实现日期2026-11-09。本页记录工具使用，不代表CI已运行、已远端部署或性能验收通过。

## 环境

Windows PowerShell7.4+、rtk、Unity6000.3.10f1及Windows IL2CPP/Dedicated支持、MSVC/SDK和有效Unity许可证。干净检出由Prepare-Lua准备固定依赖，Generate-Lua生成桥接，Build-StreamingContent生成地图内容。

签名者自行在仓库外保管RSA-3072私钥；构建仅导入对应公钥。没有内置发行私钥。CI通过secret写入runner临时目录并在finally清理；不要在不可信PR上运行带签名凭据的任务。

## 一次完整本地流水线

```powershell
rtk proxy pwsh -NoProfile -File Tools/Release/Invoke-Release.ps1 `
  -Version 0.1.0-local1 -PublicKeyPath C:/StarEraKeys/release-public.pem `
  -SigningKeyPath C:/StarEraKeys/release-private.pem -KeyId release-1 `
  -OutputPath C:/StarEraReleases/0.1.0-local1
```

父目录须存在，版本目录须不存在。依次执行依赖、桥接、EditMode、PlayMode、Addressables、可信配置、普通及Dedicated IL2CPP、签名制包和文件复核。任一步失败停止，不能用旧目录的存在代替成功。原始Unity证据保留Logs，打包包含两端build-summary/build-source和第三方许可。

`release-manifest.json`记录版本、两端来源/GUID、每个产物的相对路径/长度/SHA256，`release-manifest.sig`签署原始清单。验证先验签，再比对完整文件集合；多余、缺失或篡改文件均失败。

## 发布与启动

```powershell
rtk proxy pwsh -NoProfile -File Tools/Release/Publish-Release.ps1 `
  -PackagePath C:/StarEraReleases/0.1.0-local1 `
  -PublicKeyPath C:/StarEraKeys/release-public.pem `
  -DestinationPath D:/StarEraDeploy/0.1.0-local1
```

默认只验证并显示目的地。显式追加`-Publish`才复制到同文件系统暂存目录，复核后移动到不可覆盖的版本目录。此入口适用于本地或已挂载部署目录，不会自动创建远端账号、开放防火墙或发送凭据。

```powershell
rtk proxy pwsh -NoProfile -File D:/StarEraDeploy/0.1.0-local1/Start-Dedicated.ps1 `
  -Listen 0.0.0.0 -Port 7979 -LogPath D:/StarEraLogs/server.log
```

默认只监听127.0.0.1；远端主机、对外地址及网络配置由部署方明确设置。脚本输出PID与日志，可用`-Wait`等待并检查退出码。

## 可选GitHub Actions适配

`.github/workflows/release.yml`只允许手动触发，使用`self-hosted, Windows, X64, starera-unity` runner标签，串行构建，失败不上传成功产物。配置`STARERA_SIGNING_PRIVATE_PEM`、`STARERA_SIGNING_PUBLIC_PEM` secrets及`STARERA_SIGNING_KEY_ID`、`STARERA_UNITY_EDITOR` variables；runner须具备上述工具链和许可。仓库当前未配置remote，本轮未触发云端任务。

该工作流上传已验证构建artifact；真实部署由显式发布入口执行。CI平台适配可替换，通用流水线不依赖GitHub API。

## 工具回归

```powershell
rtk proxy pwsh -NoProfile -File Tools/Release/Test-ReleaseTools.ps1
rtk proxy pwsh -NoProfile -File Tools/Updates/Test-StartupTools.ps1
```

测试使用临时真实文件与临时RSA密钥，覆盖篡改、额外文件、拒绝覆盖、预览及显式复制。合成夹具不代表Unity构建或真实发布结果；实际功能与原生结果另记启动更新验证文档。
