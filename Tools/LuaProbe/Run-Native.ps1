param([Parameter(Mandatory)][string]$ProjectPath)
$ErrorActionPreference = 'Stop'
$taskProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$taskOutput = Join-Path $taskProject 'Output'
$taskScripts = Join-Path $taskProject 'Evidence/scripts'
$taskTracked = @('XluaProbe.exe', 'GameAssembly.dll', 'XluaProbe_Data/Plugins/x86_64/xlua.dll',
    'XluaProbe_Data/il2cpp_data/Metadata/global-metadata.dat')
function Read-ProbeHashes {
    $taskHashes = [ordered]@{}
    foreach ($taskFile in $taskTracked) {
        $taskHashes[$taskFile] = (Get-FileHash -LiteralPath (Join-Path $taskOutput $taskFile) -Algorithm SHA256).Hash
    }
    return $taskHashes
}
$taskBefore = Read-ProbeHashes
$taskReports = @()
foreach ($taskVersion in @('v1','v2')) {
    $taskContent = "local M = {}`nfunction M.title(api, hp)`n    return '$($taskVersion):' .. api:Describe(hp)`nend`nreturn M`n"
    [IO.File]::WriteAllText((Join-Path $taskScripts 'ui.lua'), $taskContent, [Text.UTF8Encoding]::new($false))
    $taskLog = Join-Path $taskProject ('Evidence/native-' + $taskVersion + '.log')
    if (Test-Path -LiteralPath $taskLog) { throw "Evidence already exists: $taskLog" }
    $taskArgs = @('-batchmode', '-nographics', '--scripts', $taskScripts,
        '--expected', ($taskVersion + ':HP 73'), '-logFile', $taskLog)
    $taskQuoted = $taskArgs | ForEach-Object {
        if ($_.Contains('"')) { throw 'Unexpected quote in Player argument.' }
        '"' + $_ + '"'
    }
    $taskProcess = Start-Process -FilePath (Join-Path $taskOutput 'XluaProbe.exe') `
        -ArgumentList $taskQuoted -WindowStyle Hidden -PassThru
    if (-not $taskProcess.WaitForExit(60000)) { Stop-Process -Id $taskProcess.Id; throw 'Player probe timed out.' }
    $taskText = Get-Content -LiteralPath $taskLog -Raw
    $taskMatch = [regex]::Match($taskText, '(?m)^\[StarEra.XluaProbe\] RESULT (.+)\r?$')
    if ($taskProcess.ExitCode -ne 0 -or -not $taskMatch.Success -or $taskText -match 'Exception:|Leak Detected') {
        Write-Output $taskText
        throw "Native $taskVersion failed with exit $($taskProcess.ExitCode)."
    }
    $taskReport = $taskMatch.Groups[1].Value | ConvertFrom-Json
    if (-not $taskReport.passed -or -not $taskReport.generatedWrapper -or -not $taskReport.generatedDelegate -or
        -not $taskReport.disposed -or $taskReport.backend -cne 'IL2CPP' -or
        $taskReport.label -cne ($taskVersion + ':HP 73') -or $taskReport.luaVersion -cne 'Lua 5.3') {
        throw 'Native bridge evidence is incomplete.'
    }
    $taskReports += $taskReport
    Write-Output ($taskReport | ConvertTo-Json -Compress)
}
$taskAfter = Read-ProbeHashes
if (($taskBefore | ConvertTo-Json -Compress) -cne ($taskAfter | ConvertTo-Json -Compress)) {
    throw 'Player binary changed between script runs.'
}
[ordered]@{ actualDate=(Get-Date -Format 'yyyy-MM-dd'); passed=$true; unchangedBinaries=$taskBefore; reports=$taskReports
    scope='Isolated Lua bridge and external script replacement between process starts; not signed updates, rollback, game integration or CI.' } |
    ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $taskProject 'Evidence/native-validation.json') -Encoding utf8
Write-Output 'IL2CPP bridge, two script versions and unchanged binaries: PASS'
