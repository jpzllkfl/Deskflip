@echo off
rem Builds the camera part. It needs the C++ tools from Visual Studio, which GitHub's build machines have.
rem Without it everything else still builds; only lending a camera to this PC is missing.
setlocal
cd /d "%~dp0.."
if not exist out mkdir out
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%VSWHERE%" echo Visual Studio's C++ tools aren't here.& exit /b 1
for /f "usebackq delims=" %%i in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VS=%%i"
call "%VS%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
rem The version from src\Update.cs, so every part of a release says the same.
for /f "usebackq tokens=1-3" %%a in (`powershell -NoProfile -Command "$m = [regex]::Match((Get-Content src\Update.cs -Raw), 'Version = .(\d+)\.(\d+)\.(\d+)'); $m.Groups[1].Value, $m.Groups[2].Value, $m.Groups[3].Value -join ' '"`) do rc /nologo /dV1=%%a /dV2=%%b /dV3=%%c /fo out\Cam.res cam\Cam.rc || exit /b 1
cl /nologo /LD /O2 /MT /W3 /EHsc /DUNICODE /DNTDDI_VERSION=0x0A00000C /D_WIN32_WINNT=0x0A00 cam\Cam.cpp out\Cam.res /Fo:out\ /Fe:out\DeskFlipCam.dll /link /DEF:cam\Cam.def mfplat.lib mfuuid.lib mfsensorgroup.lib ole32.lib strmiids.lib ksuser.lib || exit /b 1
if not "%1"=="test" exit /b 0
cl /nologo /LD /O2 /MT /W3 /EHsc /DUNICODE /DNTDDI_VERSION=0x0A00000C /D_WIN32_WINNT=0x0A00 /DCAMERA=0x41 /DMEMORY=L\"Global\\DeskFlipTest41\" cam\Cam.cpp /Fo:out\t41 /Fe:out\TestCam41.dll /link /DEF:cam\Cam.def mfplat.lib mfuuid.lib mfsensorgroup.lib ole32.lib strmiids.lib ksuser.lib || exit /b 1
cl /nologo /LD /O2 /MT /W3 /EHsc /DUNICODE /DNTDDI_VERSION=0x0A00000C /D_WIN32_WINNT=0x0A00 /DCAMERA=0x42 /DMEMORY=L\"Global\\DeskFlipTest42\" cam\Cam.cpp /Fo:out\t42 /Fe:out\TestCam42.dll /link /DEF:cam\Cam.def mfplat.lib mfuuid.lib mfsensorgroup.lib ole32.lib strmiids.lib ksuser.lib || exit /b 1
