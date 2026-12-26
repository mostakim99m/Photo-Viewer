# Photo Viewer

A fast photo viewer for Windows with a gallery, editor, slideshow and photo details. Built on the .NET Framework 4.8 that is part of Windows, so it opens instantly and needs nothing else installed.

<p align="center"><img src="docs/screenshot.png" alt="Photo Viewer" width="760"></p>

## Features

- Smooth zoom and pan, filmstrip, rotate and full-screen viewing.
- Gallery of your folders grouped by month, with favourites, search and sort.
- Editor: crop, rotate, adjustments and filters, with undo; keeps photo metadata.
- Slideshow and an info panel with camera details, histogram and location.
- Opens JPEG, PNG, GIF, BMP, TIFF and ICO, and HEIC, WebP, AVIF and RAW through Windows' own image extensions.
- Optional features can be turned off for a minimal, very fast viewer.

## Download

Get the latest version from **[Releases](https://github.com/mostakim99m/Photo-Viewer/releases/latest)**:

| File | Description |
|---|---|
| `PhotoViewerSetup-x.y.exe` | Installer — just for you, or for all users |
| `PhotoViewer-Portable-x.y.zip` | Portable — unzip and run `PhotoViewer.exe`; `register-open-with.bat` adds it to *Open with* |

Runs on Windows 10 and 11 with nothing else to install. For HEIC, WebP, AVIF or RAW photos, add the free HEIF/HEVC, WebP, AV1 or Raw Image extensions from the Microsoft Store.

> Windows SmartScreen may warn on first run because the app is not code-signed: choose **More info › Run anyway**.

## Getting started

1. Install Photo Viewer (just for you, or for all users).
2. Right-click a photo › **Open with › Photo Viewer › Always** to make it the default.

## Building

Run **Actions › Build Windows › Run workflow** (version from the `VERSION` file). To build locally, run `build.bat`: it uses the C# compiler that ships with Windows, so no SDK is needed, and writes `out\PhotoViewer.exe`.

You can also upload a `.zip` of the updated source to the repo root (**Add file › Upload files**): it is unpacked into the repo, built and released automatically. Bump the version first.

---

Developed by **Mostakim Alam**
