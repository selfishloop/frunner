# Captures the Frunner window for README screenshots: opens it with the hotkey, types a query, saves a PNG of the window.
# Usage: shot.ps1 -Query "usd" -Out docs\screenshots\rates.png [-Pad 40]
param([string]$Query = '', [string]$Out, [int]$Pad = 40, [int]$Wait = 1500, [switch]$Settings, [string]$Hotkey = '^( )', [int]$FixedHeight = 0)
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class W {
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  public struct RECT { public int L, T, R, B; }
}
'@
[void][W]::SetProcessDPIAware()
# Neutral backdrop so no private windows end up in the picture (Frunner is always on top of it).
$bd = New-Object System.Windows.Forms.Form
$bd.FormBorderStyle = 'None'; $bd.StartPosition = 'Manual'; $bd.Bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$bd.Add_Paint({ param($s, $e)
  $b = New-Object System.Drawing.Drawing2D.LinearGradientBrush($s.ClientRectangle, [System.Drawing.Color]::FromArgb(255, 24, 28, 58), [System.Drawing.Color]::FromArgb(255, 70, 40, 110), 35.0)
  $e.Graphics.FillRectangle($b, $s.ClientRectangle); $b.Dispose() })
$bd.Show(); $bd.Activate(); [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 400
[System.Windows.Forms.SendKeys]::SendWait($Hotkey)
Start-Sleep -Milliseconds 900
if ($Query) { [System.Windows.Forms.SendKeys]::SendWait($Query) }
Start-Sleep -Milliseconds $Wait
if ($Settings) { [System.Windows.Forms.SendKeys]::SendWait('^(,)'); Start-Sleep -Milliseconds 1800 }
$h = [W]::GetForegroundWindow()
$r = New-Object W+RECT
[void][W]::GetWindowRect($h, [ref]$r)
$sb = New-Object System.Text.StringBuilder 256
[void][W]::GetWindowText($h, $sb, 256)
Write-Host ("window: '{0}' {1},{2} {3}x{4}" -f $sb, $r.L, $r.T, ($r.R - $r.L), ($r.B - $r.T))
$x = [Math]::Max(0, $r.L - $Pad); $y = [Math]::Max(0, $r.T - $Pad)
$w = ($r.R - $r.L) + 2 * $Pad; $hgt = ($r.B - $r.T) + 2 * $Pad
if ($FixedHeight -gt 0) { $hgt = $FixedHeight }
$bmp = New-Object System.Drawing.Bitmap $w, $hgt
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($x, $y, 0, 0, (New-Object System.Drawing.Size $w, $hgt))
$g.Dispose()
New-Item -ItemType Directory -Force -Path (Split-Path $Out -Parent) | Out-Null
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
[System.Windows.Forms.SendKeys]::SendWait('{ESC}')
if ($Settings) { Start-Sleep -Milliseconds 300; [System.Windows.Forms.SendKeys]::SendWait('%{F4}') }
$bd.Close()
