@echo off
setlocal
cd /d "%~dp0"

where wsl >nul 2>nul
if errorlevel 1 (
    echo WSL is not installed. Native AOT cannot build for Linux on Windows. Run build-linux.sh on Linux.
    exit /b 1
)

wsl sh ./build-linux.sh
exit /b %errorlevel%
