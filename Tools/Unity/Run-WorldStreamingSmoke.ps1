param(
    [string]$ProjectPath = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent),
    [ValidateRange(15, 180)][int]$TimeoutSeconds = 90,
    [string]$RunId = ('world-' + (Get-Date -Format 'yyyyMMdd-HHmmss-ffff'))
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Benchmark-Artifacts.ps1')
$taskProject = (Resolve-Path -LiteralPath $ProjectPath).Path
if ($RunId -notmatch '\A[A-Za-z0-9_-]{1,80}\z') { throw 'Invalid run ID.' }
if (Get-CimInstance Win32_Process -Filter "Name = 'Unity.exe'" | Where-Object {
    $_.CommandLine -and $_.CommandLine.Contains($taskProject, [StringComparison]::OrdinalIgnoreCase)
}) { throw 'Close this project Editor before running the Player.' }
if (Get-CimInstance Win32_Process -Filter "Name = 'StarEra.exe'") { throw 'Close other StarEra Players first.' }
$taskBuild = Join-Path $taskProject 'Builds/WindowsRelease'
$taskReport = Read-BenchmarkJson (Join-Path $taskBuild 'build-summary.json')
Assert-BenchmarkReleaseBuildReport $taskReport
$taskIdentity = Get-BenchmarkBuildFingerprint $taskBuild
$taskSource = Read-BenchmarkJson (Join-Path $taskBuild 'build-source.json')
$taskCurrentSource = Get-BenchmarkSourceFingerprint $taskProject
if ($taskSource.buildGuid -cne $taskReport.buildGuid -or $taskSource.fingerprint -cne $taskIdentity.fingerprint -or
    $taskCurrentSource.fingerprint -cne $taskSource.sourceAfter.fingerprint -or $taskSource.changedSources.Count -ne 0) {
    throw 'Build provenance or current game source does not match the Player.'
}
$taskSettings = Join-Path $taskBuild 'StarEra_Data/StreamingAssets/aa/settings.json'
if (-not (Test-Path -LiteralPath $taskSettings)) { throw 'Build content before building this Player.' }
$taskOutput = Join-Path $taskProject ('Builds/WorldStreamingRuns/' + $RunId)
if (Test-Path -LiteralPath $taskOutput) { throw 'Run evidence already exists.' }
New-Item -ItemType Directory -Path $taskOutput | Out-Null
$taskLog = Join-Path $taskOutput 'player.log'
$taskArguments = @('--world-streaming-smoke', '-batchmode', '-nographics', '-logFile', $taskLog)
$taskQuoted = $taskArguments | ForEach-Object {
    if ($_.Contains('"')) { throw 'Unexpected quote in Player argument.' }
    '"' + $_ + '"'
}
$taskProcess = Start-Process -FilePath (Join-Path $taskBuild 'StarEra.exe') `
    -ArgumentList $taskQuoted -WindowStyle Hidden -PassThru
Write-Output "Started world streaming Player PID=$($taskProcess.Id); log: $taskLog"
if (-not $taskProcess.WaitForExit($TimeoutSeconds * 1000)) {
    Stop-Process -Id $taskProcess.Id
    throw "World streaming timeout; log: $taskLog"
}
Write-Output "Player exit code: $($taskProcess.ExitCode)"
$taskText = Get-Content -LiteralPath $taskLog -Raw
$taskMatch = [regex]::Match($taskText, '(?m)^\[StarEra.WorldStreaming\] RESULT (.+)\r?$')
if ($taskProcess.ExitCode -ne 0 -or -not $taskMatch.Success -or $taskText -match 'Exception:|Leak Detected|error CS') {
    throw "World streaming failed; log: $taskLog"
}
$taskResult = $taskMatch.Groups[1].Value | ConvertFrom-Json
if (-not $taskResult.passed -or -not $taskResult.teleport -or -not $taskResult.boundary -or -not $taskResult.bundlesLoaded -or
    $taskResult.visited -ne 64 -or $taskResult.frames -lt 65 -or $taskResult.starts -lt 65 -or
    $taskResult.released -ne $taskResult.starts -or $taskResult.activeHandles -ne 0 -or $taskResult.unity -cne $taskReport.unity) {
    throw 'World lifecycle evidence is incomplete.'
}
foreach ($taskMetric in @('pumpP95Milliseconds','pumpP99Milliseconds','pumpMaxMilliseconds')) {
    if ($null -eq $taskResult.$taskMetric) { throw "Missing metric: $taskMetric" }
    $taskValue = [double]$taskResult.$taskMetric
    if ([double]::IsNaN($taskValue) -or [double]::IsInfinity($taskValue) -or $taskValue -lt 0) { throw "Invalid metric: $taskMetric" }
}
$taskAfter = Get-BenchmarkBuildFingerprint $taskBuild
if ($taskIdentity.fingerprint -cne $taskAfter.fingerprint) { throw 'Player files changed during this run.' }
Write-BenchmarkJsonNew (Join-Path $taskOutput 'runner-validation.json') ([ordered]@{
    passed=$true; buildGuid=$taskReport.buildGuid; fingerprint=$taskIdentity.fingerprint
    sourceRevision=$taskSource.sourceRevision; processId=$taskProcess.Id; report=$taskResult
    scope='64 local graybox chunks, teleport/boundary and handle lifecycle; managed Pump timing is not GPU, whole-frame or 5ms acceptance.'
})
Write-Output ($taskResult | ConvertTo-Json -Compress)
Write-Output "Native world streaming smoke: PASS; output=$taskOutput"
