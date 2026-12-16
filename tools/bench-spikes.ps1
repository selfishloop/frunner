# docs/decisions/0001'deki ölçüm protokolünü otomatik uygular:
#   1. her spike için soğuk açılış (ColdRuns kez)
#   2. normal ve --stress oturumu: Toggles kez kısayolla aç, sonra sorguları harf harf yaz, boşta bellek
# Sentetik tuş girişi (SendInput) kullanır: çalışırken klavye ve fareye dokunma.
# Harf yazmadan önce öndeki pencerenin spike olduğu kontrol edilir; değilse yazılmaz.
# Önce tools\publish-spikes.ps1 çalıştırılmış olmalı.
param(
    [int]$ColdRuns = 5,
    [int]$Toggles = 30,
    [int]$Stress = 50000,
    [string]$Hotkey = 'Ctrl+Shift+F12',
    [int]$KeyDelayMs = 150,
    [string[]]$Only   # ör. -Only winuiaot; boşsa hepsi
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$metricsDir = Join-Path $env:LOCALAPPDATA 'Frunner\spikes'
$runDir = Join-Path $metricsDir ('bench-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$inv = [Globalization.CultureInfo]::InvariantCulture
$queries = 'excel', 'satın', 'crdm', 'şartname', 'vs code'
$spikes = @(
    @{ Name = 'wpf';   Exe = Join-Path $root 'artifacts\wpf\Frunner.Spike.Wpf.exe' },
    @{ Name = 'winui'; Exe = Join-Path $root 'artifacts\winui\Frunner.Spike.WinUI.exe' },
    @{ Name = 'winuiaot'; Exe = Join-Path $root 'artifacts\winui-aot\Frunner.Spike.WinUI.exe' }
)
if ($Only) { $spikes = @($spikes | Where-Object { $_.Name -in $Only }) }

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class BenchInput
{
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public UNION u; }

    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    const uint KEYUP = 0x2, UNICODE = 0x4;

    static INPUT Key(ushort vk, ushort scan, uint flags)
    {
        var i = new INPUT { type = 1 };
        i.u.ki.wVk = vk; i.u.ki.wScan = scan; i.u.ki.dwFlags = flags;
        return i;
    }

    static void Send(INPUT[] inputs)
    {
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT))) != inputs.Length)
            throw new InvalidOperationException("SendInput başarısız: " + Marshal.GetLastWin32Error());
    }

    public static void Chord(ushort[] mods, ushort vk)
    {
        var list = new System.Collections.Generic.List<INPUT>();
        foreach (var m in mods) list.Add(Key(m, 0, 0));
        list.Add(Key(vk, 0, 0));
        list.Add(Key(vk, 0, KEYUP));
        for (int i = mods.Length - 1; i >= 0; i--) list.Add(Key(mods[i], 0, KEYUP));
        Send(list.ToArray());
    }

    public static void Char(char c) => Send(new[] { Key(0, c, UNICODE), Key(0, c, UNICODE | KEYUP) });

    public static uint ForegroundPid()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        return pid;
    }
}
'@

# Kısayol metnini sanal tuş kodlarına çevirir (Ctrl/Shift/Alt/Win + Space/F1-F24/harf-rakam).
$mods = [Collections.Generic.List[uint16]]::new(); $mainVk = 0
foreach ($part in $Hotkey.Split('+').Trim().ToUpperInvariant()) {
    switch -Regex ($part) {
        '^(CTRL|CONTROL)$' { $mods.Add(0x11); break }
        '^SHIFT$'          { $mods.Add(0x10); break }
        '^ALT$'            { $mods.Add(0x12); break }
        '^WIN$'            { $mods.Add(0x5B); break }
        '^SPACE$'          { $mainVk = 0x20; break }
        '^F(\d{1,2})$'     { $mainVk = 0x6F + [int]$Matches[1]; break }
        '^[A-Z0-9]$'       { $mainVk = [int][char]$part; break }
        default            { throw "Tanınmayan tuş: $part" }
    }
}
$modArray = $mods.ToArray()
function Press-Hotkey { [BenchInput]::Chord($modArray, [uint16]$mainVk) }

