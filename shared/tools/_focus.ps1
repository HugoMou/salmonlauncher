param([string]$ProcessName = "SL")
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Win {
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
}
"@
try { [Win]::SetProcessDPIAware() | Out-Null } catch {}
$p = Get-Process -Name $ProcessName -ErrorAction Stop | Select-Object -First 1
[Win]::ShowWindow($p.MainWindowHandle, 9) | Out-Null   # SW_RESTORE
[Win]::SetForegroundWindow($p.MainWindowHandle) | Out-Null
Start-Sleep -Milliseconds 700
Write-Output "activated $($p.Id) '$($p.MainWindowTitle)'"
