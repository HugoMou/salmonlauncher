$ErrorActionPreference = "SilentlyContinue"
$exe = "src\SL.App\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64\SL.exe"
$log = ".trial-data\logs\app-20261128.log"
$env:SL_DATA_DIR = "D:\SalmonLauncher\.trial-data"

$routes = @(
    "launch.home","launch.tasks","dl.game","dl.loaders","dl.install","dl.pack","dl.shaders",
    "dl.packs","dl.modpacks","st.launch","st.global","st.account","st.appearance","st.downloads","st.update","st.language","st.policy","st.data","st.terms","st.about",
    "tools.online","tools.servers","tools.skins","tools.diag","tools.log","inst.overview",
    "inst.mods","inst.packs","inst.shaders","inst.saves","inst.cfg","inst.logs",
    "tools.features","tools.backups","tools.java","tools.stats"
)

$results = @()
foreach ($r in $routes) {
    Get-Process -Name SL | ForEach-Object { $_.Kill() }
    Start-Sleep -Milliseconds 700
    Remove-Item $log -Force
    $env:SL_START_PAGE = $r
    cmd /c start "" $exe
    Start-Sleep -Seconds 6
    $alive = (Get-Process -Name SL | Measure-Object).Count
    $text = if (Test-Path $log) { Get-Content $log -Raw } else { "" }
    $bad = ($text -split "`n") | Where-Object { $_ -match "\[ERROR\]|\[WARN\]" }
    $results += ("{0,-16} alive={1} problems={2}" -f $r, $alive, $bad.Count)
    foreach ($b in $bad) { $results += ("    " + $b.Trim()) }
}
Get-Process -Name SL | ForEach-Object { $_.Kill() }
$results | Set-Content ".trial-data\sweep.txt" -Encoding UTF8
$results
