@echo off
setlocal

net session >nul 2>&1
if errorlevel 1 (
  echo This setup must be run from an elevated Command Prompt by a Windows administrator.
  exit /b 1
)

set "SHOP_DATA=%ProgramData%\GarmentManager"
set "SHOP_GROUP=%COMPUTERNAME%\GarmentManagerUsers"

net localgroup GarmentManagerUsers >nul 2>&1
if errorlevel 1 (
  net localgroup GarmentManagerUsers /add
  if errorlevel 1 exit /b 1
)

if not exist "%SHOP_DATA%" mkdir "%SHOP_DATA%"
if errorlevel 1 exit /b 1

icacls "%SHOP_DATA%" /inheritance:r
if errorlevel 1 exit /b 1
icacls "%SHOP_DATA%" /grant:r "*S-1-5-18:(OI)(CI)F" "*S-1-5-32-544:(OI)(CI)F" "%SHOP_GROUP%:(OI)(CI)M"
if errorlevel 1 exit /b 1

echo Shared data folder prepared: "%SHOP_DATA%"
echo Add only shop Windows accounts that need app access with:
echo   net localgroup GarmentManagerUsers ACCOUNTNAME /add
echo Verify membership and ACLs before entering real shop data.
exit /b 0
