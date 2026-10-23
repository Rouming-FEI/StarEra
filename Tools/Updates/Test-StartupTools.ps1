$ErrorActionPreference='Stop'
$taskProject=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$taskRoot=Join-Path ([IO.Path]::GetTempPath()) ('StarEra-StartupTools-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $taskRoot | Out-Null
$taskPassed=0
function Reject([scriptblock]$Action){$failed=$false;try{& $Action | Out-Null}catch{$failed=$true};if(-not $failed){throw 'Expected rejection.'};$script:taskPassed++}
try{
    $taskKey=[Security.Cryptography.RSA]::Create(3072)
    try{
        $taskPublic=Join-Path $taskRoot 'public.pem';$taskPrivate=Join-Path $taskRoot 'private.pem'
        [IO.File]::WriteAllText($taskPublic,$taskKey.ExportSubjectPublicKeyInfoPem())
        [IO.File]::WriteAllText($taskPrivate,$taskKey.ExportPkcs8PrivateKeyPem())
    }finally{$taskKey.Dispose()}
    $taskFixture=Join-Path $taskRoot 'project'
    $taskContent=Join-Path $taskFixture 'content'
    New-Item -ItemType Directory -Path $taskContent -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $taskContent 'settings.json'),'{}')
    [IO.File]::WriteAllBytes((Join-Path $taskContent 'catalog.bin'),[byte[]](1,2,3))
    & (Join-Path $PSScriptRoot 'Prepare-StartupTrust.ps1') -ProjectPath $taskFixture -ContentPath $taskContent -PublicKeyPath $taskPublic -KeyId fixture
    $taskTrust=Get-Content -LiteralPath (Join-Path $taskFixture 'Assets/StarEra/GeneratedUpdates/Resources/StarEraStartupTrust.json.txt') -Raw | ConvertFrom-Json
    if($taskTrust.protocol -ne 2 -or $taskTrust.resources -notmatch '^[a-f0-9]{64}$'){throw 'Trust identity missing.'};$taskPassed++
    Reject { & (Join-Path $PSScriptRoot 'Prepare-StartupTrust.ps1') -ProjectPath $taskFixture -ContentPath $taskContent -PublicKeyPath $taskPrivate -KeyId fixture }
    $taskScript=Join-Path $taskRoot 'hud.lua';[IO.File]::WriteAllText($taskScript,'function health(h,m) return "ok" end function state(a,d) return a end')
    $taskPackage=Join-Path $taskRoot 'package'
    & (Join-Path $PSScriptRoot 'New-ContentUpdate.ps1') -ScriptPath $taskScript -ContentPath $taskContent -PrivateKeyPath $taskPrivate -OutputPath $taskPackage -KeyId fixture -Sequence 1
    if(-not (Test-Path -LiteralPath (Join-Path $taskPackage 'content/catalog.bin'))){throw 'Catalog not packaged.'};$taskPassed++
    Reject { & (Join-Path $PSScriptRoot 'New-ContentUpdate.ps1') -ScriptPath $taskScript -ContentPath $taskContent -PrivateKeyPath $taskPrivate -OutputPath $taskPackage -KeyId fixture -Sequence 1 }
    Write-Output "Startup tools: PASS ($taskPassed cases; synthetic content only)"
}finally{
    $taskResolved=[IO.Path]::GetFullPath($taskRoot)
    if([IO.Path]::GetRelativePath([IO.Path]::GetTempPath(),$taskResolved).StartsWith('..') -or (Split-Path $taskResolved -Leaf) -notlike 'StarEra-StartupTools-*'){throw 'Unsafe fixture cleanup path.'}
    Remove-Item -LiteralPath $taskResolved -Recurse -Force
}
