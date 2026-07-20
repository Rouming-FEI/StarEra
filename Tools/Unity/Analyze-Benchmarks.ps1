param([Parameter(Mandatory)][string]$ManifestPath)
$ErrorActionPreference = 'Stop'
$taskManifest = (Resolve-Path -LiteralPath $ManifestPath).Path
$taskRoot = Split-Path $taskManifest -Parent
$taskDocument = Get-Content -LiteralPath $taskManifest -Raw | ConvertFrom-Json
if ($taskDocument.runs.Count -ne 18 -or @($taskDocument.runs | Where-Object status -ne 'Passed').Count) {
    throw 'Analysis requires all 18 successful independent processes; failed attempts stay in the manifest.'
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
    $taskSummary = Get-Content -LiteralPath (Join-Path $taskFolder 'summary.json') -Raw | ConvertFrom-Json
    $taskEnvironment = Get-Content -LiteralPath (Join-Path $taskFolder 'environment.json') -Raw | ConvertFrom-Json
    if (-not $taskSummary.passed -or $taskSummary.preflight -or
        $taskSummary.mode -ne $taskRun.mode -or $taskSummary.actorCount -ne $taskRun.actorCount) {
        throw "Run identity or validation differs from manifest: $($taskRun.runId)"
    }
    $taskFrames = @(Import-Csv -LiteralPath (Join-Path $taskFolder 'frames.csv') | Where-Object stage -eq 'Sampling')
    [double[]]$taskWall = @($taskFrames | ForEach-Object {
        $taskDelta = [long]$_.nextEntryQpc - [long]$_.entryQpc
        if ($taskDelta -le 0) { throw 'Missing or reversed sampled wall-frame boundary.' }
        1000d * $taskDelta / [long]$taskEnvironment.qpcFrequency
    })
    if ($taskWall.Count -ne $taskSummary.frames -or $taskWall.Count -ne $taskSummary.metrics.frameWallMs.n) {
        throw 'Raw sample count differs from summary.'
    }
    foreach ($taskQuantile in @(@('p50',0.5), @('p95',0.95), @('p99',0.99), @('max',1.0))) {
        $taskActual = [double](Get-NearestRank $taskWall $taskQuantile[1])
        $taskReported = [double]$taskSummary.metrics.frameWallMs.($taskQuantile[0])
        if ([Math]::Abs($taskActual - $taskReported) -gt [Math]::Max(1e-7, [Math]::Abs($taskActual) * 1e-10)) {
            throw "Raw wall-frame quantile differs: $($taskRun.runId)/$($taskQuantile[0])"
        }
    }
    foreach ($taskMetric in $taskSummary.metrics.PSObject.Properties) {
        $taskValue = $taskMetric.Value
        $taskRows += [pscustomobject][ordered]@{
            runId = $taskRun.runId; order = $taskRun.order; repetition = $taskRun.repetition
            mode = $taskRun.mode; actorCount = $taskRun.actorCount; metric = $taskMetric.Name
            n = $taskValue.n; missing = $taskValue.missing; unit = $taskValue.unit
            p50 = $taskValue.p50; p95 = $taskValue.p95; p99 = $taskValue.p99; max = $taskValue.max
            firstTick = $taskSummary.firstTick; lastTick = $taskSummary.lastTick
            artifacts = $taskFolder
        }
    }
}
$taskPerRun = [IO.Path]::ChangeExtension($taskManifest, '.per-run.csv')
$taskRanges = [IO.Path]::ChangeExtension($taskManifest, '.ranges.csv')
if ((Test-Path -LiteralPath $taskPerRun) -or (Test-Path -LiteralPath $taskRanges)) {
    throw 'Analysis files already exist; refusing to overwrite evidence.'
}
$taskGroups = $taskRows | Group-Object mode, actorCount, metric
$taskRangeRows = foreach ($taskGroup in $taskGroups) {
    if ($taskGroup.Count -ne 3) { throw 'Every combination must contain exactly three runs.' }
    $taskFirst = $taskGroup.Group[0]
    $taskRange = [ordered]@{ mode = $taskFirst.mode; actorCount = $taskFirst.actorCount; metric = $taskFirst.metric }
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
$taskRows | Export-Csv -LiteralPath $taskPerRun -NoTypeInformation -Encoding utf8
$taskRangeRows | Export-Csv -LiteralPath $taskRanges -NoTypeInformation -Encoding utf8
Write-Output "Analysis verification: PASS; wall quantiles recomputed; per-run: $taskPerRun; three-run ranges: $taskRanges"
