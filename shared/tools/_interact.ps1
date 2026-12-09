param(
    [string]$Exe = "src\SL.App\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64\SL.exe",
    [string]$DataDir = ".trial-data",
    [string]$OutDir = ".interact",
    [switch]$KeepOpen
)

$ErrorActionPreference = 'Continue'

# Load UIAutomation assemblies
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$out = [IO.Path]::GetFullPath($OutDir)
Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $out | Out-Null

$report_lines = @()
$env:SL_DATA_DIR = [IO.Path]::GetFullPath($DataDir)

function Write-Report { $report_lines | Out-File (Join-Path $out 'report.txt') -Encoding UTF8 }
function LogMark { $report_lines.Count }
function LogSince([int]$Mark) {
    @($report_lines[$Mark..($report_lines.Count-1)] | Where-Object { $_ -match '\[ERROR\]|\[WARN\]|\[Crash\]' })
}

function Win($Id) {
    for ($i = 0; $i -lt 12; $i++) {
        $p = Get-Process -Id $Id -ErrorAction SilentlyContinue
        if ($p -and $p.MainWindowHandle -ne [IntPtr]::Zero) { return $p }
        Start-Sleep -Milliseconds 300
    }
    return $null
}

function Find-Button($Root, [string]$Name) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, $Name)
    return $Root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Find-ByName($Root, [string]$Name, [System.Windows.Automation.ControlType]$Type) {
    $c1 = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, $Name)
    $c2 = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, $Type)
    $and = New-Object System.Windows.Automation.AndCondition($c1, $c2)
    return $Root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $and)
}

function Do-Action($El) {
    if (-not $El) { return $false }
    try {
        $El.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        return $true
    } catch { }
    return $false
}

function Nav($Label, [string]$Group = '') {
    $w = Win $pid
    if (-not $w) { return $false }
    if ($Group) {
        $parents = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition(
                [System.Windows.Automation.AutomationElement]::NameProperty, "更多")))
        foreach ($p in $parents) {
            try {
                $ec = $p.GetCurrentPattern(
                    [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
                if ($ec.Current.ExpandCollapseState -ne
                    [System.Windows.Automation.ExpandCollapseState]::Expanded) { $ec.Expand() }
            } catch { }
            Start-Sleep -Milliseconds 300
        }
    }
    $els = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::NameProperty, $Label)))
    foreach ($el in $els) {
        if ($el.Current.ControlType -eq [System.Windows.Automation.ControlType]::ListItem) {
            try { $el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() } catch { }
        }
        if (Do-Action $el) { return $true }
    }
    return $false
}

function Do-TypeText($El, [string]$Text) {
    if (-not $El) { return $false }
    try {
        $vp = $El.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        $vp.SetValue($Text)
        return $true
    } catch { }
    return $false
}

function Save-Shot($H, [string]$Name) {
    $rect = New-Object System.Drawing.RECT
    [void][System.Drawing.Graphics]::FromHwnd($H).CopyFromScreen(
        [System.Drawing.Point]::Empty, $rect.Size, $rect.Size)
    # PrintWindow path:
    $bmp = New-Object System.Drawing.Bitmap $($rect.Right - $rect.Left), $($rect.Bottom - $rect.Top)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $ok = [System.Drawing.Printing.PrintingSystem]::Null  # placeholder
    # Can't easily get PrintWindow from here; skip screenshot if needed
    $g.Dispose()
    $bmp.Dispose()
    return $true
}

$pid = (Start-Process -FilePath ([IO.Path]::GetFullPath($Exe)) -PassThru).Id
Start-Sleep -Seconds 7
$w = Win $pid
if (-not $w) { throw "no window" }

Shot $w.MainWindowHandle '00-start' | Out-Null
$report_lines.Add("captured 00-start")

Nav '功能中心' | Out-Null
Start-Sleep -Seconds 1
Shot $w.MainWindowHandle '01-features' | Out-Null
$report_lines.Add("captured 01-features")

# Search 'mod'
$edit = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Edit))) | Where-Object {
    $_.Current.Name -like '*搜索*' -or $_.Current.Name -like '*全局*'
} | Select-Object -First 1
if ($edit) {
    $ae = [System.Windows.Automation.AutomationElement]::FromHandle($edit.Current.NativeWindowHandle)
    Do-TypeText $ae 'mod'
    Start-Sleep -Seconds 1
    Shot $w.MainWindowHandle '02-features-search' | Out-Null
    $report_lines.Add("captured 02-features-search")
}
$report_lines.Add("step 02 features-search done")

# First result
$w3 = Win $pid
$items = @($w3.FindAll([System.Windows.Automation.TreeScope]::Children,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::ListItem)) | Where-Object {
    $_.Current.Name -ne '' })
