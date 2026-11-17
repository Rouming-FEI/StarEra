$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Release.Common.ps1')
$taskRoot = Join-Path ([IO.Path]::GetTempPath()) ('StarEra-ReleaseTests-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $taskRoot | Out-Null
$taskPassed = 0
function Reject([scriptblock]$Operation) {
    $rejected = $false
    try { & $Operation | Out-Null } catch { $rejected=$true }
    if (-not $rejected) { throw 'Expected rejection did not occur.' }
    $script:taskPassed++
}
try {
    $taskPackage = Join-Path $taskRoot 'package'
    New-Item -ItemType Directory -Path $taskPackage | Out-Null
    [IO.File]::WriteAllText((Join-Path $taskPackage 'payload.txt'),'fixture')
    $taskManifest = [ordered]@{schema=1;version='fixture-1';files=@(Get-ReleaseFiles $taskPackage)}
    $taskBytes = [Text.Encoding]::UTF8.GetBytes(($taskManifest | ConvertTo-Json -Depth 6))
    [IO.File]::WriteAllBytes((Join-Path $taskPackage 'release-manifest.json'),$taskBytes)
    $taskKey = [Security.Cryptography.RSA]::Create(3072)
    try {
        [IO.File]::WriteAllText((Join-Path $taskRoot 'public.pem'),$taskKey.ExportSubjectPublicKeyInfoPem())
        [IO.File]::WriteAllBytes((Join-Path $taskPackage 'release-manifest.sig'),$taskKey.SignData($taskBytes,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1))
    } finally { $taskKey.Dispose() }
    $taskPublic = Join-Path $taskRoot 'public.pem'
    [void](Test-ReleasePackage $taskPackage $taskPublic); $taskPassed++
    $taskDestination = Join-Path $taskRoot 'published'
    & (Join-Path $PSScriptRoot 'Publish-Release.ps1') -PackagePath $taskPackage -PublicKeyPath $taskPublic -DestinationPath $taskDestination
    if (Test-Path -LiteralPath $taskDestination) { throw 'Preview unexpectedly published.' }; $taskPassed++
    & (Join-Path $PSScriptRoot 'Publish-Release.ps1') -PackagePath $taskPackage -PublicKeyPath $taskPublic -DestinationPath $taskDestination -Publish
    [void](Test-ReleasePackage $taskDestination $taskPublic); $taskPassed++
    Reject { & (Join-Path $PSScriptRoot 'Publish-Release.ps1') -PackagePath $taskPackage -PublicKeyPath $taskPublic -DestinationPath $taskDestination -Publish }
    Reject { & (Join-Path $PSScriptRoot 'Publish-Release.ps1') -PackagePath $taskPackage -PublicKeyPath $taskPublic -DestinationPath (Join-Path $taskPackage 'inside') -Publish }
    [IO.File]::WriteAllText((Join-Path $taskPackage 'payload.txt'),'changed')
    Reject { Test-ReleasePackage $taskPackage $taskPublic }
    [IO.File]::WriteAllText((Join-Path $taskPackage 'payload.txt'),'fixture')
    [IO.File]::WriteAllText((Join-Path $taskPackage 'extra.txt'),'extra')
    Reject { Test-ReleasePackage $taskPackage $taskPublic }
    Remove-Item -LiteralPath (Join-Path $taskPackage 'extra.txt')
    [IO.File]::WriteAllBytes((Join-Path $taskPackage 'release-manifest.sig'),[byte[]]::new(384))
    Reject { Test-ReleasePackage $taskPackage $taskPublic }
    Write-Output "Release tools: PASS ($taskPassed cases; synthetic files, no Unity build claimed)"
} finally {
    $taskResolved = [IO.Path]::GetFullPath($taskRoot)
    if ([IO.Path]::GetRelativePath([IO.Path]::GetTempPath(),$taskResolved).StartsWith('..') -or (Split-Path $taskResolved -Leaf) -notlike 'StarEra-ReleaseTests-*') { throw 'Unsafe fixture cleanup path.' }
    Remove-Item -LiteralPath $taskResolved -Recurse -Force
}
