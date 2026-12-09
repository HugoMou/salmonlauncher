Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Kb {
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    public const byte CTRL = 0x11, K = 0x4B;
    public const uint UP = 0x0002;
}
"@
try { [Kb]::SetProcessDPIAware() | Out-Null } catch {}

Start-Sleep -Milliseconds 400
[Kb]::keybd_event([Kb]::CTRL, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 80
[Kb]::keybd_event([Kb]::K, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 80
[Kb]::keybd_event([Kb]::K, 0, [Kb]::UP, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 80
[Kb]::keybd_event([Kb]::CTRL, 0, [Kb]::UP, [UIntPtr]::Zero)
Write-Output "sent ctrl+k"
