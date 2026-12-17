@echo off
setlocal
cd /d "%~dp0"

dotnet build src\Woodpile.App\Woodpile.App.csproj -c Debug -o output --nologo
if errorlevel 1 (
    echo Build failed.
    exit /b %errorlevel%
)

echo Output: %~dp0output
