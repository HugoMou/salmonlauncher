$ErrorActionPreference = 'Continue'
$root = 'D:\SalmonLauncher\src\SL.App'
$files = Get-ChildItem $root -Recurse -Include *.xaml -File | Where-Object { $_.FullName -notlike '*\obj\*' -and $_.FullName -notlike '*\bin\*' }
$results = New-Object System.Collections.Generic.List[string]
foreach($f in $files) {
  try {
    $text = [System.IO.File]::ReadAllText($f.FullName)
  } catch {
    Write-Warning ("SKIP " + $f.FullName + " : " + $_.Exception.Message)
    continue
  }
  # Find all double-quoted strings containing Chinese
  $matches = [regex]::Matches($text, '"([^"\\]*(?:\\.[^"\\]*)*)"')
  foreach($m in $matches) {
    $seg = $m.Groups[1].Value
    if($seg -match '[\u4e00-\u9fff]') {
      $rel = $f.FullName.Substring($root.Length + 1)
      $results.Add(("ATTR  " + $rel + " :: " + $seg))
    }
  }
  # Find text content between tags containing Chinese (skip markup extensions {..})
  $matches2 = [regex]::Matches($text, '>([^<]{1,200})<')
  foreach($m in $matches2) {
    $seg = $m.Groups[1].Value.Trim()
    if($seg.Length -gt 0 -and $seg -match '[\u4e00-\u9fff]' -and -not $seg -match '^\{') {
      $rel = $f.FullName.Substring($root.Length + 1)
      $results.Add(("TEXT  " + $rel + " :: " + $seg))
    }
  }
}
Write-Host ("TOTAL=" + $results.Count)
$results | Select-Object -First 100