function Read-Metrics([string]$file) {
    $fs = [IO.File]::Open($file, 'Open', 'Read', 'ReadWrite')
    try { $text = [IO.StreamReader]::new($fs).ReadToEnd() } finally { $fs.Dispose() }
    foreach ($line in ($text -split "`r?`n" | Select-Object -Skip 1)) {
        $p = $line.Split(',')
        if ($p.Count -eq 3) { [pscustomobject]@{ Metric = $p[1]; Value = [double]::Parse($p[2], $inv) } }
    }
}

function Count-Metric([string]$file, [string]$metric) {
    @(Read-Metrics $file | Where-Object Metric -eq $metric).Count
}

function Wait-Until([scriptblock]$condition, [int]$timeoutMs) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $timeoutMs) {
        if (& $condition) { return $true }
        Start-Sleep -Milliseconds 50
    }
    return $false
}

function Start-Spike($spike, [string[]]$extraArgs) {
    Start-Sleep -Milliseconds 1100   # CSV adı saniye çözünürlüklü; üst üste binmesin
    $before = (Get-Date).AddSeconds(-1)
    $proc = Start-Process $spike.Exe -ArgumentList (@('--hotkey', $Hotkey) + $extraArgs) -PassThru
    $script:csv = $null
    $found = Wait-Until {
        $script:csv = Get-ChildItem $metricsDir -Filter "$($spike.Name)-*.csv" |
            Where-Object CreationTime -ge $before | Sort-Object CreationTime | Select-Object -Last 1
        $null -ne $script:csv
    } 30000
    if (-not $found) { $proc.Kill(); throw "$($spike.Name): ölçüm dosyası oluşmadı" }
    $file = $script:csv.FullName
    if (-not (Wait-Until { (Count-Metric $file 'startup_ms') -gt 0 } 60000)) { $proc.Kill(); throw "$($spike.Name): ilk kare gelmedi" }
    [pscustomobject]@{ Process = $proc; File = $file }
}

function Stop-Spike($run, [string]$destination) {
    if (-not $run.Process.HasExited) { $run.Process.Kill(); $run.Process.WaitForExit() }
    New-Item -ItemType Directory -Force $destination | Out-Null
    Move-Item $run.File $destination
}

function Show-Spike($run) {
    # Görünür ve önde olana kadar kısayola bas (açıksa ilk basış gizler).
    for ($i = 0; $i -lt 6; $i++) {
        $n = Count-Metric $run.File 'hotkey_ms'
        Press-Hotkey
        Start-Sleep -Milliseconds 400
        if ((Count-Metric $run.File 'hotkey_ms') -gt $n -and [BenchInput]::ForegroundPid() -eq $run.Process.Id) { return $true }
    }
    return $false
}

function Run-Session($spike, [string[]]$extraArgs, [string]$destination) {
    $run = Start-Spike $spike $extraArgs
    try {
        if (-not (Wait-Until { (Count-Metric $run.File 'filter_ms') -gt 0 } 120000)) { throw 'katalog yüklenmedi' }

        $presses = 0
        while ((Count-Metric $run.File 'hotkey_ms') -lt $Toggles -and $presses -lt $Toggles * 4) {
            Press-Hotkey
            $presses++
            Start-Sleep -Milliseconds 400
            if ($presses -eq 6 -and (Count-Metric $run.File 'hotkey_ms') -eq 0) {
                throw "kısayol ($Hotkey) çalışmıyor; başka bir uygulama almış olabilir"
            }
        }

        foreach ($q in $queries) {
            if (-not (Show-Spike $run)) { Write-Warning "$($spike.Name): '$q' için pencere öne gelmedi, atlandı"; continue }
            foreach ($c in $q.ToCharArray()) {
                if ([BenchInput]::ForegroundPid() -ne $run.Process.Id) { Write-Warning "$($spike.Name): '$q' yazılırken odak kaçtı"; break }
                [BenchInput]::Char($c)
                Start-Sleep -Milliseconds $KeyDelayMs
            }
            Start-Sleep -Milliseconds 300
        }

        Start-Sleep -Seconds 12   # boşta en az bir bellek örneği (10 sn'de bir)
    }
    finally { Stop-Spike $run $destination }
}

