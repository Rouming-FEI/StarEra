param(
    [string]$ProjectPath = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent),
    [string]$EditorPath = 'C:/Program Files/Unity 6000.3.10f1/Editor/Unity.exe',
    [ValidateRange(1, 3600)][int]$TimeoutSeconds = 900
)
$ErrorActionPreference = 'Stop'
$taskProject = (Resolve-Path -LiteralPath $ProjectPath).Path
if (Get-CimInstance Win32_Process -Filter "Name = 'Unity.exe'" | Where-Object {
    $_.CommandLine -and $_.CommandLine.Contains($taskProject, [StringComparison]::OrdinalIgnoreCase)
}) { throw 'Close this project Editor before building content.' }
$taskLogs = Join-Path $taskProject 'Logs'
New-Item -ItemType Directory -Path $taskLogs -Force | Out-Null
$taskLog = Join-Path $taskLogs ('streaming-content-' + (Get-Date -Format 'yyyyMMdd-HHmmss-ffff') + '.log')
$taskArguments = @('-batchmode', '-projectPath', $taskProject, '-executeMethod',
    'StarEra.Editor.StreamingContentBuild.BuildAndExit', '-logFile', $taskLog)
$taskQuoted = $taskArguments | ForEach-Object {
    if ($_.Contains('"')) { throw 'Unexpected quote in Unity argument.' }
    '"' + $_ + '"'
}
$taskProcess = Start-Process -FilePath $EditorPath -ArgumentList $taskQuoted -WindowStyle Hidden -PassThru
Write-Output "Unity PID: $($taskProcess.Id); content log: $taskLog"
if (-not $taskProcess.WaitForExit($TimeoutSeconds * 1000)) {
    Stop-Process -Id $taskProcess.Id
    throw "Content build timeout; log: $taskLog"
}
Write-Output "Unity exit code: $($taskProcess.ExitCode)"
$taskText = Get-Content -LiteralPath $taskLog -Raw
if ($taskProcess.ExitCode -ne 0 -or $taskText -notmatch '\[StarEra.Streaming\] CONTENT built=True' -or
    $taskText -match 'error CS|Exception:') { throw "Content build failed; log: $taskLog" }
Write-Output 'Streaming content verification: PASS'
