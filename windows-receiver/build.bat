@echo off
setlocal
set CSC="C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist %CSC% (
    echo ERROR: Built-in .NET Framework csc.exe not found.
    exit /b 1
)
echo Compiling PrecisionTrackpadReceiver.exe...
%CSC% /nologo /optimize+ /platform:x64 /target:winexe ^
  /out:"%~dp0PrecisionTrackpadReceiver.exe" ^
  /r:System.dll ^
  /r:System.Drawing.dll ^
  /r:System.Windows.Forms.dll ^
  "%~dp0PrecisionTrackpadReceiver.cs"
if errorlevel 1 (
    echo BUILD FAILED
    exit /b 1
)
echo BUILD SUCCEEDED: %~dp0PrecisionTrackpadReceiver.exe
endlocal
