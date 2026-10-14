param([string]$ProjectPath = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent))
$ErrorActionPreference = 'Stop'
$taskProject = (Resolve-Path -LiteralPath $ProjectPath).Path
if (Get-CimInstance Win32_Process -Filter "Name = 'Unity.exe'" | Where-Object {
    $_.CommandLine -and $_.CommandLine.Contains($taskProject, [StringComparison]::OrdinalIgnoreCase)
}) { throw 'Close this project Editor before preparing Lua.' }
$taskStage = Join-Path $taskProject ('Builds/LuaPreparation/' + (Get-Date -Format 'yyyyMMdd-HHmmss-ffff'))
& (Join-Path $taskProject 'Tools/LuaProbe/Prepare-Probe.ps1') -ProjectPath $taskStage
$taskSourceSha = '161a6757af2ac30049e9c863534086430a12cb53'
$taskSource = Join-Path $taskStage ("SourceArchive/xLua-$taskSourceSha")
$taskGenerated = Join-Path $taskProject 'Assets/StarEra/GeneratedLua'
if (Test-Path -LiteralPath $taskGenerated) {
    throw 'GeneratedLua already exists. Keep it intact; inspect the dependency record before updating.'
}
New-Item -ItemType Directory -Path (Join-Path $taskGenerated 'Plugins/x86_64') -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $taskSource 'Assets/XLua/Src') -Destination (Join-Path $taskGenerated 'Src') -Recurse
Copy-Item -LiteralPath (Join-Path $taskSource 'LICENSE.TXT') -Destination (Join-Path $taskGenerated 'LICENSE.TXT')
Copy-Item -LiteralPath (Join-Path $taskStage 'Assets/Plugins/x86_64/xlua.dll') -Destination (Join-Path $taskGenerated 'Plugins/x86_64/xlua.dll')
Copy-Item -LiteralPath (Join-Path $taskProject 'Tools/LuaProbe/BridgePreserve.xml') -Destination (Join-Path $taskGenerated 'link.xml')
$taskCore = Join-Path $taskGenerated 'Src/Xlua.Core.asmdef'
$taskConfig = Get-Content -LiteralPath $taskCore -Raw | ConvertFrom-Json
$taskConfig.references = @('StarEra.Lua.Api')
$taskConfig | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $taskCore -Encoding utf8
$taskFiles = [ordered]@{}
foreach ($taskFile in Get-ChildItem -LiteralPath $taskGenerated -File -Recurse) {
    $taskRelative = [IO.Path]::GetRelativePath($taskGenerated, $taskFile.FullName).Replace('\','/')
    $taskFiles[$taskRelative] = (Get-FileHash -LiteralPath $taskFile.FullName -Algorithm SHA256).Hash
}
$taskRecord = [ordered]@{ sourceRevision=$taskSourceSha; version='2.1.16'; lua='5.3'; platform='Windows-x64'
    nativeSha256='4D7426D6211131F28AE5373A3401EDB1A5BE6C968C44B1353591595DB80FC471'
    adaptation='Core references only the project presentation ABI; generated bridges share Core.'; files=$taskFiles }
$taskRecord | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskGenerated 'dependency-source.json') -Encoding utf8
Write-Output "Pinned Lua dependency prepared: $taskGenerated"
Write-Output 'Next: run the Unity LuaBuild.Generate entry before tests or Player builds.'
