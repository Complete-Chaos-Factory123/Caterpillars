@echo off
setlocal
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\csc.exe" set "FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
taskkill /f /im CaterpillarOverlay.exe >nul 2>&1
if exist "%~dp0CaterpillarOverlay.exe" del "%~dp0CaterpillarOverlay.exe"
"%FW%\csc.exe" /nologo /platform:anycpu /target:winexe /optimize+ /win32icon:"%~dp0Caterpillar.ico" /out:"%~dp0CaterpillarOverlay.exe" /r:"%FW%\System.dll" /r:"%FW%\System.Core.dll" /r:"%FW%\System.Xaml.dll" /r:"%FW%\System.Drawing.dll" /r:"%FW%\System.Windows.Forms.dll" /r:"%FW%\WPF\WindowsBase.dll" /r:"%FW%\WPF\PresentationCore.dll" /r:"%FW%\WPF\PresentationFramework.dll" /r:"%FW%\WPF\UIAutomationClient.dll" /r:"%FW%\WPF\UIAutomationTypes.dll" "%~dp0CaterpillarOverlay.cs"
if errorlevel 1 (
  echo.
  echo Build failed. See the error above.
  pause
  exit /b 1
)
if not exist "%~dp0CaterpillarOverlay.exe" (
  echo Build did not create CaterpillarOverlay.exe.
  pause
  exit /b 1
)
start "" "%~dp0CaterpillarOverlay.exe"