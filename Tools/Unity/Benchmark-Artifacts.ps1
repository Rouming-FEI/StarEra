# Shared evidence validation. This file never launches Unity or a Player.
function Assert-BenchmarkReleaseBuildReport($Report) {
    if ($Report.result -cne 'Succeeded' -or $Report.backend -cne 'IL2CPP' -or
        $Report.development -ne $false -or $Report.frameTimingStats -ne $true -or
        $Report.cppConfiguration -cne 'Release' -or $Report.codeGeneration -cne 'OptimizeSpeed' -or
        [string]::IsNullOrWhiteSpace($Report.buildGuid)) {
        throw 'A successful Release/OptimizeSpeed ordinary IL2CPP build with FTM and build GUID is required.'
    }
}

function Get-BenchmarkOrder {
    @('RM200','RJ200','DJ200','RM500','RJ500','DJ500',
        'RJ500','DJ500','RM500','RJ200','DJ200','RM200',
        'DJ200','RM200','RJ200','DJ500','RM500','RJ500')
}

function Assert-BenchmarkMatrixDefinition($Document) {
    if ($Document.gpuPolicy -cne 'AvailabilityOnlyV1') { throw 'Matrix GPU policy is incompatible.' }
    $order = @(Get-BenchmarkOrder)
    $rows = @($Document.runs)
    if ($rows.Count -ne 18) { throw 'Analysis requires exactly 18 independent processes.' }
    $ids = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $modes = @{ RM='ReferenceMain'; RJ='ReferenceJobs'; DJ='DotsJobs' }
    for ($index = 0; $index -lt 18; $index++) {
        $row = $rows[$index]
        $code = $order[$index]
        if ($row.runId -notmatch '\A[A-Za-z0-9_-]{1,80}\z' -or -not $ids.Add($row.runId)) {
            throw 'Manifest run IDs must be safe and unique, including case-insensitive paths.'
        }
        if ($row.order -ne $index + 1 -or $row.repetition -ne [int][Math]::Floor($index / 6) + 1 -or
            $row.mode -cne $modes[$code.Substring(0,2)] -or $row.actorCount -ne [int]$code.Substring(2) -or
            $row.status -cne 'Passed' -or $row.exitCode -ne 0) {
            throw "Matrix order, combination, repetition or process success differs at row $($index+1)."
        }
    }
    if ([string]::IsNullOrWhiteSpace($Document.buildGuid) -or
        (Get-BenchmarkFingerprintFromHashes $Document.hashes) -cne $Document.fingerprint) {
        throw 'Matrix build GUID or canonical fingerprint is invalid.'
    }
}

function Get-BenchmarkHashNames($Hashes) {
    [string[]]$names = if ($Hashes -is [Collections.IDictionary]) { @($Hashes.Keys) }
        else { @($Hashes.PSObject.Properties.Name) }
    [Array]::Sort($names, [StringComparer]::Ordinal)
    $names
}

function Get-BenchmarkFingerprintFromHashes($Hashes, [switch]$Source) {
    if ($null -eq $Hashes) { throw 'Runtime artifact hashes are missing.' }
    $required = @('StarEra.exe', 'GameAssembly.dll', 'StarEra_Data/globalgamemanagers',
        'StarEra_Data/Plugins/x86_64/lib_burst_generated.dll')
    $names = @(Get-BenchmarkHashNames $Hashes)
    if (-not $Source) {
        foreach ($name in $required) {
            if ($names -cnotcontains $name) { throw "Required runtime artifact hash missing: $name" }
        }
    }
    $text = [Text.StringBuilder]::new()
    foreach ($name in $names) {
        if ($name -match '\\|\t|\r|\n|^/|^[A-Za-z]:|(^|/)\.\.(/|$)') { throw 'Unsafe artifact relative path.' }
        $hash = if ($Hashes -is [Collections.IDictionary]) { [string]$Hashes[$name] } else { [string]$Hashes.$name }
        if ($hash -notmatch '\A[0-9A-Fa-f]{64}\z') { throw "Invalid SHA256 for $name" }
        $null = $text.Append($name).Append("`t").Append($hash.ToLowerInvariant()).Append("`n")
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $bytes = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($text.ToString())) }
    finally { $sha.Dispose() }
    [BitConverter]::ToString($bytes).Replace('-', '').ToLowerInvariant()
}

