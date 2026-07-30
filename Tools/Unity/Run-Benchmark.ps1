param(
    [ValidateSet('ReferenceMain', 'ReferenceJobs', 'DotsJobs')][string]$Mode = 'DotsJobs',
    [ValidateSet(200, 500)][int]$ActorCount = 200,
    [switch]$Preflight,
    [string]$RunId,
    [string]$ProjectPath = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent),
    [ValidateRange(1, 1800)][int]$TimeoutSeconds = 600
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Benchmark-Artifacts.ps1')
. (Join-Path $PSScriptRoot 'Benchmark-Focus.ps1')
$taskProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$taskBuild = Join-Path $taskProject 'Builds/WindowsRelease'
$taskPlayer = Join-Path $taskBuild 'StarEra.exe'
$taskBuildReport = Get-Content -LiteralPath (Join-Path $taskBuild 'build-summary.json') -Raw | ConvertFrom-Json
Assert-BenchmarkReleaseBuildReport $taskBuildReport
if (-not (Test-Path -LiteralPath $taskPlayer)) { throw 'Release Player missing.' }
if (Get-CimInstance Win32_Process -Filter "Name = 'StarEra.exe'") { throw 'Close the other StarEra Player first.' }
$taskEditor = Get-CimInstance Win32_Process -Filter "Name = 'Unity.exe'" |
    Where-Object { $_.CommandLine -and $_.CommandLine.Contains($taskProject, [StringComparison]::OrdinalIgnoreCase) }
if ($taskEditor) { throw 'Close this Unity Editor before measuring the Player.' }
if (-not $RunId) {
    $taskTag = if ($Preflight) { 'preflight' } else { 'sample' }
    $RunId = "$Mode-$ActorCount-$taskTag-" + (Get-Date -Format 'yyyyMMdd-HHmmss-ffff')
}
if ($RunId -notmatch '\A[A-Za-z0-9_-]{1,80}\z') { throw 'Invalid run ID.' }
$taskOutput = Join-Path $taskProject ('Builds/BenchmarkRuns/' + $RunId)
if (Test-Path -LiteralPath $taskOutput) { throw "Run directory already exists: $taskOutput" }
New-Item -ItemType Directory -Path $taskOutput | Out-Null
$taskLog = Join-Path $taskOutput 'player.log'
$taskFingerprint = Get-BenchmarkBuildFingerprint $taskBuild
$taskPower = & rtk powercfg /getactivescheme
if ($LASTEXITCODE -ne 0) { throw 'Could not record the active power scheme.' }
$taskRevision = if ($taskBuildReport.sourceRevision) { $taskBuildReport.sourceRevision }
    else { 'unknown (not recorded by this build)' }
$taskHost = [ordered]@{
    runId = $RunId; mode = $Mode; actorCount = $ActorCount; preflight = [bool]$Preflight
    startedUtc = [DateTime]::UtcNow.ToString('o'); sourceRevision = "$taskRevision"
    powerScheme = "$taskPower"; buildFingerprint = $taskFingerprint.fingerprint; buildHashes = $taskFingerprint.hashes
    battery = @(Get-CimInstance Win32_Battery | Select-Object BatteryStatus, EstimatedChargeRemaining)
    processor = @(Get-CimInstance Win32_Processor | Select-Object Name, NumberOfCores, NumberOfLogicalProcessors)
}
Write-BenchmarkJsonNew (Join-Path $taskOutput 'host.json') $taskHost
$taskArgs = @('--benchmark', '--benchmark-mode', $Mode, '--benchmark-count', "$ActorCount",
    '--benchmark-id', $RunId, '--benchmark-output', $taskOutput,
    '-screen-width', '1920', '-screen-height', '1080', '-screen-fullscreen', '0', '-force-d3d11', '-logFile', $taskLog)
