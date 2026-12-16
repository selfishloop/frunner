#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Installs the optional Frunner Fast Mode service (FrunnerIndex): instant search across all local NTFS drives.

.DESCRIPTION
  Frunner works without this service (it then searches your selected folders and watches them for changes).
  Fast Mode reads the NTFS master file table and USN journal, so every file on every local NTFS drive is searchable
  in well under a millisecond. It needs administrator rights once, to install a Windows service (LocalSystem).
  The Frunner window itself keeps running as a normal user.

  The service executable is expected next to this script in .\service\frunner-service.exe (the Setup and the portable
  zip both ship it there), or pass -Exe.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\install-fast-mode.ps1
#>
param(
    [string]$Exe = (Join-Path $PSScriptRoot 'service\frunner-service.exe')
)
$ErrorActionPreference = 'Stop'
$name = 'FrunnerIndex'
$pipe = 'Frunner.Index.v1'
$dest = Join-Path $env:ProgramFiles 'Frunner\service-rs'
$destExe = Join-Path $dest 'frunner-service.exe'

if (-not (Test-Path $Exe)) { throw "Not found: $Exe" }

$existing = Get-Service $name -ErrorAction SilentlyContinue
if ($existing) {
    if ($existing.Status -ne 'Stopped') { Stop-Service $name -Force; $existing.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30)) }
    sc.exe delete $name | Out-Null
    Start-Sleep -Seconds 2
}

New-Item -ItemType Directory -Force -Path $dest | Out-Null
Copy-Item $Exe $destExe -Force

New-Service -Name $name -BinaryPathName "`"$destExe`"" -DisplayName 'Frunner Index' `
    -Description 'Frunner file index (NTFS MFT + USN journal)' -StartupType Automatic | Out-Null
# Restart automatically after a failure: 5 s, 30 s, 60 s.
sc.exe failure $name reset= 86400 actions= restart/5000/restart/30000/restart/60000 | Out-Null
sc.exe failureflag $name 1 | Out-Null
Start-Service $name

Write-Host "Waiting for \\.\pipe\$pipe ..."
$ok = $false
for ($i = 0; $i -lt 120; $i++) {
    if (Test-Path "\\.\pipe\$pipe") { $ok = $true; break }
    Start-Sleep -Milliseconds 500
}
Get-Service $name | Format-Table Name, Status, StartType -AutoSize
if ($ok) { Write-Host 'Fast Mode is running. Restart Frunner if it is open.' -ForegroundColor Green }
else { Write-Warning 'The service did not open its pipe within 60 s. Log: C:\Windows\System32\config\systemprofile\AppData\Local\Frunner\frunner-service.log' }
