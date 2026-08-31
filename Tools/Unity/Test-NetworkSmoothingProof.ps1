$ErrorActionPreference = 'Stop'
$taskTokens = $null
$taskErrors = $null
$taskAst = [Management.Automation.Language.Parser]::ParseFile(
    (Join-Path $PSScriptRoot 'Run-NetworkSmoke.ps1'), [ref]$taskTokens, [ref]$taskErrors)
if ($taskErrors.Count) { throw 'Network runner has syntax errors.' }
$taskFunction = $taskAst.Find({ param($node)
    $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Read-NetworkSmoothingProof'
}, $true)
if ($null -eq $taskFunction) { throw 'Runner does not verify remote smoothing evidence.' }
. ([scriptblock]::Create($taskFunction.Extent.Text))
$taskValid = '[StarEra.Network] SMOOTHING passed=True remotePlayers=1 enemies=9 samples=32 catmull=120 linear=2 held=3 extrapolated=0 discontinuities=0 rejected=0 tick=100 session=77 epoch=2'
$taskProof = Read-NetworkSmoothingProof $taskValid '77' '2'
if ($taskProof.samples -ne 32 -or $taskProof.catmull -ne 120) { throw 'Valid smoothing evidence was not preserved.' }
$taskRejected = 0
foreach ($taskInvalid in @('', $taskValid.Replace('samples=32', 'samples=3'),
    $taskValid.Replace('samples=32', 'samples=65'), $taskValid.Replace('catmull=120', 'catmull=0'),
    $taskValid.Replace('remotePlayers=1', 'remotePlayers=0'), $taskValid.Replace('enemies=9', 'enemies=0'),
    $taskValid.Replace('tick=100', 'tick=0'), $taskValid.Replace('session=77', 'session=78'),
    $taskValid.Replace('epoch=2', 'epoch=1'))) {
    $taskFailed = $false
    try { $null = Read-NetworkSmoothingProof $taskInvalid '77' '2' }
    catch { $taskFailed = $true }
    if (-not $taskFailed) { throw "Invalid smoothing evidence was accepted: $taskInvalid" }
    $taskRejected++
}
Write-Output "Smoothing proof validation: PASS; valid=1; rejected=$taskRejected"
