@echo off
setlocal
set "SELF=%~f0"
title DeskFlip install

rem Ask for administrator rights if we don't have them.
fltmc >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -Command "Start-Process -FilePath $env:ComSpec -ArgumentList '/c', ('\"\"' + $env:SELF + '\"\"') -Verb RunAs"
  exit /b
)

cd /d "%~dp0"
if not exist "DeskFlip.exe" if not exist "src\Engine.cs" (
  echo Please extract the whole zip first, then run Install.cmd from the extracted folder.
  pause
  exit /b 1
)

rem A release comes ready built. From the source, build it with the compiler that ships with Windows.
set "FROM=%~dp0"
if not exist "DeskFlip.exe" (
  call "%~dp0build.cmd"
  if errorlevel 1 (
    echo.
    echo Building failed. The messages above say why.
    pause
    exit /b 1
  )
  set "FROM=%~dp0out\"
)

set "DEST=%ProgramFiles%\DeskFlip"
taskkill /im DeskFlip.exe /f >nul 2>&1
taskkill /im DeskFlipHand.exe /f >nul 2>&1
timeout /t 2 /nobreak >nul
if not exist "%DEST%" mkdir "%DEST%"
del /q "%DEST%\*.old" >nul 2>&1
copy /y "%FROM%DeskFlip.exe" "%DEST%\" >nul && copy /y "%FROM%DeskFlipHand.exe" "%DEST%\" >nul
if errorlevel 1 (
  echo Couldn't copy DeskFlip into %DEST%.
  pause
  exit /b 1
)
rem Windows marks downloaded files, and would ask about them again at every sign-in.
powershell -NoProfile -Command "Get-ChildItem -LiteralPath $env:DEST -Filter *.exe | Unblock-File"

echo Setting up the firewall rule and start at sign-in...
start "" /wait "%DEST%\DeskFlip.exe" /install
if errorlevel 3 (
  echo Couldn't add the sign-in task. DeskFlip will still run now, but won't start by itself.
  start "" "%DEST%\DeskFlip.exe"
  pause
  exit /b 1
)
if errorlevel 2 echo Couldn't add the firewall rule. If the PCs don't find each other, allow port 47800 on this PC.

schtasks /Run /TN DeskFlip >nul
echo.
echo Done. The setup window should open now. After that, DeskFlip lives near the clock.
pause
