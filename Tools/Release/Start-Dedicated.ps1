param(
    [string]$ReleasePath = $PSScriptRoot,
    [ValidatePattern('^([0-9]{1,3}\.){3}[0-9]{1,3}$')][string]$Listen = '127.0.0.1',
    [ValidateRange(1,65535)][int]$Port = 7979,
    [string]$LogPath,
    [switch]$Wait
)
$ErrorActionPreference = 'Stop'
foreach ($taskOctet in $Listen.Split('.')) { if ([int]$taskOctet -gt 255) { throw 'Invalid IPv4 listen address.' } }
$taskRelease = (Resolve-Path -LiteralPath $ReleasePath).Path
$taskExe = Join-Path $taskRelease 'Server/StarEra.exe'
if (-not (Test-Path -LiteralPath $taskExe -PathType Leaf)) { throw 'Dedicated executable is missing.' }
if (-not $LogPath) { $LogPath = Join-Path ([IO.Path]::GetTempPath()) ('starera-server-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.log') }
$taskLog = [IO.Path]::GetFullPath($LogPath)
if ($taskLog.Contains('"')) { throw 'Invalid log path.' }
$taskArgs = @('-batchmode','-nographics','--listen',$Listen,'--port',"$Port",'-logFile',('"'+$taskLog+'"'))
$taskProcess = Start-Process -FilePath $taskExe -ArgumentList $taskArgs -WorkingDirectory (Split-Path $taskExe -Parent) -WindowStyle Hidden -PassThru
Write-Output "Dedicated PID=$($taskProcess.Id) listen=${Listen}:$Port log=$taskLog"
if ($Wait) { $taskProcess.WaitForExit(); if ($taskProcess.ExitCode -ne 0) { throw "Dedicated exit=$($taskProcess.ExitCode)" } }