function Get-Stats([double[]]$values) {
    $v = @($values | Sort-Object)
    if ($v.Count -eq 0) { return $null }
    [pscustomobject]@{
        N      = $v.Count
        Median = [math]::Round($v[[int][math]::Floor(($v.Count - 1) / 2)], 1)
        P95    = [math]::Round($v[[int][math]::Floor(($v.Count - 1) * 0.95)], 1)
        Max    = [math]::Round($v[-1], 1)
    }
}

# --- Hazırlık ---------------------------------------------------------------
foreach ($s in $spikes) { if (-not (Test-Path $s.Exe)) { throw "Bulunamadı: $($s.Exe). Önce tools\publish-spikes.ps1" } }
$running = @(Get-Process Frunner.Spike.* -ErrorAction SilentlyContinue)
$running | Stop-Process -Force
$running | Wait-Process -Timeout 10 -ErrorAction SilentlyContinue
$old = @(Get-ChildItem $metricsDir -Filter '*.csv' -File -ErrorAction SilentlyContinue)
if ($old.Count -gt 0) {
    $oldDir = Join-Path $metricsDir 'old'
    New-Item -ItemType Directory -Force $oldDir | Out-Null
    $old | Move-Item -Destination $oldDir -Force
}

# --- Ölçüm ------------------------------------------------------------------
foreach ($s in $spikes) {
    for ($i = 1; $i -le $ColdRuns; $i++) {
        Write-Host "$($s.Name): soğuk açılış $i/$ColdRuns"
        $run = Start-Spike $s @()
        Stop-Spike $run (Join-Path $runDir 'cold')
    }
}
foreach ($scenario in @(@{ Name = 'normal'; Args = @() }, @{ Name = 'stress'; Args = @('--stress', "$Stress") })) {
    foreach ($s in $spikes) {
        Write-Host "$($s.Name): $($scenario.Name) oturumu"
        Run-Session $s $scenario.Args (Join-Path $runDir $scenario.Name)
    }
}

# --- Özet -------------------------------------------------------------------
# Oturumlarda ilk type_ms/filter_ms katalog yüklenince boş sorgudan gelir, tuş vuruşu değildir: atlanır.
$rows = foreach ($scenario in 'cold', 'normal', 'stress') {
    foreach ($s in $spikes) {
        $files = @(Get-ChildItem (Join-Path $runDir $scenario) -Filter "$($s.Name)-*.csv" -ErrorAction SilentlyContinue)
        $metrics = if ($scenario -eq 'cold') { @('startup_ms') } else { @('hotkey_ms', 'type_ms', 'filter_ms', 'ws_mb', 'private_mb') }
        foreach ($m in $metrics) {
            $values = foreach ($f in $files) {
                $v = @(Read-Metrics $f.FullName | Where-Object Metric -eq $m | ForEach-Object Value)
                if ($m -in 'type_ms', 'filter_ms') { $v | Select-Object -Skip 1 }
                elseif ($m -in 'ws_mb', 'private_mb') { $v | Select-Object -Last 1 }   # boştaki son örnek
                else { $v }
            }
            $st = Get-Stats $values
            if ($st) { [pscustomobject]@{ Senaryo = $scenario; Metric = $m; Spike = $s.Name; N = $st.N; Median = $st.Median; P95 = $st.P95; Max = $st.Max } }
        }
    }
}

$targets = @{ hotkey_ms = 50; type_ms = 30 }
$verdicts = foreach ($r in $rows | Where-Object { $targets.ContainsKey($_.Metric) }) {
    '{0,-7} {1,-8} {2,-10} p95 {3,7:N1} ms  hedef < {4} ms  {5}' -f $r.Senaryo, $r.Spike, $r.Metric, $r.P95, $targets[$r.Metric], ($(if ($r.P95 -lt $targets[$r.Metric]) { 'TUTUYOR' } else { 'TUTMUYOR' }))
}

$report = @(
    ($rows | Sort-Object Senaryo, Metric, Spike | Format-Table -AutoSize | Out-String).TrimEnd()
    ''
    $verdicts
) -join "`n"
$report | Set-Content (Join-Path $runDir 'summary.txt') -Encoding utf8
$report
"`nHam veriler: $runDir"
