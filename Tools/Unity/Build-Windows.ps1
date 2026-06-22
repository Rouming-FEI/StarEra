param(
    [string]$ProjectPath = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent),
    [string]$EditorPath = 'C:/Program Files/Unity 6000.3.10f1/Editor/Unity.exe',
    [ValidateRange(1, 7200)][int]$TimeoutSeconds = 1800
)
$ErrorActionPreference = 'Stop'
$taskProject = (Resolve-Path -LiteralPath $ProjectPath).Path
if (-not (Test-Path -LiteralPath $EditorPath)) { throw "Editor missing: $EditorPath" }
$taskActive = Get-CimInstance Win32_Process -Filter "Name = 'Unity.exe'" |
    Where-Object { $_.CommandLine -and $_.CommandLine.Contains($taskProject, [StringComparison]::OrdinalIgnoreCase) }
if ($taskActive) { throw 'This project is already open in Unity; close it before building.' }
$taskLogs = Join-Path $taskProject 'Logs'
New-Item -ItemType Directory -Path $taskLogs -Force | Out-Null
$taskLog = Join-Path $taskLogs ('windows-build-' + (Get-Date -Format 'yyyyMMdd-HHmmss-ffff') + '.log')
$taskSummary = Join-Path $taskProject 'Builds/Windows/build-summary.json'
if (Test-Path -LiteralPath $taskSummary) { Remove-Item -LiteralPath $taskSummary }
$taskArguments = @('-batchmode', '-projectPath', $taskProject,
    '-executeMethod', 'StarEra.Editor.WindowsBuild.Build', '-logFile', $taskLog)
$taskQuoted = @($taskArguments | ForEach-Object {
    if ($_.Contains('"')) { throw 'Unexpected quote in Unity argument.' }
    '"' + $_ + '"'
})
$taskProcess = Start-Process -FilePath $EditorPath -ArgumentList $taskQuoted -WindowStyle Hidden -PassThru
Write-Output "Unity PID: $($taskProcess.Id); build log: $taskLog"
if (-not $taskProcess.WaitForExit($TimeoutSeconds * 1000)) {
    Stop-Process -Id $taskProcess.Id
    throw "Unity build timeout; log: $taskLog"
}
Write-Output "Unity exit code: $($taskProcess.ExitCode)"
if ($taskProcess.ExitCode -ne 0) { throw "Unity build failed; log: $taskLog" }
if (-not (Test-Path -LiteralPath $taskSummary)) { throw 'No build summary was produced.' }
$taskReport = Get-Content -LiteralPath $taskSummary -Raw | ConvertFrom-Json
$taskReport | ConvertTo-Json -Compress | Write-Output
if ($taskReport.result -ne 'Succeeded' -or $taskReport.errors -ne 0 -or $taskReport.backend -ne 'IL2CPP') {
    throw 'Build report failed validation.'
}
$taskExe = Join-Path $taskProject 'Builds/Windows/StarEra.exe'
if (-not (Test-Path -LiteralPath $taskExe)) { throw 'Player executable missing.' }
Write-Output "Build verification: PASS; Player: $taskExe"
