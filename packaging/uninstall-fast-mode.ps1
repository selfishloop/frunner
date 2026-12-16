#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Removes the optional Frunner Fast Mode service. Frunner keeps working in "selected folders" mode.
#>
$ErrorActionPreference = 'Stop'
$name = 'FrunnerIndex'
$s = Get-Service $name -ErrorAction SilentlyContinue
if ($s) {
    if ($s.Status -ne 'Stopped') { Stop-Service $name -Force; $s.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30)) }
    sc.exe delete $name | Out-Null
    Write-Host "Service removed: $name"
} else {
    Write-Host 'Service is not installed.'
}
$dir = Join-Path $env:ProgramFiles 'Frunner'
if (Test-Path $dir) { Remove-Item $dir -Recurse -Force -ErrorAction SilentlyContinue; Write-Host "Removed: $dir" }