function Get-BenchmarkBuildFingerprint([string]$BuildPath) {
    $resolved = (Resolve-Path -LiteralPath $BuildPath).Path
    $data = Join-Path $resolved 'StarEra_Data'
    if (-not (Test-Path -LiteralPath $data -PathType Container)) { throw 'Runtime StarEra_Data directory missing.' }
    $files = @(Get-ChildItem -LiteralPath $resolved -File -Force | Where-Object Extension -in @('.exe', '.dll'))
    $files += @(Get-ChildItem -LiteralPath $data -File -Recurse -Force)
    $byPath = @{}
    foreach ($file in $files) {
        $relative = [IO.Path]::GetRelativePath($resolved, $file.FullName).Replace('\', '/')
        if ($relative -match '(?i)(^|/)([^/]*(ButDontShipItWithYourGame|DoNotShip)[^/]*|Backup|DebugInformation)(/|$)') { continue }
        $byPath.Add($relative, $file.FullName)
    }
    $hashes = [ordered]@{}
    [string[]]$paths = @($byPath.Keys)
    [Array]::Sort($paths, [StringComparer]::Ordinal)
    foreach ($relative in $paths) {
        $hashes[$relative] = (Get-FileHash -LiteralPath $byPath[$relative] -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    [pscustomobject]@{ fingerprint = (Get-BenchmarkFingerprintFromHashes $hashes); hashes = $hashes }
}

function Assert-BenchmarkBuildFingerprint([string]$BuildPath, $Expected) {
    $actual = Get-BenchmarkBuildFingerprint $BuildPath
    if ($actual.fingerprint -cne $Expected.fingerprint) { throw 'Runtime build fingerprint changed; retain failed evidence.' }
    $actual
}

function Get-BenchmarkSourceFingerprint([string]$ProjectPath) {
    $resolved = (Resolve-Path -LiteralPath $ProjectPath).Path
    $byPath = @{}
    foreach ($name in @('Assets','Packages','ProjectSettings')) {
        $folder = Join-Path $resolved $name
        if (-not (Test-Path -LiteralPath $folder -PathType Container)) { throw "Source folder missing: $name" }
        foreach ($file in Get-ChildItem -LiteralPath $folder -File -Recurse -Force) {
            $relative = [IO.Path]::GetRelativePath($resolved, $file.FullName).Replace('\', '/')
            $byPath.Add($relative, $file.FullName)
        }
    }
    $hashes = [ordered]@{}
    [string[]]$paths = @($byPath.Keys)
    [Array]::Sort($paths, [StringComparer]::Ordinal)
    foreach ($relative in $paths) {
        $hashes[$relative] = (Get-FileHash -LiteralPath $byPath[$relative] -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    [pscustomobject]@{ fingerprint=(Get-BenchmarkFingerprintFromHashes $hashes -Source); hashes=$hashes }
}

function Read-BenchmarkJson([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "Evidence JSON missing: $Path" }
    $value = Get-Content -LiteralPath $Path -Raw -Encoding utf8 | ConvertFrom-Json
    if ($null -eq $value) { throw "Evidence JSON was empty: $Path" }
    $value
}

function Write-BenchmarkJsonNew([string]$Path, $Value) {
    $stream = [IO.FileStream]::new($Path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
    try {
        $writer = [IO.StreamWriter]::new($stream, [Text.UTF8Encoding]::new($false))
        try { $writer.Write(($Value | ConvertTo-Json -Depth 14)) }
        finally { $writer.Dispose() }
    }
    finally { $stream.Dispose() }
}

function Assert-BenchmarkAvailability($Summary, $Availability, $Config) {
    if ($Config.gpuPolicy -cne 'AvailabilityOnlyV1' -or $Availability.gpuPolicy -cne 'AvailabilityOnlyV1') {
        throw 'GPU availability policy is missing or incompatible.'
    }
    $counts = [ordered]@{ frames=$Summary.frames; sampleFrames=$Availability.sampleFrames
        cpu=$Availability.cpuSamples; gpu=$Availability.gpuSamples; gpuMissing=$Availability.gpuMissingFrames
        missing=$Availability.missingFrames; ambiguous=$Availability.ambiguousFrames
        noSuccessor=$Availability.noSuccessorFrames }
    foreach ($name in @('frameWallMs','ftmCpuMs','ftmMainMs','ftmGpuMs')) {
        $metric = $Summary.metrics.$name
        if ($null -eq $metric -or $metric.unit -cne 'ms') { throw "Required metric missing or wrong unit: $name" }
        $counts[$name + '.n'] = $metric.n
        $counts[$name + '.missing'] = $metric.missing
    }
    foreach ($name in @($counts.Keys)) {
        $value = 0L
        if (-not [long]::TryParse([string]$counts[$name], [Globalization.NumberStyles]::None,
            [Globalization.CultureInfo]::InvariantCulture, [ref]$value) -or $value -gt [int]::MaxValue) {
            throw "Invalid nonnegative availability count: $name"
        }
        $counts[$name] = $value
    }
    $frames = $counts.frames
    if ($frames -le 0 -or $counts.sampleFrames -ne $frames -or $counts.cpu -ne $frames -or
        $counts.gpu -gt $frames -or $counts.gpuMissing -ne $frames - $counts.gpu -or
        $counts.missing -ne 0 -or $counts.ambiguous -ne 0 -or $counts.noSuccessor -ne 0 -or
        $Availability.windowMapped -isnot [bool] -or -not $Availability.windowMapped -or
        $Availability.overflow -isnot [bool] -or $Availability.overflow) {
        throw 'Availability window, CPU completeness or GPU counts are inconsistent.'
    }
    foreach ($name in @('frameWallMs','ftmCpuMs','ftmMainMs','ftmGpuMs')) {
        $metric = $Summary.metrics.$name
        $expected = if ($name -eq 'ftmGpuMs') { $counts.gpu } else { $frames }
        if ($counts[$name + '.n'] -ne $expected -or $counts[$name + '.missing'] -ne $frames - $expected) {
            throw "Required metric coverage differs: $name"
        }
        foreach ($key in @('p50','p95','p99','max')) {
            if ($expected -eq 0) {
                if ($metric.$key -cne 'N/A') { throw 'Unavailable GPU statistics must remain N/A.' }
            } else {
                $number = 0d
                if (-not [double]::TryParse([string]$metric.$key, [Globalization.NumberStyles]::Float,
                    [Globalization.CultureInfo]::InvariantCulture, [ref]$number) -or
                    [double]::IsNaN($number) -or [double]::IsInfinity($number) -or $number -le 0) {
                    throw "Invalid positive timing statistic: $name/$key"
                }
            }
        }
    }
    $rate = 0d
    if ($Availability.gpuMissingRate -isnot [string] -or
        -not [double]::TryParse($Availability.gpuMissingRate, [Globalization.NumberStyles]::Float,
            [Globalization.CultureInfo]::InvariantCulture, [ref]$rate) -or
        [double]::IsNaN($rate) -or [double]::IsInfinity($rate) -or $rate -lt 0 -or $rate -gt 1 -or
        [Math]::Abs($rate - $counts.gpuMissing / [double]$frames) -gt 1e-12 -or
        $Availability.gpuCoverageComplete -isnot [bool] -or
        $Availability.gpuCoverageComplete -ne ($counts.gpu -eq $frames)) {
        throw 'GPU missing rate or coverage flag differs from the sampled denominator.'
    }
}

function Assert-BenchmarkReceipt([string]$Directory, [string]$RunId, [string]$Mode,
    [int]$ActorCount, [bool]$Preflight, $ExpectedBuild) {
    $receipt = Read-BenchmarkJson (Join-Path $Directory 'runner-validation.json')
    if ($receipt.runId -cne $RunId -or $receipt.mode -cne $Mode -or
        $receipt.actorCount -ne $ActorCount -or $receipt.exitCode -ne 0 -or
        $receipt.preflight -isnot [bool] -or $receipt.preflight -ne $Preflight) {
        throw "Runner receipt identity or process validation differs: $RunId"
    }
    if ([string]::IsNullOrWhiteSpace($receipt.buildGuid) -or [string]::IsNullOrWhiteSpace($receipt.validatedUtc)) {
        throw "Runner receipt lacks build GUID or completion time: $RunId"
    }
    $null = [DateTime]::Parse($receipt.validatedUtc, [Globalization.CultureInfo]::InvariantCulture,
        [Globalization.DateTimeStyles]::RoundtripKind)
    if ($receipt.fingerprint -cne $ExpectedBuild.fingerprint -or
        (Get-BenchmarkFingerprintFromHashes $receipt.hashes) -cne $receipt.fingerprint -or
        ((Get-BenchmarkFingerprintFromHashes $ExpectedBuild.hashes) -cne $ExpectedBuild.fingerprint)) {
        throw "Runner receipt build fingerprint differs: $RunId"
    }
    if ($ExpectedBuild.buildGuid -and $receipt.buildGuid -cne $ExpectedBuild.buildGuid) {
        throw "Runner receipt build GUID differs: $RunId"
    }
    $summary = Read-BenchmarkJson (Join-Path $Directory 'summary.json')
    $availability = Read-BenchmarkJson (Join-Path $Directory 'availability.json')
    $config = Read-BenchmarkJson (Join-Path $Directory 'config.json')
    Assert-BenchmarkAvailability $summary $availability $config
    if ($receipt.gpuPolicy -cne $config.gpuPolicy) { throw 'Runner receipt GPU policy differs.' }
    $environment = Read-BenchmarkJson (Join-Path $Directory 'environment.json')
    $hostInfo = Read-BenchmarkJson (Join-Path $Directory 'host.json')
    if ($summary.passed -isnot [bool] -or -not $summary.passed -or $summary.mode -cne $Mode -or
        $summary.actorCount -ne $ActorCount -or $summary.preflight -isnot [bool] -or
        $summary.preflight -ne $Preflight -or $environment.buildGuid -cne $receipt.buildGuid -or
        $hostInfo.runId -cne $RunId -or $hostInfo.buildFingerprint -cne $receipt.fingerprint -or
        (Get-BenchmarkFingerprintFromHashes $hostInfo.buildHashes) -cne $receipt.fingerprint) {
        throw "Run documents differ from the successful Runner receipt: $RunId"
    }
    [pscustomobject]@{ Receipt=$receipt; Summary=$summary; Environment=$environment; HostInfo=$hostInfo
        Availability=$availability; Config=$config }
}

function Assert-BenchmarkPlayerLog([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw 'Player log missing.' }
    $errors = @(Select-String -LiteralPath $Path -Pattern 'Exception:', 'Leak Detected', 'Crash!!!',
        'Assertion failed', 'A Native Collection has not been disposed', '^\s*(Assert|Assertion|Error):')
    if ($errors.Count) { throw ('Player reported runtime diagnostics: ' + ($errors.Line -join ' | ')) }
}

function Find-BenchmarkPreflights([string]$Root, $ExpectedBuild) {
    foreach ($directory in Get-ChildItem -LiteralPath $Root -Directory) {
        try {
            $receipt = Read-BenchmarkJson (Join-Path $directory.FullName 'runner-validation.json')
            if ($receipt.preflight -eq $true) {
                $candidate = Assert-BenchmarkReceipt $directory.FullName $directory.Name $receipt.mode `
                    $receipt.actorCount $true $ExpectedBuild
                [pscustomobject]@{ path=$directory.FullName; summary=$candidate.Summary; receipt=$candidate.Receipt }
            }
        }
        catch { Write-Warning "Skipping incomplete or incompatible candidate $($directory.FullName): $($_.Exception.Message)" }
    }
}

function Assert-BenchmarkPreparationImage([string]$Path, [DateTime]$StartedUtc) {
    $file = Get-Item -LiteralPath $Path
    if ($file.Length -eq 0 -or $file.LastWriteTimeUtc -lt $StartedUtc) { throw 'Preparation screenshot missing or stale.' }
    Add-Type -AssemblyName System.Drawing
    $bitmap = [Drawing.Bitmap]::new($file.FullName)
    try {
        if ($bitmap.Width -ne 1920 -or $bitmap.Height -ne 1080) { throw 'Preparation screenshot must be 1920x1080.' }
        $colors = [Collections.Generic.HashSet[int]]::new()
        for ($y = 15; $y -lt $bitmap.Height; $y += 30) {
            for ($x = 15; $x -lt $bitmap.Width; $x += 30) {
                $null = $colors.Add($bitmap.GetPixel($x, $y).ToArgb())
            }
        }
        if ($colors.Count -lt 8) { throw 'Preparation screenshot is blank or has insufficient sampled colors.' }
        Write-Output "Preparation screenshot: 1920x1080; sampled colors=$($colors.Count)"
    }
    finally { $bitmap.Dispose() }
}
