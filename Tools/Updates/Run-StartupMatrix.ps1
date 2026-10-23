param(
    [Parameter(Mandatory)][string]$PrivateKeyPath,
    [Parameter(Mandatory)][string]$RunPath,
    [string]$ProjectPath=(Split-Path (Split-Path $PSScriptRoot -Parent) -Parent)
)
$ErrorActionPreference='Stop'
$taskProject=(Resolve-Path -LiteralPath $ProjectPath).Path
$taskRoot=[IO.Path]::GetFullPath($RunPath)
if(Test-Path -LiteralPath $taskRoot){throw 'Matrix output already exists.'}
New-Item -ItemType Directory -Path $taskRoot | Out-Null
$taskTrust=Get-Content -LiteralPath (Join-Path $taskProject 'Assets/StarEra/GeneratedUpdates/Resources/StarEraStartupTrust.json.txt') -Raw | ConvertFrom-Json
$taskStore=Join-Path $taskRoot 'store'
$taskIncoming=Join-Path $taskStore 'incoming'
$taskScript=Join-Path $taskRoot 'hud.lua'
$taskBuiltin=[IO.File]::ReadAllText((Join-Path $taskProject 'Assets/StarEra/Resources/Lua/hud.lua.txt'))
$taskUpdated=$taskBuiltin.Replace("HP %d / %d","UPDATED %d / %d")
$taskResults=@()
function Run-Case([string]$Name,[int]$Sequence){
    & (Join-Path $PSScriptRoot 'Run-StartupSmoke.ps1') -ProjectPath $taskProject -StorePath $taskStore -ExpectedSequence $Sequence -RunPath (Join-Path $taskRoot $Name)
    $script:taskResults += [ordered]@{name=$Name;sequence=$Sequence;passed=$true}
}
function Incoming([int]$Sequence,[string]$Script){
    if(Test-Path -LiteralPath $taskIncoming){
        $resolved=[IO.Path]::GetFullPath($taskIncoming)
        if([IO.Path]::GetRelativePath($taskRoot,$resolved).StartsWith('..') -or (Split-Path $resolved -Leaf) -cne 'incoming'){throw 'Unsafe incoming cleanup.'}
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
    [IO.File]::WriteAllText($taskScript,$Script,[Text.UTF8Encoding]::new($false))
    & (Join-Path $PSScriptRoot 'New-SignedPackage.ps1') -ScriptPath $taskScript -PrivateKeyPath $PrivateKeyPath -OutputPath $taskIncoming -KeyId $taskTrust.keyId -Sequence $Sequence -MinimumClient $taskTrust.client -Protocol $taskTrust.protocol -Presentation $taskTrust.presentation -Resources $taskTrust.resources
}
Run-Case '00-builtin' 0
Incoming 1 $taskUpdated
Run-Case '01-valid-update' 1
Incoming 2 $taskUpdated
[IO.File]::WriteAllText((Join-Path $taskIncoming 'hud.lua'),'tampered')
Run-Case '02-tampered-script' 1
Incoming 3 'this is invalid Lua'
Run-Case '03-bad-lua' 1
if(Test-Path -LiteralPath $taskIncoming){Remove-Item -LiteralPath $taskIncoming -Recurse -Force}
[IO.File]::WriteAllText($taskScript,$taskUpdated,[Text.UTF8Encoding]::new($false))
& (Join-Path $PSScriptRoot 'New-ContentUpdate.ps1') -ScriptPath $taskScript -ContentPath (Join-Path $taskProject 'Library/com.unity.addressables/aa/Windows') -PrivateKeyPath $PrivateKeyPath -OutputPath $taskIncoming -KeyId $taskTrust.keyId -Sequence 4 -MinimumClient $taskTrust.client
Run-Case '04-script-and-content' 4
[IO.File]::WriteAllText((Join-Path $taskIncoming 'content/catalog.bin'),'tampered catalog')
Run-Case '05-tampered-content' 4
$taskState=Join-Path $taskStore 'state.txt'
$taskStateText=[IO.File]::ReadAllText($taskState)
if(-not $taskStateText.Contains("pending=0`n")){throw 'Confirmed state missing.'}
[IO.File]::WriteAllText($taskState,$taskStateText.Replace("pending=0`n","pending=1`n"),[Text.UTF8Encoding]::new($false))
Run-Case '06-pending-recovery' 1
$taskResults | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $taskRoot 'matrix-results.json') -Encoding utf8
Write-Output "Startup native matrix: PASS ($($taskResults.Count) cases)"
