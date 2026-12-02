@echo off
rem Pull the latest code, build, run the tests, then start the app.
rem Double-click it from anywhere; it works out where the repo is.
setlocal
cd /d "%~dp0..\SpeedSetControls" || goto :fail

echo === Pulling latest from GitHub ===
git pull || goto :fail

echo.
echo === Building ===
dotnet build -nologo -v q || goto :fail

echo.
echo === Running tests ===
dotnet test -nologo -v q --no-build || goto :fail

echo.
echo === Starting Speed Set Controls ===
dotnet run --no-build --project src\SpeedSetControls.App
exit /b 0

:fail
echo.
echo *** Something failed, see the message above. ***
pause
exit /b 1
