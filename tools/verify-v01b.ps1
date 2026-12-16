# v0.1-B1 kabul ölçümü: kısayoldan görünme, tuş başına sonuç, açılış ve bellek. Yönetici gerekmez.
# Sentetik tuş girişi kullanır: çalışırken klavyeye ve fareye dokunma.
param([int]$Toggles = 30, [int]$KeyDelayMs = 150)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
$log = Join-Path $root 'artifacts\verify-v01b.log'
New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
Start-Transcript -Path $log -Force | Out-Null

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class VerifyInput
{
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public UNION u; }
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    static INPUT Key(ushort vk, ushort scan, uint flags) { var i = new INPUT { type = 1 }; i.u.ki.wVk = vk; i.u.ki.wScan = scan; i.u.ki.dwFlags = flags; return i; }
    static void Send(INPUT[] a) { SendInput((uint)a.Length, a, Marshal.SizeOf(typeof(INPUT))); }
    public static void CtrlSpace() { Send(new[] { Key(0x11, 0, 0), Key(0x20, 0, 0), Key(0x20, 0, 2), Key(0x11, 0, 2) }); }
    public static void Char(char c) { Send(new[] { Key(0, c, 4), Key(0, c, 4 | 2) }); }
    public static uint ForegroundPid() { uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid); return pid; }
}
'@

function Read-Metric([string]$file, [string]$metric) {
    $fs = [IO.File]::Open($file, 'Open', 'Read', 'ReadWrite')
    try { $text = [IO.StreamReader]::new($fs).ReadToEnd() } finally { $fs.Dispose() }
    @($text -split "`r?`n" | Where-Object { $_ -match ",$metric," } | ForEach-Object {
        [double]::Parse($_.Split(',')[2], [Globalization.CultureInfo]::InvariantCulture) })
}

function Stats([double[]]$v) {
    $s = @($v | Sort-Object)
    if ($s.Count -eq 0) { return 'n=0' }
    'n={0} medyan={1:N1} p95={2:N1} maks={3:N1}' -f $s.Count, $s[[int][math]::Floor(($s.Count - 1) / 2)], $s[[int][math]::Floor(($s.Count - 1) * 0.95)], $s[-1]
}

function P95([double[]]$v) { $s = @($v | Sort-Object); if ($s.Count -eq 0) { return [double]::MaxValue }; $s[[int][math]::Floor(($s.Count - 1) * 0.95)] }

