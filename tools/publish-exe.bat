@echo off
rem Make a standalone SpeedSetControls.exe (no .NET install needed to run it) in the "publish" folder
rem at the top of the repo. Keep the whole folder together: the sim mapping files sit beside the exe.
setlocal
cd /d "%~dp0..\SpeedSetControls" || goto :fail
git pull || goto :fail
dotnet publish src\SpeedSetControls.App -c Release -r win-x64 --self-contained true -o "%~dp0..\publish" || goto :fail
echo.
echo Done. Run "%~dp0..\publish\SpeedSetControls.exe"
pause
exit /b 0
:fail
echo.
echo *** Something failed, see the message above. ***
pause
exit /b 1
