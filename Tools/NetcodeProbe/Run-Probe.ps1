param(
    [string]$EditorPath = 'C:/Program Files/Unity 6000.3.10f1/Editor/Unity.exe',
    [int]$TimeoutSeconds = 600
)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$taskOutput = Join-Path $taskRoot '.git/experiments'
$taskProject = Join-Path $taskOutput 'netcode-probe'
$taskManifest = Join-Path $taskProject 'Packages/manifest.json'

if (-not (Test-Path -LiteralPath $EditorPath)) { throw "Editor missing: $EditorPath" }
if (-not (Test-Path -LiteralPath (Join-Path $taskRoot '.git') -PathType Container)) {
    throw 'Run this probe from a checkout with a .git directory.'
}
New-Item -ItemType Directory -Path $taskOutput -Force | Out-Null

function Invoke-ProbeEditor([string[]]$TaskArguments, [string]$TaskLog) {
    # Start-Process joins its argument array; retain quoting for paths with spaces.
    $taskQuoted = @($TaskArguments + @('-logFile', $TaskLog) | ForEach-Object {
        if ($_.Contains('"')) { throw 'Unexpected quote in Unity argument.' }
        '"' + $_ + '"'
    })
    $taskProcess = Start-Process -FilePath $EditorPath -ArgumentList $taskQuoted `
        -WindowStyle Hidden -PassThru
    Write-Output "Unity PID: $($taskProcess.Id); log: $TaskLog"
    if (-not $taskProcess.WaitForExit($TimeoutSeconds * 1000)) {
        Stop-Process -Id $taskProcess.Id
        throw "Probe exceeded $TimeoutSeconds seconds; see $TaskLog"
    }
    Write-Output "Unity exit code: $($taskProcess.ExitCode)"
    if ($taskProcess.ExitCode -ne 0) { throw "Unity failed; see $TaskLog" }
}

if (-not (Test-Path -LiteralPath $taskManifest)) {
    if (Test-Path -LiteralPath $taskProject) {
        throw "Incomplete probe project exists; inspect it before reuse: $taskProject"
    }
    Invoke-ProbeEditor @('-batchmode', '-nographics', '-createProject', $taskProject, '-quit') `
        (Join-Path $taskOutput 'netcode-create.log')
}

$taskEditorFolder = Join-Path $taskProject 'Assets/Editor'
New-Item -ItemType Directory -Path $taskEditorFolder -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'PackageBootstrap.cs') -Destination $taskEditorFolder
$taskDependencies = (Get-Content -LiteralPath $taskManifest -Raw | ConvertFrom-Json).dependencies
if ($taskDependencies.'com.unity.netcode' -ne '1.14.3' -or
    $taskDependencies.'com.unity.test-framework' -ne '1.6.0') {
    Invoke-ProbeEditor @('-batchmode', '-nographics', '-projectPath', $taskProject,
        '-executeMethod', 'StarEra.NetcodeProbe.PackageBootstrap.Install') `
        (Join-Path $taskOutput 'netcode-install.log')
}

foreach ($taskFile in @('RuntimeProbe.cs', 'SnapshotProbe.cs', 'ImportanceProbe.cs')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $taskFile) -Destination $taskEditorFolder
}
$taskOldLeakMode = $env:UNITY_JOBS_NATIVE_LEAK_DETECTION_MODE
$taskRunLog = Join-Path $taskOutput 'netcode-runtime.log'
try {
    $env:UNITY_JOBS_NATIVE_LEAK_DETECTION_MODE = '2'
    Invoke-ProbeEditor @('-batchmode', '-nographics', '-projectPath', $taskProject,
        '-executeMethod', 'StarEra.NetcodeProbe.RuntimeProbe.Run') $taskRunLog
}
finally { $env:UNITY_JOBS_NATIVE_LEAK_DETECTION_MODE = $taskOldLeakMode }

$taskLines = Get-Content -LiteralPath $taskRunLog
$taskIssues = $taskLines | Select-String -Pattern 'error CS', 'Exception:', 'Leak Detected'
if ($taskIssues) {
    $taskIssues | ForEach-Object { Write-Output $_.Line }
    throw 'Probe log contains compilation, runtime or native-allocation errors.'
}
if (-not ($taskLines | Select-String -SimpleMatch '[NetcodeProbe] PASS 8 checks; history=32')) {
    throw 'Expected probe completion marker is absent.'
}
$taskLines | Select-String -SimpleMatch '[NetcodeProbe]' | ForEach-Object { Write-Output $_.Line }
Write-Output 'Compile/runtime exception/native leak scan: PASS'
