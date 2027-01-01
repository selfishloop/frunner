<#
.SYNOPSIS
  Builds the Siftwake NuGet package (C# library + native DLL) from a pinned tag into artifacts\siftwake\feed.

.DESCRIPTION
  The tag's sources are exported with 'git archive', so the Siftwake working tree is not touched and its current
  state does not leak into Frunner. nuget.config points at the feed folder; run this once before the first
  'dotnet build' and again when the version in Frunner.Core.csproj changes.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\build-siftwake.ps1
#>
param(
    [string]$Tag = 'v0.4.1',
    [string]$Repo = 'D:\Vibeprojects\siftwake'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'artifacts\siftwake'
$src = Join-Path $out "src-$Tag"
$tar = Join-Path $out "src-$Tag.tar"
$feed = Join-Path $out 'feed'
New-Item -ItemType Directory -Force -Path $feed | Out-Null
if (Test-Path $src) { Remove-Item $src -Recurse -Force }
git -C $Repo archive --format=tar -o $tar $Tag
if ($LASTEXITCODE -ne 0) { throw "git archive failed for $Tag (git -C $Repo fetch --tags)" }
New-Item -ItemType Directory -Path $src | Out-Null
& "$env:SystemRoot\System32\tar.exe" -xf $tar -C $src # much faster than Expand-Archive
if ($LASTEXITCODE -ne 0) { throw 'tar failed' }
Remove-Item $tar
Remove-Item Env:CARGO_TARGET_DIR -ErrorAction SilentlyContinue # the package looks for the DLL under <src>\target

# The tag's own script: native library (static CRT) + dotnet pack.
& (Join-Path $src 'bindings\dotnet\pack.ps1')
Copy-Item (Join-Path $src 'bindings\dotnet\out\*.nupkg') $feed -Force
Write-Host "== $Tag -> $feed"