if ($Preflight) { $taskArgs += '--benchmark-preflight' }
$taskQuoted = @($taskArgs | ForEach-Object {
    if ($_.Contains('"')) { throw 'Unexpected quote in Player argument.' }
    '"' + $_ + '"'
})
$taskStartedUtc = [DateTime]::UtcNow
$taskProcess = Start-Process -FilePath $taskPlayer -ArgumentList $taskQuoted -WindowStyle Normal -PassThru
Write-Output "Benchmark PID: $($taskProcess.Id); output: $taskOutput"
try {
    $taskFocus = Initialize-BenchmarkFocus $taskProcess
    Write-Output "Player startup window request: PID=$($taskFocus.processId); restorePosted=$($taskFocus.restorePosted)"
}
catch {
    $taskProcess.Refresh()
    if (-not $taskProcess.HasExited) { Stop-Process -Id $taskProcess.Id; $taskProcess.WaitForExit() }
    Write-BenchmarkJsonNew (Join-Path $taskOutput 'focus-acquisition.json') ([ordered]@{
        acquired=$false; processId=$taskProcess.Id; failure=$_.Exception.Message
    })
    throw
}
if (-not $taskProcess.WaitForExit($TimeoutSeconds * 1000)) {
    Stop-Process -Id $taskProcess.Id
    throw "Benchmark timed out; partial artifacts retained: $taskOutput"
}
Write-Output "Player exit code: $($taskProcess.ExitCode)"
Write-BenchmarkJsonNew (Join-Path $taskOutput 'focus-acquisition.json') $taskFocus
$null = Assert-BenchmarkBuildFingerprint $taskBuild $taskFingerprint
if ($taskProcess.ExitCode -ne 0) { throw "Benchmark process failed; evidence retained: $taskOutput" }
foreach ($taskName in @('config.json', 'environment.json', 'frames.csv', 'phases.csv', 'ticks.csv',
    'ftm.csv', 'ftm-observations.csv', 'availability.json', 'summary.json', 'clock-preflight.json',
    'marker-events.csv', 'prepare.png')) {
    $taskPath = Join-Path $taskOutput $taskName
    if (-not (Test-Path -LiteralPath $taskPath) -or (Get-Item -LiteralPath $taskPath).Length -eq 0) {
        throw "Missing benchmark artifact: $taskName; partial run retained: $taskOutput"
    }
}
$taskSummary = Get-Content -LiteralPath (Join-Path $taskOutput 'summary.json') -Raw | ConvertFrom-Json
$taskAvailability = Get-Content -LiteralPath (Join-Path $taskOutput 'availability.json') -Raw | ConvertFrom-Json
$taskEnvironment = Get-Content -LiteralPath (Join-Path $taskOutput 'environment.json') -Raw | ConvertFrom-Json
$taskConfig = Read-BenchmarkJson (Join-Path $taskOutput 'config.json')
$taskProof = Read-BenchmarkJson (Join-Path $taskOutput 'clock-preflight.json')
if ($taskConfig.runId -cne $RunId -or $taskConfig.mode -cne $Mode -or
    $taskConfig.actorCount -ne $ActorCount -or $taskConfig.preflight -ne [bool]$Preflight -or
    $taskProof.verified -ne $true -or [string]::IsNullOrWhiteSpace($taskEnvironment.buildGuid) -or
    $taskEnvironment.buildGuid -cne $taskBuildReport.buildGuid) {
    throw 'Run identity, clock proof or runtime build GUID missing.'
}
if ($taskProcess.ExitCode -ne 0 -or -not $taskSummary.passed -or $taskSummary.mode -ne $Mode -or
    $taskSummary.actorCount -ne $ActorCount -or $taskSummary.preflight -ne [bool]$Preflight -or
    $taskSummary.frames -le 0 -or -not $taskAvailability.windowMapped -or $taskAvailability.overflow -or
    $taskAvailability.cpuSamples -ne $taskSummary.frames) {
    $taskSummary | ConvertTo-Json -Depth 6 | Write-Output
    throw "Benchmark validation failed; artifacts retained: $taskOutput"
}
Assert-BenchmarkAvailability $taskSummary $taskAvailability $taskConfig
if ($taskEnvironment.backend -ne 'IL2CPP' -or $taskEnvironment.development -or
    $taskEnvironment.width -ne 1920 -or $taskEnvironment.height -ne 1080 -or
    $taskEnvironment.quality -ne 'Balanced' -or $taskEnvironment.graphicsApi -ne 'Direct3D11' -or
    $taskEnvironment.vSyncCount -ne 0 -or $taskEnvironment.targetFrameRate -ne -1) {
    throw 'Runtime measurement configuration differs from the fixed protocol.'
}
if (($Mode -eq 'DotsJobs' -and -not $taskSummary.simulationBurst) -or
    ($Mode -ne 'ReferenceMain' -and -not $taskSummary.poseBurst)) {
    throw 'Native Burst execution proof missing.'
}
Assert-BenchmarkPlayerLog $taskLog
Assert-BenchmarkPreparationImage (Join-Path $taskOutput 'prepare.png') $taskStartedUtc
$null = Assert-BenchmarkBuildFingerprint $taskBuild $taskFingerprint
$taskReceipt = [ordered]@{
    runId=$RunId; exitCode=0; preflight=[bool]$Preflight; mode=$Mode; actorCount=$ActorCount
    buildGuid=$taskEnvironment.buildGuid; fingerprint=$taskFingerprint.fingerprint
    gpuPolicy=$taskConfig.gpuPolicy
    hashes=$taskFingerprint.hashes; validatedUtc=[DateTime]::UtcNow.ToString('o')
}
Write-BenchmarkJsonNew (Join-Path $taskOutput 'runner-validation.json') $taskReceipt
$taskSummary | ConvertTo-Json -Depth 6 -Compress | Write-Output
Write-Output "Benchmark verification: PASS; output: $taskOutput"
