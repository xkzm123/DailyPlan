# Build DailyPlan.tray.ico from assets/tray-icon-source.svg.
# Dedicated tray artwork: cream face + #98C4D8 shadow + dark #22384A outline and bold #1E5D79 hands.
# The high-contrast redraw stays readable when Windows scales it down to 16-24 px in the notification area.
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$svgPath = Join-Path $root 'assets\tray-icon-source.svg'
$icoPath = Join-Path $root 'DailyPlan.tray.ico'
$tmpDir = Join-Path $root 'tmp\tray-icon'
$pngPath = Join-Path $tmpDir 'tray-1024.png'
$htmlPath = Join-Path $tmpDir 'tray.html'
$sizes = @(16, 20, 24, 32, 40, 48, 64)

if (-not (Test-Path -LiteralPath $svgPath)) { throw "missing $svgPath" }
New-Item -ItemType Directory -Path $tmpDir -Force | Out-Null

$svg = [System.IO.File]::ReadAllText($svgPath, [System.Text.Encoding]::UTF8)
$svg = [regex]::Replace($svg, '\s+width="[^"]*"', '')
$svg = [regex]::Replace($svg, '\s+height="[^"]*"', '')
$html = @"
<!doctype html>
<html><head><meta charset="utf-8"><style>
html,body{margin:0;width:1024px;height:1024px;background:transparent;overflow:hidden}
.glyph{position:absolute;left:0;top:0;width:1024px;height:1024px}
.glyph svg{display:block;width:100%;height:100%}
</style></head><body>
<div class="glyph">$svg</div>
</body></html>
"@
[System.IO.File]::WriteAllText($htmlPath, $html, (New-Object System.Text.UTF8Encoding($false)))

$edge = $null
foreach ($p in @('C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',
                 'C:\Program Files\Microsoft\Edge\Application\msedge.exe',
                 'C:\Program Files\Google\Chrome\Application\chrome.exe')) {
    if (Test-Path -LiteralPath $p) { $edge = $p; break }
}
if (-not $edge) { throw 'Edge/Chrome not found for SVG rasterization' }
if (Test-Path -LiteralPath $pngPath) { Remove-Item -LiteralPath $pngPath -Force }
$profile = Join-Path $tmpDir 'edge-profile'
$uri = 'file:///' + ($htmlPath -replace '\\', '/')
$argLine = '--headless=new --disable-gpu --hide-scrollbars --no-first-run --window-size=1024,1024 --force-device-scale-factor=1 --default-background-color=00000000 ' +
           '--user-data-dir="' + $profile + '" --screenshot="' + $pngPath + '" "' + $uri + '"'
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $edge
$psi.Arguments = $argLine
$psi.UseShellExecute = $false
$psi.RedirectStandardError = $true
$psi.RedirectStandardOutput = $true
$p = [System.Diagnostics.Process]::Start($psi)
if (-not $p.WaitForExit(30000)) { try { $p.Kill() } catch { }; throw 'Edge screenshot timed out' }
if (-not (Test-Path -LiteralPath $pngPath)) { throw ('Edge did not produce tray PNG: ' + $p.StandardError.ReadToEnd()) }

function Resize-Png([System.Drawing.Image]$source, [int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.DrawImage($source, (New-Object System.Drawing.Rectangle(0, 0, $size, $size)), 0, 0, $source.Width, $source.Height, [System.Drawing.GraphicsUnit]::Pixel)
    $g.Dispose()
    return $bmp
}

function Make-Dib([System.Drawing.Bitmap]$bmp) {
    # Classic 32bpp DIB entries: NotifyIcon on .NET Framework reads these reliably at every small size.
    $w = $bmp.Width; $h = $bmp.Height
    $rect = New-Object System.Drawing.Rectangle(0, 0, $w, $h)
    $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $stride = $data.Stride
    $pixels = New-Object byte[] ($stride * $h)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
    $bmp.UnlockBits($data)
    $andStride = [int]([Math]::Floor(($w + 31) / 32) * 4)
    $xorSize = $w * $h * 4
    $andSize = $andStride * $h
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)
    $bw.Write([uint32]40)
    $bw.Write([int32]$w)
    $bw.Write([int32]($h * 2))
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]0)
    $bw.Write([uint32]$xorSize)
    $bw.Write([int32]0); $bw.Write([int32]0)
    $bw.Write([uint32]0); $bw.Write([uint32]0)
    for ($y = $h - 1; $y -ge 0; $y--) { $bw.Write($pixels, $y * $stride, $w * 4) }
    $zeros = New-Object byte[] $andSize
    $bw.Write($zeros)
    $bw.Flush()
    $arr = $ms.ToArray()
    $bw.Dispose(); $ms.Dispose()
    return ,$arr
}

$src = [System.Drawing.Image]::FromFile($pngPath)
$entries = @()
foreach ($size in $sizes) {
    $bmp = Resize-Png $src $size
    $entries += , (Make-Dib $bmp)
    if ($size -eq 64) {
        $bmp.Save((Join-Path $root 'docs\tray-icon.png'), [System.Drawing.Imaging.ImageFormat]::Png)
    }
    $bmp.Dispose()
}
$src.Dispose()

$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $bw.Write([byte]$s)
    $bw.Write([byte]$s)
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]$entries[$i].Length)
    $bw.Write([uint32]$offset)
    $offset += $entries[$i].Length
}
foreach ($entry in $entries) { $bw.Write($entry) }
$bw.Flush(); $bw.Close(); $fs.Close()
Write-Output ('tray icon: {0}  {1} KB  sizes={2}' -f (Split-Path -Leaf $icoPath), [math]::Round((Get-Item -LiteralPath $icoPath).Length / 1KB, 1), ($sizes -join ','))
