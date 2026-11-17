param([Parameter(Mandatory)][string]$ProjectPath)
$ErrorActionPreference = 'Stop'
$taskProject = [IO.Path]::GetFullPath($ProjectPath)
if (Test-Path -LiteralPath $taskProject) { throw 'Use a new probe path to preserve previous evidence.' }
$taskRepo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$taskCache = Join-Path $taskRepo 'Builds/XluaProbeDownloads'
New-Item -ItemType Directory -Path $taskCache -Force | Out-Null
$taskSourceSha = '161a6757af2ac30049e9c863534086430a12cb53'
$taskArchives = @(
    @{ Name='source.zip'; Hash='3961D7112CEFEFEDE895762D4AB8B0C2130047974F4E5AB476C551BADD387EA3'
       Uri="https://codeload.github.com/Tencent/xLua/zip/$taskSourceSha" },
    @{ Name='lua53-win.tgz'; Hash='96990FC724239C53837E83F01E27F12F922B6F62A5EF97B4C4FE8286602FD542'
       Uri='https://github.com/Tencent/xLua/releases/download/v2.1.16_ndkr21b_with_win/lua53_v2.1.16_ndkr21b_with_win.tgz' }
)
foreach ($taskArchive in $taskArchives) {
    $taskFile = Join-Path $taskCache $taskArchive.Name
    if (-not (Test-Path -LiteralPath $taskFile)) { Invoke-WebRequest -Uri $taskArchive.Uri -OutFile $taskFile }
    if ((Get-FileHash -LiteralPath $taskFile -Algorithm SHA256).Hash -cne $taskArchive.Hash) {
        throw "Pinned archive hash mismatch: $taskFile"
    }
    $taskEntries = @(& rtk proxy tar -tf $taskFile)
    if ($LASTEXITCODE -ne 0 -or $taskEntries.Count -eq 0 -or
        @($taskEntries | Where-Object { $_ -match '(^/|^[A-Za-z]:|(^|/)\.\.(/|$))' }).Count) {
        throw 'Archive listing failed or contains unsafe paths.'
    }
}
foreach ($taskDir in @('Assets/XLua', 'Assets/Plugins/x86_64', 'Assets/Editor',
    'Assets/BridgePreserve', 'Packages', 'ProjectSettings', 'Evidence/scripts', 'SourceArchive', 'NativeArchive')) {
    New-Item -ItemType Directory -Path (Join-Path $taskProject $taskDir) -Force | Out-Null
}
Expand-Archive -LiteralPath (Join-Path $taskCache 'source.zip') -DestinationPath (Join-Path $taskProject 'SourceArchive')
& rtk proxy tar -xzf (Join-Path $taskCache 'lua53-win.tgz') -C (Join-Path $taskProject 'NativeArchive')
if ($LASTEXITCODE -ne 0) { throw 'Native archive extraction failed.' }
$taskSource = Join-Path $taskProject ("SourceArchive/xLua-$taskSourceSha")
Copy-Item -LiteralPath (Join-Path $taskSource 'Assets/XLua/Src') -Destination (Join-Path $taskProject 'Assets/XLua/Src') -Recurse
Copy-Item -LiteralPath (Join-Path $taskSource 'LICENSE.TXT') -Destination (Join-Path $taskProject 'Evidence/XLua-LICENSE.TXT')
Copy-Item -LiteralPath (Join-Path $taskProject 'NativeArchive/Plugins/x86_64/xlua.dll') `
    -Destination (Join-Path $taskProject 'Assets/Plugins/x86_64/xlua.dll')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ProbeApi.cs') -Destination (Join-Path $taskProject 'Assets/XLua/Src/ProbeApi.cs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LuaBridgeProbe.cs') -Destination (Join-Path $taskProject 'Assets/LuaBridgeProbe.cs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ProbeBuild.cs') -Destination (Join-Path $taskProject 'Assets/Editor/ProbeBuild.cs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'BridgePreserve.xml') -Destination (Join-Path $taskProject 'Assets/BridgePreserve/link.xml')
Copy-Item -LiteralPath (Join-Path $taskRepo 'ProjectSettings/ProjectVersion.txt') -Destination (Join-Path $taskProject 'ProjectSettings/ProjectVersion.txt')
[IO.File]::WriteAllText((Join-Path $taskProject 'Packages/manifest.json'),
    '{"dependencies":{"com.unity.modules.jsonserialize":"1.0.0"}}', [Text.UTF8Encoding]::new($false))
$taskLua = "local M = {}`nfunction M.title(api, hp)`n return 'v1:' .. api:Describe(hp)`nend`nreturn M`n"
[IO.File]::WriteAllText((Join-Path $taskProject 'Evidence/scripts/ui.lua'), $taskLua, [Text.UTF8Encoding]::new($false))
[ordered]@{ sourceRevision=$taskSourceSha; archives=$taskArchives
    nativeHash=(Get-FileHash -LiteralPath (Join-Path $taskProject 'Assets/Plugins/x86_64/xlua.dll')).Hash } |
    ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskProject 'Evidence/dependency-source.json') -Encoding utf8
Write-Output "Probe prepared: $taskProject"
