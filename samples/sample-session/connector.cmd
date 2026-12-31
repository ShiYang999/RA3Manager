@echo off
if not exist "%RA3_CONTEXT%" exit /b 1
if "%1"=="onExit" goto done
if not "%1 %2"=="enable late" exit /b 2
echo {"success":true,"code":0,"message":"Session started"}>"%RA3_RESULT%"
exit /b 0
:done
echo {"success":true,"code":0,"message":"Session finished"}>"%RA3_RESULT%"
exit /b 0
