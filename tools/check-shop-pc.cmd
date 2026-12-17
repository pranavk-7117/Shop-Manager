@echo off
setlocal DisableDelayedExpansion
set "GM_SMOKE_TLS_PORT="
set "GM_SMOKE_TLS_TOKEN="
set "GM_SMOKE_TLS_CERT="
set "GM_SMOKE_SYNC_FIXTURE="
set "GM_EXCHANGE_FIXTURE="
set "GARMENT_MANAGER_TEST_DATA_DIR="
set "REPORT=%~dp0PC-check-%RANDOM%-%RANDOM%.txt"
if exist "%REPORT%" goto writeFailure
echo Garment Manager x86 - isolated compatibility test>"%REPORT%"
if errorlevel 1 goto writeFailure
ver >>"%REPORT%"
echo Architecture %PROCESSOR_ARCHITECTURE% %PROCESSOR_ARCHITEW6432% >>"%REPORT%"
echo Running offline checks with temporary sample data. Please wait.
set "INFO=1"
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "%~dp0Desktop\tools\collect-system-info.ps1" -Report "%REPORT%" -Append
set "INFO=%ERRORLEVEL%"
if "%INFO%"=="2" goto servicepack
set "RELEASE=0"
for /f "tokens=1,2,3" %%A in ('reg.exe query "HKLM\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" /v Release 2^>nul') do if /i "%%A"=="Release" if /i "%%B"=="REG_DWORD" set /a "RELEASE=%%C" >nul
echo Framework release %RELEASE% >>"%REPORT%"
if %RELEASE% LSS 528040 goto framework
if not exist "%~dp0Check\GarmentManager.DatabaseSmokeTest.exe" goto incomplete
if not exist "%~dp0Check\ScannerCheck.exe" goto incomplete
if not exist "%~dp0Check\System.Data.SQLite.dll" goto incomplete
if not exist "%~dp0Check\e_sqlite3.dll" goto incomplete
"%~dp0Check\GarmentManager.DatabaseSmokeTest.exe" >>"%REPORT%" 2>&1
if errorlevel 1 goto failed
if not errorlevel 0 goto failed
findstr.exe /b /c:"PASS: migration, authentication" "%REPORT%" >nul
if errorlevel 1 goto failed
echo Checking WPF startup, barcode lookup and offline recovery with sample records.
"%~dp0Check\ScannerCheck.exe" >>"%REPORT%" 2>&1
if errorlevel 1 goto failed
if not errorlevel 0 goto failed
findstr.exe /b /c:"PASS: WPF barcode entry" "%REPORT%" >nul
if errorlevel 1 goto failed
if not "%INFO%"=="0" goto review
set "RESULT=PASS - Sample data checks passed. Printer, scanner and restart checks are still required."
set "RC=0"
goto finish
:servicepack
set "RESULT=STOP - Windows 7 Service Pack 1 is required."
goto stop
:review
set "RESULT=REVIEW - Sample checks passed but system information is incomplete. Check prerequisites manually."
goto stop
:framework
set "RESULT=STOP - .NET Framework 4.8 or later was not detected. Check Windows 7 SP1 and runtime prerequisites."
goto stop
:incomplete
set "RESULT=STOP - Missing test files. Extract the whole ZIP to a writable local folder."
goto stop
:failed
set "RESULT=STOP - Sample data test failed. Review the report before installation."
:stop
set "RC=1"
:finish
echo %RESULT% >>"%REPORT%"
echo %RESULT%
echo Report saved in "%REPORT%"
if /i not "%~1"=="--quiet" pause
exit /b %RC%
:writeFailure
echo Cannot create the report. Extract the ZIP to a writable local folder and retry.
if /i not "%~1"=="--quiet" pause
exit /b 1
