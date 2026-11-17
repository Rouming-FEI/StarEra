param(
    [ValidateSet('EditMode', 'PlayMode')][string]$Mode = 'EditMode',
    [string]$Filter = 'StarEra.Tests',
    [string]$ProjectPath = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent),
    [string]$EditorPath = 'C:/Program Files/Unity 6000.3.10f1/Editor/Unity.exe',
    [ValidateRange(1, 3600)][int]$TimeoutSeconds = 600
)
$ErrorActionPreference = 'Stop'
$taskProject = (Resolve-Path -LiteralPath $ProjectPath).Path
if (-not (Test-Path -LiteralPath $EditorPath)) { throw "Editor missing: $EditorPath" }
$taskActive = Get-CimInstance Win32_Process -Filter "Name = 'Unity.exe'" |
    Where-Object { $_.CommandLine -and $_.CommandLine.Contains($taskProject, [StringComparison]::OrdinalIgnoreCase) }
if ($taskActive) { throw 'This project is already open in Unity; use its live connection or close it first.' }
$taskLogs = Join-Path $taskProject 'Logs'
New-Item -ItemType Directory -Path $taskLogs -Force | Out-Null
$taskRunId = Get-Date -Format 'yyyyMMdd-HHmmss-ffff'
$taskResult = Join-Path $taskLogs ("{0}-{1}.xml" -f $Mode.ToLowerInvariant(), $taskRunId)
$taskLog = [IO.Path]::ChangeExtension($taskResult, '.log')
$taskArguments = @('-batchmode', '-projectPath', $taskProject, '-runTests',
    '-testPlatform', $Mode, '-testFilter', $Filter, '-testResults', $taskResult, '-logFile', $taskLog)
$taskQuoted = @($taskArguments | ForEach-Object {
    if ($_.Contains('"')) { throw 'Unexpected quote in Unity argument.' }
    '"' + $_ + '"'
})
$taskProcess = Start-Process -FilePath $EditorPath -ArgumentList $taskQuoted `
    -WindowStyle Hidden -PassThru
Write-Output "Unity PID: $($taskProcess.Id); results: $taskResult"
if (-not $taskProcess.WaitForExit($TimeoutSeconds * 1000)) {
    Stop-Process -Id $taskProcess.Id
    throw "Unity test timeout; log: $taskLog"
}
Write-Output "Unity exit code: $($taskProcess.ExitCode)"
if (-not (Test-Path -LiteralPath $taskResult)) { throw "No test result XML; log: $taskLog" }
[xml]$taskXml = Get-Content -LiteralPath $taskResult -Raw
$taskRun = $taskXml.'test-run'
if (-not $taskRun -or -not $taskRun.HasAttribute('total') -or -not $taskRun.HasAttribute('failed')) {
    throw 'Unsupported or incomplete NUnit result document.'
}
$taskTotal = [int]$taskRun.total
$taskFailed = [int]$taskRun.failed
$taskSkipped = [int]$taskRun.skipped
Write-Output "Tests: mode=$Mode total=$taskTotal passed=$($taskRun.passed) failed=$taskFailed skipped=$taskSkipped"
foreach ($taskCase in $taskXml.SelectNodes('//test-case[@result="Failed"]')) {
    Write-Output ("FAIL " + $taskCase.fullname)
    if ($taskCase.failure.message) { Write-Output $taskCase.failure.message.InnerText }
}
if ($taskTotal -eq 0) { throw 'Zero tests were executed.' }
if ($taskProcess.ExitCode -ne 0 -or $taskFailed -gt 0 -or $taskSkipped -gt 0 -or $taskRun.result -ne 'Passed') {
    throw "Test run did not fully pass; results: $taskResult"
}
$taskErrors = Select-String -LiteralPath $taskLog -Pattern 'error CS', 'Leak Detected', 'Exception:'
if ($taskErrors) {
    $taskErrors | ForEach-Object { Write-Output $_.Line }
    throw 'Test log contains compilation, runtime or allocation errors.'
}
Write-Output 'Test verification: PASS'
