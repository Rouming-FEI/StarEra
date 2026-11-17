param(
    [string]$ProjectPath = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent),
    [string]$RunId = ('lua-hud-' + (Get-Date -Format 'yyyyMMdd-HHmmss-ffff'))
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../Unity/Benchmark-Artifacts.ps1')
$taskProject = (Resolve-Path -LiteralPath $ProjectPath).Path
if ($RunId -notmatch '\A[A-Za-z0-9_-]{1,80}\z') { throw 'Invalid run ID.' }
if (Get-CimInstance Win32_Process | Where-Object {
    $_.Name -eq 'StarEra.exe' -or $_.Name -eq 'Unity.exe' -and $_.CommandLine -and
    $_.CommandLine.Contains($taskProject, [StringComparison]::OrdinalIgnoreCase)
}) { throw 'Close this project Editor and other StarEra Players first.' }
$taskBuild = Join-Path $taskProject 'Builds/WindowsRelease'
$taskReport = Read-BenchmarkJson (Join-Path $taskBuild 'build-summary.json')
Assert-BenchmarkReleaseBuildReport $taskReport
if ($taskReport.subtarget -cne 'Player') { throw 'Ordinary Player build required.' }
$taskSource = Read-BenchmarkJson (Join-Path $taskBuild 'build-source.json')
$taskIdentity = Get-BenchmarkBuildFingerprint $taskBuild
$taskCurrent = Get-BenchmarkSourceFingerprint $taskProject
if ($taskSource.fingerprint -cne $taskIdentity.fingerprint -or $taskSource.buildGuid -cne $taskReport.buildGuid -or
    $taskSource.sourceAfter.fingerprint -cne $taskCurrent.fingerprint) { throw 'Player and source provenance differ.' }
$taskOutput = Join-Path $taskProject ('Builds/LuaHudRuns/' + $RunId)
if (Test-Path -LiteralPath $taskOutput) { throw 'Run evidence already exists.' }
New-Item -ItemType Directory -Path $taskOutput | Out-Null
$taskLog = Join-Path $taskOutput 'player.log'
$taskArgs = @('--lua-hud-smoke', '-batchmode', '-nographics', '-logFile', $taskLog)
$taskQuoted = $taskArgs | ForEach-Object {
    if ($_.Contains('"')) { throw 'Unexpected quote in Player argument.' }
    '"' + $_ + '"'
}
$taskProcess = Start-Process -FilePath (Join-Path $taskBuild 'StarEra.exe') -ArgumentList $taskQuoted -WindowStyle Hidden -PassThru
Write-Output "Player PID=$($taskProcess.Id); log=$taskLog"
if (-not $taskProcess.WaitForExit(60000)) { Stop-Process -Id $taskProcess.Id; throw 'HUD smoke timed out.' }
$taskText = Get-Content -LiteralPath $taskLog -Raw
if ($taskProcess.ExitCode -ne 0 -or $taskText -notmatch '\[StarEra.Lua\] HUD_SMOKE passed=True builtin=True activeSessions=0' -or
    $taskText -match 'Exception:|Leak Detected|error CS') { throw "HUD smoke failed; exit=$($taskProcess.ExitCode); log=$taskLog" }
$taskAfter = Get-BenchmarkBuildFingerprint $taskBuild
if ($taskIdentity.fingerprint -cne $taskAfter.fingerprint) { throw 'Player changed during the run.' }
Write-BenchmarkJsonNew (Join-Path $taskOutput 'runner-validation.json') ([ordered]@{
    passed=$true; exitCode=$taskProcess.ExitCode; buildGuid=$taskReport.buildGuid; fingerprint=$taskIdentity.fingerprint
    sourceRevision=$taskSource.sourceRevision; scope='Built-in Lua HUD text and session lifecycle; not signed updates, rollback, CI or visual acceptance.'
})
Write-Output 'Native Lua HUD smoke: PASS; activeSessions=0'
