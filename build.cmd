@echo off
rem Builds ActiveScreen.exe with the C# compiler that ships with Windows. No SDK needed.
setlocal
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
if not exist "%FW%\csc.exe" set FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319
if not exist "%FW%\csc.exe" (
  echo Could not find csc.exe from .NET Framework 4.x.
  exit /b 1
)
if not exist "%~dp0dist" mkdir "%~dp0dist"
"%FW%\csc.exe" /nologo /target:winexe /optimize+ /platform:anycpu ^
  /out:"%~dp0dist\ActiveScreen.exe" ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
  /r:"%FW%\WPF\UIAutomationClient.dll" /r:"%FW%\WPF\UIAutomationTypes.dll" /r:"%FW%\WPF\WindowsBase.dll" ^
  "%~dp0src\ActiveScreen.cs"
if errorlevel 1 exit /b 1
echo Built dist\ActiveScreen.exe
