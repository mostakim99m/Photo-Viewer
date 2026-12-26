@echo off
rem Builds out\PhotoViewer.exe with the C# compiler that ships with Windows (.NET Framework 4.8): no SDK needed.
setlocal
cd /d "%~dp0"
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\csc.exe" set "FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
set /p VER=<VERSION
if not exist out mkdir out
> out\Version.cs echo [assembly: System.Reflection.AssemblyVersion("%VER%.0.0")] [assembly: System.Reflection.AssemblyFileVersion("%VER%.0.0")]
"%FW%\csc.exe" /nologo /target:winexe /optimize+ /out:out\PhotoViewer.exe /win32icon:PhotoViewer\Assets\AppIcon.ico /win32manifest:PhotoViewer\app.manifest ^
  /lib:"%FW%\WPF" /r:PresentationCore.dll /r:PresentationFramework.dll /r:WindowsBase.dll /r:System.Xaml.dll ^
  /r:System.dll /r:System.Core.dll /r:System.Xml.dll /r:System.Web.Extensions.dll /r:Microsoft.VisualBasic.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
  PhotoViewer\*.cs out\Version.cs
if errorlevel 1 (del out\Version.cs & exit /b 1)
del out\Version.cs
copy /y PhotoViewer\PhotoViewer.exe.config out\ >nul
echo Built out\PhotoViewer.exe %VER%
