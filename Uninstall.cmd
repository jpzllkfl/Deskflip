@echo off
setlocal
set "SELF=%~f0"
fltmc >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -Command "Start-Process -FilePath $env:ComSpec -ArgumentList '/c', ('\"\"' + $env:SELF + '\"\"') -Verb RunAs"
  exit /b
)
taskkill /im DeskFlip.exe /f >nul 2>&1
taskkill /im DeskFlipHand.exe /f >nul 2>&1
timeout /t 2 /nobreak >nul
if exist "%ProgramFiles%\DeskFlip\DeskFlip.exe" start "" /wait "%ProgramFiles%\DeskFlip\DeskFlip.exe" /uninstall
rmdir /s /q "%ProgramFiles%\DeskFlip"
echo Removed. Your settings are still in %APPDATA%\DeskFlip. Delete that folder too if you don't want them.
pause
