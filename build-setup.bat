@echo off
setlocal
cd /d "%~dp0"
title Photo Viewer - Build installer

echo.
echo  =======================================
echo    Photo Viewer - Build the installer
echo  =======================================
echo.

rem --- 1. .NET SDK ------------------------------------------------------------
where dotnet >nul 2>nul
if errorlevel 1 goto :nosdk
dotnet --list-sdks | findstr /r /b "1[0-9]\." >nul
if errorlevel 1 goto :nosdk

set "APPNAME=Photo Viewer"
set "PROJ=PhotoViewer\PhotoViewer.csproj"
set "PROJDIR=PhotoViewer"
set "OUT=publish"
set "EXE=PhotoViewer.exe"
set "SETUP=PhotoViewerSetup"

rem --- 2. Inno Setup (free) - install it with winget if it is missing ----------
set "TRIED="
:findiscc
set "ISCC="
for %%p in ("%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" "%ProgramFiles%\Inno Setup 6\ISCC.exe" "%LocalAppData%\Programs\Inno Setup 6\ISCC.exe" "%ProgramFiles%\Inno Setup 7\ISCC.exe" "%LocalAppData%\Programs\Inno Setup 7\ISCC.exe") do if not defined ISCC if exist "%%~p" set "ISCC=%%~p"
if not defined ISCC for /f "delims=" %%i in ('where ISCC.exe 2^>nul') do if not defined ISCC set "ISCC=%%i"
if defined ISCC goto :haveiscc
if defined TRIED goto :noinno

echo  Making the installer needs Inno Setup 6. It is free.
echo.
choice /c YN /m " Install Inno Setup now with winget"
if errorlevel 2 goto :noinno
set "TRIED=1"
winget install --id JRSoftware.InnoSetup -e -s winget --accept-package-agreements --accept-source-agreements
goto :findiscc

:haveiscc
echo  Inno Setup: %ISCC%

rem --- 3. Version from the project file --------------------------------------
set "VER=1.0.0"
for /f "tokens=3 delims=<>" %%v in ('findstr /c:"<Version>" "%PROJ%"') do set "VER=%%v"
echo  Version:    %VER%
echo.

rem --- 4. Build the app (folder, x64) ----------------------------------------
echo  Building %APPNAME%...
if exist "%OUT%" rmdir /s /q "%OUT%"
if exist "%PROJDIR%\obj" rmdir /s /q "%PROJDIR%\obj"
if exist "%PROJDIR%\bin" rmdir /s /q "%PROJDIR%\bin"
dotnet publish "%PROJ%" -c Release -r win-x64 -p:Platform=x64 -p:DebugType=none -o "%OUT%" --nologo
if errorlevel 1 goto :failed
if not exist "%OUT%\%EXE%" goto :failed

rem --- 5. Make the installer --------------------------------------------------
echo.
echo  Making the installer...
"%ISCC%" /Qp /DAppVersion=%VER% "installer\PhotoViewer.iss"
if errorlevel 1 goto :failed
if not exist "dist\%SETUP%-%VER%.exe" goto :failed

echo.
echo  [OK] Installer ready:
echo       %~dp0dist\%SETUP%-%VER%.exe
echo.
start "" explorer "%~dp0dist"
goto :end

:nosdk
echo  [X] .NET 10 SDK not found.
echo      Install it from https://dotnet.microsoft.com/download/dotnet/10.0 and run this again.
echo.
pause
exit /b 1

:noinno
echo.
echo  [X] Inno Setup was not found.
echo      Install Inno Setup 6 from https://jrsoftware.org/isdl.php and run this again.
echo.
pause
exit /b 1

:failed
echo.
echo  [X] Something went wrong. Scroll up to see the first error message.
echo.
pause
exit /b 1

:end
pause
endlocal
