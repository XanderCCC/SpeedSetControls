@echo off
rem Build (quick if nothing changed) and start the app, no pull and no tests.
setlocal
cd /d "%~dp0..\SpeedSetControls" || goto :fail
dotnet build -nologo -v q || goto :fail
dotnet run --no-build --project src\SpeedSetControls.App
exit /b 0
:fail
echo.
echo *** Build failed, see the message above. ***
pause
exit /b 1
