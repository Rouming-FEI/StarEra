param(
    [string]$ProjectPath = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent),
    [string]$MatrixId = ('matrix-' + (Get-Date -Format 'yyyyMMdd-HHmmss-ffff'))
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Benchmark-Artifacts.ps1')
$taskProject = (Resolve-Path -LiteralPath $ProjectPath).Path
if ($MatrixId -notmatch '\A[A-Za-z0-9_-]{1,40}\z') { throw 'Invalid matrix ID.' }
$taskRoot = Join-Path $taskProject 'Builds/BenchmarkRuns'
$taskManifest = Join-Path $taskRoot ($MatrixId + '.json')
if (Test-Path -LiteralPath $taskManifest) { throw 'Matrix manifest already exists; attempts are never overwritten.' }
$taskBuild = Join-Path $taskProject 'Builds/WindowsRelease'
$taskFingerprint = Get-BenchmarkBuildFingerprint $taskBuild
$taskExpected = [pscustomobject]@{ fingerprint=$taskFingerprint.fingerprint; hashes=$taskFingerprint.hashes; buildGuid=$null }
$taskCandidates = @(Find-BenchmarkPreflights $taskRoot $taskExpected)
$taskProofs = @()
foreach ($taskMode in @('ReferenceMain', 'ReferenceJobs', 'DotsJobs')) {
    foreach ($taskCount in @(200, 500)) {
        $taskProof = @($taskCandidates | Where-Object {
            $_.summary.mode -eq $taskMode -and $_.summary.actorCount -eq $taskCount -and
            (-not $taskExpected.buildGuid -or $_.receipt.buildGuid -ceq $taskExpected.buildGuid)
        })
        if (-not $taskProof.Count) { throw "Missing passing preflight for current build: $taskMode/$taskCount" }
        if (-not $taskExpected.buildGuid) { $taskExpected.buildGuid = $taskProof[-1].receipt.buildGuid }
        $taskProofs += $taskProof[-1].path
    }
}
$taskOrder = @(Get-BenchmarkOrder)
$taskModes = @{ RM = 'ReferenceMain'; RJ = 'ReferenceJobs'; DJ = 'DotsJobs' }
$taskRows = @()
for ($taskIndex = 0; $taskIndex -lt $taskOrder.Count; $taskIndex++) {
    $taskCode = $taskOrder[$taskIndex]
    $taskRows += [pscustomobject][ordered]@{
        order = $taskIndex + 1; repetition = [int][Math]::Floor($taskIndex / 6) + 1
        mode = $taskModes[$taskCode.Substring(0,2)]; actorCount = [int]$taskCode.Substring(2)
        runId = ('{0}-r{1:00}-{2}' -f $MatrixId, ($taskIndex + 1), $taskCode)
        status = 'Pending'; startedUtc = $null; finishedUtc = $null; exitCode = $null; failure = $null
    }
}
$taskDocument = [ordered]@{ matrixId=$MatrixId; gpuPolicy='AvailabilityOnlyV1'; preflights=$taskProofs; runs=$taskRows
    fingerprint=$taskExpected.fingerprint; hashes=$taskExpected.hashes; buildGuid=$taskExpected.buildGuid }
Write-BenchmarkJsonNew $taskManifest $taskDocument
foreach ($taskRow in $taskRows) {
    $taskRow.status = 'Running'
    $taskRow.startedUtc = [DateTime]::UtcNow.ToString('o')
    $taskDocument | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath $taskManifest -Encoding utf8
    try {
        $null = Assert-BenchmarkBuildFingerprint $taskBuild $taskExpected
        & rtk proxy pwsh -NoProfile -File (Join-Path $PSScriptRoot 'Run-Benchmark.ps1') `
            -ProjectPath $taskProject -Mode $taskRow.mode -ActorCount $taskRow.actorCount -RunId $taskRow.runId
        $taskRow.exitCode = $LASTEXITCODE
        if ($taskRow.exitCode -ne 0) { throw 'Runner process failed.' }
        $null = Assert-BenchmarkBuildFingerprint $taskBuild $taskExpected
        $null = Assert-BenchmarkReceipt (Join-Path $taskRoot $taskRow.runId) $taskRow.runId `
            $taskRow.mode $taskRow.actorCount $false $taskExpected
        $taskRow.status = 'Passed'
    }
    catch {
        $taskRow.status = 'Failed'
        $taskRow.failure = $_.Exception.Message
        if ($null -eq $taskRow.exitCode) { $taskRow.exitCode = 1 }
    }
    finally {
        $taskRow.finishedUtc = [DateTime]::UtcNow.ToString('o')
        $taskDocument | ConvertTo-Json -Depth 14 | Set-Content -LiteralPath $taskManifest -Encoding utf8
    }
    if ($taskRow.status -eq 'Failed') {
        throw "Matrix stopped at run $($taskRow.order): $($taskRow.failure); manifest: $taskManifest"
    }
}
Write-Output "Matrix capture validation: PASS; runs=18; performance/comparability requires analysis; manifest: $taskManifest"
