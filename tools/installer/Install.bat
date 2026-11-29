@echo off
rem Installs BepInEx 5 (if missing) and the WTTG2 Multiplayer mod into Welcome to the Game II.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" %*
echo.
pause
