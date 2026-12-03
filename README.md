# Photo Viewer

A fast, modern photo viewer for Windows with a gallery, a simple editor, a slideshow and a photo info panel. Built with WinUI 3.

**Download:** https://github.com/mostakim99m/Photo-Viewer/releases

## Features

- **Viewer:** zoom with Ctrl + mouse wheel and drag to pan, Fit ↔ 100% on double-click, filmstrip of the folder, rotate, fullscreen. Photos are turned upright automatically from their EXIF data. Delete sends photos to the Recycle Bin.
- **Gallery:** All photos, Favorites and your folders (Pictures, Screenshots and Downloads are added on first start), grouped by month, with search and sorting.
- **Editor:** crop with aspect ratios, rotate and flip, brightness / contrast / saturation / warmth, filters (Vivid, Mono, Warm, Cool, Fade), undo / redo. Saves at full resolution and keeps the date, camera and GPS data. The original goes to the Recycle Bin as a backup, or use *Save a copy*.
- **Slideshow:** fullscreen with fade, 3 / 5 / 10 / 20 s, shuffle and repeat.
- **Info panel:** date taken, camera and lens, exposure, histogram, size and location with an *Open in map* link.
- **Formats:** JPEG, PNG, BMP, GIF, TIFF, WebP, HEIC / HEIF, AVIF, ICO, JXR, DNG and more.
- **Light mode:** switch off the gallery, editor, slideshow, info panel or favourites in Settings for a plain, very fast viewer.
- Keyboard shortcuts for everything; remembers window size and position.

## How to use

1. Download **PhotoViewerSetup-x.y.z.exe** from Releases and run it. Install *just for me* (no admin rights) or for all users.
   Windows SmartScreen may warn because the app is not code-signed: **More info › Run anyway**.
2. To make it your default: right-click a photo › **Open with › Choose another app › Photo Viewer › Always**, or pick it in **Settings › Apps › Default apps**.

**Portable:** unzip **PhotoViewer-Portable-x.y.z.zip** anywhere, e.g. `E:\`, and run `E:\PhotoViewer\PhotoViewer.exe`. Run `register-open-with.bat` once to add it to *Open with*. Settings stay in `%LocalAppData%\PhotoViewer`, so the installed and portable versions share them.

Runs on Windows 10 (1809 or newer) and Windows 11, x64, without installing anything else.

A full guide with every feature and keyboard shortcut (in Bengali) is in [GUIDE.md](GUIDE.md).

## Building

- **On GitHub:** Actions › **Build Windows** › **Run workflow**. The Setup .exe and portable zip appear under the run's Artifacts and, with *Publish a Release* ticked, as a Release. Pushing a tag like `v1.2.1` does the same.
  The version comes from `<Version>` in `PhotoViewer/PhotoViewer.csproj`.
- **On your PC:** install the .NET 10 SDK, then double-click `build.bat` (app in `publish\`) or `build-setup.bat` (installer in `dist\`, uses Inno Setup).

Built with C# / .NET 8, WinUI 3 and the Windows App SDK 1.8 (unpackaged, self-contained).

## Privacy

- Photo Viewer works only with the files on your PC. Nothing is uploaded and there is no account.
- *Open in map* opens the photo's GPS location in your browser only when you click it.

## বাংলায় সংক্ষেপে

Windows-এর জন্য দ্রুত, আধুনিক ফটো ভিউয়ার: গ্যালারি, এডিটর (ক্রপ, রঙ, ফিল্টার), স্লাইডশো আর ছবির তথ্য সহ। যে ফিচার লাগে না, Settings থেকে বন্ধ করে একদম হালকা ভিউয়ার বানানো যায়। Releases থেকে Setup .exe নামিয়ে ইনস্টল করুন, অথবা পোর্টেবল zip extract করে চালান। বিস্তারিত বাংলা গাইড: [GUIDE.md](GUIDE.md)।

---

Made by **Mostakim Alam**
