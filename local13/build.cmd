@echo off
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
"%CSC%" /target:library /platform:x86 /codepage:65001 /optimize+ /out:CnCFpsUnlocker.dll plugin\*.cs || exit /b 1
"%CSC%" /target:winexe /platform:anycpu /codepage:65001 /optimize+ /r:System.Windows.Forms.dll /r:System.Drawing.dll /win32manifest:setup\setup.manifest /win32icon:setup\Corona.ico /resource:d3d9.dll,d3d9.dll /resource:CnCFpsUnlocker.dll,CnCFpsUnlocker.dll /resource:RA3Local.ini,RA3Local.ini /out:RA3LocalSetup.exe setup\*.cs
