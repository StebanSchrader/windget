@echo off
rem Compile WindgetMenu.dll. Utile seulement si WindgetMenu.cpp change.
cd /d "%~dp0"
for /f "usebackq delims=" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -latest -property installationPath`) do set VS=%%i
call "%VS%\VC\Auxiliary\Build\vcvars64.bat" >nul
cl /nologo /utf-8 /std:c++17 /EHsc /O1 /MT /LD /DUNICODE WindgetMenu.cpp /link /DEF:WindgetMenu.def /OUT:WindgetMenu.dll
del /q WindgetMenu.obj WindgetMenu.lib WindgetMenu.exp 2>nul
