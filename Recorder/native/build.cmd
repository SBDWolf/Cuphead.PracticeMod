@echo off
setlocal
cd /d "%~dp0"
for /f "usebackq tokens=*" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VS=%%i"
if not defined VS exit /b 1
if not exist ..\..\obj\capture mkdir ..\..\obj\capture
call :build 32 || exit /b 1
call :build 64 || exit /b 1
exit /b 0

:build
setlocal
call "%VS%\VC\Auxiliary\Build\vcvars%1.bat" || exit /b 1
set "OUT=..\..\obj\capture"
set "FLAGS=/nologo /std:c11 /experimental:c11atomics /O2 /MT /W3 /Brepro"
cl %FLAGS% /LD d3d.c /Fo%OUT%\capture%1.obj /Fe:capture%1.dll /link /IMPLIB:%OUT%\capture%1.lib /Brepro || exit /b 1
cl %FLAGS% benchmark.c d3d11.lib /Fo%OUT%\benchmark%1.obj /Fe:%OUT%\benchmark%1.exe /link /IMPLIB:%OUT%\benchmark%1.lib /Brepro || exit /b 1
exit /b 0
