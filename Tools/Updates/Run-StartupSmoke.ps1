param(
    [Parameter(Mandatory)][string]$StorePath,
    [Parameter(Mandatory)][ValidateRange(0,2147483647)][int]$ExpectedSequence,
    [Parameter(Mandatory)][string]$RunPath,
    [string]$ProjectPath=(Split-Path (Split-Path $PSScriptRoot -Parent) -Parent),
    [ValidateRange(10,300)][int]$TimeoutSeconds=90
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot '../Unity/Benchmark-Artifacts.ps1')
$taskProject=(Resolve-Path -LiteralPath $ProjectPath).Path
$taskBuild=Join-Path $taskProject 'Builds/WindowsRelease'
$taskStore=[IO.Path]::GetFullPath($StorePath)
$taskRun=[IO.Path]::GetFullPath($RunPath)
if(Test-Path -LiteralPath $taskRun){throw 'Run evidence directory already exists.'}
New-Item -ItemType Directory -Path $taskRun -Force | Out-Null
$taskIdentity=Get-BenchmarkBuildFingerprint $taskBuild
$taskSource=Get-Content -LiteralPath (Join-Path $taskBuild 'build-source.json') -Raw | ConvertFrom-Json
$taskSummary=Get-Content -LiteralPath (Join-Path $taskBuild 'build-summary.json') -Raw | ConvertFrom-Json
if($taskSource.fingerprint -cne $taskIdentity.fingerprint -or $taskSummary.result -cne 'Succeeded' -or $taskSummary.backend -cne 'IL2CPP' -or $taskSummary.development){throw 'Build evidence is invalid or changed.'}
$taskLog=Join-Path $taskRun 'player.log'
$taskArgs=@('-batchmode','-nographics','--startup-update-smoke','--startup-store',$taskStore,'-logFile',$taskLog)
$taskQuoted=$taskArgs | ForEach-Object{if($_.Contains('"')){throw 'Invalid quoted argument.'};'"'+$_+'"'}
$taskProcess=Start-Process -FilePath (Join-Path $taskBuild 'StarEra.exe') -ArgumentList $taskQuoted -WindowStyle Hidden -PassThru
if(-not $taskProcess.WaitForExit($TimeoutSeconds*1000)){Stop-Process -Id $taskProcess.Id;throw 'Startup smoke timed out.'}
$taskText=Get-Content -LiteralPath $taskLog -Raw
$taskPassed=$taskProcess.ExitCode -eq 0 -and $taskText -match ('\[StarEra.Update\] SMOKE passed=True sequence='+$ExpectedSequence+' text=')
$taskAfter=Get-BenchmarkBuildFingerprint $taskBuild
if($taskAfter.fingerprint -cne $taskIdentity.fingerprint){$taskPassed=$false}
$taskEvidence=[ordered]@{passed=$taskPassed;exitCode=$taskProcess.ExitCode;expectedSequence=$ExpectedSequence
    buildGuid=$taskSummary.buildGuid;fingerprint=$taskIdentity.fingerprint;sourceRevision=$taskSource.sourceRevision
    runUtc=[DateTime]::UtcNow.ToString('o');store=$taskStore;log=$taskLog}
$taskEvidence | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $taskRun 'runner-validation.json') -Encoding utf8
if(-not $taskPassed){throw "Startup smoke failed; retain $taskRun"}
Write-Output "Startup IL2CPP smoke: PASS sequence=$ExpectedSequence run=$taskRun"
