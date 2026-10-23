param([Parameter(Mandatory)][string]$PrivateKeyPath,[Parameter(Mandatory)][string]$PublicKeyPath)
$ErrorActionPreference='Stop'
$taskProject=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
Add-Type -Path @((Get-ChildItem -LiteralPath (Join-Path $taskProject 'Assets/StarEra/Runtime/Updates') -Filter '*.cs' -File).FullName)
$taskRoot=Join-Path ([IO.Path]::GetTempPath()) ('StarEra-PathProof-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $taskRoot | Out-Null
$taskScript=Join-Path $taskRoot 'hud.lua';[IO.File]::WriteAllText($taskScript,'signed script')
$taskKey=[Security.Cryptography.RSA]::Create()
try{$taskKey.ImportFromPem([IO.File]::ReadAllText($PublicKeyPath));$taskPublic=$taskKey.ExportParameters($false)}finally{$taskKey.Dispose()}
$taskTrust=[StarEra.Updates.StartupTrust]::new()
$taskTrust.keyId='fixture';$taskTrust.client='0.1.0';$taskTrust.protocol=2;$taskTrust.presentation=1
$taskTrust.resources='a'*64;$taskTrust.modulus=[Convert]::ToBase64String($taskPublic.Modulus);$taskTrust.exponent=[Convert]::ToBase64String($taskPublic.Exponent)
$taskRead=[Func[string,StarEra.Updates.SignedUpdatePackage]]{param($path)[StarEra.Updates.LocalUpdatePackage]::ReadStartup($path,$taskTrust)}
try{
    & (Join-Path $PSScriptRoot 'New-SignedPackage.ps1') -ScriptPath $taskScript -PrivateKeyPath $PrivateKeyPath -OutputPath (Join-Path $taskRoot 'incoming') -KeyId fixture -Sequence 1 -MinimumClient '0.1.0' -Protocol 2 -Presentation 1 -Resources $taskTrust.resources
    $taskStore=[StarEra.Updates.UpdateTransaction]::new($taskRoot,$taskRead,[Action[string]]{param($script)},$null,30,$false,$taskTrust.resources)
    $taskSelected=$taskStore.Select('builtin')
    $taskArchives=@(Get-ChildItem -LiteralPath (Join-Path $taskRoot 'packages') -Directory)
    if($taskArchives.Count -ne 1 -or $taskArchives[0].Name.Length -gt 43){throw 'Archive ID uses more than 43 path characters.'}
    if(($taskRead.Invoke($taskArchives[0].FullName)).Id -cne $taskSelected.Id -or $taskSelected.Id.Length -ne 64){throw 'Short path lost the complete signed identity.'}
    if($taskStore.Select('builtin').Sequence -ne 1){throw 'Short-path package cannot reload.'}
    Write-Output 'Compact package paths: PASS (complete SHA-256 retained)'
}finally{
    $taskResolved=[IO.Path]::GetFullPath($taskRoot)
    if([IO.Path]::GetRelativePath([IO.Path]::GetTempPath(),$taskResolved).StartsWith('..') -or (Split-Path $taskResolved -Leaf) -notlike 'StarEra-PathProof-*'){throw 'Unsafe fixture cleanup.'}
    Remove-Item -LiteralPath $taskResolved -Recurse -Force
}
