$ErrorActionPreference = 'Stop'
$taskTokens = $null
$taskErrors = $null
$taskAst = [Management.Automation.Language.Parser]::ParseFile(
    (Join-Path $PSScriptRoot 'Run-NetworkSmoke.ps1'), [ref]$taskTokens, [ref]$taskErrors)
if ($taskErrors.Count) { throw 'Network runner has syntax errors.' }
$taskFunction = $taskAst.Find({ param($node)
    $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Read-NetworkInputProof'
}, $true)
if ($null -eq $taskFunction) { throw 'Input proof validator is missing.' }
. ([scriptblock]::Create($taskFunction.Extent.Text))
$taskOld = '[StarEra.Network] INPUT passed=True role=Client actorId=10 sequence=2 session=77 epoch=1'
$taskValid = $taskOld + ' ack=2 consumedTick=100 snapshotTick=102'
$taskRejected = 0
foreach ($taskInvalid in @($taskOld, '', $taskValid.Replace('ack=2', 'ack=0'),
    $taskValid.Replace('ack=2', 'ack=3'), $taskValid.Replace('consumedTick=100', 'consumedTick=0'),
    $taskValid.Replace('consumedTick=100', 'consumedTick=103'),
    $taskValid.Replace('snapshotTick=102', 'snapshotTick=0'),
    $taskValid.Replace('session=77', 'session=78'), $taskValid.Replace('epoch=1', 'epoch=2'),
    $taskValid.Replace('actorId=10', 'actorId=0'), $taskValid.Replace('sequence=2', 'sequence=0'))) {
    $taskFailed = $false
    try { $null = Read-NetworkInputProof $taskInvalid 'Client' '77' '1' }
    catch { $taskFailed = $true }
    if (-not $taskFailed) { throw "Invalid input acknowledgement proof was accepted: $taskInvalid" }
    $taskRejected++
}
$taskProof = Read-NetworkInputProof $taskValid 'Client' '77' '1'
if ($taskProof.ack -ne '2' -or $taskProof.consumedTick -ne '100' -or $taskProof.snapshotTick -ne '102') {
    throw 'Client acknowledgement evidence was not preserved.'
}
$null = Read-NetworkInputProof '[StarEra.Network] INPUT passed=True role=Server actorId=0 sequence=4 session=77 epoch=0' 'Server' '77' '0'
Write-Output "Input acknowledgement proof validation: PASS; client=1; server=1; rejected=$taskRejected"
