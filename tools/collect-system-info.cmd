@echo off
setlocal DisableDelayedExpansion
set "REPORT=%~dp0system-info.txt"
if exist "%REPORT%" set "REPORT=%~dp0system-info-%RANDOM%-%RANDOM%.txt"
if exist "%REPORT%" exit /b 1
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "%~dp0collect-system-info.ps1" -Report "%REPORT%"
set "RC=%ERRORLEVEL%"
if exist "%REPORT%" echo Review the report at "%REPORT%"
if not "%RC%"=="0" echo System details are incomplete or a prerequisite failed.
exit /b %RC%
