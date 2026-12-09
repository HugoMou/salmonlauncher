# 临时脚本（tools/_*.ps1 已在 .gitignore 内）：用 UIAutomation 把当前页面的文字抓出来，
# 因为本会话的模型看不到截图，只能靠文字证据验证界面文案（日期格式、单复数、本地化）。
param(
    [string]$Exe = "D:\SalmonLauncher\src\SL.App\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64\SL.exe",
    [string]$DataDir = "D:\SalmonLauncher\.trial-data",
    [string]$Page = "",
    [string]$Language = "",
    [int]$WaitMs = 6000
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]

$settingsPath = Join-Path $DataDir "config\settings.json"
$backupPath = "$settingsPath.uia-bak"
Copy-Item $settingsPath $backupPath -Force
$text = [System.IO.File]::ReadAllText($settingsPath)

if ($Page -ne "") {
    if ($text -match '"LastPageKey":\s*"[^"]*"') {
        $text = [regex]::Replace($text, '"LastPageKey":\s*"[^"]*"', '"LastPageKey": "' + $Page + '"')
    } else {
        $text = [regex]::Replace($text, '"Language"', '"LastPageKey": "' + $Page + '", "Language"')
    }
}
if ($Language -ne "") {
    $text = [regex]::Replace($text, '"Language":\s*"[^"]*"', '"Language": "' + $Language + '"')
}
[System.IO.File]::WriteAllText($settingsPath, $text, (New-Object System.Text.UTF8Encoding($false)))

$env:SL_DATA_DIR = $DataDir
Get-Process SL -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 400
Start-Process -FilePath "cmd.exe" -ArgumentList ('/c start "" "' + $Exe + '"') -WorkingDirectory "D:\SalmonLauncher"
Start-Sleep -Milliseconds $WaitMs

$proc = Get-Process SL -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if ($proc -eq $null) { "NO WINDOW"; Copy-Item $backupPath $settingsPath -Force; exit 1 }

$root = $AE::FromHandle($proc.MainWindowHandle)
$all = $root.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition)

$lines = New-Object System.Collections.Generic.List[string]
foreach ($el in $all) {
    $ct = $el.Current.ControlType.ProgrammaticName
    if ($ct -eq "ControlType.Text" -or $ct -eq "ControlType.Button" -or $ct -eq "ControlType.ComboBox" -or $ct -eq "ControlType.Switch" -or $ct -eq "ControlType.CheckBox") {
        $n = $el.Current.Name
        if ($n -ne $null -and $n.Trim().Length -gt 0) {
            $lines.Add("[" + $ct.Replace("ControlType.", "") + "] " + $n)
        }
    }
}

"PAGE=$Page LANGUAGE=$Language elements=$($lines.Count)"
$lines | ForEach-Object { $_ }

Get-Process SL -ErrorAction SilentlyContinue | Stop-Process -Force
Copy-Item $backupPath $settingsPath -Force