try {
    Write-Host '=== 1. Yayın (AOT)' -ForegroundColor Cyan
    $vsInstaller = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
    if ((Test-Path $vsInstaller) -and ($env:Path -notlike "*$vsInstaller*")) { $env:Path += ";$vsInstaller" }
    Get-Process Frunner -ErrorAction SilentlyContinue | Stop-Process -Force
    dotnet publish src/Frunner.App -c Release -r win-x64 -p:Platform=x64 -o artifacts/app 2>&1 | Select-String ' error |IL\d{4}|CsWinRT\d+'
    if ($LASTEXITCODE -ne 0) { throw 'Yayın başarısız' }

    Write-Host '=== 2. Başlatma' -ForegroundColor Cyan
    $perfDir = Join-Path $env:LOCALAPPDATA 'Frunner\perf'
    $before = Get-Date
    $env:FRUNNER_METRICS = '1'
    $proc = Start-Process .\artifacts\app\Frunner.exe -PassThru
    $env:FRUNNER_METRICS = $null
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do { Start-Sleep -Milliseconds 200; $file = Get-ChildItem $perfDir -Filter 'app-*.csv' -ErrorAction SilentlyContinue | Where-Object CreationTime -ge $before.AddSeconds(-1) | Select-Object -First 1 }
    while (-not $file -and $sw.Elapsed.TotalSeconds -lt 20)
    if (-not $file) { throw 'Ölçüm dosyası oluşmadı' }
    $file = $file.FullName
    while ((Read-Metric $file 'startup_ms').Count -eq 0 -and $sw.Elapsed.TotalSeconds -lt 20) { Start-Sleep -Milliseconds 200 }
    Start-Sleep -Seconds 3 # uygulama kataloğu ve servis bağlantısı

    Write-Host "=== 3. Kısayol ($Toggles açılış)" -ForegroundColor Cyan
    $presses = 0
    while ((Read-Metric $file 'hotkey_ms').Count -lt $Toggles -and $presses -lt $Toggles * 4) {
        [VerifyInput]::CtrlSpace(); $presses++; Start-Sleep -Milliseconds 400
        if ($presses -eq 6 -and (Read-Metric $file 'hotkey_ms').Count -eq 0) { throw 'Ctrl+Space çalışmıyor (başka uygulamada olabilir)' }
    }

    Write-Host '=== 4. Yazma' -ForegroundColor Cyan
    foreach ($q in 'exc', 'teklif', 'sartname', '1250*1,2+340', 'explorer.exe') {
        $shown = $false
        for ($i = 0; $i -lt 6 -and -not $shown; $i++) {
            $n = (Read-Metric $file 'hotkey_ms').Count
            [VerifyInput]::CtrlSpace(); Start-Sleep -Milliseconds 400
            $shown = (Read-Metric $file 'hotkey_ms').Count -gt $n -and [VerifyInput]::ForegroundPid() -eq $proc.Id
        }
        if (-not $shown) { Write-Warning "'$q': pencere öne gelmedi, atlandı"; continue }
        foreach ($c in $q.ToCharArray()) {
            if ([VerifyInput]::ForegroundPid() -ne $proc.Id) { Write-Warning "'$q': odak kaçtı"; break }
            [VerifyInput]::Char($c); Start-Sleep -Milliseconds $KeyDelayMs
        }
        Start-Sleep -Milliseconds 300
    }

    Write-Host '=== 5. Boşta bellek (görünürken 5 sn, sonra gizli 15 sn)' -ForegroundColor Cyan
    Start-Sleep -Seconds 5
    $proc.Refresh()
    $visibleMb = [int]($proc.PrivateMemorySize64 / 1MB)
    if ([VerifyInput]::ForegroundPid() -eq $proc.Id) { [VerifyInput]::CtrlSpace() } # gizle: OnIdle 3 sn sonra ölçer ve belleği iade eder
    Start-Sleep -Seconds 15
    $proc.Refresh()
    $privateMb = [int]($proc.PrivateMemorySize64 / 1MB)
    $wsMb = [int]($proc.WorkingSet64 / 1MB)

    $hotkey = Read-Metric $file 'hotkey_ms'
    $type = Read-Metric $file 'type_ms'
    ''
    "açılış   : $(Stats (Read-Metric $file 'startup_ms'))"
    "kısayol  : $(Stats $hotkey)"
    "tuş      : $(Stats $type)"
    "  arama  : $(Stats (Read-Metric $file 'search_ms'))"
    "  satır  : $(Stats (Read-Metric $file 'rows_ms'))"
    "  arayüz : $(Stats (Read-Metric $file 'ui_ms'))"
    "  hale   : $(Stats (Read-Metric $file 'glow_ms'))"
    "  ikon   : $(Stats (Read-Metric $file 'icon_ms')) (arka planda, tuş süresine girmez)"
    "bellek   : gizli boşta private $privateMb MB · WS $wsMb MB (pencere görünürken $visibleMb MB)"
    $last = { param($m) $v = @(Read-Metric $file $m); if ($v.Count) { '{0:N1}' -f $v[-1] } else { '-' } }
    "  kırılım: GC yığını $(& $last 'mem_gc_heap_mb') MB · GC commit $(& $last 'mem_gc_committed_mb') MB · yerel $(& $last 'mem_native_mb') MB"
    "kısayoldan görünme p95 < 50 ms : $(if ((P95 $hotkey) -lt 50) { 'TUTUYOR' } else { 'TUTMUYOR' })"
    "tuş başına sonuç p95 < 30 ms   : $(if ((P95 $type) -lt 30) { 'TUTUYOR' } else { 'TUTMUYOR' })"
    "arayüz boşta private < 60 MB   : $(if ($privateMb -lt 60) { 'TUTUYOR' } else { 'TUTMUYOR' })"
}
finally {
    Get-Process Frunner -ErrorAction SilentlyContinue | Stop-Process -Force
    Stop-Transcript | Out-Null
    Write-Host "`nÇıktı: $log" -ForegroundColor Green
}
