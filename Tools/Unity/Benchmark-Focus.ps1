# Windows desktop setup only. No focus requests are made by the sampling loop.
if (-not ('StarEra.Benchmark.WindowFocusNative' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace StarEra.Benchmark {
    public static class WindowFocusNative {
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out uint owner);
        [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ShowWindowAsync(IntPtr window, int command);
        [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr window);
    }
}
'@
}

function Get-BenchmarkForegroundOwner {
    $taskOwner = 0u
    $taskWindow = [StarEra.Benchmark.WindowFocusNative]::GetForegroundWindow()
    $null = [StarEra.Benchmark.WindowFocusNative]::GetWindowThreadProcessId($taskWindow, [ref]$taskOwner)
    $taskOwner
}

function Initialize-BenchmarkFocus([Diagnostics.Process]$Process) {
    if (-not $IsWindows) { throw 'Benchmark focus setup requires Windows.' }
    if ($null -eq $Process) { throw 'Player process is required.' }
    $taskWatch = [Diagnostics.Stopwatch]::StartNew()
    $taskWindow = [IntPtr]::Zero
    while ($taskWatch.Elapsed.TotalSeconds -lt 10) {
        $Process.Refresh()
        if ($Process.HasExited) { throw 'Player exited before its window was ready.' }
        $taskWindow = $Process.MainWindowHandle
        if ($taskWindow -ne [IntPtr]::Zero) { break }
        Start-Sleep -Milliseconds 50
    }
    if ($taskWindow -eq [IntPtr]::Zero) { throw 'Player did not expose a desktop window within 10 seconds.' }
    # Let Unity finish replacing/configuring its initial window, before warmup/sampling.
    Start-Sleep -Seconds 2
    $Process.Refresh()
    if ($Process.HasExited) { throw 'Player exited during window setup.' }
    $taskWindow = $Process.MainWindowHandle
    $taskOwner = 0u
    $taskThread = [StarEra.Benchmark.WindowFocusNative]::GetWindowThreadProcessId($taskWindow, [ref]$taskOwner)
    if ($taskThread -eq 0 -or $taskOwner -ne $Process.Id) { throw 'Player window ownership changed.' }
    $taskBefore = Get-BenchmarkForegroundOwner
    $taskRestored = $false
    $taskRequested = $false
    if ($taskBefore -ne $Process.Id) {
        $taskRestored = [StarEra.Benchmark.WindowFocusNative]::ShowWindowAsync($taskWindow, 9)
        $taskRequested = [StarEra.Benchmark.WindowFocusNative]::SetForegroundWindow($taskWindow)
    }
    if ($taskBefore -ne $Process.Id -and -not $taskRestored) { throw 'Player window restore request failed.' }
    # These are startup observations, not proof of Unity sampling focus. The existing per-frame
    # Application.isFocused/configuration acceptance remains authoritative and unchanged.
    return [pscustomobject][ordered]@{
        processId=$Process.Id; window=$taskWindow.ToInt64(); beforeOwner=$taskBefore
        foregroundOwner=(Get-BenchmarkForegroundOwner); restorePosted=$taskRestored
        foregroundRequestReturned=$taskRequested; elapsedMilliseconds=$taskWatch.Elapsed.TotalMilliseconds
        checkedUtc=[DateTime]::UtcNow.ToString('o')
    }
}
