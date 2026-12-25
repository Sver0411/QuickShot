@echo off
cd /d "%~dp0"
if not exist bin mkdir bin
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /win32icon:camera.ico /out:bin\QuickShot.exe QuickShot.cs
exit /b %errorlevel%
