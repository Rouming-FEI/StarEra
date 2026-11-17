param(
    [Parameter(Mandatory)][string]$ScriptPath,
    [Parameter(Mandatory)][string]$ContentPath,
    [Parameter(Mandatory)][string]$PrivateKeyPath,
    [Parameter(Mandatory)][string]$OutputPath,
    [Parameter(Mandatory)][string]$KeyId,
    [Parameter(Mandatory)][ValidateRange(1,2147483647)][int]$Sequence,
    [string]$MinimumClient='0.1.0'
)
$ErrorActionPreference='Stop'
$taskContent=(Resolve-Path -LiteralPath $ContentPath).Path
$taskOutput=[IO.Path]::GetFullPath($OutputPath)
if (Test-Path -LiteralPath $taskOutput) { throw 'Output already exists.' }
if (-not [IO.Path]::GetRelativePath($taskContent,$taskOutput).StartsWith('..')) { throw 'Output must be outside source content.' }
$taskRows=[Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::Ordinal)
$taskTotal=0L
foreach($taskItem in Get-ChildItem -LiteralPath $taskContent -Force -Recurse){
    if($taskItem.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked content rejected.'}
    if($taskItem.PSIsContainer){continue}
    $taskRelative=[IO.Path]::GetRelativePath($taskContent,$taskItem.FullName).Replace('\','/')
    if($taskRelative.Length -gt 200 -or $taskRelative -notmatch '^[A-Za-z0-9._/-]+$' -or $taskRelative.Split('/') -contains '..'){throw 'Invalid content path.'}
    $taskTotal+=$taskItem.Length
    if($taskItem.Length -gt 268435456 -or $taskTotal -gt 2147483648 -or $taskRows.Count -ge 512){throw 'Content package exceeds bounds.'}
    $taskRows.Add($taskRelative,(Get-FileHash -LiteralPath $taskItem.FullName -Algorithm SHA256).Hash.ToLowerInvariant())
}
if(-not $taskRows.ContainsKey('catalog.bin') -or -not $taskRows.ContainsKey('settings.json')){throw 'Complete Addressables runtime content is required.'}
$taskText=[Text.StringBuilder]::new()
foreach($taskPair in $taskRows.GetEnumerator()){[void]$taskText.Append($taskPair.Key+"`n"+$taskPair.Value+"`n")}
$taskIdentity=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($taskText.ToString()))).ToLowerInvariant()
$taskParent=Split-Path $taskOutput -Parent
$taskStage=Join-Path $taskParent ('.starera-content-'+[Guid]::NewGuid().ToString('N'))
try{
    & (Join-Path $PSScriptRoot 'New-SignedPackage.ps1') -ScriptPath $ScriptPath -PrivateKeyPath $PrivateKeyPath -OutputPath $taskStage -KeyId $KeyId -Sequence $Sequence -MinimumClient $MinimumClient -Protocol 2 -Presentation 1 -Resources $taskIdentity
    Copy-Item -LiteralPath $taskContent -Destination (Join-Path $taskStage 'content') -Recurse
    Move-Item -LiteralPath $taskStage -Destination $taskOutput
}finally{
    if(Test-Path -LiteralPath $taskStage){
        if((Split-Path $taskStage -Parent) -cne $taskParent -or (Split-Path $taskStage -Leaf) -notlike '.starera-content-*'){throw 'Unexpected content staging path.'}
        Remove-Item -LiteralPath $taskStage -Recurse -Force
    }
}
Write-Output "Signed script/content package: $taskOutput resources=$taskIdentity"
