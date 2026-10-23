param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9][A-Za-z0-9.-]{0,63}$')][string]$Version,
    [Parameter(Mandatory)][string]$SigningKeyPath,
    [Parameter(Mandatory)][string]$OutputPath,
    [string]$ProjectPath = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent)
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Release.Common.ps1')
$taskProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$taskOutput = [IO.Path]::GetFullPath($OutputPath)
$taskKeyPath = (Resolve-Path -LiteralPath $SigningKeyPath).Path
if ($taskKeyPath.StartsWith($taskProject.TrimEnd('\','/')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw 'Keep the signing key outside the repository.' }
if (Test-Path -LiteralPath $taskOutput) { throw 'Release output already exists.' }
$taskParent = Split-Path $taskOutput -Parent
if (-not (Test-Path -LiteralPath $taskParent -PathType Container)) { throw 'Create the output parent first.' }
$taskClient = Join-Path $taskProject 'Builds/WindowsRelease'
$taskServer = Join-Path $taskProject 'Builds/WindowsServerRelease'
foreach ($taskSourcePath in @($taskClient,$taskServer)) {
    if ($taskOutput.StartsWith($taskSourcePath.TrimEnd('\','/')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw 'Release output cannot be inside a source build.' }
}
$taskClientProof = Assert-ReleaseBuild $taskClient 'Player'
$taskServerProof = Assert-ReleaseBuild $taskServer 'Server'
if ($taskClientProof.revision -cne $taskServerProof.revision) { throw 'Client and Server revisions differ.' }
if ($taskClientProof.runtimeSources -cne $taskServerProof.runtimeSources) { throw 'Client and Server runtime sources differ.' }
$taskStage = Join-Path $taskParent ('.starera-release-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $taskStage | Out-Null
try {
    foreach ($taskPair in @(@($taskClient,'Client'),@($taskServer,'Server'))) {
        [void](Get-ReleaseFiles $taskPair[0])
        $taskSide = Join-Path $taskStage $taskPair[1]
        New-Item -ItemType Directory -Path $taskSide | Out-Null
        foreach ($taskItem in Get-ChildItem -LiteralPath $taskPair[0] -Force) {
            if ($taskItem.Name -match 'ButDontShipItWithYourGame|DoNotShip|Backup|DebugInformation') { continue }
            Copy-Item -LiteralPath $taskItem.FullName -Destination (Join-Path $taskSide $taskItem.Name) -Recurse
        }
    }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Start-Dedicated.ps1') -Destination (Join-Path $taskStage 'Start-Dedicated.ps1')
    $taskManifest = [ordered]@{schema=1;version=$Version;createdUtc=[DateTime]::UtcNow.ToString('o')
        client=$taskClientProof;server=$taskServerProof;files=@(Get-ReleaseFiles $taskStage)}
    $taskBytes = [Text.UTF8Encoding]::new($false).GetBytes(($taskManifest | ConvertTo-Json -Depth 8))
    [IO.File]::WriteAllBytes((Join-Path $taskStage 'release-manifest.json'),$taskBytes)
    $taskRsa = [Security.Cryptography.RSA]::Create()
    try {
        $taskRsa.ImportFromPem([IO.File]::ReadAllText($taskKeyPath))
        if ($taskRsa.KeySize -ne 3072) { throw 'RSA-3072 signing key required.' }
        [IO.File]::WriteAllBytes((Join-Path $taskStage 'release-manifest.sig'),$taskRsa.SignData($taskBytes,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1))
    } finally { $taskRsa.Dispose() }
    Move-Item -LiteralPath $taskStage -Destination $taskOutput
} finally {
    if (Test-Path -LiteralPath $taskStage) {
        if ((Split-Path $taskStage -Parent) -cne $taskParent -or (Split-Path $taskStage -Leaf) -notlike '.starera-release-*') { throw 'Unexpected staging path.' }
        Remove-Item -LiteralPath $taskStage -Recurse -Force
    }
}
Write-Output "Signed release package created: $taskOutput"
