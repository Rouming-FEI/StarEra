param(
    [string]$EditorPath = 'C:/Program Files/Unity 6000.3.10f1/Editor/Unity.exe',
    [string]$RunId = ('lua-' + (Get-Date -Format 'yyyyMMdd-HHmmss-ffff')),
    [ValidateRange(60, 3600)][int]$TimeoutSeconds = 1200
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $EditorPath)) { throw 'Matching Unity Editor is required.' }
if ($RunId -notmatch '\A[A-Za-z0-9_-]{1,80}\z') { throw 'Invalid probe run ID.' }
$taskRepo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$taskProject = Join-Path $taskRepo ('Builds/XluaProbes/' + $RunId)
& (Join-Path $PSScriptRoot 'Prepare-Probe.ps1') -ProjectPath $taskProject
function Invoke-ProbeEditor([string]$TaskMethod, [string]$TaskLogName) {
    $taskLog = Join-Path $taskProject ('Evidence/' + $TaskLogName + '.log')
    $taskArgs = @('-batchmode', '-projectPath', $taskProject, '-buildTarget', 'Win64',
        '-executeMethod', ('ProbeBuild.' + $TaskMethod), '-logFile', $taskLog)
    $taskQuoted = $taskArgs | ForEach-Object {
        if ($_.Contains('"')) { throw 'Unexpected quote in Editor argument.' }
        '"' + $_ + '"'
    }
    $taskProcess = Start-Process -FilePath $EditorPath -ArgumentList $taskQuoted -WindowStyle Hidden -PassThru
    Write-Output "Probe Unity PID=$($taskProcess.Id); phase=$TaskMethod; log=$taskLog"
    if (-not $taskProcess.WaitForExit($TimeoutSeconds * 1000)) {
        Stop-Process -Id $taskProcess.Id; throw "Probe $TaskMethod timed out."
    }
    Write-Output "Unity exit code: $($taskProcess.ExitCode)"
    $taskText = Get-Content -LiteralPath $taskLog -Raw
    if ($taskProcess.ExitCode -ne 0 -or $taskText -match 'error CS|Exception:|Leak Detected') {
        throw "Probe $TaskMethod failed; see $taskLog"
    }
}
Invoke-ProbeEditor 'Generate' 'generate'
if (-not (Test-Path -LiteralPath (Join-Path $taskProject 'Assets/XLua/Src/Gen/DelegatesGensBridge.cs'))) {
    throw 'Delegate bridge generation did not produce its source.'
}
Invoke-ProbeEditor 'EditorSmoke' 'editor-generated'
$taskEditor = Get-Content -LiteralPath (Join-Path $taskProject 'Evidence/editor-result.json') -Raw | ConvertFrom-Json
if (-not $taskEditor.passed -or -not $taskEditor.generatedWrapper -or -not $taskEditor.generatedDelegate -or
    -not $taskEditor.disposed -or $taskEditor.backend -cne 'Mono' -or $taskEditor.label -cne 'v1:HP 73') {
    throw 'Editor bridge evidence is incomplete.'
}
Invoke-ProbeEditor 'Build' 'il2cpp-build'
$taskBuild = Get-Content -LiteralPath (Join-Path $taskProject 'Evidence/build-result.json') -Raw | ConvertFrom-Json
if ($taskBuild.result -cne 'Succeeded' -or $taskBuild.errors -ne 0 -or $taskBuild.backend -cne 'IL2CPP' -or
    $taskBuild.stripping -cne 'High' -or [string]::IsNullOrWhiteSpace($taskBuild.guid)) {
    throw 'Native build evidence is incomplete.'
}
& (Join-Path $PSScriptRoot 'Run-Native.ps1') -ProjectPath $taskProject
Write-Output "xLua isolated probe: PASS; project=$taskProject"
