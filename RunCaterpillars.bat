@echo off
setlocal
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\csc.exe" set "FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
set "EXE=%~dp0CaterpillarOverlay.exe"
taskkill /f /im CaterpillarOverlay.exe >nul 2>&1
if exist "%EXE%" del "%EXE%"
rem Clear up work folders that earlier runs could not remove
pushd "%~dp0"
for /d %%D in (build-*) do call :oldfolder "%~dp0%%~nxD" "%%~nxD"
popd
set "WORK=%~dp0build-%RANDOM%%RANDOM%"
md "%WORK%"
set BUILD=/nologo /platform:anycpu /target:winexe /optimize+ /r:"%FW%\System.dll" /r:"%FW%\System.Core.dll" /r:"%FW%\System.Xaml.dll" /r:"%FW%\System.Drawing.dll" /r:"%FW%\System.Windows.Forms.dll" /r:"%FW%\WPF\WindowsBase.dll" /r:"%FW%\WPF\PresentationCore.dll" /r:"%FW%\WPF\PresentationFramework.dll" /r:"%FW%\WPF\UIAutomationClient.dll" /r:"%FW%\WPF\UIAutomationTypes.dll" "%~dp0CaterpillarOverlay.cs"

rem The icon is stored in CaterpillarOverlay.cs, but the compiler wants it as a file. So the program is
rem built in a work folder first, writes the icon out, and is then built again with it.
rem The finished .exe is only put in place once, so Windows never sees it without its icon.
echo Building Caterpillars...
"%FW%\csc.exe" /out:"%WORK%\CaterpillarOverlay.exe" %BUILD%
if errorlevel 1 goto buildfailed
if not exist "%WORK%\CaterpillarOverlay.exe" goto buildfailed

echo Adding the icon...
start "" "%WORK%\CaterpillarOverlay.exe" /writeicon "%WORK%\icon.ico"
call :waitfor "%WORK%\icon.ico" "%WORK%\icon.ico.txt"
set "WHY=The program could not write the icon file."
if exist "%WORK%\icon.ico.txt" goto noicon
set "WHY=The program did not write the icon file within 20 seconds. Antivirus may be holding it back."
if not exist "%WORK%\icon.ico" goto noicon

set "WHY=The compiler could not add the icon."
set TRY=0
:compile
set /a TRY+=1
"%FW%\csc.exe" /win32icon:"%WORK%\icon.ico" /out:"%EXE%" %BUILD% >"%WORK%\icon.ico.txt" 2>&1
if not errorlevel 1 if exist "%EXE%" goto compiled
if %TRY% geq 4 goto noicon
ping -n 3 127.0.0.1 >nul
goto compile

:compiled
start "" "%WORK%\CaterpillarOverlay.exe" /checkicon "%EXE%" "%WORK%\answer"
call :waitfor "%WORK%\answer.yes" "%WORK%\answer.no"
set "WHY=Windows finds no icon in the finished program."
if exist "%WORK%\answer.no" goto noicon
if not exist "%WORK%\answer.yes" goto unchecked
echo Done. CaterpillarOverlay.exe has its icon.
goto run
:unchecked
echo Done. The icon was added, but it could not be checked.
:run
call :cleanup
start "" "%EXE%"
ping -n 5 127.0.0.1 >nul
exit /b 0

:noicon
echo.
echo The icon was NOT added. The caterpillars will still run.
echo Reason: %WHY%
if exist "%WORK%\icon.ico.txt" type "%WORK%\icon.ico.txt"
echo.
set TRY=0
:plaincopy
if exist "%EXE%" goto plainrun
set /a TRY+=1
copy /y "%WORK%\CaterpillarOverlay.exe" "%EXE%" >nul 2>&1
if exist "%EXE%" goto plainrun
if %TRY% geq 6 goto plainfailed
ping -n 2 127.0.0.1 >nul
goto plaincopy
:plainrun
call :cleanup
start "" "%EXE%"
pause
exit /b 0
:plainfailed
echo Could not put CaterpillarOverlay.exe in place. The built copy is in "%WORK%".
pause
exit /b 1

:buildfailed
call :cleanup
echo.
echo Build failed. See the error above.
pause
exit /b 1

rem Waits up to 20 seconds for either file
:waitfor
for /l %%I in (1,1,20) do if not exist %1 if not exist %2 ping -n 2 127.0.0.1 >nul
exit /b 0

rem Removes the work folder, trying for a few seconds in case something still has a file open
:cleanup
taskkill /f /im CaterpillarOverlay.exe >nul 2>&1
for /l %%I in (1,1,6) do if exist "%WORK%\" call :removefolder "%WORK%"
if exist "%WORK%\" echo Could not remove "%WORK%" yet. The next run will try again.
exit /b 0

:removefolder
del /q "%~1\icon.ico" "%~1\icon.ico.txt" "%~1\answer.yes" "%~1\answer.no" "%~1\*.part" "%~1\CaterpillarOverlay.exe" "%~1\CSC*.TMP" >nul 2>&1
rd "%~1" >nul 2>&1
if exist "%~1\" ping -n 2 127.0.0.1 >nul
exit /b 0

rem Only folders named build- and a number are ours. A folder with anything else in it is left alone.
:oldfolder
set "NUMBER=%~2"
set "NUMBER=%NUMBER:~6%"
if not defined NUMBER exit /b 0
set "OTHER="
for /f "delims=0123456789" %%X in ("%NUMBER%") do set OTHER=1
pushd "%~1"
if errorlevel 1 exit /b 0
for %%F in (*) do if /i not "%%~nxF"=="icon.ico" if /i not "%%~nxF"=="icon.ico.txt" if /i not "%%~nxF"=="answer.yes" if /i not "%%~nxF"=="answer.no" if /i not "%%~nxF"=="CaterpillarOverlay.exe" if /i not "%%~xF"==".part" if /i not "%%~xF"==".tmp" set OTHER=1
popd
if defined OTHER exit /b 0
call :removefolder "%~1"
exit /b 0
