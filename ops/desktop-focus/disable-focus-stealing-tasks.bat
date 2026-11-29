@echo off
title ADMIN: Disable All Focus Stealers
echo ============================================
echo   Disabling ALL focus-stealing tasks
echo   (requires Admin rights - run as Admin!)
echo ============================================
echo.

echo [1/4] Disabling Windows Hotpatch Monitoring (cmd.exe popup)...
schtasks /Change /TN "\Microsoft\Windows\Hotpatch\Monitoring" /Disable
if %ERRORLEVEL% EQU 0 (echo    [OK] Hotpatch Monitoring DISABLED) else (echo    [FAIL] Need admin rights!)
echo.

echo [2/4] Disabling ThunderMaster (GPU utility focus stealer)...
schtasks /Change /TN "ThunderMaster" /Disable
if %ERRORLEVEL% EQU 0 (echo    [OK] ThunderMaster DISABLED) else (echo    [FAIL] Need admin rights!)
echo.

echo [3/4] Killing ThPanel.exe process...
taskkill /F /IM ThPanel.exe /T 2>nul
if %ERRORLEVEL% EQU 0 (echo    [OK] ThPanel KILLED) else (echo    [INFO] ThPanel not running)
echo.

echo [4/4] Disabling NVIDIA App SelfUpdate...
schtasks /Change /TN "NVIDIA App SelfUpdate_{B2FE1952-0186-46C3-BAEC-A80AA35AC5B8}" /Disable
if %ERRORLEVEL% EQU 0 (echo    [OK] NVIDIA SelfUpdate DISABLED) else (echo    [FAIL] Need admin rights!)
echo.
echo ============================================
echo   DONE! Close this window.
echo ============================================
pause
