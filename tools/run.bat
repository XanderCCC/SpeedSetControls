@echo off
rem Build (quick if nothing changed) and start the app, no pull and no tests.
setlocal
cd /d "%~dp0..\SpeedSetControls" || goto :fail
dotnet build -nologo -v q || goto :fail
rem Start the built exe on its own so this window closes as soon as the app is up.
start "" "src\SpeedSetControls.App\bin\Debug\net8.0-windows\SpeedSetControls.exe"
exit /b 0
:fail
echo.
echo *** Build failed, see the message above. ***
pause
exit /b 1
