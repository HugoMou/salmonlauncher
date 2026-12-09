# Generates built-in theme wallpapers (scratch, gitignored).
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$outDir = 'D:\SalmonLauncher\src\SL.App\Assets\Themes'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

function Get-Color($hex) {
  $s = $hex.TrimStart('#')
  [System.Drawing.Color]::FromArgb(255, [Convert]::ToByte($s.Substring(0, 2), 16),
    [Convert]::ToByte($s.Substring(2, 2), 16), [Convert]::ToByte($s.Substring(4, 2), 16))
}

$themes = @(
  @{ Name = 'salmon-dusk';  Top = '#2A1B2E'; Bottom = '#7A3B4A'; Glow = '#FA8072' },
  @{ Name = 'deep-space';  Top = '#0B1026'; Bottom = '#1B2A4A'; Glow = '#4C6FFF' },
  @{ Name = 'aurora';      Top = '#06282E'; Bottom = '#0E4A44'; Glow = '#3FE0B0' },
  @{ Name = 'forest';      Top = '#12240F'; Bottom = '#244A1E'; Glow = '#6BBF7A' },
  @{ Name = 'ocean';       Top = '#062B3A'; Bottom = '#0E5A73'; Glow = '#4FA3D9' },
  @{ Name = 'sunset';      Top = '#33140F'; Bottom = '#8A3B1E'; Glow = '#F59E42' }
)

$W = 512; $H = 288
foreach ($t in $themes) {
  $bmp = New-Object System.Drawing.Bitmap($W, $H)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
  $rect = New-Object System.Drawing.Rectangle(0, 0, $W, $H)

  # base vertical gradient
  $lg = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, (Get-Color $t.Top), (Get-Color $t.Bottom), 90)
  $g.FillRectangle($lg, $rect)

  # soft radial glow
  $glowRect = New-Object System.Drawing.Rectangle(-[int]($W * 0.35), -[int]($H * 0.55), [int]($W * 1.7), [int]($H * 1.5))
  $path = New-Object System.Drawing.Drawing2D.GraphicsPath
  $path.AddEllipse($glowRect)
  $pg = New-Object System.Drawing.Drawing2D.PathGradientBrush($path)
  $pg.CenterColor = [System.Drawing.Color]::FromArgb(235, (Get-Color $t.Glow))
  $pg.SurroundColors = @([System.Drawing.Color]::FromArgb(0, (Get-Color $t.Glow)))
  $g.FillPath($pg, $path)

  # gentle vignette
  $vRect = New-Object System.Drawing.Rectangle(0, 0, $W, $H)
  $vp = New-Object System.Drawing.Drawing2D.GraphicsPath
  $vp.AddRectangle($vRect)
  $vg = New-Object System.Drawing.Drawing2D.PathGradientBrush($vp)
  $vg.CenterColor = [System.Drawing.Color]::FromArgb(0, 0, 0, 0)
  $vg.SurroundColors = @([System.Drawing.Color]::FromArgb(120, 0, 0, 0))
  $g.FillPath($vg, $vp)

  $g.Dispose()
  $path.Dispose(); $vp.Dispose(); $lg.Dispose(); $pg.Dispose(); $vg.Dispose()
  $path = $null; $vp = $null; $lg = $null; $pg = $null; $vg = $null

  $p = Join-Path $outDir ($t.Name + '.png')
  $bmp.Save($p, [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  "wrote $p"
}
