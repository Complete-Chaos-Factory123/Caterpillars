@echo off
setlocal
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\csc.exe" set "FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
taskkill /f /im CaterpillarOverlay.exe >nul 2>&1
if exist "%~dp0CaterpillarOverlay.exe" del "%~dp0CaterpillarOverlay.exe"
set BUILD=/nologo /platform:anycpu /target:winexe /optimize+ /r:"%FW%\System.dll" /r:"%FW%\System.Core.dll" /r:"%FW%\System.Xaml.dll" /r:"%FW%\System.Drawing.dll" /r:"%FW%\System.Windows.Forms.dll" /r:"%FW%\WPF\WindowsBase.dll" /r:"%FW%\WPF\PresentationCore.dll" /r:"%FW%\WPF\PresentationFramework.dll" /r:"%FW%\WPF\UIAutomationClient.dll" /r:"%FW%\WPF\UIAutomationTypes.dll" "%~dp0CaterpillarOverlay.cs"
"%FW%\csc.exe" /out:"%~dp0CaterpillarOverlay.exe" %BUILD%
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

rem The icon is stored in CaterpillarOverlay.cs, but the compiler wants it as a file. So the program
rem writes it out, and is built again with it. If any of this fails, the first build is used as it is.
set "WORK=%~dp0build-%RANDOM%%RANDOM%"
md "%WORK%" >nul 2>&1
start "" /wait "%~dp0CaterpillarOverlay.exe" /writeicon "%WORK%\icon.ico"
if exist "%WORK%\icon.ico" "%FW%\csc.exe" /win32icon:"%WORK%\icon.ico" /out:"%WORK%\CaterpillarOverlay.exe" %BUILD% >nul 2>&1
if exist "%WORK%\CaterpillarOverlay.exe" copy /y "%WORK%\CaterpillarOverlay.exe" "%~dp0CaterpillarOverlay.exe" >nul 2>&1
del /q "%WORK%\icon.ico" "%WORK%\CaterpillarOverlay.exe" >nul 2>&1
rd "%WORK%" >nul 2>&1

start "" "%~dp0CaterpillarOverlay.exe"
