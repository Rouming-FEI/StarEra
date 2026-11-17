param(
    [string]$ProjectPath = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent),
    [ValidateSet('Reference', 'Dots')][string]$Simulation = 'Reference',
    [ValidateSet('MainThread', 'Jobs')][string]$Poses = 'MainThread',
    [switch]$TraceLeaks,
    [switch]$NativeQuit,
    [switch]$ExpectFailure,
    [ValidateRange(1, 600)][int]$TimeoutSeconds = 180
)
$ErrorActionPreference = 'Stop'
$taskProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$taskPlayer = Join-Path $taskProject 'Builds/Windows/StarEra.exe'
if (-not (Test-Path -LiteralPath $taskPlayer)) { throw 'Build the Windows Player first.' }
$taskActive = Get-CimInstance Win32_Process -Filter "Name = 'StarEra.exe'" |
    Where-Object { $_.ExecutablePath -eq $taskPlayer }
if ($taskActive) { throw 'This Player is already running.' }
$taskLog = Join-Path $taskProject ('Logs/player-smoke-' + (Get-Date -Format 'yyyyMMdd-HHmmss-ffff') + '.log')
$taskArgs = @('--smoke', '-screen-width', '1920', '-screen-height', '1080',
    '-screen-fullscreen', '0', '-force-d3d11', '-logFile', $taskLog)
if ($TraceLeaks) { $taskArgs += @('-native-leak-detection', 'EnabledWithStackTrace') }
if ($NativeQuit) { $taskArgs += '--quit-via-application' }
if ($ExpectFailure) { $taskArgs += '--smoke-fail' }
if ($Simulation -eq 'Dots') { $taskArgs += '--dots' }
if ($Poses -eq 'Jobs') { $taskArgs += '--pose-jobs' }
$taskQuoted = @($taskArgs | ForEach-Object {
    if ($_.Contains('"')) { throw 'Unexpected quote in Player argument.' }
    '"' + $_ + '"'
})
$taskStarted = [DateTime]::UtcNow
# 图形验收需要可见的交互式 Player，隐藏窗口可能不提交有效画面。
$taskProcess = Start-Process -FilePath $taskPlayer -ArgumentList $taskQuoted -WindowStyle Normal -PassThru
Write-Output "Player PID: $($taskProcess.Id); log: $taskLog"
if (-not $taskProcess.WaitForExit($TimeoutSeconds * 1000)) {
    Stop-Process -Id $taskProcess.Id
    throw "Player smoke timeout; log: $taskLog"
}
Write-Output "Player exit code: $($taskProcess.ExitCode)"
$taskLines = Get-Content -LiteralPath $taskLog
$taskRuntime = @($taskLines | Where-Object { $_ -match '\[StarEra.Runtime\]' })
$taskSmoke = @($taskLines | Where-Object { $_ -match '\[StarEra.Smoke\]' })
$taskRuntime | Write-Output
$taskSmoke | Write-Output
$taskPose = @($taskLines | Where-Object { $_ -match '\[StarEra.Pose\]' })
$taskPose | Write-Output
$taskPoseBurst = if ($Poses -eq 'Jobs') { 'True' } else { 'False' }
if (-not ($taskPose -match ("mode=$Poses roots=10 burst=$taskPoseBurst independent=True valid=True"))) {
    throw 'Pose job execution, ownership or transform validation failed.'
}
if ($Poses -eq 'Jobs' -and -not (Test-Path -LiteralPath (Join-Path $taskProject 'Builds/Windows/StarEra_Data/Plugins/x86_64/lib_burst_generated.dll'))) {
    throw 'Pose Burst AOT library missing.'
}
if ($Simulation -eq 'Dots') {
    $taskDots = @($taskLines | Where-Object { $_ -match '\[StarEra.Dots\]' })
    $taskDots | Write-Output
    if (-not ($taskDots -match 'burst=True entities=10 deferred=True published=True')) {
        throw 'DOTS native execution or asynchronous publication proof missing.'
    }
    $taskBurstLibrary = Join-Path $taskProject 'Builds/Windows/StarEra_Data/Plugins/x86_64/lib_burst_generated.dll'
    if (-not (Test-Path -LiteralPath $taskBurstLibrary)) { throw 'Burst AOT library missing.' }
}
$taskExit = @($taskLines | Where-Object { $_ -match '\[StarEra.Exit\]' })
$taskExit | Write-Output
$taskExpectedCode = if ($ExpectFailure) { 2 } else { 0 }
$taskExpectedPassed = if ($ExpectFailure) { 'False' } else { 'True' }
if ($ExpectFailure -and -not ($taskSmoke -match 'injectedFailure=True')) { throw 'Failure injection marker missing.' }
if ($taskProcess.ExitCode -ne $taskExpectedCode -or -not ($taskRuntime -match 'backend=IL2CPP') -or
    -not ($taskRuntime -match 'resolution=1920x1080 quality=Balanced') -or
    -not ($taskRuntime -match ("simulation=$Simulation")) -or
    -not ($taskRuntime -match ("poses=$Poses")) -or
    -not ($taskSmoke -match ("passed=$taskExpectedPassed actors=10 views=10")) -or
    -not ($taskExit -match ("code=$taskExpectedCode"))) {
    throw 'Player smoke failed validation.'
}
$taskErrors = @($taskLines | Where-Object { $_ -match 'Exception:|Leak Detected|Crash!!!' })
if ($taskErrors.Count) { $taskErrors | Write-Output; throw 'Player log contains runtime errors.' }
Add-Type -AssemblyName System.Drawing
foreach ($taskName in @('graybox-start.png', 'graybox-respawn.png')) {
    $taskImage = Join-Path $taskProject ('Builds/Windows/SmokeArtifacts/' + $taskName)
    $taskFile = Get-Item -LiteralPath $taskImage
    if ($taskFile.Length -eq 0 -or $taskFile.LastWriteTimeUtc -lt $taskStarted) { throw 'Screenshot missing or stale.' }
    $taskBitmap = [Drawing.Bitmap]::new($taskImage)
    try {
        if ($taskBitmap.Width -ne 1920 -or $taskBitmap.Height -ne 1080) { throw 'Unexpected screenshot size.' }
        $taskColors = [Collections.Generic.HashSet[int]]::new()
        for ($taskY = 15; $taskY -lt $taskBitmap.Height; $taskY += 30) {
            for ($taskX = 15; $taskX -lt $taskBitmap.Width; $taskX += 30) {
                $null = $taskColors.Add($taskBitmap.GetPixel($taskX, $taskY).ToArgb())
            }
        }
        if ($taskColors.Count -lt 8) { throw 'Screenshot is blank; visual verification failed.' }
        Write-Output "Screenshot sampled colors: $($taskColors.Count)"
    }
    finally { $taskBitmap.Dispose() }
    Write-Output "Screenshot: $taskImage"
}
Write-Output "Player smoke verification: PASS; expectedExit=$taskExpectedCode (manual input feel remains unverified)"
