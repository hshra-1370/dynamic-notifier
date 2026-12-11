@echo off
setlocal
set "INSTALLED_EXE=%LOCALAPPDATA%\Programs\DynamicNotifier\DynamicNotifier.exe"
if exist "%INSTALLED_EXE%" (
    start "" "%INSTALLED_EXE%"
    exit /b 0
)

set "SETUP_EXE=%~dp0dist\DynamicNotifier-Setup.exe"
if exist "%SETUP_EXE%" (
    start "" "%SETUP_EXE%"
    exit /b 0
)

set "LOCAL_BUILD_EXE=%~dp0src\NotchIsland.App\bin\Release\net8.0-windows10.0.22621.0\win-x64\DynamicNotifier.exe"
if exist "%LOCAL_BUILD_EXE%" (
    start "" "%LOCAL_BUILD_EXE%"
    exit /b 0
)

echo DynamicNotifier is not installed. Run dist\DynamicNotifier-Setup.exe or build from source.
pause
exit /b 1
