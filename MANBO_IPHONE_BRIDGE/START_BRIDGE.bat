@echo off
chcp 65001 >nul
title MANBO iPhone Wi-Fi Bridge
cd /d "%~dp0"
set "PORT=%~1"
if "%PORT%"=="" set "PORT=COM3"
MANBO_IPHONE_BRIDGE.exe %PORT% 8765
echo.
echo Мост остановлен. Нажмите любую клавишу для закрытия.
pause >nul
