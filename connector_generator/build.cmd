@echo off
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist obj mkdir obj
"%CSC%" /nologo /codepage:65001 /optimize+ /platform:anycpu /target:exe /r:System.Web.Extensions.dll /out:obj\StaticAdapter.exe adapter\StaticAdapter.cs src\Portable.cs
if errorlevel 1 exit /b 1
"%CSC%" /nologo /codepage:65001 /optimize+ /platform:anycpu /target:exe /r:System.Web.Extensions.dll /out:obj\SessionAdapter.exe adapter\AdjutantSession.cs src\Portable.cs src\AdjutantProfile.cs
if errorlevel 1 exit /b 1
"%CSC%" /nologo /codepage:65001 /optimize+ /platform:anycpu /target:winexe /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.Management.dll /resource:obj\StaticAdapter.exe,adapter/StaticAdapter.exe /resource:obj\SessionAdapter.exe,adapter/SessionAdapter.exe @kit.rsp /out:connector_generator.exe src\*.cs
exit /b %errorlevel%
