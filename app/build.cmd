@echo off
rem Builds Czft.exe with the C# compiler that comes with Windows (.NET Framework 4.x).
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
rem The typeface (app\fonts: IBM Plex Sans Arabic, SIL Open Font License) goes inside the exe.
set ICON=
if exist "%~dp0Czft.ico" set ICON=/win32icon:"%~dp0Czft.ico"
"%CSC%" /nologo /target:winexe /optimize+ /codepage:65001 /out:"%~dp0Czft.exe" %ICON% ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll ^
  /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll ^
  /resource:"%~dp0fonts\IBMPlexSansArabic-Regular.ttf",IBMPlexSansArabic-Regular.ttf /resource:"%~dp0fonts\IBMPlexSansArabic-SemiBold.ttf",IBMPlexSansArabic-SemiBold.ttf /resource:"%~dp0fonts\IBMPlexSansArabic-Bold.ttf",IBMPlexSansArabic-Bold.ttf ^
  /resource:"%~dp0..\engine\cars.json",cars.json "%~dp0*.cs"
