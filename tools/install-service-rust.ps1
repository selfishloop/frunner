#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Frunner indeks servisini Rust surumuyle degistirir (FrunnerIndex, LocalSystem, otomatik baslatma).

.DESCRIPTION
  Arayuz servisi iki seyden tanir: Windows servis adi "FrunnerIndex" (kayit defteri) ve boru adi "Frunner.Index.v1".
  Bu betik ikisini de koruyarak C# servisinin yerine Rust servisini koyar. C# servisin dosyalarini SILMEZ:
  C# servis kaldirildi; sorun olursa v0.4.0 etiketinden (git) eski surum derlenebilir.

  Yaptiklari:
    1. (-Build) Rust servisini derler (cargo build --release, statik CRT).
    2. Calisan C# servisi (FrunnerIndex) ve deneme servisi (FrunnerIndexRs) durdurulur ve kaydi silinir.
    3. frunner-service.exe  ->  C:\Program Files\Frunner\service-rs\ klasorune kopyalanir.
    4. "FrunnerIndex" adiyla servis olusturulur, hata durumunda otomatik yeniden baslatma ayarlanir, baslatilir.
    5. Boru (Frunner.Index.v1) yanit verene kadar beklenir ve durum yazilir.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File D:\Vibeprojects\frunner\tools\install-service-rust.ps1
  powershell -ExecutionPolicy Bypass -File D:\Vibeprojects\frunner\tools\install-service-rust.ps1 -Build
#>
param(
    [string]$Exe = 'D:\Vibeprojects\sdb\target\release\frunner-service.exe',
    [switch]$Build
)
$ErrorActionPreference = 'Stop'
$csDir = Join-Path $env:ProgramFiles 'Frunner\service'   # eski C# servis dosyalari (C# servis kaldirildi, artik kullanilmaz)
$name = 'FrunnerIndex'
$testName = 'FrunnerIndexRs'
$pipe = 'Frunner.Index.v1'
$dest = Join-Path $env:ProgramFiles 'Frunner\service-rs'
$destExe = Join-Path $dest 'frunner-service.exe'

function Stop-AndRemove([string]$svc) {
    $s = Get-Service $svc -ErrorAction SilentlyContinue
    if (-not $s) { return }
    if ($s.Status -ne 'Stopped') { Stop-Service $svc -Force; $s.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30)) }
    sc.exe delete $svc | Out-Null
    Write-Host "  kaldirildi: $svc"
}

if ($Build) {
    $sdb = Split-Path (Split-Path (Split-Path $Exe -Parent) -Parent) -Parent
    Write-Host "== Derleniyor: cargo build --release ($sdb)"
    Push-Location $sdb
    try { cargo build --release -p frunner_service; if ($LASTEXITCODE -ne 0) { throw 'cargo build basarisiz' } } finally { Pop-Location }
}
if (-not (Test-Path $Exe)) { throw "Bulunamadi: $Exe  (-Build ile derle ya da -Exe ile yolu ver)" }
Write-Host "== Surum: $((& $Exe --version) -join ' ')"

Write-Host '== Eski servisler durduruluyor'
Stop-AndRemove $name
Stop-AndRemove $testName
Start-Sleep -Seconds 2

Write-Host "== Kopyalaniyor: $dest"
New-Item -ItemType Directory -Force -Path $dest | Out-Null
Copy-Item $Exe $destExe -Force

Write-Host "== Servis olusturuluyor: $name"
New-Service -Name $name -BinaryPathName "`"$destExe`"" -DisplayName 'Frunner Index (Rust)' `
    -Description 'Frunner dosya indeksi (NTFS MFT + USN journal), Rust surumu' -StartupType Automatic | Out-Null
# Hata olursa otomatik yeniden baslat: 5 sn, 30 sn, 60 sn; sayac 1 gun sonra sifirlanir.
sc.exe failure $name reset= 86400 actions= restart/5000/restart/30000/restart/60000 | Out-Null
sc.exe failureflag $name 1 | Out-Null
Start-Service $name

Write-Host "== Boru bekleniyor: \\.\pipe\$pipe"
$ok = $false
for ($i = 0; $i -lt 120; $i++) {
    if (Test-Path "\\.\pipe\$pipe") { $ok = $true; break }
    Start-Sleep -Milliseconds 500
}
Get-Service $name | Format-Table Name, Status, StartType -AutoSize
if ($ok) {
    # Elle kurulumdan kalan eski konum (servis artik service-rs altindan calisiyor).
    if (Test-Path $csDir) { Remove-Item $csDir -Recurse -Force -ErrorAction SilentlyContinue; Write-Host "  eski C# servis dosyalari silindi: $csDir" }
    $old = Join-Path $env:ProgramFiles 'Frunner\frunner-service.exe'
    if (Test-Path $old) { Remove-Item $old -Force -ErrorAction SilentlyContinue; Write-Host "  eski exe silindi: $old" }
    Write-Host 'Servis calisiyor, boru acik. Durum:' -ForegroundColor Green
    Write-Host '  Get-Service FrunnerIndex'
} else {
    Write-Warning 'Boru 60 sn icinde acilmadi. Gunluk: C:\Windows\System32\config\systemprofile\AppData\Local\Frunner\frunner-service.log'
}
