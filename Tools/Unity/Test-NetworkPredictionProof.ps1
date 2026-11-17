$ErrorActionPreference = 'Stop'
$taskTokens = $null
$taskErrors = $null
$taskAst = [Management.Automation.Language.Parser]::ParseFile(
    (Join-Path $PSScriptRoot 'Run-NetworkSmoke.ps1'), [ref]$taskTokens, [ref]$taskErrors)
if ($taskErrors.Count) { throw 'Network runner has syntax errors.' }
$taskFunction = $taskAst.Find({ param($node)
    $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Read-NetworkPredictionProof'
}, $true)
if ($null -eq $taskFunction) { throw 'Runner does not verify local prediction evidence.' }
. ([scriptblock]::Create($taskFunction.Extent.Text))
$taskValid = '[StarEra.Network] PREDICTION passed=True steps=120 repeated=12 commandSlots=32 restored=True tick=105 authoritativeTick=103 networkTick=207 session=77 epoch=1'
$taskProof = Read-NetworkPredictionProof $taskValid '77' '1'
if ($taskProof.steps -ne 120 -or -not $taskProof.restored) { throw 'Valid prediction evidence was not preserved.' }
$taskRejected = 0
foreach ($taskInvalid in @('', $taskValid.Replace('steps=120', 'steps=0'),
    $taskValid.Replace('repeated=12', 'repeated=0'), $taskValid.Replace('commandSlots=32', 'commandSlots=0'),
    $taskValid.Replace('commandSlots=32', 'commandSlots=65'), $taskValid.Replace('restored=True', 'restored=False'),
    $taskValid.Replace('tick=105', 'tick=102'), $taskValid.Replace('authoritativeTick=103', 'authoritativeTick=0'),
    $taskValid.Replace('networkTick=207', 'networkTick=0'), $taskValid.Replace('session=77', 'session=78'),
    $taskValid.Replace('epoch=1', 'epoch=2'))) {
    $taskFailed = $false
    try { $null = Read-NetworkPredictionProof $taskInvalid '77' '1' }
    catch { $taskFailed = $true }
    if (-not $taskFailed) { throw "Invalid prediction proof was accepted: $taskInvalid" }
    $taskRejected++
}
Write-Output "Prediction proof validation: PASS; valid=1; rejected=$taskRejected"
