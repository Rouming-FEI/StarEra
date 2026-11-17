param([Parameter(Mandatory)][string]$PrivateKeyPath,[Parameter(Mandatory)][string]$PublicKeyPath)
$ErrorActionPreference='Stop'
$taskProject=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
Add-Type -Path @((Get-ChildItem -LiteralPath (Join-Path $taskProject 'Assets/StarEra/Runtime/Updates') -Filter '*.cs' -File).FullName)
$taskRoot=Join-Path ([IO.Path]::GetTempPath()) ('StarEra-LockProof-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $taskRoot | Out-Null
$taskStorePath=Join-Path $taskRoot 'store';New-Item -ItemType Directory -Path $taskStorePath | Out-Null
$taskScript=Join-Path $taskRoot 'hud.lua';[IO.File]::WriteAllText($taskScript,'valid signed script')
$taskKey=[Security.Cryptography.RSA]::Create()
try{$taskKey.ImportFromPem([IO.File]::ReadAllText($PublicKeyPath));$taskPublic=$taskKey.ExportParameters($false)}finally{$taskKey.Dispose()}
$taskTrust=[StarEra.Updates.StartupTrust]::new()
$taskTrust.keyId='fixture';$taskTrust.client='0.1.0';$taskTrust.protocol=2;$taskTrust.presentation=1
$taskTrust.resources='a'*64;$taskTrust.modulus=[Convert]::ToBase64String($taskPublic.Modulus);$taskTrust.exponent=[Convert]::ToBase64String($taskPublic.Exponent)
$taskRead=[Func[string,StarEra.Updates.SignedUpdatePackage]]{param($path)[StarEra.Updates.LocalUpdatePackage]::ReadStartup($path,$taskTrust)}
$taskPreflight=[Action[string]]{param($text)}
$taskStore=$null
try{
    & (Join-Path $PSScriptRoot 'New-SignedPackage.ps1') -ScriptPath $taskScript -PrivateKeyPath $PrivateKeyPath -OutputPath (Join-Path $taskStorePath 'incoming') -KeyId fixture -Sequence 1 -MinimumClient '0.1.0' -Protocol 2 -Presentation 1 -Resources $taskTrust.resources
    $taskStore=[StarEra.Updates.UpdateTransaction]::new($taskStorePath,$taskRead,$taskPreflight,$null,30,$true,$taskTrust.resources)
    $taskSelection=$taskStore.Select('builtin')
    $taskOther=[StarEra.Updates.UpdateTransaction]::new($taskStorePath,$taskRead,$taskPreflight,$null,30,$false,$taskTrust.resources)
    $taskBlocked=$false
    try{[void]$taskOther.Select('builtin')}catch{$taskBlocked=$_.Exception.ToString().Contains('IOException')}
    if(-not $taskBlocked){throw 'Second startup did not block while activation was pending.'}
    $taskStore.Confirm($taskSelection.Id)
    if($taskOther.Select('builtin').Sequence -ne 1){throw 'Confirmation did not release startup ownership.'}
    Write-Output 'Deferred activation lock: PASS'
}finally{
    if($taskStore -is [IDisposable]){$taskStore.Dispose()}
    $taskResolved=[IO.Path]::GetFullPath($taskRoot)
    if([IO.Path]::GetRelativePath([IO.Path]::GetTempPath(),$taskResolved).StartsWith('..') -or (Split-Path $taskResolved -Leaf) -notlike 'StarEra-LockProof-*'){throw 'Unsafe fixture cleanup.'}
    Remove-Item -LiteralPath $taskResolved -Recurse -Force
}
