<#
.SYNOPSIS
  Builds the release packages: portable zip and Velopack Setup.exe.

.DESCRIPTION
  1. dotnet publish (Native AOT, win-x64) to artifacts\release\<version>\app
  2. stages the app + optional Fast Mode service (frunner-service.exe, install/uninstall scripts)
  3. writes Frunner-<version>-portable-win-x64.zip
  4. runs vpk (Velopack) to produce Frunner-win-Setup.exe + update packages

  Needs: VS Build Tools (C++) for AOT, the Rust binaries from the sdb repo (frunner-service.exe), and `vpk`
  (dotnet tool install -g vpk).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\package-release.ps1
#>
param(
    [string]$ServiceExe = 'D:\Vibeprojects\sdb\target\release\frunner-service.exe',
    # Siftwake C ABI v2 DLL (tag v0.3.1). The siftwake repo HEAD is a newer ABI, so build the DLL from the tag.
    [string]$SiftwakeDll = '',
    [switch]$SkipPublish,
    [switch]$SkipInstaller
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$csproj = Join-Path $root 'src\Frunner.App\Frunner.App.csproj'
$version = ([xml](Get-Content $csproj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw 'Version not found in Frunner.App.csproj' }
$out = Join-Path $root "artifacts\release\$version"
$app = Join-Path $out 'app'
$stage = Join-Path $out 'stage'
Write-Host "== Frunner $version -> $out"

if (-not $SkipPublish) {
    $vs = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"
    if (Test-Path $vs) { $env:PATH += ";$vs" }
    if (Test-Path $app) { Remove-Item $app -Recurse -Force }
    if (-not $SiftwakeDll -or -not (Test-Path $SiftwakeDll)) { throw 'Pass -SiftwakeDll <path to siftwake_capi.dll built from tag v0.3.1>' }
    dotnet publish $csproj -c Release -r win-x64 -o $app "-p:FrunnerSiftwakeDll=$SiftwakeDll"
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }
    # Outlook mail sync helper (not AOT: classic Outlook COM), single-file self-contained, goes next to Frunner.exe.
    $mail = Join-Path $out 'mailsync'
    if (Test-Path $mail) { Remove-Item $mail -Recurse -Force }
    dotnet publish (Join-Path $root 'tools\Frunner.MailSync\Frunner.MailSync.csproj') -c Release -r win-x64 -o $mail
    if ($LASTEXITCODE -ne 0) { throw 'mailsync publish failed' }
    Copy-Item (Join-Path $mail 'frunner-mailsync.exe') $app -Force
}

# --- stage
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Path $stage | Out-Null
Copy-Item (Join-Path $app '*') $stage -Recurse -Exclude '*.pdb'
if (Test-Path $ServiceExe) {
    $svc = Join-Path $stage 'service'
    New-Item -ItemType Directory -Path $svc | Out-Null
    Copy-Item $ServiceExe $svc
    Copy-Item (Join-Path $root 'packaging\install-fast-mode.ps1') $stage
    Copy-Item (Join-Path $root 'packaging\uninstall-fast-mode.ps1') $stage
} else { Write-Warning "Service exe not found, Fast Mode files skipped: $ServiceExe" }
Copy-Item (Join-Path $root 'README.md') $stage -ErrorAction SilentlyContinue
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') $stage -ErrorAction SilentlyContinue
foreach ($must in 'siftwake_capi.dll', 'frunner_index_capi.dll', 'frunner-extract.exe', 'pdfium.dll', 'frunner-mailsync.exe') {
    if (-not (Test-Path (Join-Path $stage $must))) { throw "Missing in package: $must" }
}
$exe = Join-Path $stage 'Frunner.exe'
if (-not (Test-Path $exe)) { throw "Frunner.exe missing in $stage" }
$size = [math]::Round(((Get-ChildItem $stage -Recurse -File | Measure-Object Length -Sum).Sum) / 1MB, 1)
Write-Host "== Staged: $size MB"

# --- portable zip
$zip = Join-Path $out "Frunner-$version-portable-win-x64.zip"
if (Test-Path $zip) { Remove-Item $zip }
$tmp = Join-Path $out 'zip-root'
if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
New-Item -ItemType Directory -Path (Join-Path $tmp 'Frunner') | Out-Null
Copy-Item (Join-Path $stage '*') (Join-Path $tmp 'Frunner') -Recurse
Compress-Archive -Path (Join-Path $tmp 'Frunner') -DestinationPath $zip -CompressionLevel Optimal
Remove-Item $tmp -Recurse -Force
Write-Host "== Portable: $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"

# --- Velopack installer
if (-not $SkipInstaller) {
    if (-not (Get-Command vpk -ErrorAction SilentlyContinue)) { throw 'vpk not found: dotnet tool install -g vpk' }
    $vpkOut = Join-Path $out 'installer'
    if (Test-Path $vpkOut) { Remove-Item $vpkOut -Recurse -Force }
    # packId is not "Frunner": Velopack owns %LOCALAPPDATA%\<packId> and would share it with the user's settings folder.
    vpk pack --packId FrunnerApp --packTitle Frunner --packAuthors Serkan --packVersion $version `
        --packDir $stage --mainExe Frunner.exe --icon (Join-Path $root 'src\Frunner.App\Assets\app.ico') --outputDir $vpkOut
    if ($LASTEXITCODE -ne 0) { throw 'vpk pack failed' }
    Get-ChildItem $vpkOut | Select-Object Name, @{n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } } | Format-Table -AutoSize
}
Write-Host '== Done'
