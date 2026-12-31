@echo off
if not exist "%RA3_CONTEXT%" exit /b 1
if not "%1 %2"=="enable early" exit /b 2
echo {"success":true,"code":0,"message":"Preflight complete"}>"%RA3_RESULT%"
exit /b 0
