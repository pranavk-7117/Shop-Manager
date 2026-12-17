@echo off
setlocal
set "TEMP=%~dp0..\.task-temp"
set "TMP=%TEMP%"
if not exist "%TEMP%" mkdir "%TEMP%"
pushd "%~dp0..\backend"
python -m pip wheel --no-deps --no-build-isolation . --wheel-dir dist
set "RESULT=%ERRORLEVEL%"
popd
exit /b %RESULT%
