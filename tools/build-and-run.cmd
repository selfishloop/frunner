@echo off
rem Iki spike'i Release olarak derler ve ikisini de acar.
rem WPF: Ctrl+Alt+Space, WinUI: Ctrl+Shift+Space (ayni kisayolu ikisi birden alamaz).
chcp 65001 >nul
cd /d "%~dp0.."
if not exist artifacts mkdir artifacts
set LOG=artifacts\build.log
echo === %date% %time% > %LOG%

where dotnet >nul 2>&1
if errorlevel 1 (
  echo HATA: dotnet bulunamadi. .NET 10 SDK kurulu degil. >> %LOG%
  echo HATA: dotnet bulunamadi. .NET 10 SDK kurulu degil.
  echo FAILED >> %LOG%
  pause
  exit /b 1
)
dotnet --list-sdks >> %LOG% 2>&1

powershell -NoProfile -ExecutionPolicy Bypass -Command "& '.\tools\publish-spikes.ps1' *>&1 | Tee-Object -FilePath '%LOG%' -Append"

if not exist artifacts\wpf\Frunner.Spike.Wpf.exe (
  echo FAILED >> %LOG%
  echo Derleme basarisiz, ayrintilar: %LOG%
  pause
  exit /b 1
)
start "" artifacts\wpf\Frunner.Spike.Wpf.exe
if exist artifacts\winui\Frunner.Spike.WinUI.exe (
  start "" artifacts\winui\Frunner.Spike.WinUI.exe --hotkey "Ctrl+Shift+Space"
) else (
  echo WINUI_MISSING >> %LOG%
)
echo DONE >> %LOG%
timeout /t 5
