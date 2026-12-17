@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install-update-garment-manager.ps1" %*
exit /b %ERRORLEVEL%
