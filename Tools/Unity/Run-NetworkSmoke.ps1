param(
    [ValidateSet('Ordinary', 'Dedicated')][string]$ServerTarget = 'Ordinary',
    [string]$ProjectPath = (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent),
    [ValidateRange(15, 120)][int]$TimeoutSeconds = 60,
    [string]$RunId = ('udp-' + (Get-Date -Format 'yyyyMMdd-HHmmss-ffff'))
)
$ErrorActionPreference = 'Stop'
function Read-NetworkRuntimeBuildProof([string]$Text, [string]$Role, [bool]$Dedicated, $Report) {
    $taskTarget = if ($Dedicated) { 'Server' } else { 'Player' }
    $taskMatch = [regex]::Match($Text,
        '\[StarEra.Network\] BUILD dedicated=(True|False) world=(Server|Client) graphics=(\w+)')
    if ($Report.target -cne 'StandaloneWindows64' -or $Report.subtarget -cne $taskTarget -or
        -not $taskMatch.Success -or $taskMatch.Groups[1].Value -cne "$Dedicated" -or
        $taskMatch.Groups[2].Value -cne $Role -or
        ($Dedicated -and ($Role -cne 'Server' -or $taskMatch.Groups[3].Value -cne 'Null'))) {
        throw 'Runtime compile target, World or graphics device differs from the expected build.'
    }
    return [ordered]@{ dedicated=$Dedicated; world=$Role; graphics=$taskMatch.Groups[3].Value }
}
function Read-NetworkPredictionProof([string]$Text, [string]$SessionId, [string]$Epoch) {
    $taskMatch = [regex]::Match($Text, '\[StarEra.Network\] PREDICTION passed=True steps=(\d+) repeated=(\d+)' +
        ' commandSlots=(\d+) restored=True tick=(\d+) authoritativeTick=(\d+) networkTick=(\d+) session=(\d+) epoch=(\d+)')
    if (-not $taskMatch.Success -or [int]$taskMatch.Groups[1].Value -lt 1 -or
        [int]$taskMatch.Groups[2].Value -lt 1 -or [int]$taskMatch.Groups[3].Value -lt 1 -or
        [int]$taskMatch.Groups[3].Value -gt 64 -or [ulong]$taskMatch.Groups[5].Value -eq 0 -or
        [ulong]$taskMatch.Groups[4].Value -lt [ulong]$taskMatch.Groups[5].Value -or
        [uint]$taskMatch.Groups[6].Value -eq 0 -or $taskMatch.Groups[7].Value -cne $SessionId -or
        $taskMatch.Groups[8].Value -cne $Epoch) { throw 'Missing local prediction, replay or correction proof.' }
    return [ordered]@{ steps=[int]$taskMatch.Groups[1].Value; repeated=[int]$taskMatch.Groups[2].Value
        commandSlots=[int]$taskMatch.Groups[3].Value; restored=$true; tick=$taskMatch.Groups[4].Value
        authoritativeTick=$taskMatch.Groups[5].Value; networkTick=$taskMatch.Groups[6].Value }
}
function Read-NetworkSmoothingProof([string]$Text, [string]$SessionId, [string]$Epoch) {
    $taskMatch = [regex]::Match($Text, '\[StarEra.Network\] SMOOTHING passed=True remotePlayers=(\d+) enemies=(\d+)' +
        ' samples=(\d+) catmull=(\d+) linear=(\d+) held=(\d+) extrapolated=(\d+) discontinuities=(\d+) rejected=(\d+)' +
        ' tick=(\d+) session=(\d+) epoch=(\d+)')
    if (-not $taskMatch.Success -or [int]$taskMatch.Groups[1].Value -lt 1 -or
        [int]$taskMatch.Groups[2].Value -lt 1 -or [int]$taskMatch.Groups[3].Value -lt 4 -or
        [int]$taskMatch.Groups[3].Value -gt 64 -or [int]$taskMatch.Groups[4].Value -lt 1 -or
        [uint]$taskMatch.Groups[10].Value -eq 0 -or $taskMatch.Groups[11].Value -cne $SessionId -or
        $taskMatch.Groups[12].Value -cne $Epoch) { throw 'Missing timestamped remote smoothing proof.' }
    return [ordered]@{ remotePlayers=[int]$taskMatch.Groups[1].Value; enemies=[int]$taskMatch.Groups[2].Value
        samples=[int]$taskMatch.Groups[3].Value; catmull=[int]$taskMatch.Groups[4].Value
        linear=[int]$taskMatch.Groups[5].Value; held=[int]$taskMatch.Groups[6].Value
        extrapolated=[int]$taskMatch.Groups[7].Value; discontinuities=[int]$taskMatch.Groups[8].Value
        rejected=[int]$taskMatch.Groups[9].Value; tick=$taskMatch.Groups[10].Value }
}
function Read-NetworkEventProof([string]$Text, [string]$Role, [string]$SessionId, [string]$Epoch) {
    $taskMatch = [regex]::Match($Text, '\[StarEra.Network\] EVENTS passed=True role=' + $Role +
        ' received=(\d+) pending=(\d+) last=(\d+) session=(\d+) epoch=(\d+)')
    if (-not $taskMatch.Success -or [int]$taskMatch.Groups[1].Value -lt 2 -or
        [int]$taskMatch.Groups[2].Value -ne 0 -or [ulong]$taskMatch.Groups[3].Value -eq 0 -or
        $taskMatch.Groups[4].Value -cne $SessionId -or $taskMatch.Groups[5].Value -cne $Epoch) {
        throw "Missing reliable event delivery or acknowledgement proof for $Role."
    }
    return [ordered]@{ received=[int]$taskMatch.Groups[1].Value; pending=0; last=$taskMatch.Groups[3].Value }
}
function Read-NetworkInputProof([string]$Text, [string]$Role, [string]$SessionId, [string]$Epoch) {
    $taskReceipt = if ($Role -eq 'Client') { ' ack=(\d+) consumedTick=(\d+) snapshotTick=(\d+)' } else { '' }
    $taskMatch = [regex]::Match($Text, '\[StarEra.Network\] INPUT passed=True role=' + $Role +
        ' actorId=(\d+) sequence=(\d+) session=(\d+) epoch=(\d+)' + $taskReceipt)
    if (-not $taskMatch.Success -or [ulong]$taskMatch.Groups[2].Value -eq 0 -or
        $taskMatch.Groups[3].Value -cne $SessionId -or $taskMatch.Groups[4].Value -cne $Epoch -or
        ($Role -eq 'Client' -and [int]$taskMatch.Groups[1].Value -le 0)) { throw "Missing input execution proof for $Role." }
    $taskResult = [ordered]@{ actorId=[int]$taskMatch.Groups[1].Value; sequence=$taskMatch.Groups[2].Value }
    if ($Role -eq 'Client') {
        $taskAck = [ulong]$taskMatch.Groups[5].Value
        $taskConsumed = [ulong]$taskMatch.Groups[6].Value
        $taskSnapshot = [ulong]$taskMatch.Groups[7].Value
        if ($taskAck -eq 0 -or $taskAck -gt [ulong]$taskMatch.Groups[2].Value -or
            $taskConsumed -eq 0 -or $taskConsumed -gt $taskSnapshot) {
            throw 'Client input acknowledgement sequence or simulation tick is invalid.'
        }
        $taskResult.ack = $taskMatch.Groups[5].Value
        $taskResult.consumedTick = $taskMatch.Groups[6].Value
        $taskResult.snapshotTick = $taskMatch.Groups[7].Value
    }
    return $taskResult
}
function Read-NetworkCombatProof([string]$Text, [string]$Role, [string]$SessionId, [string]$Epoch) {
    $taskMatch = [regex]::Match($Text, '\[StarEra.Network\] COMBAT passed=True role=' + $Role +
        ' actors=(\d+) tick=(\d+) actorId=(\d+) generation=(\d+) session=(\d+) epoch=(\d+)')
    if (-not $taskMatch.Success -or [int]$taskMatch.Groups[1].Value -ne 11 -or
        [ulong]$taskMatch.Groups[2].Value -lt 11 -or $taskMatch.Groups[5].Value -cne $SessionId -or
        $taskMatch.Groups[6].Value -cne $Epoch) { throw "Missing or invalid combat replication proof for $Role." }
    $taskActorId = [int]$taskMatch.Groups[3].Value
    $taskGeneration = [uint]$taskMatch.Groups[4].Value
    if ($Role -eq 'Client' -and ($taskActorId -le 0 -or $taskGeneration -eq 0)) {
        throw 'Client combat ownership proof is invalid.'
    }
    return [ordered]@{ actors=11; tick=$taskMatch.Groups[2].Value; actorId=$taskActorId; generation=$taskGeneration }
}
function Assert-NetworkBuildProvenance($Provenance, $Report, $Identity) {
    if ($null -eq $Provenance -or $Provenance.buildGuid -cne $Report.buildGuid -or
        $Provenance.fingerprint -cne $Identity.fingerprint -or
        $Provenance.sourceRevision -notmatch '\A[0-9a-f]{40}([0-9a-f]{24})?\z' -or
        (Get-BenchmarkFingerprintFromHashes $Provenance.hashes) -cne $Identity.fingerprint) {
        throw 'Build provenance does not identify this runtime build and source revision.'
    }
}
. (Join-Path $PSScriptRoot 'Benchmark-Artifacts.ps1')
$taskProject = (Resolve-Path -LiteralPath $ProjectPath).Path
if ($RunId -notmatch '\A[A-Za-z0-9_-]{1,80}\z') { throw 'Invalid run ID.' }
if (Get-CimInstance Win32_Process -Filter "Name = 'Unity.exe'" | Where-Object {
    $_.CommandLine -and $_.CommandLine.Contains($taskProject, [StringComparison]::OrdinalIgnoreCase)
}) { throw 'Close this project Editor before running Players.' }
if (Get-CimInstance Win32_Process -Filter "Name = 'StarEra.exe'") { throw 'Close other StarEra Players first.' }
$taskBuild = Join-Path $taskProject 'Builds/WindowsRelease'
$taskReport = Read-BenchmarkJson (Join-Path $taskBuild 'build-summary.json')
Assert-BenchmarkReleaseBuildReport $taskReport
$taskFingerprint = Get-BenchmarkBuildFingerprint $taskBuild
$taskSource = Read-BenchmarkJson (Join-Path $taskBuild 'build-source.json')
Assert-NetworkBuildProvenance $taskSource $taskReport $taskFingerprint
$taskServerBuild = if ($ServerTarget -eq 'Dedicated') { Join-Path $taskProject 'Builds/WindowsServerRelease' } else { $taskBuild }
$taskServerReport = Read-BenchmarkJson (Join-Path $taskServerBuild 'build-summary.json')
Assert-BenchmarkReleaseBuildReport $taskServerReport
$taskServerFingerprint = Get-BenchmarkBuildFingerprint $taskServerBuild
$taskServerSource = Read-BenchmarkJson (Join-Path $taskServerBuild 'build-source.json')
Assert-NetworkBuildProvenance $taskServerSource $taskServerReport $taskServerFingerprint
$taskOutput = Join-Path $taskProject ('Builds/NetworkRuns/' + $RunId)
if (Test-Path -LiteralPath $taskOutput) { throw 'Run evidence already exists.' }
New-Item -ItemType Directory -Path $taskOutput | Out-Null
$taskPlayers = [Collections.Generic.List[object]]::new()
$taskWatch = [Diagnostics.Stopwatch]::StartNew()

