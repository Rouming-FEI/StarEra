param(
    [string]$ProjectPath = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent),
    [string]$EditorPath = 'C:/Program Files/Unity 6000.3.10f1/Editor/Unity.exe'
)
$ErrorActionPreference = 'Stop'
$taskProject = (Resolve-Path -LiteralPath $ProjectPath).Path
if (Get-CimInstance Win32_Process -Filter "Name = 'Unity.exe'" | Where-Object {
    $_.CommandLine -and $_.CommandLine.Contains($taskProject, [StringComparison]::OrdinalIgnoreCase)
}) { throw 'Close this project Editor before generating Lua bridges.' }
$taskLog = Join-Path $taskProject ('Logs/lua-generate-' + (Get-Date -Format 'yyyyMMdd-HHmmss-ffff') + '.log')
New-Item -ItemType Directory -Path (Split-Path $taskLog -Parent) -Force | Out-Null
$taskArgs = @('-batchmode', '-projectPath', $taskProject, '-executeMethod', 'StarEra.Editor.LuaBuild.Generate', '-logFile', $taskLog)
$taskQuoted = $taskArgs | ForEach-Object {
    if ($_.Contains('"')) { throw 'Unexpected quote in Editor argument.' }
    '"' + $_ + '"'
}
$taskProcess = Start-Process -FilePath $EditorPath -ArgumentList $taskQuoted -WindowStyle Hidden -PassThru
Write-Output "Unity PID=$($taskProcess.Id); log=$taskLog"
if (-not $taskProcess.WaitForExit(600000)) { Stop-Process -Id $taskProcess.Id; throw 'Bridge generation timed out.' }
$taskText = Get-Content -LiteralPath $taskLog -Raw
if ($taskProcess.ExitCode -ne 0 -or $taskText -notmatch '\[StarEra.Lua\] GENERATED' -or $taskText -match 'error CS|Exception:') {
    throw "Bridge generation failed; log=$taskLog"
}
Write-Output 'Lua bridge generation: PASS'
