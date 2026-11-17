$ErrorActionPreference = 'Stop'
$taskTokens = $null
$taskErrors = $null
$taskAst = [Management.Automation.Language.Parser]::ParseFile(
    (Join-Path $PSScriptRoot 'Run-NetworkSmoke.ps1'), [ref]$taskTokens, [ref]$taskErrors)
if ($taskErrors.Count) { throw 'Network runner has syntax errors.' }
$taskFunction = $taskAst.Find({ param($node)
    $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Read-NetworkRuntimeBuildProof'
}, $true)
if ($null -eq $taskFunction) { throw 'Runner does not verify the Dedicated runtime build.' }
. ([scriptblock]::Create($taskFunction.Extent.Text))
$taskServer = [pscustomobject]@{ subtarget='Server'; target='StandaloneWindows64' }
$taskClient = [pscustomobject]@{ subtarget='Player'; target='StandaloneWindows64' }
$taskDedicated = '[StarEra.Network] BUILD dedicated=True world=Server graphics=Null'
$taskOrdinary = '[StarEra.Network] BUILD dedicated=False world=Client graphics=Null'
$taskProof = Read-NetworkRuntimeBuildProof $taskDedicated 'Server' $true $taskServer
if (-not $taskProof.dedicated -or $taskProof.world -cne 'Server') { throw 'Dedicated evidence lost.' }
$taskProof = Read-NetworkRuntimeBuildProof $taskOrdinary 'Client' $false $taskClient
if ($taskProof.dedicated -or $taskProof.world -cne 'Client') { throw 'Client evidence lost.' }
$taskRejected = 0
foreach ($taskCase in @(
    @{ text=''; role='Server'; dedicated=$true; report=$taskServer },
    @{ text=$taskDedicated.Replace('True','False'); role='Server'; dedicated=$true; report=$taskServer },
    @{ text=$taskDedicated.Replace('Server','Client'); role='Server'; dedicated=$true; report=$taskServer },
    @{ text=$taskDedicated.Replace('Null','Direct3D11'); role='Server'; dedicated=$true; report=$taskServer },
    @{ text=$taskDedicated; role='Server'; dedicated=$true; report=$taskClient },
    @{ text=$taskOrdinary; role='Client'; dedicated=$false; report=$taskServer },
    @{ text=$taskOrdinary.Replace('False','True'); role='Client'; dedicated=$false; report=$taskClient },
    @{ text=$taskDedicated; role='Server'; dedicated=$true; report=[pscustomobject]@{target='StandaloneWindows64'} },
    @{ text=$taskDedicated; role='Server'; dedicated=$true; report=[pscustomobject]@{subtarget='Server';target='StandaloneLinux64'} }
)) {
    $taskFailed = $false
    try { $null = Read-NetworkRuntimeBuildProof $taskCase.text $taskCase.role $taskCase.dedicated $taskCase.report }
    catch { $taskFailed = $true }
    if (-not $taskFailed) { throw "Invalid build proof accepted: $($taskCase | ConvertTo-Json -Compress)" }
    $taskRejected++
}
Write-Output "Runtime build proof: PASS; valid=2; rejected=$taskRejected"
