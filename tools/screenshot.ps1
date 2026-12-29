<#
.SYNOPSIS
    Screenshots every display, including the NexaDock bar.

.DESCRIPTION
    The bar is a per-pixel layered window (WPF AllowsTransparency, WS_EX_LAYERED). Screen captures
    that BitBlt without CAPTUREBLT (Graphics.CopyFromScreen, some automation screenshot tools) leave
    layered windows out, so the bar looks missing. This script BitBlts with SRCCOPY | CAPTUREBLT.

    Writes one PNG per display to -OutDir and prints the paths.

.PARAMETER Strip
    Only capture this many pixels at the bottom and top of each display (where the bar sits).
    0 captures the whole display.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\screenshot.ps1 -OutDir $env:TEMP\shots -Strip 160
#>
param(
    [string]$OutDir = (Join-Path $env:TEMP 'nexadock-shots'),
    [int]$Strip = 0
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
if (-not ('NexaShot' -as [type])) {
    Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class NexaShot
{
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] public static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
    public const int SRCCOPY_CAPTUREBLT = 0x00CC0020 | 0x40000000;
}
'@
}

# Physical pixels on every display, whatever its scaling.
[NexaShot]::SetProcessDpiAwarenessContext([IntPtr]-4) | Out-Null
New-Item -ItemType Directory -Force $OutDir | Out-Null

$i = 0
foreach ($screen in [System.Windows.Forms.Screen]::AllScreens) {
    $i++
    $b = $screen.Bounds
    # The outer @() keeps a single part a list of one part; without it PowerShell unrolls it to two numbers.
    $parts = @(if ($Strip -gt 0 -and $Strip * 2 -lt $b.Height) { @($b.Y, $Strip), @(($b.Bottom - $Strip), $Strip) } else { , @($b.Y, $b.Height) })
    $height = ($parts | ForEach-Object { $_[1] } | Measure-Object -Sum).Sum
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $height
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $screenDc = [NexaShot]::GetDC([IntPtr]::Zero)
    $dst = $g.GetHdc()
    $y = 0
    foreach ($p in $parts) {
        [NexaShot]::BitBlt($dst, 0, $y, $b.Width, $p[1], $screenDc, $b.X, $p[0], [NexaShot]::SRCCOPY_CAPTUREBLT) | Out-Null
        $y += $p[1]
    }
    $g.ReleaseHdc($dst)
    [NexaShot]::ReleaseDC([IntPtr]::Zero, $screenDc) | Out-Null
    $name = 'display{0}{1}.png' -f $i, ($(if ($screen.Primary) { '-primary' } else { '' }))
    $path = Join-Path $OutDir $name
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    Write-Output $path
}
