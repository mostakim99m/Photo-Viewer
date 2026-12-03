@echo off
setlocal
cd /d "%~dp0"
title Photo Viewer - Build

echo.
echo  ===============================
echo    Photo Viewer - Build
echo  ===============================
echo.

rem --- 1. Check that the .NET 10 SDK is installed ---------------------------
where dotnet >nul 2>nul
if errorlevel 1 goto :nosdk
dotnet --list-sdks | findstr /r /b "1[0-9]\." >nul
if errorlevel 1 goto :nosdk

rem --- 2. Pick the CPU type of this PC ---------------------------------------
set "RID=win-x64"
set "PLAT=x64"
if /i "%PROCESSOR_ARCHITECTURE%"=="ARM64" (
    set "RID=win-arm64"
    set "PLAT=ARM64"
)

set "APPNAME=Photo Viewer"
set "PROJ=PhotoViewer\PhotoViewer.csproj"
set "PROJDIR=PhotoViewer"
set "OUT=publish"
set "EXE=PhotoViewer.exe"

rem --- 3. Choose the output style --------------------------------------------
echo.
echo  How should %APPNAME% be built?
echo.
echo    1 = Single exe file   one file, about 80-100 MB; first start is a bit slower
echo    2 = Folder            exe + many runtime files; fastest start
echo.
choice /c 12 /n /m " Press 1 or 2: "
set "EXTRA="
if errorlevel 2 goto :build
set "EXTRA=-p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:IncludeAllContentForSelfExtract=true"

:build
echo.
echo  Building %APPNAME% for %PLAT% (first build downloads packages, may take a few minutes)...
echo.
if exist "%OUT%" rmdir /s /q "%OUT%"
if exist "%PROJDIR%\obj" rmdir /s /q "%PROJDIR%\obj"
if exist "%PROJDIR%\bin" rmdir /s /q "%PROJDIR%\bin"

dotnet publish "%PROJ%" -c Release -r %RID% -p:Platform=%PLAT% -p:DebugType=none %EXTRA% -o "%OUT%" --nologo
if errorlevel 1 goto :failed
if not exist "%OUT%\%EXE%" goto :failed

rem Safety net: remove leftover non-English language folders (only .mui translation files)
for /d %%d in ("%OUT%\*-*") do (
    if /i not "%%~nxd"=="en-us" if exist "%%~d\*.mui" rmdir /s /q "%%~d"
)

echo.
echo  [OK] Build finished.
echo       App: %~dp0%OUT%\%EXE%
echo.
echo  Tip: run register-open-with.bat once to add it to "Open with",
echo       or make an installer with build-setup.bat.
echo.
choice /c YN /m " Start %APPNAME% now"
if errorlevel 2 goto :end
start "" "%~dp0%OUT%\%EXE%"
goto :end

:nosdk
echo  [X] .NET 10 SDK not found.
echo.
echo      Install it from:  https://dotnet.microsoft.com/download/dotnet/10.0
echo      (choose "SDK", Windows x64), then run build.bat again.
echo.
pause
exit /b 1

:failed
echo.
echo  [X] Build failed. Scroll up to see the first error message.
echo.
pause
exit /b 1

:end
endlocal
