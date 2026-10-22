#requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$ScriptPath,
    [Parameter(Mandatory)][string]$PrivateKeyPath,
    [Parameter(Mandatory)][string]$OutputPath,
    [Parameter(Mandatory)][string]$KeyId,
    [Parameter(Mandatory)][ValidateRange(1, 2147483647)][int]$Sequence,
    [Parameter(Mandatory)][string]$MinimumClient,
    [Parameter(Mandatory)][ValidateRange(1, 2147483647)][int]$Protocol,
    [Parameter(Mandatory)][ValidateRange(1, 2147483647)][int]$Presentation,
    [Parameter(Mandatory)][string]$Resources
)
$ErrorActionPreference = 'Stop'
function Read-TaskBounded([string]$Path, [int]$Limit) {
    $taskStream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    try {
        if ($taskStream.Length -lt 1 -or $taskStream.Length -gt $Limit) { throw 'Input file size is invalid.' }
        $taskBytes = [byte[]]::new([int]$taskStream.Length)
        $taskOffset = 0
        while ($taskOffset -lt $taskBytes.Length) {
            $taskRead = $taskStream.Read($taskBytes, $taskOffset, $taskBytes.Length - $taskOffset)
            if ($taskRead -eq 0) { throw 'Input file was truncated.' }
            $taskOffset += $taskRead
        }
        if ($taskStream.ReadByte() -ne -1) { throw 'Input file grew during reading.' }
        return ,$taskBytes
    }
    finally { $taskStream.Dispose() }
}
$taskProject = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
if (-not ('StarEra.Updates.SignedUpdatePackage' -as [type])) {
    Add-Type -Path @(
        (Join-Path $taskProject 'Assets/StarEra/Runtime/Updates/UpdateManifest.cs'),
        (Join-Path $taskProject 'Assets/StarEra/Runtime/Updates/SignedUpdatePackage.cs')
    )
}
$taskPrivate = Get-Item -LiteralPath $PrivateKeyPath -Force
if ($taskPrivate.PSIsContainer -or $taskPrivate.Length -gt 16384 -or
    ($taskPrivate.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid private key file.' }
$taskAncestor = $taskPrivate.Directory
while ($null -ne $taskAncestor) {
    if (($taskAncestor.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        (Test-Path -LiteralPath (Join-Path $taskAncestor.FullName '.git'))) {
        throw 'Private key must be outside Git repositories and reparse paths.'
    }
    $taskAncestor = $taskAncestor.Parent
}
$taskDestination = [IO.Path]::GetFullPath($OutputPath)
if (Test-Path -LiteralPath $taskDestination) { throw 'Output must not exist.' }
$taskParent = Get-Item -LiteralPath (Split-Path $taskDestination -Parent) -Force
if (-not $taskParent.PSIsContainer) { throw 'Output parent must be a directory.' }
$taskAncestor = $taskParent
while ($null -ne $taskAncestor) {
    if ($taskAncestor.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Output path must not contain links.' }
    $taskAncestor = $taskAncestor.Parent
}
$taskInput = Get-Item -LiteralPath $ScriptPath -Force
if ($taskInput.PSIsContainer -or $taskInput.Length -lt 1 -or $taskInput.Length -gt 65536 -or
    ($taskInput.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid HUD script size or type.' }
$taskHud = Read-TaskBounded $taskInput.FullName 65536
$taskUtf8 = [Text.UTF8Encoding]::new($false, $true)
$null = $taskUtf8.GetString($taskHud)
$taskHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($taskHud)).ToLowerInvariant()
$taskText = "starera-update/1`nkey=$KeyId`nsequence=$Sequence`nminimumClient=$MinimumClient`n"
$taskText += "protocol=$Protocol`npresentation=$Presentation`nresources=$Resources`n"
$taskText += "hudBytes=$($taskHud.Length)`nhudSha256=$taskHash`n"
$taskManifest = $taskUtf8.GetBytes($taskText)
$null = [StarEra.Updates.UpdateManifest]::Parse($taskManifest)
$taskSigner = [Security.Cryptography.RSA]::Create()
$taskStage = Join-Path $taskParent.FullName ('.starera-signing-' + [Guid]::NewGuid().ToString('N'))
try {
    $taskSigner.ImportFromPem($taskUtf8.GetString((Read-TaskBounded $taskPrivate.FullName 16384)))
    if ($taskSigner.KeySize -ne 3072) { throw 'A 3072-bit RSA private key is required.' }
    $taskSignature = $taskSigner.SignData($taskManifest, [Security.Cryptography.HashAlgorithmName]::SHA256,
        [Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $taskVerified = [StarEra.Updates.SignedUpdatePackage]::Verify($taskManifest, $taskSignature, $taskHud,
        $KeyId, $taskSigner.ExportParameters($false), $MinimumClient, $Protocol, $Presentation, $Resources)
    New-Item -ItemType Directory -Path $taskStage | Out-Null
    [IO.File]::WriteAllBytes((Join-Path $taskStage 'manifest.txt'), $taskManifest)
    [IO.File]::WriteAllBytes((Join-Path $taskStage 'manifest.sig'), $taskSignature)
    [IO.File]::WriteAllBytes((Join-Path $taskStage 'hud.lua'), $taskHud)
    [IO.Directory]::Move($taskStage, $taskDestination)
    Write-Output "Signed package: id=$($taskVerified.Id) sequence=$Sequence output=$taskDestination"
}
finally {
    $taskSigner.Dispose()
    $taskResolved = [IO.Path]::GetFullPath($taskStage)
    if ([IO.Path]::GetDirectoryName($taskResolved) -cne $taskParent.FullName -or
        [IO.Path]::GetFileName($taskResolved) -notlike '.starera-signing-*') { throw 'Unsafe staging cleanup path.' }
    if (Test-Path -LiteralPath $taskResolved) { Remove-Item -LiteralPath $taskResolved -Recurse -Force }
}
