param(
    [Parameter(Mandatory)][string]$PackagePath,
    [Parameter(Mandatory)][string]$PublicKeyPath,
    [Parameter(Mandatory)][string]$DestinationPath,
    [switch]$Publish
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Release.Common.ps1')
$taskManifest = Test-ReleasePackage $PackagePath $PublicKeyPath
$taskDestination = [IO.Path]::GetFullPath($DestinationPath)
if (-not $Publish) { Write-Output "Verified release $($taskManifest.version). Preview destination=$taskDestination; pass -Publish to copy."; return }
if (Test-Path -LiteralPath $taskDestination) { throw 'Publish destination already exists; releases are immutable.' }
$taskSourceRoot=(Resolve-Path -LiteralPath $PackagePath).Path.TrimEnd('\','/')+[IO.Path]::DirectorySeparatorChar
if ($taskDestination.StartsWith($taskSourceRoot,[StringComparison]::OrdinalIgnoreCase)) { throw 'Publish destination cannot be inside its source package.' }
$taskParent = Split-Path $taskDestination -Parent
if (-not (Test-Path -LiteralPath $taskParent -PathType Container)) { throw 'Publish parent must already exist.' }
$taskStage = Join-Path $taskParent ('.starera-publish-' + [Guid]::NewGuid().ToString('N'))
try {
    Copy-Item -LiteralPath (Resolve-Path -LiteralPath $PackagePath).Path -Destination $taskStage -Recurse
    [void](Test-ReleasePackage $taskStage $PublicKeyPath)
    Move-Item -LiteralPath $taskStage -Destination $taskDestination
} finally {
    if (Test-Path -LiteralPath $taskStage) {
        if ((Split-Path $taskStage -Parent) -cne $taskParent -or (Split-Path $taskStage -Leaf) -notlike '.starera-publish-*') { throw 'Unexpected publish staging path.' }
        Remove-Item -LiteralPath $taskStage -Recurse -Force
    }
}
Write-Output "Published verified release: $taskDestination"