function Start-NetworkParticipant([string]$Label, [string[]]$ModeArguments, [string]$BuildPath) {
    $taskLog = Join-Path $taskOutput ($Label + '.log')
    $taskArgs = @($ModeArguments) + @('--network-smoke', '--network-timeout', "$TimeoutSeconds",
        '-batchmode', '-nographics', '-logFile', $taskLog)
    $taskQuoted = @($taskArgs | ForEach-Object {
        if ($_.Contains('"')) { throw 'Unexpected quote in Player argument.' }
        '"' + $_ + '"'
    })
    $taskProcess = Start-Process -FilePath (Join-Path $BuildPath 'StarEra.exe') `
        -ArgumentList $taskQuoted -WindowStyle Hidden -PassThru
    $taskParticipant = [pscustomobject]@{ label=$Label; process=$taskProcess; log=$taskLog }
    $taskPlayers.Add($taskParticipant)
    Write-Output "Started $Label PID=$($taskProcess.Id) log=$taskLog"
}

try {
    $taskServerArgs = if ($ServerTarget -eq 'Dedicated') { @('--port', '0') } else { @('--server', '--port', '0') }
    Start-NetworkParticipant 'server' $taskServerArgs $taskServerBuild
    $taskServer = $taskPlayers[0]
    $taskReady = $null
    while ($taskWatch.Elapsed.TotalSeconds -lt 30) {
        $taskServer.process.Refresh()
        if ($taskServer.process.HasExited) { throw 'Server exited before READY; inspect its log.' }
        if (Test-Path -LiteralPath $taskServer.log) {
            $taskText = [string](Get-Content -LiteralPath $taskServer.log -Raw)
            $taskReady = [regex]::Match($taskText,
                '\[StarEra.Network\] READY role=Server port=(\d+) transport=UDP backend=IL2CPP guid=([a-f0-9]{32}) protocol=1 session=(\d+)')
            if ($taskReady.Success) { break }
        }
        Start-Sleep -Milliseconds 100
    }
    if (-not $taskReady -or -not $taskReady.Success) { throw 'Server READY timeout.' }
    $taskPort = [ushort]$taskReady.Groups[1].Value
    if ($taskPort -eq 0 -or $taskReady.Groups[2].Value -cne $taskServerReport.buildGuid) { throw 'Server build or port mismatch.' }
    $taskSessionId = $taskReady.Groups[3].Value
    if ([ulong]$taskSessionId -eq 0) { throw 'Invalid server session identity.' }
    Start-NetworkParticipant 'client-a' @('--connect', '127.0.0.1', '--port', "$taskPort") $taskBuild
    Start-NetworkParticipant 'client-b' @('--connect', '127.0.0.1', '--port', "$taskPort") $taskBuild
    while ($taskWatch.Elapsed.TotalSeconds -lt $TimeoutSeconds + 45) {
        $taskRunning = 0
        foreach ($taskParticipant in $taskPlayers) {
            $taskParticipant.process.Refresh()
            if (-not $taskParticipant.process.HasExited) { $taskRunning++; continue }
            $taskParticipant.process.WaitForExit()
            if ($taskParticipant.process.ExitCode -ne 0) { throw "Player failed: $($taskParticipant.label); retain logs." }
        }
        if ($taskRunning -eq 0) { break }
        Start-Sleep -Milliseconds 200
    }
    if ($taskRunning -ne 0) { throw 'Network smoke timed out; incomplete logs retained.' }
}
finally {
    foreach ($taskParticipant in $taskPlayers) {
        $taskParticipant.process.Refresh()
        if (-not $taskParticipant.process.HasExited) { Stop-Process -Id $taskParticipant.process.Id }
    }
}

$taskClientProofs = @()
$taskIdentities = [Collections.Generic.HashSet[string]]::new()
$taskNetworkIds = [Collections.Generic.HashSet[int]]::new()
foreach ($taskParticipant in $taskPlayers) {
    $taskText = [string](Get-Content -LiteralPath $taskParticipant.log -Raw)
    if ($taskText -match 'Exception:|Crash!!!|Assertion failed|A Native Collection has not been disposed|Leak Detected') {
        throw "Runtime error in $($taskParticipant.label); retain logs."
    }
    if ($taskText -match '\[StarEra.Runtime\]') { throw 'Online Player started the offline encounter.' }
    if ($taskParticipant.label -eq 'server') {
        $taskServerRuntime = Read-NetworkRuntimeBuildProof $taskText 'Server' ($ServerTarget -eq 'Dedicated') $taskServerReport
        if ($taskText -notmatch '\[StarEra.Network\] SMOKE passed=True role=Server reason=two_clients_left joined=2 left=2 active=0 peak=2 rejected=0') {
            throw 'Server did not prove two simultaneous accepted clients and two departures.'
        }
        $taskServerCombat = Read-NetworkCombatProof $taskText 'Server' $taskSessionId '0'
        $taskServerInput = Read-NetworkInputProof $taskText 'Server' $taskSessionId '0'
        $taskServerEvents = Read-NetworkEventProof $taskText 'Server' $taskSessionId '0'
        continue
    }
    $taskClientReady = [regex]::Match($taskText,
        '\[StarEra.Network\] READY role=Client port=(\d+) transport=UDP backend=IL2CPP guid=([a-f0-9]{32}) protocol=1')
    if (-not $taskClientReady.Success -or [ushort]$taskClientReady.Groups[1].Value -ne $taskPort -or
        $taskClientReady.Groups[2].Value -cne $taskReport.buildGuid) { throw 'Client READY/build/port proof mismatch.' }
    $taskClient = [regex]::Match($taskText,
        '\[StarEra.Network\] SMOKE passed=True role=Client reason=client_left joined=1 left=1 active=0 peak=1 rejected=0 networkId=(\d+) session=(\d+) epoch=(\d+)')
    if (-not $taskClient.Success) { throw 'Client Join/departure proof is missing.' }
    $taskNetworkId = [int]$taskClient.Groups[1].Value
    $taskClientSession = $taskClient.Groups[2].Value
    $taskEpoch = $taskClient.Groups[3].Value
    if ($taskClientSession -cne $taskSessionId -or [ulong]$taskEpoch -eq 0 -or $taskNetworkId -le 0 -or
        -not $taskIdentities.Add($taskClientSession + '/' + $taskEpoch) -or -not $taskNetworkIds.Add($taskNetworkId)) {
        throw 'Client identities are invalid, duplicated or belong to another server session.'
    }
    $taskClientProofs += [ordered]@{
        runtime=(Read-NetworkRuntimeBuildProof $taskText 'Client' $false $taskReport)
        label=$taskParticipant.label; processId=$taskParticipant.process.Id; networkId=$taskNetworkId
        sessionId=$taskClientSession; connectionEpoch=$taskEpoch; log=$taskParticipant.log
        combat=(Read-NetworkCombatProof $taskText 'Client' $taskSessionId $taskEpoch)
        input=(Read-NetworkInputProof $taskText 'Client' $taskSessionId $taskEpoch)
        events=(Read-NetworkEventProof $taskText 'Client' $taskSessionId $taskEpoch)
        smoothing=(Read-NetworkSmoothingProof $taskText $taskSessionId $taskEpoch)
        prediction=(Read-NetworkPredictionProof $taskText $taskSessionId $taskEpoch)
    }
}
if ($taskClientProofs.Count -ne 2) { throw 'Exactly two independent clients are required.' }
$null = Assert-BenchmarkBuildFingerprint $taskBuild $taskFingerprint
$null = Assert-BenchmarkBuildFingerprint $taskServerBuild $taskServerFingerprint
Write-BenchmarkJsonNew (Join-Path $taskOutput 'runner-validation.json') ([ordered]@{
    passed=$true; buildGuid=$taskReport.buildGuid; fingerprint=$taskFingerprint.fingerprint
    hashes=$taskFingerprint.hashes; sourceRevision=$taskSource.sourceRevision
    serverProcessId=$taskServer.process.Id; sessionId=$taskSessionId; port=$taskPort
    serverTarget=$ServerTarget
    serverBuild=[ordered]@{ buildGuid=$taskServerReport.buildGuid; fingerprint=$taskServerFingerprint.fingerprint
        hashes=$taskServerFingerprint.hashes; sourceRevision=$taskServerSource.sourceRevision; runtime=$taskServerRuntime }
    serverCombat=$taskServerCombat
    serverInput=$taskServerInput
    serverEvents=$taskServerEvents
    clients=$taskClientProofs; elapsedSeconds=$taskWatch.Elapsed.TotalSeconds
    scope="$ServerTarget Server plus two ordinary Windows IL2CPP Clients; local headless UDP, Command/ack, prediction/replay/correction, reliable events and remote smoothing; not weak-network visual, capacity or performance validation."
})
Write-Output "Native UDP smoke: PASS; participants=3; joined=2; left=2; output=$taskOutput"
