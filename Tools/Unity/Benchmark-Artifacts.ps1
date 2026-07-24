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
    $environment = Read-BenchmarkJson (Join-Path $Directory 'environment.json')
    $hostInfo = Read-BenchmarkJson (Join-Path $Directory 'host.json')
    if ($summary.passed -isnot [bool] -or -not $summary.passed -or $summary.mode -cne $Mode -or
        $summary.actorCount -ne $ActorCount -or $summary.preflight -isnot [bool] -or
        $summary.preflight -ne $Preflight -or $environment.buildGuid -cne $receipt.buildGuid -or
        $hostInfo.runId -cne $RunId -or $hostInfo.buildFingerprint -cne $receipt.fingerprint -or
        (Get-BenchmarkFingerprintFromHashes $hostInfo.buildHashes) -cne $receipt.fingerprint) {
        throw "Run documents differ from the successful Runner receipt: $RunId"
    }
    [pscustomobject]@{ Receipt=$receipt; Summary=$summary; Environment=$environment; HostInfo=$hostInfo }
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
