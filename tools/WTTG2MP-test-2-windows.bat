@echo off
rem Starts two WTTG2 windows on this PC for a solo multiplayer test: the left one is the host (hacker), the other the
rem guest (operator, guard or director). They connect over 127.0.0.1, not Steam. The host never writes the save file.
title WTTG2 Multiplayer - test with two windows
cd /d "%~dp0"
echo WTTG2 Multiplayer - test with two windows on this PC
echo.
echo   1 = Operator (E)    2 = Guard (A)    3 = Director (B)    4 = Ghost (connection test)
echo   5 = close both game windows
echo.
choice /c 12345 /n /m "Choose 1-5: "
if errorlevel 5 goto stop
if errorlevel 4 (set M=ghost) else if errorlevel 3 (set M=director) else if errorlevel 2 (set M=guard) else (set M=operator)
echo.
echo Starting the host window, then the guest window 8 s later...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0two-instances.ps1" -Mode %M% -NoDeploy -Width 1280 -Height 720
echo.
echo  - The FIRST window is the host (hacker): press New Game there. The guest window follows by itself.
echo  - Drag one window to your other screen. Mouse and keys go to the window you clicked last.
echo  - Run this file again and pick 5 to close both windows.
echo.
pause
goto :eof
:stop
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0two-instances.ps1" -Stop
echo Both game windows closed.
timeout /t 3 >nul
