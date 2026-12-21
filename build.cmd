@echo off
setlocal
cd /d "%~dp0"

set "RID=%~1"
if "%RID%"=="" set "RID=win-x64"
if not "%RID%"=="win-x64" if not "%RID%"=="win-arm64" (
    echo Usage: build.cmd [win-x64^|win-arm64]
    exit /b 1
)

rem VsDevCmd.bat calls vswhere.exe without a path; NoDefaultCurrentDirectoryInExePath breaks it.
set "VSWHERE_DIR=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer"
if exist "%VSWHERE_DIR%\vswhere.exe" set "PATH=%VSWHERE_DIR%;%PATH%"

set "OUT=%~dp0output\%RID%"
set "EXE=%OUT%\Woodpile.exe"
if exist "%EXE%" (
    2>nul (>>"%EXE%" call ) || (
        echo Woodpile.exe in output\%RID% is running. Close it and run build.cmd again.
        exit /b 1
    )
)

dotnet publish src\Woodpile.App\Woodpile.App.csproj -c Release -r %RID% -o "%OUT%" --nologo
if errorlevel 1 (
    echo Build failed.
    exit /b %errorlevel%
)

echo Output: %OUT%
