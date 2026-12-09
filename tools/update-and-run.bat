@echo off
rem Pull the latest code, build, run the tests, then start the app.
rem Double-click it from anywhere; it works out where the repo is.
setlocal
cd /d "%~dp0.." || goto :fail

echo === Pulling latest from GitHub ===
git pull || goto :fail

echo.
echo === Building ===
dotnet build -nologo -v q || goto :fail

rem One-off: the app used to live in a SpeedSetControls subfolder. Bring your saved settings (calibration) across.
set "OLD=%~dp0..\SpeedSetControls\src\SpeedSetControls.App\bin\Debug\net8.0-windows"
set "NEW=src\SpeedSetControls.App\bin\Debug\net8.0-windows"
if exist "%OLD%\settings.json" if not exist "%NEW%\settings.json" copy "%OLD%\settings.json" "%NEW%\settings.json" >nul && echo Copied your settings from the old folder.

echo.
echo === Running tests ===
dotnet test -nologo -v q --no-build || goto :fail

echo.
echo === Starting Speed Set Controls ===
rem Start the built exe on its own so this window closes as soon as the app is up.
start "" "src\SpeedSetControls.App\bin\Debug\net8.0-windows\SpeedSetControls.exe"
exit /b 0

:fail
echo.
echo *** Something failed, see the message above. ***
pause
exit /b 1
