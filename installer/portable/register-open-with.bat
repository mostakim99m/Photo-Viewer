@echo off
setlocal
cd /d "%~dp0"
title Photo Viewer - Add to "Open with"

rem Portable version: registers PhotoViewer.exe from THIS folder (the installer does this itself).
set "EXE=%~dp0PhotoViewer.exe"
set "NAME=PhotoViewer.exe"
set "FRIENDLY=Photo Viewer"

if not exist "%EXE%" (
    echo  [X] PhotoViewer.exe not found next to this file.
    pause
    exit /b 1
)

rem Current user only - no admin rights needed.
set "KEY=HKCU\Software\Classes\Applications\%NAME%"
reg add "%KEY%" /v FriendlyAppName /d "%FRIENDLY%" /f >nul
reg add "%KEY%\shell\open\command" /ve /d "\"%EXE%\" \"%%1\"" /f >nul

for %%e in (.jpg .jpeg .jpe .jfif .png .bmp .gif .tif .tiff .webp .heic .heif .avif .ico .jxr .dng) do (
    reg add "%KEY%\SupportedTypes" /v %%e /d "" /f >nul
    reg add "HKCU\Software\Classes\%%e\OpenWithList\%NAME%" /f >nul
)

echo.
echo  [OK] %FRIENDLY% was added to "Open with".
echo.
echo  To make it the default: right-click any photo ^> Open with ^> Choose another app
echo  ^> %FRIENDLY% ^> "Always".
echo.
pause
endlocal
