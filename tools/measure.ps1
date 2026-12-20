param(
    [string]$Exe = (Join-Path (Split-Path -Parent $PSScriptRoot) 'DailyPlan.exe'),
    [string]$DataDir = (Join-Path (Split-Path -Parent $PSScriptRoot) 'tmp\memtest'),
    [int]$Cycles = 5
)

$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class WinProbe
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORY_COUNTERS
    {
        public uint cb;
        public uint PageFaultCount;
        public IntPtr PeakWorkingSetSize;
        public IntPtr WorkingSetSize;
        public IntPtr QuotaPeakPagedPoolUsage;
        public IntPtr QuotaPagedPoolUsage;
        public IntPtr QuotaPeakNonPagedPoolUsage;
        public IntPtr QuotaNonPagedPoolUsage;
        public IntPtr PagefileUsage;
        public IntPtr PeakPagefileUsage;
        public IntPtr PrivateUsage;
        public IntPtr PrivateWorkingSetSize;
        public IntPtr SharedWorkingSetSize;
    }

    [DllImport("psapi.dll", SetLastError = true)]
    static extern bool GetProcessMemoryInfo(IntPtr hProcess, ref MEMORY_COUNTERS counters, int cb);

    delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    public static double[] ReadMemory(int pid)
    {
        using (var p = System.Diagnostics.Process.GetProcessById(pid))
        {
            var c = new MEMORY_COUNTERS();
            c.cb = (uint)Marshal.SizeOf(typeof(MEMORY_COUNTERS));
            bool ok = GetProcessMemoryInfo(p.Handle, ref c, (int)c.cb);
            double privWs = ok ? c.PrivateWorkingSetSize.ToInt64() / 1048576.0 : -1;
            double priv = ok ? c.PrivateUsage.ToInt64() / 1048576.0 : -1;
            double ws = ok ? c.WorkingSetSize.ToInt64() / 1048576.0 : p.WorkingSet64 / 1048576.0;
            return new double[] { privWs, priv, ws, p.Threads.Count, p.HandleCount };
        }
    }

    public static IntPtr FindVisibleWindow(int pid, string title)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            uint wpid;
            GetWindowThreadProcessId(h, out wpid);
            if ((int)wpid != pid || !IsWindowVisible(h)) return true;
            var sb = new StringBuilder(256);
            GetWindowText(h, sb, sb.Capacity);
            if (sb.ToString() == title) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static void CloseWindow(IntPtr hwnd)
    {
        PostMessage(hwnd, 0x0010, IntPtr.Zero, IntPtr.Zero);
    }
}
'@

function Format-Mem([int]$ProcessId) {
    $m = [WinProbe]::ReadMemory($ProcessId)
    [pscustomobject]@{
        PrivateWorkingSetMB = [math]::Round($m[0], 2)
        PrivateCommitMB     = [math]::Round($m[1], 2)
        WorkingSetMB        = [math]::Round($m[2], 2)
        Threads             = [int]$m[3]
        Handles             = [int]$m[4]
    }
}

function Wait-Until([scriptblock]$Condition, [int]$TimeoutMs = 5000) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
        if (& $Condition) { return $true }
        Start-Sleep -Milliseconds 100
    }
    return $false
}

function Start-App([string[]]$AppArgs) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $Exe
    $psi.Arguments = ($AppArgs -join ' ')
    $psi.WorkingDirectory = (Split-Path -Parent $Exe)
    $psi.UseShellExecute = $false
    return [System.Diagnostics.Process]::Start($psi)
}

if (Test-Path -LiteralPath $DataDir) {
    $resolved = (Resolve-Path -LiteralPath $DataDir).Path
    $expected = [System.IO.Path]::GetFullPath($DataDir)
    if ($resolved -ne $expected) { throw "refuse to clean unexpected path: $resolved" }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
New-Item -ItemType Directory -Path $DataDir -Force | Out-Null

$results = New-Object System.Collections.Generic.List[object]
$proc = $null
try {
    $args1 = @('--autostart', '--data-dir', ('"' + $DataDir + '"'))
    $proc = Start-App $args1
    Start-Sleep -Seconds 4
    if ($proc.HasExited) { throw "app exited early, code=$($proc.ExitCode)" }
    $m = Format-Mem $proc.Id
    $results.Add([pscustomobject]@{ Stage = 'tray-idle'; PrivateWorkingSetMB = $m.PrivateWorkingSetMB; PrivateCommitMB = $m.PrivateCommitMB; WorkingSetMB = $m.WorkingSetMB; Threads = $m.Threads; Handles = $m.Handles })

    for ($i = 1; $i -le $Cycles; $i++) {
        $args2 = @('--data-dir', ('"' + $DataDir + '"'))
        $second = Start-App $args2
        [void]$second.WaitForExit(3000)
        $hwnd = [IntPtr]::Zero
        $ok = Wait-Until { $script:hwnd = [WinProbe]::FindVisibleWindow($proc.Id, ([char]0x6BCF + [char]0x65E5 + [char]0x5B89 + [char]0x6392)); $script:hwnd -ne [IntPtr]::Zero } 5000
        if (-not $ok) { throw "main window did not appear in cycle $i" }
        Start-Sleep -Milliseconds 1200
        $m = Format-Mem $proc.Id
        $results.Add([pscustomobject]@{ Stage = ("main-open #" + $i); PrivateWorkingSetMB = $m.PrivateWorkingSetMB; PrivateCommitMB = $m.PrivateCommitMB; WorkingSetMB = $m.WorkingSetMB; Threads = $m.Threads; Handles = $m.Handles })

        [WinProbe]::CloseWindow([IntPtr]$script:hwnd)
        $closed = Wait-Until { [WinProbe]::FindVisibleWindow($proc.Id, ([char]0x6BCF + [char]0x65E5 + [char]0x5B89 + [char]0x6392)) -eq [IntPtr]::Zero } 5000
        if (-not $closed) { throw "main window did not close in cycle $i" }
        Start-Sleep -Milliseconds 900
        $m = Format-Mem $proc.Id
        $results.Add([pscustomobject]@{ Stage = ("main-closed #" + $i); PrivateWorkingSetMB = $m.PrivateWorkingSetMB; PrivateCommitMB = $m.PrivateCommitMB; WorkingSetMB = $m.WorkingSetMB; Threads = $m.Threads; Handles = $m.Handles })
    }
}
finally {
    if ($proc -ne $null) {
        try { if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } } catch { }
    }
}

$results | Format-Table -AutoSize
