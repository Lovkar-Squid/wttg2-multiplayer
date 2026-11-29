@echo off
rem Removes the WTTG2 Multiplayer mod (and BepInEx, if this mod's installer put it there and you say yes).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0uninstall.ps1" %*
echo.
pause
