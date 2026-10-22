#requires -Version 7.4
$ErrorActionPreference = 'Stop'
$taskProject = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$taskTemporary = Join-Path ([IO.Path]::GetTempPath()) ('StarEra-SignedPackage-' + [Guid]::NewGuid().ToString('N'))
$taskPrivate = Join-Path $taskTemporary 'private.pem'
$taskScript = Join-Path $taskTemporary 'hud.lua'
$taskOutput = Join-Path $taskTemporary 'package'
$taskSigner = [Security.Cryptography.RSA]::Create(3072)
$taskFakeKey = Join-Path $taskProject ('Logs/not-a-key-' + [Guid]::NewGuid().ToString('N') + '.txt')
function Assert-TaskReject([scriptblock]$Operation) {
    $taskRejected = $false
    try { & $Operation | Out-Null } catch { $taskRejected = $true }
    if (-not $taskRejected) { throw 'Expected the operation to reject this input.' }
}
try {
    New-Item -ItemType Directory -Path $taskTemporary | Out-Null
    [IO.File]::WriteAllText($taskPrivate, $taskSigner.ExportPkcs8PrivateKeyPem())
    [IO.File]::WriteAllText($taskScript, "function health(h,m) return '更新 '..h end`n", [Text.UTF8Encoding]::new($false))
    $taskParameters = @{
        ScriptPath = $taskScript; PrivateKeyPath = $taskPrivate; OutputPath = $taskOutput
        KeyId = 'release-1'; Sequence = 1; MinimumClient = '0.1.0'
        Protocol = 2; Presentation = 1; Resources = ('a' * 64)
    }
    $taskSources = @('UpdateManifest.cs', 'SignedUpdatePackage.cs', 'LocalUpdatePackage.cs') |
        ForEach-Object { Join-Path $taskProject ('Assets/StarEra/Runtime/Updates/' + $_) }
    Add-Type -Path $taskSources
    & (Join-Path $PSScriptRoot 'New-SignedPackage.ps1') @taskParameters
    $taskPublic = $taskSigner.ExportParameters($false)
    $taskRead = {
        [StarEra.Updates.LocalUpdatePackage]::Read($taskOutput, 'release-1', $taskPublic, '0.1.0', 2, 1, ('a' * 64))
    }
    $taskPackage = & $taskRead
    if ($taskPackage.Script -cne [IO.File]::ReadAllText($taskScript) -or $taskPackage.Manifest.Sequence -ne 1) {
        throw 'C# could not consume the package produced by PowerShell.'
    }
    $taskManifestFile = Join-Path $taskOutput 'manifest.txt'
    $taskManifestHash = (Get-FileHash -LiteralPath $taskManifestFile -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($taskPackage.Id -cne $taskManifestHash) { throw 'Package ID differs across implementations.' }
    if (@(Get-ChildItem -LiteralPath $taskOutput -Force).Count -ne 3) { throw 'Unexpected package files.' }
    Assert-TaskReject { & (Join-Path $PSScriptRoot 'New-SignedPackage.ps1') @taskParameters }
    $taskHud = Join-Path $taskOutput 'hud.lua'
    [IO.File]::WriteAllText($taskHud, 'tampered')
    Assert-TaskReject $taskRead
    [IO.File]::Copy($taskScript, $taskHud, $true)
    $taskSignature = Join-Path $taskOutput 'manifest.sig'
    $taskOriginal = [IO.File]::ReadAllBytes($taskSignature)
    $taskCorrupt = $taskOriginal.Clone(); $taskCorrupt[0] = $taskCorrupt[0] -bxor 1
    [IO.File]::WriteAllBytes($taskSignature, $taskCorrupt)
    Assert-TaskReject $taskRead
    [IO.File]::WriteAllBytes($taskSignature, $taskOriginal)
    if ((& $taskRead).Script -cne $taskPackage.Script) { throw 'Restored package differs.' }
    New-Item -ItemType Directory -Path (Split-Path $taskFakeKey -Parent) -Force | Out-Null
    [IO.File]::WriteAllText($taskFakeKey, 'This is a path rejection fixture, not a private key.')
    $taskBad = $taskParameters.Clone()
    $taskBad.OutputPath = Join-Path $taskTemporary 'bad-key'
    $taskBad.PrivateKeyPath = $taskFakeKey
    Assert-TaskReject { & (Join-Path $PSScriptRoot 'New-SignedPackage.ps1') @taskBad }
    foreach ($taskInvalid in @('00.1.0', '0.1', '0.1.0.0')) {
        $taskBad = $taskParameters.Clone(); $taskBad.OutputPath = Join-Path $taskTemporary 'bad-version'
        $taskBad.MinimumClient = $taskInvalid
        Assert-TaskReject { & (Join-Path $PSScriptRoot 'New-SignedPackage.ps1') @taskBad }
        if (Test-Path -LiteralPath $taskBad.OutputPath) { throw 'Invalid input left a partial package.' }
    }
    $taskPublicPem = $taskSigner.ExportSubjectPublicKeyInfoPem()
    [IO.File]::WriteAllText($taskPrivate, $taskPublicPem)
    $taskBad = $taskParameters.Clone(); $taskBad.OutputPath = Join-Path $taskTemporary 'public-only'
    Assert-TaskReject { & (Join-Path $PSScriptRoot 'New-SignedPackage.ps1') @taskBad }
    if (Test-Path -LiteralPath $taskBad.OutputPath) { throw 'Public-only key left a partial package.' }
    $taskSmall = [Security.Cryptography.RSA]::Create(1024)
    try { [IO.File]::WriteAllText($taskPrivate, $taskSmall.ExportPkcs8PrivateKeyPem()) }
    finally { $taskSmall.Dispose() }
    $taskBad.OutputPath = Join-Path $taskTemporary 'small-key'
    Assert-TaskReject { & (Join-Path $PSScriptRoot 'New-SignedPackage.ps1') @taskBad }
    if (Test-Path -LiteralPath $taskBad.OutputPath) { throw 'Short key left a partial package.' }
    [IO.File]::WriteAllText($taskPrivate, $taskSigner.ExportPkcs8PrivateKeyPem())
    foreach ($taskInvalid in @([byte[]]@(0xff), [byte[]]::new(65537), [byte[]]::new(0))) {
        [IO.File]::WriteAllBytes($taskScript, $taskInvalid)
        $taskBad = $taskParameters.Clone(); $taskBad.OutputPath = Join-Path $taskTemporary 'bad-script'
        Assert-TaskReject { & (Join-Path $PSScriptRoot 'New-SignedPackage.ps1') @taskBad }
        if (Test-Path -LiteralPath $taskBad.OutputPath) { throw 'Invalid script left a partial package.' }
    }
    Write-Output 'Signed package interoperability: PASS; valid, tampered, key type/path, version and size cases.'
}
finally {
    $taskSigner.Dispose()
    if (Test-Path -LiteralPath $taskFakeKey) { Remove-Item -LiteralPath $taskFakeKey }
    $taskResolved = [IO.Path]::GetFullPath($taskTemporary)
    $taskParent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    if (-not $taskResolved.StartsWith($taskParent, [StringComparison]::OrdinalIgnoreCase) -or
        [IO.Path]::GetFileName($taskResolved) -notlike 'StarEra-SignedPackage-*') { throw 'Unsafe test cleanup path.' }
    if (Test-Path -LiteralPath $taskResolved) { Remove-Item -LiteralPath $taskResolved -Recurse -Force }
}
