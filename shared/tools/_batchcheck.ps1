$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing

$src = @'
using System;
using System.Runtime.InteropServices;
public static class PWin2 {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT2 r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [StructLayout(LayoutKind.Sequential)] public struct RECT2 { public int Left, Top, Right, Bottom; }
}
'@
if (-not ('PWin2' -as [type])) { Add-Type -TypeDefinition $src }

$env:SL_DATA_DIR = 'D:\SalmonLauncher\.trial-data'
$exe = 'D:\SalmonLauncher\src\SL.App\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64\SL.exe'
$out = 'D:\SalmonLauncher\.cap23'
New-Item -ItemType Directory -Path $out -Force | Out-Null

$before = @(Get-Process SL -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Id)
Start-Process -FilePath 'cmd.exe' -ArgumentList ('/c start "" "' + $exe + '"') -WorkingDirectory 'D:\SalmonLauncher'
Start-Sleep -Seconds 2

$proc = $null
for ($i = 0; $i -lt 40; $i++) {
    Start-Sleep -Milliseconds 800
    $cand = Get-Process SL -ErrorAction SilentlyContinue | Where-Object { $before -notcontains $_.Id }
    if ($cand) {
        $p = @($cand)[0]
        if ($p.MainWindowHandle -ne [IntPtr]::Zero) { $proc = $p; break }
    }
}
if (-not $proc) { throw 'launcher window not found' }
Write-Host ("pid=" + $proc.Id)

$hwnd = $proc.MainWindowHandle
if ([PWin2]::IsIconic($hwnd)) { [PWin2]::ShowWindow($hwnd, 9) | Out-Null }
[PWin2]::SetWindowPos($hwnd, [IntPtr]::Zero, 0, 0, 1600, 1000, 0x0040) | Out-Null
[PWin2]::SetForegroundWindow($hwnd) | Out-Null
Start-Sleep -Milliseconds 1200

function Shot([string]$name) {
    $r = New-Object PWin2+RECT2
    [PWin2]::GetWindowRect($hwnd, [ref]$r) | Out-Null
    $w = $r.Right - $r.Left
    $h = $r.Bottom - $r.Top
    if ($w -le 0 -or $h -le 0) { return }
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $hdc = $g.GetHdc()
    [PWin2]::PrintWindow($hwnd, $hdc, 2) | Out-Null
    $g.ReleaseHdc($hdc)
    $g.Dispose()
    $path = Join-Path $out $name
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Host "shot $path"
}

function FindByName([string]$name) {
    $win = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
    $c = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, $name)
    return $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $c)
}

$navCond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'NavView')
$nav = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd).FindFirst(
    [System.Windows.Automation.TreeScope]::Descendants, $navCond)
$nameCond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::NameProperty, '批量执行')
$typeCond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::ListItem)
$andCond = New-Object System.Windows.Automation.AndCondition($nameCond, $typeCond)
$items = $nav.FindAll([System.Windows.Automation.TreeScope]::Descendants, $andCond)
Write-Host ("nav matches=" + $items.Count)
if ($items.Count -lt 1) { throw 'nav item 批量执行 not found' }
$navItem = $items.Item(0)
$navItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
Start-Sleep -Milliseconds 1800
Shot '01-batch-page.png'

$startBtn = FindByName '开始执行'
if (-not $startBtn) { throw 'button 开始执行 not found' }
$startBtn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Write-Host 'invoked 开始执行'
Start-Sleep -Milliseconds 1200
Shot '02-running.png'
Start-Sleep -Seconds 5
Shot '03-result.png'

Get-Process SL -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Host 'done'
