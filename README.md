# Photo Viewer

A fast, modern photo viewer for Windows with a gallery, editor, slideshow and photo details. Built with WinUI 3.

<p align="center"><img src="docs/screenshot.png" alt="Photo Viewer" width="760"></p>

## Features

- Smooth zoom and pan, filmstrip, rotate and full-screen viewing.
- Gallery of your folders grouped by month, with favourites, search and sort.
- Editor: crop, rotate, adjustments and filters, with undo; keeps photo metadata.
- Slideshow and an info panel with camera details, histogram and location.
- Wide format support, including HEIC, WebP, AVIF and RAW (DNG).
- Optional features can be turned off for a minimal, very fast viewer.

## Download

Get the latest version from **[Releases](https://github.com/mostakim99m/Photo-Viewer/releases/latest)**:

| File | Description |
|---|---|
| `PhotoViewerSetup-x.y.z.exe` | Installer — current user or all users; adds the runtimes below if they are missing |
| `PhotoViewer-Portable-x.y.z.zip` | Portable — unzip and run `PhotoViewer.exe`; `register-open-with.bat` adds it to *Open with* |

Requires Windows 10 (1809+) or 11, x64, with the free [.NET 10 Desktop Runtime](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe) and [Windows App Runtime 1.8](https://aka.ms/windowsappsdk/1.8/latest/windowsappruntimeinstall-x64.exe).

> Windows SmartScreen may warn on first run because the app is not code-signed: choose **More info › Run anyway**.

## Getting started

1. Install Photo Viewer (just for you, or for all users).
2. Right-click a photo › **Open with › Photo Viewer › Always** to make it the default.

## Building

Run **Actions › Build Windows › Run workflow** (version from `PhotoViewer/PhotoViewer.csproj`). To build locally, install the .NET SDK and run `build.bat` or `build-setup.bat`.

You can also upload a `.zip` of the updated source to the repo root (**Add file › Upload files**): it is unpacked into the repo, built and released automatically. Bump the version first.

---

Developed by **Mostakim Alam**
