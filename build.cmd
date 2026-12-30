@echo off
rem Builds DeskFlip into the out folder with the C# compiler that's already in Windows.
rem   build.cmd         the app
rem   build.cmd test    the app, then the tests
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo Can't find the C# compiler that ships with Windows at:
  echo   %CSC%
  exit /b 1
)
if not exist out mkdir out
set "OPT=/nologo /noconfig /unsafe+ /optimize+ /platform:x64 /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Security.dll /r:System.IO.Compression.dll /r:System.ServiceProcess.dll /r:System.Xml.dll"
rem The camera part needs C++ tools, so it is built by cam\build.cmd first, if at all.
if exist out\DeskFlipCam.dll set "OPT=%OPT% /resource:out\DeskFlipCam.dll,DeskFlipCam.dll"

echo Building DeskFlip...
"%CSC%" %OPT% /target:winexe /win32manifest:app.manifest /out:out\DeskFlip.exe src\*.cs || exit /b 1
rem The same program without administrator rights, for dragging files. See docs\how-it-works.md.
"%CSC%" %OPT% /target:winexe /win32manifest:hand.manifest /out:out\DeskFlipHand.exe src\*.cs || exit /b 1

if /i not "%~1"=="test" exit /b 0
echo Testing...
"%CSC%" %OPT% /target:exe /main:DeskFlip.U /out:out\Tests.exe src\*.cs tests\Tests.cs || exit /b 1
"%CSC%" %OPT% /target:exe /main:DeskFlip.DragTest /out:out\DragTest.exe src\*.cs tests\DragTest.cs || exit /b 1
"%CSC%" %OPT% /target:exe /main:DeskFlip.KeyTest /out:out\KeyTest.exe src\*.cs tests\KeyTest.cs || exit /b 1
"%CSC%" %OPT% /target:exe /main:DeskFlip.VideoTest /out:out\VideoTest.exe src\*.cs tests\VideoTest.cs || exit /b 1
out\Tests.exe || exit /b 1
out\VideoTest.exe || exit /b 1
rem These use the mouse and keyboard for a few seconds.
out\DragTest.exe out\DeskFlipHand.exe || exit /b 1
out\KeyTest.exe
exit /b %ERRORLEVEL%
