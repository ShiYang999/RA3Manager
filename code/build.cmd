@echo off
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe" /nologo /target:winexe /platform:anycpu /codepage:65001 /optimize+ /win32manifest:setup.manifest /win32icon:Corona.ico /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:RA3Manager.exe Engine.cs Controls.cs Manager.cs
