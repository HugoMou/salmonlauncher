$ErrorActionPreference = 'Continue'
$root = 'D:\SalmonLauncher\src\SL.App'
$files = Get-ChildItem $root -Recurse -Include *.xaml -File | Where-Object { $_.FullName -notlike '*\obj\*' -and $_.FullName -notlike '*\bin\*' }
$results = New-Object System.Collections.Generic.List[string]
foreach($f in $files) {
  try {
    $text = [System.IO.File]::ReadAllText($f.FullName)
  } catch {
    continue
  }
  $matches = [regex]::Matches($text, '"([^"\\]*(?:\\.[^"\\]*)*)"')
  foreach($m in $matches) {
    $seg = $m.Groups[1].Value
    if($seg -match '[\u4e00-\u9fff]') {
      $rel = $f.FullName.Substring($root.Length + 1)
      $results.Add(("ATTR  " + $rel + " :: " + $seg))
    }
  }
  $matches2 = [regex]::Matches($text, '>([^<]{1,200})<')
  foreach($m in $matches2) {
    $seg = $m.Groups[1].Value.Trim()
    if($seg.Length -gt 0 -and $seg -match '[\u4e00-\u9fff]' -and -not $seg -match '^\{') {
      $rel = $f.FullName.Substring($root.Length + 1)
      $results.Add(("TEXT  " + $rel + " :: " + $seg))
    }
  }
}
$out = New-Object System.Collections.Generic.List[string]
$out.Add(("TOTAL=" + $results.Count))
$out.AddRange($results)
[System.IO.File]::WriteAllLines('D:\SalmonLauncher/tools/_xaml_scan_full.txt', $out, (New-Object System.Text.UTF8Encoding($false)))
Write-Host ("WROTE " + $out.Count + " lines")
