@echo off
title WorksThere test
if not exist "%~dp0sandbox\start.ps1" (
    echo Please extract the whole zip file first: right-click it and choose "Extract All".
    pause
    exit /b 1
)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0sandbox\start.ps1" -TestEverything
if errorlevel 1 pause
