Photo Viewer - portable version

  - Put this PhotoViewer folder where it will stay, e.g. E:\PhotoViewer
  - Run PhotoViewer.exe
  - To open photos with it from Explorer, run register-open-with.bat once
    (run it again if you move the folder). Then right-click a photo >
    Open with > Choose another app > Photo Viewer > Always.

Settings are stored in %LocalAppData%\PhotoViewer, the same place the installed
version uses. Runs on Windows 10 (1809+) / 11 x64.

Needs two free Microsoft runtimes (the installer version adds them by itself):
  - .NET 10 Desktop Runtime (x64): https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe
  - Windows App Runtime 1.8 (x64): https://aka.ms/windowsappsdk/1.8/latest/windowsappruntimeinstall-x64.exe
If one is missing, Photo Viewer tells you when it starts.

Windows SmartScreen may warn because the app is not code-signed: More info > Run anyway.
Developed by Md Mostakim Alam
