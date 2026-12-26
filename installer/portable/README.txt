Photo Viewer - portable version

  - Put this PhotoViewer folder where it will stay, e.g. E:\PhotoViewer
  - Run PhotoViewer.exe
  - To open photos with it from Explorer, run register-open-with.bat once
    (run it again if you move the folder). Then right-click a photo >
    Open with > Choose another app > Photo Viewer > Always.

Settings are stored in %LocalAppData%\PhotoViewer, the same place the installed
version uses. Runs on Windows 10 / 11 with nothing else to install (it uses the
.NET Framework 4.8 that is part of Windows).

HEIC, WebP, AVIF and RAW photos open when their free Windows extensions are
installed from the Microsoft Store (HEIF/HEVC, WebP, AV1, Raw Image Extension).

Windows SmartScreen may warn because the app is not code-signed: More info > Run anyway.
Developed by Md Mostakim Alam
