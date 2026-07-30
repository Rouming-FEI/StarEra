# Host verification: parser 0 errors; extracted raw functions match recorded 984 CPU/Main,
# 900 GPU counts/quantiles. In-memory all-missing GPU and five rejection paths passed.
# Actual per-run/range AST blocks passed mixed-coverage and slow-workload checks in memory.
# Full integration awaits the shared gate and updated fixtures; raw FTM is always required.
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
    $Values[$taskRank].ToString('R', [Globalization.CultureInfo]::InvariantCulture)
}
function Get-BenchmarkFtmIndex($Value) {
    $index = 0
    if (-not [int]::TryParse([string]$Value, [Globalization.NumberStyles]::Integer,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$index) -or $index -lt 0) {
        throw 'Raw FTM index is missing, negative or outside Int32.'
    }
    $index
}
function Get-BenchmarkRawPositive($Value) {
    $parsed = 0d
    if (-not [double]::TryParse([string]$Value, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$parsed) -or
        [double]::IsNaN($parsed) -or [double]::IsInfinity($parsed) -or $parsed -le 0) { return $null }
    $parsed
}
function Assert-BenchmarkRawMetric([double[]]$Values, $Metric, [int]$Frames, [string]$Name) {
    if ($null -eq $Metric -or $Metric.unit -cne 'ms' -or $Metric.n -ne $Values.Count -or
        $Metric.missing -ne $Frames - $Values.Count) { throw "Raw FTM counts differ: $Name" }
    foreach ($quantile in @(@('p50',0.5), @('p95',0.95), @('p99',0.99), @('max',1.0))) {
        $key = $quantile[0]
        if ($Values.Count -eq 0) {
            if ($Metric.$key -cne 'N/A') { throw "Unavailable raw FTM metric must remain N/A: $Name/$key" }
        } else {
            $actual = [double](Get-NearestRank $Values $quantile[1])
            Assert-Near $actual (Get-FiniteNumber $Metric.$key $Name) "$Name/$key"
        }
    }
}
function Assert-BenchmarkRawFtm([object[]]$Frames, [object[]]$Timings, $Summary, $Availability, [string]$RunId) {
    # BenchmarkCsv.cs: frames.ftmIndex addresses ftm.csv.index, not observation receipt order.
    $byIndex = [Collections.Generic.Dictionary[int,object]]::new()
    foreach ($timing in $Timings) {
        foreach ($column in @('index','cpuMs','mainMs','gpuMs')) {
            if ($timing.PSObject.Properties.Name -cnotcontains $column) {
                throw "Raw FTM column missing: $column"
            }
        }
        $index = Get-BenchmarkFtmIndex $timing.index
        if ($byIndex.ContainsKey($index)) { throw 'Duplicate raw FTM index.' }
        $byIndex.Add($index, $timing)
    }
    $used = [Collections.Generic.HashSet[int]]::new()
    $cpu = [Collections.Generic.List[double]]::new($Frames.Count)
    $main = [Collections.Generic.List[double]]::new($Frames.Count)
    $gpu = [Collections.Generic.List[double]]::new($Frames.Count)
    foreach ($frame in $Frames) {
        if ($frame.ftmStatus -cne 'Unique' -or [string]$frame.ftmClockVerified -cne 'True') {
            throw "Raw sample lacks a verified Unique FTM source: $RunId"
        }
        $index = Get-BenchmarkFtmIndex $frame.ftmIndex
        if (-not $byIndex.ContainsKey($index) -or -not $used.Add($index)) {
            throw "Raw sample FTM index is missing or reused: $RunId"
        }
        $timing = $byIndex[$index]
        $cpuValue = Get-BenchmarkRawPositive $timing.cpuMs
        $mainValue = Get-BenchmarkRawPositive $timing.mainMs
        if ($null -eq $cpuValue -or $null -eq $mainValue) { throw "Raw CPU/Main timing is incomplete: $RunId" }
        $cpu.Add($cpuValue)
        $main.Add($mainValue)
        $gpuValue = Get-BenchmarkRawPositive $timing.gpuMs
        if ($null -ne $gpuValue) { $gpu.Add($gpuValue) }
    }
    if ($cpu.Count -ne $Availability.cpuSamples -or $gpu.Count -ne $Availability.gpuSamples) {
        throw "Raw FTM sample counts differ from availability: $RunId"
    }
    Assert-BenchmarkRawMetric $cpu.ToArray() $Summary.metrics.ftmCpuMs $Frames.Count "$RunId/ftmCpuMs"
    Assert-BenchmarkRawMetric $main.ToArray() $Summary.metrics.ftmMainMs $Frames.Count "$RunId/ftmMainMs"
    Assert-BenchmarkRawMetric $gpu.ToArray() $Summary.metrics.ftmGpuMs $Frames.Count "$RunId/ftmGpuMs"
}
$taskRows = @()
foreach ($taskRun in $taskDocument.runs) {
    if ($taskRun.runId -notmatch '\A[A-Za-z0-9_-]{1,80}\z') { throw 'Unsafe run ID in manifest.' }
    $taskFolder = Join-Path $taskRoot $taskRun.runId
    # Receipt invokes shared Assert-BenchmarkAvailability(summary, availability, config).
    $taskValidated = Assert-BenchmarkReceipt $taskFolder $taskRun.runId $taskRun.mode `
        $taskRun.actorCount $false $taskDocument
    $taskSummary = $taskValidated.Summary
    $taskEnvironment = $taskValidated.Environment
    $taskAvailability = $taskValidated.Availability
    $taskConfig = $taskValidated.Config
    if ($null -eq $taskAvailability -or $null -eq $taskConfig) { throw 'AvailabilityOnlyV1 receipt contract is missing.' }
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
    # Required even for synthetic fixtures: no wall-only bypass of raw FTM validation.
    $taskTimings = @(Import-Csv -LiteralPath (Join-Path $taskFolder 'ftm.csv'))
    Assert-BenchmarkRawFtm $taskFrames $taskTimings $taskSummary $taskAvailability $taskRun.runId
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
        $taskIsGpu = $taskMetric.Name -ceq 'ftmGpuMs'
        $taskEligible = $taskSummary.workloadComparable -and $taskValue.missing -eq 0 -and $taskValue.n -gt 0
        if ($taskIsGpu) { $taskEligible = $taskEligible -and $taskAvailability.gpuCoverageComplete }
        $taskNote = if ($taskIsGpu -and -not $taskAvailability.gpuCoverageComplete) {
            'GPU observed subset only; missing GPU timings make percentage comparison N/A.'
        } elseif (-not $taskEligible) {
            'Workload or metric coverage differs; percentage comparison is N/A. All rounds are retained.'
        } else { 'No percentage calculated; cross-mode window-edge tick differences require review.' }
        $taskRows += [pscustomobject][ordered]@{
            runId=$taskRun.runId; order=$taskRun.order; repetition=$taskRun.repetition
            mode=$taskRun.mode; actorCount=$taskRun.actorCount; metric=$taskMetric.Name
            n=$taskValue.n; missing=$taskValue.missing; unit=$taskValue.unit
            missingRate=($taskValue.missing / [double]$taskSummary.frames).ToString('R', [Globalization.CultureInfo]::InvariantCulture)
            gpuPolicy=$taskConfig.gpuPolicy; gpuCoverageComplete=$taskAvailability.gpuCoverageComplete
            comparisonEligible=[bool]$taskEligible
            p50=$taskValue.p50; p95=$taskValue.p95; p99=$taskValue.p99; max=$taskValue.max
            firstTick=$taskSummary.firstTick; lastTick=$taskSummary.lastTick
            sampleTicks=$taskSummary.sampleTicks; simulatedSeconds=$taskSimulated; sampleWallSeconds=$taskSampleWall
            finalDebtSeconds=$taskDebt; clampedFrames=$taskSummary.clampedFrames
            workloadComparable=$taskSummary.workloadComparable; workloadConserved=$taskConserved
            fingerprint=$taskDocument.fingerprint; buildGuid=$taskDocument.buildGuid
            comparisonNote=$taskNote; artifacts=$taskFolder
        }
    }
}
$taskGroups = $taskRows | Group-Object mode, actorCount, metric
$taskRangeRows = foreach ($taskGroup in $taskGroups) {
    if ($taskGroup.Count -ne 3) { throw 'Every combination must contain exactly three runs.' }
    $taskFirst = $taskGroup.Group[0]
    $taskComparable = @($taskGroup.Group | Where-Object { -not $_.workloadComparable }).Count -eq 0
    $taskEligible = @($taskGroup.Group | Where-Object { -not $_.comparisonEligible }).Count -eq 0
    $taskGpuComplete = @($taskGroup.Group | Where-Object { -not $_.gpuCoverageComplete }).Count -eq 0
    $taskNote = if ($taskFirst.metric -ceq 'ftmGpuMs' -and -not $taskGpuComplete) {
        'GPU observed subsets only; at least one run lacks GPU timings. Percentage comparison is N/A.'
    } elseif (-not $taskEligible) {
        'Workload or metric coverage differs; percentage comparison is N/A. All slow rounds are retained.'
    } else { 'No percentage calculated; review cross-mode window-edge tick differences.' }
    $taskRange = [ordered]@{
        mode=$taskFirst.mode; actorCount=$taskFirst.actorCount; metric=$taskFirst.metric
        workloadComparable=$taskComparable; comparisonEligible=$taskEligible
        gpuPolicy=$taskFirst.gpuPolicy; gpuCoverageComplete=$taskGpuComplete
        fingerprint=$taskDocument.fingerprint; buildGuid=$taskDocument.buildGuid; comparisonNote=$taskNote
    }
    foreach ($taskField in @('n','missing','sampleTicks','simulatedSeconds','sampleWallSeconds','finalDebtSeconds','clampedFrames')) {
        $taskSpan = @($taskGroup.Group | ForEach-Object { [double]$_.$taskField }) | Measure-Object -Minimum -Maximum
        $taskRange[$taskField + 'Min'] = $taskSpan.Minimum
        $taskRange[$taskField + 'Max'] = $taskSpan.Maximum
    }
    # These are three per-run rate extrema, not a pooled/averaged missing rate.
    $taskRateSpan = @($taskGroup.Group | ForEach-Object {
        Get-FiniteNumber $_.missingRate 'missingRate'
    }) | Measure-Object -Minimum -Maximum
    $taskRange['missingRateMin'] = $taskRateSpan.Minimum.ToString('R', [Globalization.CultureInfo]::InvariantCulture)
    $taskRange['missingRateMax'] = $taskRateSpan.Maximum.ToString('R', [Globalization.CultureInfo]::InvariantCulture)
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
