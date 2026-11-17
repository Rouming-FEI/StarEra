param(
    [ValidateSet('Player', 'Server')][string]$Target = 'Player',
    [ValidateSet('Development', 'Release')][string]$Configuration = 'Development',
    [string]$ProjectPath = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent),
    [string]$EditorPath = 'C:/Program Files/Unity 6000.3.10f1/Editor/Unity.exe',
    [ValidateRange(1, 7200)][int]$TimeoutSeconds = 1800
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Benchmark-Artifacts.ps1')
$taskProject = (Resolve-Path -LiteralPath $ProjectPath).Path
if (-not (Test-Path -LiteralPath $EditorPath)) { throw "Editor missing: $EditorPath" }
if ($Target -eq 'Server') {
    if ($Configuration -ne 'Release') { throw 'Dedicated Server currently supports Release builds only.' }
    $taskModule = Join-Path (Split-Path $EditorPath -Parent) 'Data/PlaybackEngines/windowsstandalonesupport/Variations/win64_server_nondevelopment_il2cpp'
    if (-not (Test-Path -LiteralPath $taskModule)) { throw 'Install the matching Windows Dedicated Server module first.' }
}
$taskActive = Get-CimInstance Win32_Process -Filter "Name = 'Unity.exe'" |
    Where-Object { $_.CommandLine -and $_.CommandLine.Contains($taskProject, [StringComparison]::OrdinalIgnoreCase) }
if ($taskActive) { throw 'This project is already open in Unity; close it before building.' }
$taskSourceBefore = Get-BenchmarkSourceFingerprint $taskProject
$taskRevision = & rtk proxy git -C $taskProject rev-parse HEAD
if ($LASTEXITCODE -ne 0) { throw 'Cannot record the build source revision.' }
$taskSourceStatus = @(& rtk proxy git -C $taskProject status --porcelain)
if ($LASTEXITCODE -ne 0) { throw 'Cannot record the source worktree state.' }
$taskStartedUtc = [DateTime]::UtcNow.ToString('o')
$taskLogs = Join-Path $taskProject 'Logs'
New-Item -ItemType Directory -Path $taskLogs -Force | Out-Null
$taskLog = Join-Path $taskLogs ('windows-' + $Target.ToLowerInvariant() + '-build-' + (Get-Date -Format 'yyyyMMdd-HHmmss-ffff') + '.log')
$taskFolder = if ($Target -eq 'Server') { 'Builds/WindowsServerRelease' } elseif ($Configuration -eq 'Release') { 'Builds/WindowsRelease' } else { 'Builds/Windows' }
$taskMethod = if ($Target -eq 'Server') { 'BuildServerRelease' } elseif ($Configuration -eq 'Release') { 'BuildRelease' } else { 'Build' }
$taskSummary = Join-Path $taskProject ($taskFolder + '/build-summary.json')
if (Test-Path -LiteralPath $taskSummary) { Remove-Item -LiteralPath $taskSummary }
$taskArguments = @('-batchmode', '-projectPath', $taskProject,
    '-buildTarget', 'Win64', '-standaloneBuildSubtarget', $Target,
    '-executeMethod', ('StarEra.Editor.WindowsBuild.' + $taskMethod), '-logFile', $taskLog)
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
if ($taskReport.target -cne 'StandaloneWindows64' -or $taskReport.subtarget -cne $Target) {
    throw 'Build target or subtarget differs from the requested Player/Server configuration.'
}
if ($taskReport.development -ne ($Configuration -eq 'Development') -or -not $taskReport.frameTimingStats) {
    throw 'Build configuration or Frame Timing Stats did not match the request.'
}
$taskExe = Join-Path $taskProject ($taskFolder + '/StarEra.exe')
if (-not (Test-Path -LiteralPath $taskExe)) { throw 'Player executable missing.' }
$taskSourceAfter = Get-BenchmarkSourceFingerprint $taskProject
$taskSourcePaths = @(@($taskSourceBefore.hashes.Keys) + @($taskSourceAfter.hashes.Keys) | Sort-Object -Unique)
$taskChangedSources = @($taskSourcePaths | Where-Object {
    $taskSourceBefore.hashes[$_] -cne $taskSourceAfter.hashes[$_]
})
$taskBuildIdentity = Get-BenchmarkBuildFingerprint (Join-Path $taskProject $taskFolder)
$taskProvenance = [ordered]@{
    startedUtc = $taskStartedUtc; finishedUtc = [DateTime]::UtcNow.ToString('o')
    sourceRevision = "$taskRevision".Trim(); sourceStatus = $taskSourceStatus
    sourceBefore = $taskSourceBefore; sourceAfter = $taskSourceAfter; changedSources = $taskChangedSources
    buildGuid = $taskReport.buildGuid; fingerprint = $taskBuildIdentity.fingerprint; hashes = $taskBuildIdentity.hashes
    cppConfiguration = $taskReport.cppConfiguration; codeGeneration = $taskReport.codeGeneration
}
$taskProvenance | ConvertTo-Json -Depth 8 |
    Set-Content -LiteralPath (Join-Path $taskProject ($taskFolder + '/build-source.json')) -Encoding utf8
if (@($taskChangedSources | Where-Object { $_ -notlike 'ProjectSettings/*' }).Count) {
    throw 'Assets or Packages changed during the build; source provenance requires investigation.'
}
if ($taskReport.cppConfiguration -ne 'Release' -or $taskReport.codeGeneration -ne 'OptimizeSpeed' -or
    [string]::IsNullOrWhiteSpace($taskReport.buildGuid)) { throw 'Native build optimization or GUID evidence is invalid.' }
Write-Output "Build verification: PASS; Player: $taskExe"
