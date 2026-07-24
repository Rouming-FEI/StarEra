param([Parameter(Mandatory)][string]$ManifestPath)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Benchmark-Artifacts.ps1')
$taskManifest = (Resolve-Path -LiteralPath $ManifestPath).Path
$taskRoot = Split-Path $taskManifest -Parent
$taskDocument = Get-Content -LiteralPath $taskManifest -Raw | ConvertFrom-Json
Assert-BenchmarkMatrixDefinition $taskDocument
$taskPerRun = [IO.Path]::ChangeExtension($taskManifest, '.per-run.csv')
$taskRanges = [IO.Path]::ChangeExtension($taskManifest, '.ranges.csv')
if ((Test-Path -LiteralPath $taskPerRun) -or (Test-Path -LiteralPath $taskRanges)) {
    throw 'Analysis files already exist; refusing to overwrite evidence.'
}
function Get-FiniteNumber($Value, [string]$Name) {
    $parsed = 0d
    if (-not [double]::TryParse([string]$Value, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$parsed) -or
        [double]::IsNaN($parsed) -or [double]::IsInfinity($parsed)) { throw "Invalid finite number: $Name" }
    $parsed
}
function Assert-Near([double]$Actual, [double]$Reported, [string]$Name) {
    if ([Math]::Abs($Actual - $Reported) -gt [Math]::Max(1e-7, [Math]::Abs($Actual) * 1e-10)) {
        throw "Raw evidence differs from summary: $Name"
    }
}
function Get-NearestRank([double[]]$Values, [double]$Quantile) {
    if (-not $Values.Count) { return 'N/A' }
    [Array]::Sort($Values)
    $taskRank = [Math]::Max(1, [int][Math]::Ceiling($Values.Count * $Quantile)) - 1
    return $Values[$taskRank].ToString('R', [Globalization.CultureInfo]::InvariantCulture)
}
$taskRows = @()
foreach ($taskRun in $taskDocument.runs) {
    if ($taskRun.runId -notmatch '\A[A-Za-z0-9_-]{1,80}\z') { throw 'Unsafe run ID in manifest.' }
    $taskFolder = Join-Path $taskRoot $taskRun.runId
    $taskValidated = Assert-BenchmarkReceipt $taskFolder $taskRun.runId $taskRun.mode `
        $taskRun.actorCount $false $taskDocument
    $taskSummary = $taskValidated.Summary
    $taskEnvironment = $taskValidated.Environment
    if ($taskEnvironment.qpcFrequency -le 0) { throw 'QPC frequency must be positive.' }
    $taskFrames = @(Import-Csv -LiteralPath (Join-Path $taskFolder 'frames.csv') | Where-Object stage -eq 'Sampling')
    if (-not $taskFrames.Count) { throw 'Sampling frames are missing.' }
    $taskPrevious = $null
    $taskRawTicks = 0ul
    [double[]]$taskWall = @($taskFrames | ForEach-Object {
        $taskDelta = [long]$_.nextEntryQpc - [long]$_.entryQpc
        if ($taskDelta -le 0) { throw 'Missing or reversed sampled wall-frame boundary.' }
        $taskTickCount = [int]$_.tickCount
        if ($taskTickCount -lt 0 -or $taskTickCount -gt 4 -or
            [ulong]$_.tickEnd -lt [ulong]$_.tickStart -or
            [ulong]$_.tickEnd - [ulong]$_.tickStart -ne [ulong]$taskTickCount) {
            throw 'Raw sampled tick endpoints or four-tick cap are invalid.'
        }
        if ($taskPrevious -and ([long]$taskPrevious.nextEntryQpc -ne [long]$_.entryQpc -or
            [ulong]$taskPrevious.tickEnd -ne [ulong]$_.tickStart -or
            [long]$_.sequence -ne [long]$taskPrevious.sequence + 1)) { throw 'Raw sampling frames are not contiguous.' }
        $taskRawTicks += [ulong]$taskTickCount
        $taskPrevious = $_
        1000d * $taskDelta / [long]$taskEnvironment.qpcFrequency
    })
    if ($taskWall.Count -ne $taskSummary.frames -or $taskWall.Count -ne $taskSummary.metrics.frameWallMs.n) {
        throw 'Raw sample count differs from summary.'
    }
    foreach ($taskQuantile in @(@('p50',0.5), @('p95',0.95), @('p99',0.99), @('max',1.0))) {
        $taskActual = [double](Get-NearestRank $taskWall $taskQuantile[1])
        $taskReported = Get-FiniteNumber $taskSummary.metrics.frameWallMs.($taskQuantile[0]) 'wall quantile'
        Assert-Near $taskActual $taskReported "$($taskRun.runId)/$($taskQuantile[0])"
    }
    $taskSimulated = Get-FiniteNumber $taskSummary.simulatedSeconds 'simulatedSeconds'
    $taskSampleWall = Get-FiniteNumber $taskSummary.sampleWallSeconds 'sampleWallSeconds'
    $taskDebt = Get-FiniteNumber $taskSummary.finalDebtSeconds 'finalDebtSeconds'
    if ($taskSummary.workloadComparable -isnot [bool] -or $taskDebt -lt 0 -or
        $taskSummary.clampedFrames -lt 0 -or $taskRawTicks -ne [ulong]$taskSummary.sampleTicks -or
        [ulong]$taskFrames[0].tickStart -ne [ulong]$taskSummary.firstTick -or
        [ulong]$taskFrames[-1].tickEnd -ne [ulong]$taskSummary.lastTick) { throw 'Invalid workload summary or tick count.' }
    Assert-Near ($taskRawTicks / 60d) $taskSimulated 'simulatedSeconds'
    $taskClosedWall = ([long]$taskFrames[-1].nextEntryQpc - [long]$taskFrames[0].entryQpc) / [double]$taskEnvironment.qpcFrequency
    Assert-Near $taskClosedWall $taskSampleWall 'sampleWallSeconds'
    if ($taskSampleWall -lt 60) { throw 'Formal sample window must preserve at least 60 seconds.' }
    $taskMatureWall = ([long]$taskFrames[-1].entryQpc - [long]$taskFrames[0].entryQpc) / [double]$taskEnvironment.qpcFrequency
    $taskConserved = [Math]::Abs($taskMatureWall - $taskSimulated - $taskDebt) -le 1e-6
    if ($taskSummary.workloadComparable -and (-not $taskConserved -or $taskDebt -ge 1d/60)) {
        throw 'Summary claims equal-rate workload despite unresolved mature tick debt or failed conservation.'
    }
    foreach ($taskMetric in $taskSummary.metrics.PSObject.Properties) {
        $taskValue = $taskMetric.Value
        if ($taskValue.n -lt 0 -or $taskValue.missing -lt 0 -or
            $taskValue.n + $taskValue.missing -ne $taskSummary.frames) { throw 'Metric counts are inconsistent.' }
        foreach ($taskKey in @('p50','p95','p99','max')) {
            if ($taskValue.n -eq 0) {
                if ($taskValue.$taskKey -cne 'N/A') { throw 'Unavailable metrics must remain N/A.' }
            }
            elseif ((Get-FiniteNumber $taskValue.$taskKey $taskMetric.Name) -lt 0) { throw 'Negative timing metric.' }
        }
        $taskRows += [pscustomobject][ordered]@{
            runId = $taskRun.runId; order = $taskRun.order; repetition = $taskRun.repetition
            mode = $taskRun.mode; actorCount = $taskRun.actorCount; metric = $taskMetric.Name
            n = $taskValue.n; missing = $taskValue.missing; unit = $taskValue.unit
            p50 = $taskValue.p50; p95 = $taskValue.p95; p99 = $taskValue.p99; max = $taskValue.max
            firstTick = $taskSummary.firstTick; lastTick = $taskSummary.lastTick
            sampleTicks=$taskSummary.sampleTicks; simulatedSeconds=$taskSimulated; sampleWallSeconds=$taskSampleWall
            finalDebtSeconds=$taskDebt; clampedFrames=$taskSummary.clampedFrames
            workloadComparable=$taskSummary.workloadComparable; workloadConserved=$taskConserved
            fingerprint=$taskDocument.fingerprint; buildGuid=$taskDocument.buildGuid
            comparisonNote='No percentage calculated; cross-mode window-edge tick differences require review.'
            artifacts = $taskFolder
        }
    }
}
$taskGroups = $taskRows | Group-Object mode, actorCount, metric
$taskRangeRows = foreach ($taskGroup in $taskGroups) {
    if ($taskGroup.Count -ne 3) { throw 'Every combination must contain exactly three runs.' }
    $taskFirst = $taskGroup.Group[0]
    $taskComparable = @($taskGroup.Group | Where-Object { -not $_.workloadComparable }).Count -eq 0
    $taskRange = [ordered]@{ mode=$taskFirst.mode; actorCount=$taskFirst.actorCount; metric=$taskFirst.metric
        workloadComparable=$taskComparable; fingerprint=$taskDocument.fingerprint; buildGuid=$taskDocument.buildGuid
        comparisonNote=$(if ($taskComparable) { 'No percentage calculated; review cross-mode window-edge tick differences.' }
            else { 'Workload differs; percentage comparison is N/A. All slow rounds are retained.' }) }
    foreach ($taskField in @('sampleTicks','simulatedSeconds','sampleWallSeconds','finalDebtSeconds','clampedFrames')) {
        $taskSpan = @($taskGroup.Group | ForEach-Object { [double]$_.$taskField }) | Measure-Object -Minimum -Maximum
        $taskRange[$taskField + 'Min'] = $taskSpan.Minimum
        $taskRange[$taskField + 'Max'] = $taskSpan.Maximum
    }
    foreach ($taskKey in @('p50','p95','p99','max')) {
        $taskValues = @($taskGroup.Group | ForEach-Object { $_.$taskKey })
        if ($taskValues -contains 'N/A') {
            $taskRange[$taskKey + 'Min'] = 'N/A'; $taskRange[$taskKey + 'Max'] = 'N/A'
        } else {
            $taskSpan = @($taskValues | ForEach-Object { [double]$_ }) | Measure-Object -Minimum -Maximum
            $taskRange[$taskKey + 'Min'] = $taskSpan.Minimum; $taskRange[$taskKey + 'Max'] = $taskSpan.Maximum
        }
    }
    [pscustomobject]$taskRange
}
$taskRows | Export-Csv -LiteralPath $taskPerRun -NoTypeInformation -Encoding utf8 -NoClobber
$taskRangeRows | Export-Csv -LiteralPath $taskRanges -NoTypeInformation -Encoding utf8 -NoClobber
Write-Output "Analysis evidence validation: PASS; no performance/percentage conclusion; per-run: $taskPerRun; three-run ranges: $taskRanges"
