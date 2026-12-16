# İki spike'ı Release olarak artifacts\ altına yayınlar ve klasör boyutlarını yazar.
# Soğuk açılış ölçümleri Debug ya da `dotnet run` ile değil, buradaki exe'lerle yapılmalı.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

# Native AOT'un çağırdığı vcvarsall.bat, vswhere.exe'yi PATH'te arıyor; Build Tools kurulumu bunu PATH'e eklemiyor.
$vsInstaller = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
if ((Test-Path $vsInstaller) -and ($env:Path -notlike "*$vsInstaller*")) { $env:Path += ";$vsInstaller" }

$spikes = @(
    @{ Name = 'wpf';   Project = 'spikes\Frunner.Spike.Wpf\Frunner.Spike.Wpf.csproj' },
    @{ Name = 'winui'; Project = 'spikes\Frunner.Spike.WinUI\Frunner.Spike.WinUI.csproj' },
    @{ Name = 'winui-aot'; Project = 'spikes\Frunner.Spike.WinUI\Frunner.Spike.WinUI.csproj'; Extra = @('-p:PublishAot=true', '-p:SelfContained=true') }
)

foreach ($s in $spikes) {
    $out = Join-Path $root "artifacts\$($s.Name)"
    Write-Host "==> $($s.Name) yayınlanıyor..." -ForegroundColor Cyan
    dotnet publish (Join-Path $root $s.Project) -c Release -r win-x64 -p:Platform=x64 -o $out @($s.Extra)
    if ($LASTEXITCODE -ne 0) { throw "$($s.Name) yayınlanamadı" }
}

Write-Host ""
foreach ($s in $spikes) {
    $out = Join-Path $root "artifacts\$($s.Name)"
    $size = (Get-ChildItem $out -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
    $exe = Get-ChildItem $out -Filter 'Frunner.Spike.*.exe' | Select-Object -First 1
    '{0,-6} {1,8:N1} MB   {2}' -f $s.Name, $size, $exe.FullName
}
