@echo off
setlocal
if "%~1"=="" exit /b 1
if not defined VSINSTALLDIR for /f "usebackq tokens=*" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSINSTALLDIR=%%i\"
if not defined VSINSTALLDIR (
    echo Install Visual Studio Build Tools with Desktop development with C++ and the Windows SDK.
    exit /b 1
)
call "%VSINSTALLDIR%Common7\Tools\VsDevCmd.bat" -arch=x64 -host_arch=x64 -no_logo
if errorlevel 1 exit /b 1
if not exist "%~1" mkdir "%~1"
if not exist "%~1" exit /b 1
cl.exe /nologo /std:c++20 /EHsc /O2 /MT /W4 /LD /utf-8 /permissive- /GS /sdl /guard:cf /Fo"%~1\DeckPdf.obj" "%~dp0..\DeckPdf.cpp" /link /DYNAMICBASE /HIGHENTROPYVA /NXCOMPAT /GUARD:CF /CETCOMPAT /out:"%~1\DeckPdf.dll" /implib:"%~1\DeckPdf.lib" d3d11.lib windowsapp.lib windows.data.pdf.lib shcore.lib
exit /b %errorlevel%
