$ErrorActionPreference = 'Stop'
function Get-ReleaseFiles([string]$Root) {
    $base = (Resolve-Path -LiteralPath $Root).Path
    for ($ancestor = [IO.DirectoryInfo]::new($base); $ancestor; $ancestor = $ancestor.Parent) {
        if ($ancestor.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Release paths cannot contain links.' }
    }
    $items = [Collections.Generic.SortedDictionary[string,object]]::new([StringComparer]::Ordinal)
    foreach ($item in Get-ChildItem -LiteralPath $base -Recurse -Force) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Release entries cannot contain links.' }
        if ($item.PSIsContainer) { continue }
        $relative = [IO.Path]::GetRelativePath($base,$item.FullName).Replace('\','/')
        if ($relative -in @('release-manifest.json','release-manifest.sig')) { continue }
        $items.Add($relative,[ordered]@{path=$relative;bytes=$item.Length;sha256=(Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash.ToLowerInvariant()})
    }
    return @($items.Values)
}
function Test-ReleasePackage([string]$Root,[string]$PublicKeyPath) {
    $base = (Resolve-Path -LiteralPath $Root).Path
    $manifestPath = Join-Path $base 'release-manifest.json'
    $signaturePath = Join-Path $base 'release-manifest.sig'
    foreach ($p in @($manifestPath,$signaturePath)) {
        if ((Get-Item -LiteralPath $p).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked metadata rejected.' }
    }
    if ((Get-Item -LiteralPath $manifestPath).Length -gt 4194304 -or (Get-Item -LiteralPath $signaturePath).Length -ne 384) { throw 'Invalid release metadata size.' }
    $bytes = [IO.File]::ReadAllBytes($manifestPath)
    $key = [Security.Cryptography.RSA]::Create()
    try {
        $key.ImportFromPem([IO.File]::ReadAllText((Resolve-Path -LiteralPath $PublicKeyPath).Path))
        if ($key.KeySize -ne 3072 -or -not $key.VerifyData($bytes,[IO.File]::ReadAllBytes($signaturePath),[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)) { throw 'Release signature rejected.' }
    } finally { $key.Dispose() }
    $manifest = [Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json
    if ($manifest.schema -ne 1 -or -not $manifest.version -or @($manifest.files).Count -eq 0) { throw 'Invalid release manifest.' }
    $actual = @(Get-ReleaseFiles $base)
    if ($actual.Count -ne @($manifest.files).Count) { throw 'Release file count differs.' }
    for ($i=0;$i -lt $actual.Count;$i++) {
        $a=$actual[$i]; $b=$manifest.files[$i]
        if ($a.path -cne $b.path -or $a.bytes -ne $b.bytes -or $a.sha256 -cne $b.sha256) { throw "Release file differs: $($a.path)" }
    }
    return $manifest
}
function Assert-ReleaseBuild([string]$Path,[string]$Target) {
    . (Join-Path $PSScriptRoot '../Unity/Benchmark-Artifacts.ps1')
    $report = Get-Content -LiteralPath (Join-Path $Path 'build-summary.json') -Raw | ConvertFrom-Json
    $source = Get-Content -LiteralPath (Join-Path $Path 'build-source.json') -Raw | ConvertFrom-Json
    if ($report.result -cne 'Succeeded' -or $report.errors -ne 0 -or $report.backend -cne 'IL2CPP' -or $report.subtarget -cne $Target -or $report.development -or -not $report.buildGuid) { throw "Invalid $Target build." }
    if ($source.buildGuid -cne $report.buildGuid -or -not $source.fingerprint -or -not $source.sourceRevision) { throw "Missing $Target provenance." }
    if (-not (Test-Path -LiteralPath (Join-Path $Path 'StarEra.exe'))) { throw "Missing $Target executable." }
    if ((Get-BenchmarkBuildFingerprint $Path).fingerprint -cne $source.fingerprint) { throw "$Target runtime files differ from build provenance." }
    $sourceRows = [Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach ($property in $source.sourceAfter.hashes.PSObject.Properties) {
        if ($property.Name.StartsWith('Assets/') -or $property.Name.StartsWith('Packages/')) { $sourceRows.Add($property.Name,[string]$property.Value) }
    }
    if ($sourceRows.Count -eq 0) { throw 'Runtime source hashes are missing.' }
    $sourceText = [Text.StringBuilder]::new()
    foreach ($pair in $sourceRows.GetEnumerator()) { [void]$sourceText.Append($pair.Key+"`n"+$pair.Value+"`n") }
    $sourceHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($sourceText.ToString()))).ToLowerInvariant()
    return [ordered]@{guid=$report.buildGuid;revision=$source.sourceRevision;fingerprint=$source.fingerprint;runtimeSources=$sourceHash}
}
