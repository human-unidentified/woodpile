@echo off
setlocal
cd /d "%~dp0"

dotnet publish src\Woodpile.App\Woodpile.App.csproj -c Release -r win-x64 -o output --nologo
if errorlevel 1 (
    echo Build failed.
    exit /b %errorlevel%
)

echo Output: %~dp0output