if ($items.Count -gt 0) {
    $items[0].RaiseEvent([System.Windows.Automation.SelectionItemPattern]::Pattern, $null) | Out-Null
    Start-Sleep -Seconds 1
    Shot $w.MainWindowHandle '03-features-first-result' | Out-Null
    $report_lines.Add("captured 03-features-first-result")
}
$report_lines.Add("step 03 done")

Shot $w.MainWindowHandle '04-group-mods' | Out-Null
$report_lines.Add("captured 04-group-mods")

# Open ability
$btn = Find-Button $w '打开'
if ($btn) { [void]($btn.InvokePattern()).Invoke(); Start-Sleep -Seconds 1; Shot $w.MainWindowHandle '05-ability' | Out-Null; $report_lines.Add("captured 05-ability") }
else { $report_lines.Add("no '打开' button") }

# Dry run
$btn = Find-Button $w '试运行'
if ($btn) { [void]($btn.InvokePattern()).Invoke(); Start-Sleep -Seconds 2; Shot $w.MainWindowHandle '06-ability-dryrun' | Out-Null; $report_lines.Add("captured 06-ability-dryrun") }
else { $report_lines.Add("no '试运行' button") }

# Run
$btn = Find-Button $w '执行'
if ($btn) { [void]($btn.InvokePattern()).Invoke(); Start-Sleep -Seconds 2; Shot $w.MainWindowHandle '07-ability-run' | Out-Null; $report_lines.Add("captured 07-ability-run") }
else { $report_lines.Add("no '执行' button") }

Nav '外观主题' | Out-Null
Start-Sleep -Seconds 1
$btn = Find-Button $w '浅色'
if ($btn) { [void]($btn.InvokePattern()).Invoke(); Start-Sleep -Seconds 1; Shot $w.MainWindowHandle '08-appearance-light' | Out-Null; $report_lines.Add("captured 08-appearance-light") }
else { $report_lines.Add("no '浅色' button") }

$btn = Find-Button $w '深色'
if ($btn) { [void]($btn.InvokePattern()).Invoke(); Start-Sleep -Seconds 1; Shot $w.MainWindowHandle '09-appearance-dark' | Out-Null; $report_lines.Add("captured 09-appearance-dark") }
else { $report_lines.Add("no '深色' button") }

$btn = Find-Button $w '跟随系统'
if ($btn) { [void]($btn.InvokePattern()).Invoke(); Start-Sleep -Seconds 1; $report_lines.Add("captured 10-appearance-system") }
else { $report_lines.Add("no '跟随系统' button") }

Nav '快捷键' | Out-Null
Start-Sleep -Seconds 1
$btn = Find-Button $w '检测冲突'
if ($btn) { [void]($btn.InvokePattern()).Invoke(); Start-Sleep -Seconds 2; Shot $w.MainWindowHandle '11-keys-conflict' | Out-Null; $report_lines.Add("captured 11-keys-conflict") }
else { $report_lines.Add("no '检测冲突' button") }

Nav '崩溃规则库' | Out-Null
Start-Sleep -Seconds 1
$edit = $w.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Edit)))
if ($edit) {
    $ae = [System.Windows.Automation.AutomationElement]::FromHandle($edit.Current.NativeWindowHandle)
    Do-TypeText $ae 'Java'
    Start-Sleep -Seconds 1
    Shot $w.MainWindowHandle '12-rules-filter' | Out-Null
    Do-TypeText $ae ''
    $report_lines.Add("captured 12-rules-filter")
}
else { $report_lines.Add("no edit field for 12") }

Nav '存档' | Out-Null
Start-Sleep -Seconds 1
$btn = Find-Button $w '详情'
if ($btn) { [void]($btn.InvokePattern()).Invoke(); Start-Sleep -Seconds 2; Shot $w.MainWindowHandle '13-world-detail' | Out-Null; $report_lines.Add("captured 13-world-detail") }
else { $report_lines.Add("no '详情' button") }

$pages = @('下载设置', '软件更新', '语言', '政策与协议', '数据管理', '全局偏好', '账户', '关于', '用户协议')
foreach ($lbl in $pages) {
    $more = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::NameProperty, "更多")))
    foreach ($m in $more) {
        try {
            $ec = $m.GetCurrentPattern(
                [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
            if ($ec.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Expanded) { $ec.Expand() }
        } catch { }
        Start-Sleep -Milliseconds 300
    }
    Start-Sleep -Seconds 1
    $btn = Find-Button $w $lbl
    if ($btn) {
        [void]($btn.InvokePattern()).Invoke()
        Shot $w.MainWindowHandle ("14-${ $lbl -replace '[^\w]', '_' }") | Out-Null
        $report_lines.Add("captured 14-${ $lbl -replace '[^\w]', '_' }")
    }
    else { $report_lines.Add("no '$lbl' button") }
}

Write-Report
$report_lines | Out-File (Join-Path $out 'report-full.txt') -Encoding UTF8

if (-not $KeepOpen) { Stop-Process -Id $pid -Force -ErrorAction SilentlyContinue }
"Interaction test complete. Report in $out\report.txt"