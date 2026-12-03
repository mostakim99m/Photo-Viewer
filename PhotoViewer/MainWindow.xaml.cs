using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace PhotoViewer;

public sealed partial class MainWindow : Window
{
    private static readonly float[] ZoomLevels =
        { 0.02f, 0.05f, 0.1f, 0.125f, 0.25f, 0.33f, 0.5f, 0.67f, 0.75f, 1f, 1.25f, 1.5f, 2f, 3f, 4f, 6f, 8f, 12f, 16f, 24f, 32f };

    private readonly ObservableCollection<PhotoItem> _photos = new();
    private readonly string? _startupFile;

    private int _index = -1;
    private int _loadVersion;
    private BitmapRotation _rotation = BitmapRotation.None;
    private bool _fitMode = true;
    private float _fitZoom = 1f;
    private bool _suppressSelection;
    private bool _isFullScreen;
    private bool _dialogOpen;
    private bool _overlayVisible;
    private Windows.Foundation.Point? _lastPointer;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _hideControlsTimer;
    private double _imgW, _imgH; // real image size in DIPs (1 DIP = 1 screen pixel at 100% zoom)

    // ScrollViewer can't zoom below 0.1. For huge photos the Image element is drawn smaller
    // by _base, so: real zoom = Scroller.ZoomFactor * _base.
    private const double MinScrollerZoom = 0.1;
    private double _base = 1.0;

    private MousePanner? _panner;
    private SoftwareBitmap? _currentBitmap;
    private SoftwareBitmapSource? _currentSource;

    public MainWindow(string? startupFile)
    {
        InitializeComponent();
        _startupFile = startupFile;

        // Custom dark title bar, like design A
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        var tb = AppWindow.TitleBar;
        tb.ButtonBackgroundColor = Colors.Transparent;
        tb.ButtonInactiveBackgroundColor = Colors.Transparent;
        tb.ButtonForegroundColor = Colors.White;
        tb.ButtonInactiveForegroundColor = ColorHelper.FromArgb(255, 0x9A, 0x9A, 0x9A);
        tb.ButtonHoverBackgroundColor = ColorHelper.FromArgb(255, 0x33, 0x33, 0x33);
        tb.ButtonHoverForegroundColor = Colors.White;
        tb.ButtonPressedBackgroundColor = ColorHelper.FromArgb(255, 0x2A, 0x2A, 0x2A);
        tb.ButtonPressedForegroundColor = Colors.White;

        SetAppIcon();
        PlaceWindow();
        AppWindow.Changed += AppWindow_Changed;
        AppWindow.Closing += (_, _) => SaveWindowPlacement();

        // handledEventsToo: the ScrollViewer may mark pointer events as handled
        Root.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(Root_PointerMoved), true);
        Scroller.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(Scroller_PointerWheelChanged), true);
        _panner = new MousePanner(Scroller, PhotoArea); // drag a zoomed-in photo with the mouse

        Filmstrip.ItemsSource = _photos;
        InitGallery();
        ApplyViewerLayout();
        NavFavorites.Visibility = _settings.EnableFavorites ? Visibility.Visible : Visibility.Collapsed;
        RegisterShortcuts();
        UpdateUi();

        Root.Loaded += Root_Loaded;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private RectInt32? _normalBounds; // last size/position while not maximized or full screen

    /// <summary>Restores the last window position, or uses 1280×820 (at 100 % scaling),
    /// never larger than 90 % of the screen area above the taskbar, centred.</summary>
    private void PlaceWindow()
    {
        if (TryRestoreWindow()) return;
        try
        {
            double scale = GetDpiForWindow(WindowNative.GetWindowHandle(this)) / 96.0;
            if (scale <= 0) scale = 1;
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;

            int w = (int)Math.Min(1280 * scale, area.Width * 0.9);
            int h = (int)Math.Min(820 * scale, area.Height * 0.9);
            int x = area.X + (area.Width - w) / 2;
            int y = area.Y + (area.Height - h) / 2;
            AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
            _normalBounds = new RectInt32(x, y, w, h);
        }
        catch
        {
            AppWindow.Resize(new SizeInt32(1100, 700));
        }
    }

    private bool TryRestoreWindow()
    {
        try
        {
            var saved = _settings.Window;
            if (saved == null || saved.Width < 400 || saved.Height < 300) return false;

            var rect = new RectInt32(saved.X, saved.Y, saved.Width, saved.Height);
            var display = DisplayArea.GetFromRect(rect, DisplayAreaFallback.None);
            if (display == null) return false; // that monitor is gone

            // Keep it inside the screen area above the taskbar.
            var area = display.WorkArea;
            int w = Math.Min(rect.Width, area.Width);
            int h = Math.Min(rect.Height, area.Height);
            int x = Math.Clamp(rect.X, area.X, area.X + area.Width - w);
            int y = Math.Clamp(rect.Y, area.Y, area.Y + area.Height - h);
            AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
            _normalBounds = new RectInt32(x, y, w, h);

            if (saved.Maximized && AppWindow.Presenter is OverlappedPresenter op) op.Maximize();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void AppWindow_Changed(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!(args.DidPositionChange || args.DidSizeChange) || _isFullScreen) return;
        if (sender.Presenter is OverlappedPresenter op && op.State == OverlappedPresenterState.Restored)
            _normalBounds = new RectInt32(sender.Position.X, sender.Position.Y, sender.Size.Width, sender.Size.Height);
    }

    private void SaveWindowPlacement()
    {
        try
        {
            bool maximized = !_isFullScreen && AppWindow.Presenter is OverlappedPresenter op
                             && op.State == OverlappedPresenterState.Maximized;
            if (_normalBounds is { } b)
            {
                _settings.Window = new WindowPlacement
                {
                    X = b.X, Y = b.Y, Width = b.Width, Height = b.Height, Maximized = maximized,
                };
                SettingsStore.Save(_settings);
            }
        }
        catch
        {
            // never block closing
        }
    }

    /// <summary>Icon for the taskbar, Alt+Tab and the window.</summary>
    private void SetAppIcon()
    {
        try
        {
            string icon = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (File.Exists(icon)) AppWindow.SetIcon(icon);
        }
        catch
        {
            // Not critical: Windows shows a default icon.
        }
    }

    private void Root_Loaded(object sender, RoutedEventArgs e)
    {
        Root.Loaded -= Root_Loaded;
        RunSafe(StartAsync);
    }

    private async Task StartAsync()
    {
        if (!string.IsNullOrWhiteSpace(_startupFile) && File.Exists(_startupFile))
            await OpenPathAsync(_startupFile);          // double-clicked a photo: straight to the viewer
        else if (!string.IsNullOrWhiteSpace(_startupFile) && Directory.Exists(_startupFile))
            await OpenFolderAsync(_startupFile);
        else
            ShowGallery();                              // normal start: the gallery
    }

    // ───────────────────────── Opening ─────────────────────────

    private async Task OpenPathAsync(string path)
    {
        path = System.IO.Path.GetFullPath(path);
        string? dir = System.IO.Path.GetDirectoryName(path);

        List<string> files;
        try
        {
            files = dir == null ? new List<string>() : ListImages(dir);
        }
        catch
        {
            files = new List<string>();
        }

        int idx = files.FindIndex(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
        if (idx < 0)
        {
            files.Insert(0, path);
            idx = 0;
        }

        SetPhotos(files.Select(f => new PhotoItem(f)));
        ShowViewer();
        await ShowAsync(idx);
    }

    private async Task OpenFolderAsync(string dir)
    {
        List<string> files;
        try { files = ListImages(dir); }
        catch (Exception ex) { await ShowMessageAsync("Couldn't open folder", ex.Message); return; }

        if (files.Count == 0)
        {
            await ShowMessageAsync("No photos here", "This folder doesn't contain any supported images.");
            return;
        }
        SetPhotos(files.Select(f => new PhotoItem(f)));
        ShowViewer();
        await ShowAsync(0);
    }

    private static List<string> ListImages(string dir) =>
        Directory.EnumerateFiles(dir)
                 .Where(ImageFormats.IsSupported)
                 .OrderBy(f => System.IO.Path.GetFileName(f), NaturalComparer.Instance)
                 .ToList();

    private void SetPhotos(IEnumerable<PhotoItem> items)
    {
        _suppressSelection = true;
        _photos.Clear();
        foreach (var item in items) _photos.Add(item);
        _suppressSelection = false;
    }

    private async Task ShowAsync(int i, bool keepRotation = false)
    {
        if (i < 0 || i >= _photos.Count) return;

        _index = i;
        if (!keepRotation) _rotation = BitmapRotation.None;
        var item = _photos[i];
        int version = ++_loadVersion;

        _suppressSelection = true;
        Filmstrip.SelectedIndex = i;
        _suppressSelection = false;
        Filmstrip.ScrollIntoView(item);

        FileNameText.Text = item.Name;
        TitleText.Text = $"Photos — {item.Name}";
        Title = $"{item.Name} - Photos";
        ErrorText.Visibility = Visibility.Collapsed;
        UpdateUi();
        UpdateFavoriteIcon();
        LoadingRing.IsActive = !_slideshow; // the slideshow keeps the old photo up instead of a spinner

        try
        {
            var file = await StorageFile.GetFileFromPathAsync(item.Path);

            // The slideshow may already have decoded this photo in the background.
            SoftwareBitmap bitmap = TakePreloaded(item.Path, _rotation)
                                    ?? await DecodeAsync(file, _rotation);

            if (version != _loadVersion) { bitmap.Dispose(); return; }

            var source = new SoftwareBitmapSource();
            await source.SetBitmapAsync(bitmap);

            if (version != _loadVersion) { source.Dispose(); bitmap.Dispose(); return; }

            // Swap in the new image and free the previous one.
            MainImage.Source = source;
            _currentSource?.Dispose();
            _currentBitmap?.Dispose();
            _currentSource = source;
            _currentBitmap = bitmap;

            double scale = Root.XamlRoot?.RasterizationScale ?? 1.0;
            _imgW = bitmap.PixelWidth / scale;
            _imgH = bitmap.PixelHeight / scale;
            FitToWindow();
            if (_settings.DefaultZoom == "Actual" && !_slideshow && _fitZoom * _base < 0.999)
                ZoomAt(1.0); // setting: open big photos at 100 %

            // File details for the header and status bar
            var basic = await file.GetBasicPropertiesAsync();
            var imageProps = await file.Properties.GetImagePropertiesAsync();
            if (version != _loadVersion) return;

            DateTimeOffset when = imageProps.DateTaken.Year > 1900 ? imageProps.DateTaken : file.DateCreated;
            FileDateText.Text = when.ToLocalTime().ToString("dddd, d MMM yyyy · h:mm tt");
            string ext = System.IO.Path.GetExtension(item.Path).TrimStart('.').ToUpperInvariant();
            StatusRight.Text = $"{bitmap.PixelWidth} × {bitmap.PixelHeight} · {FormatSize(basic.Size)} · {ext}";

            if (InfoPanel.Visibility == Visibility.Visible) RunSafe(() => LoadInfoAsync(item));
        }
        catch (Exception ex)
        {
            if (version != _loadVersion) return;
            MainImage.Source = null;
            _imgW = _imgH = 0;
            ZoomText.Text = "—";
            FileDateText.Text = string.Empty;
            StatusRight.Text = string.Empty;
            ErrorText.Text = $"Couldn't open this file.\n{ex.Message}";
            ErrorText.Visibility = Visibility.Visible;
        }
        finally
        {
            if (version == _loadVersion) LoadingRing.IsActive = false;
        }
    }

    /// <summary>Full-size, upright (EXIF orientation applied), sRGB, ready for SoftwareBitmapSource.</summary>
    private static async Task<SoftwareBitmap> DecodeAsync(StorageFile file, BitmapRotation rotation)
    {
        using var stream = await file.OpenReadAsync();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var transform = new BitmapTransform { Rotation = rotation };
        return await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            transform,
            ExifOrientationMode.RespectExifOrientation,
            ColorManagementMode.ColorManageToSRgb);
    }

    private void ClearViewer()
    {
        _index = -1;
        _loadVersion++;
        MainImage.Source = null;
        _currentSource?.Dispose();
        _currentBitmap?.Dispose();
        _currentSource = null;
        _currentBitmap = null;
        _imgW = _imgH = 0;
        _base = 1.0;
        DropPreloaded();
        Title = "Photos";
        ErrorText.Visibility = Visibility.Collapsed;
        LoadingRing.IsActive = false;
        UpdateUi();
    }

    private void UpdateUi()
    {
        bool has = _index >= 0 && _index < _photos.Count;

        ZoomOutButton.IsEnabled = has;
        ZoomInButton.IsEnabled = has;
        FitButton.IsEnabled = has;
        RotateButton.IsEnabled = has;
        DeleteButton.IsEnabled = has;
        OpenLocationButton.IsEnabled = has;
        FullScreenButton.IsEnabled = has;
        FavoriteButton.IsEnabled = has;
        InfoButton.IsEnabled = has;
        SlideshowButton.IsEnabled = has && _photos.Count > 1;
        EditButton.IsEnabled = has;

        // Features switched off in Settings › Features
        SlideshowButton.Visibility = _settings.EnableSlideshow ? Visibility.Visible : Visibility.Collapsed;
        InfoButton.Visibility = _settings.EnableInfoPanel ? Visibility.Visible : Visibility.Collapsed;
        FavoriteButton.Visibility = _settings.EnableFavorites ? Visibility.Visible : Visibility.Collapsed;
        EditButton.Visibility = _settings.EnableEditor ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = _settings.EnableGallery ? Visibility.Visible : Visibility.Collapsed;
        UpdateInfoPanelVisibility();

        EmptyState.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        bool navAllowed = !_isFullScreen || _overlayVisible;
        PrevButton.Visibility = has && navAllowed && _index > 0 ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Visibility = has && navAllowed && _index < _photos.Count - 1 ? Visibility.Visible : Visibility.Collapsed;
        BottomBar.Visibility = has && !_isFullScreen ? Visibility.Visible : Visibility.Collapsed;
        Filmstrip.Visibility = _settings.ShowFilmstrip ? Visibility.Visible : Visibility.Collapsed;

        if (has)
        {
            string folder = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(_photos[_index].Path) ?? string.Empty);
            StatusLeft.Text = $"{_index + 1} of {_photos.Count} · {folder}";
        }
        else
        {
            FileNameText.Text = "Photos";
            TitleText.Text = "Photos";
            FileDateText.Text = string.Empty;
            ZoomText.Text = "—";
            StatusLeft.Text = string.Empty;
            StatusRight.Text = string.Empty;
        }
    }

    private static string FormatSize(ulong bytes)
    {
        if (bytes >= 1024UL * 1024) return $"{bytes / (1024.0 * 1024):0.0} MB";
        if (bytes >= 1024) return $"{bytes / 1024.0:0} KB";
        return $"{bytes} B";
    }

    // ───────────────────────── Zoom ─────────────────────────

    private double RealZoom => Scroller.ZoomFactor * _base;

    private string ZoomLabel(double realZoom) => $"{Math.Round(realZoom * 100)}%";

    private void FitToWindow()
    {
        if (_imgW <= 0 || _imgH <= 0) return;
        double vw = Scroller.ActualWidth, vh = Scroller.ActualHeight;
        if (vw < 1 || vh < 1) return;

        // Shrink big photos to fit; never enlarge small ones past 100 %.
        double fit = Math.Min(1.0, Math.Min((vw - 24) / _imgW, (vh - 24) / _imgH));
        if (fit <= 0) return;

        // Below the ScrollViewer's 0.1 limit, draw the Image element smaller instead.
        _base = fit < MinScrollerZoom ? fit / MinScrollerZoom : 1.0;
        MainImage.Width = _imgW * _base;
        MainImage.Height = _imgH * _base;
        Scroller.UpdateLayout();

        float z = (float)Math.Clamp(fit / _base, Scroller.MinZoomFactor, Scroller.MaxZoomFactor);
        _fitMode = true;
        _fitZoom = z;
        Scroller.ChangeView(0, 0, z, true);
        ZoomText.Text = ZoomLabel(z * _base);
    }

    /// <summary>
    /// Zooms to the real zoom <paramref name="realZoom"/> (1 = 100 %), keeping the given point
    /// (in real image DIPs) or the view centre in the middle.
    /// </summary>
    private void ZoomAt(double realZoom, double? imageX = null, double? imageY = null)
    {
        if (_imgW <= 0) return;
        float z = (float)Math.Clamp(realZoom / _base, Scroller.MinZoomFactor, Scroller.MaxZoomFactor);

        double dW = _imgW * _base, dH = _imgH * _base; // drawn size of the Image element
        double vw = Scroller.ViewportWidth, vh = Scroller.ViewportHeight, cur = Scroller.ZoomFactor;
        double cx = imageX.HasValue ? imageX.Value * _base : (dW * cur <= vw ? dW / 2 : (Scroller.HorizontalOffset + vw / 2) / cur);
        double cy = imageY.HasValue ? imageY.Value * _base : (dH * cur <= vh ? dH / 2 : (Scroller.VerticalOffset + vh / 2) / cur);

        _fitMode = false;
        Scroller.ChangeView(Math.Max(0, cx * z - vw / 2), Math.Max(0, cy * z - vh / 2), z);
    }

    private void ZoomStep(int direction)
    {
        double cur = RealZoom;
        float next = direction > 0
            ? ZoomLevels.FirstOrDefault(l => l > cur * 1.01, ZoomLevels[^1])
            : ZoomLevels.LastOrDefault(l => l < cur * 0.99, ZoomLevels[0]);
        ZoomAt(next);
    }

    private void Scroller_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (_imgW <= 0) return;
        ZoomText.Text = ZoomLabel(RealZoom);
        if (!e.IsIntermediate && Math.Abs(Scroller.ZoomFactor - _fitZoom) > 0.0005f)
            _fitMode = false; // the user zoomed with Ctrl+wheel or pinch
    }

    private void Scroller_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_fitMode) FitToWindow();
    }

    private void Scroller_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (_imgW <= 0) return;
        if (_fitMode && _fitZoom * _base < 0.999)
        {
            var p = e.GetPosition(MainImage); // in drawn units
            ZoomAt(1.0, p.X / _base, p.Y / _base);
        }
        else
        {
            FitToWindow();
        }
    }

    // ───────────────────────── Commands ─────────────────────────

    private void Open_Click(object sender, RoutedEventArgs e) => RunSafe(PickFileAsync);

    private async Task PickFileAsync()
    {
        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.PicturesLibrary,
            ViewMode = PickerViewMode.Thumbnail,
        };
        foreach (var ext in ImageFormats.Extensions) picker.FileTypeFilter.Add(ext);
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));

        var file = await picker.PickSingleFileAsync();
        if (file != null) await OpenPathAsync(file.Path);
    }

    private void Prev_Click(object sender, RoutedEventArgs e) => RunSafe(() => GoAsync(-1));
    private void Next_Click(object sender, RoutedEventArgs e) => RunSafe(() => GoAsync(+1));

    private async Task GoAsync(int delta)
    {
        if (_index < 0) return;
        if (_slideshow)
        {
            await AdvanceSlideAsync(delta, manual: true);
            return;
        }
        int target = _index + delta;
        if (target >= 0 && target < _photos.Count) await ShowAsync(target);
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => ZoomStep(+1);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => ZoomStep(-1);
    private void Fit_Click(object sender, RoutedEventArgs e) => FitToWindow();

    private void Rotate_Click(object sender, RoutedEventArgs e) => RunSafe(RotateAsync);

    private async Task RotateAsync()
    {
        if (_index < 0) return;
        _rotation = _rotation switch
        {
            BitmapRotation.None => BitmapRotation.Clockwise90Degrees,
            BitmapRotation.Clockwise90Degrees => BitmapRotation.Clockwise180Degrees,
            BitmapRotation.Clockwise180Degrees => BitmapRotation.Clockwise270Degrees,
            _ => BitmapRotation.None,
        };
        await ShowAsync(_index, keepRotation: true); // view only; the file is not changed
    }

    private void Delete_Click(object sender, RoutedEventArgs e) => RunSafe(DeleteCurrentAsync);

    private async Task DeleteCurrentAsync()
    {
        if (_index < 0 || _dialogOpen) return;
        if (_slideshow) StopSlideshow();
        var item = _photos[_index];

        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Style = Application.Current.Resources["DefaultContentDialogStyle"] as Style,
            Title = "Delete this photo?",
            Content = $"\"{item.Name}\" will be moved to the Recycle Bin.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };

        if (_settings.ConfirmDelete)
        {
            _dialogOpen = true;
            var result = await dialog.ShowAsync();
            _dialogOpen = false;
            if (result != ContentDialogResult.Primary) return;
        }

        try
        {
            var file = await StorageFile.GetFileFromPathAsync(item.Path);
            await file.DeleteAsync(StorageDeleteOption.Default); // Default = Recycle Bin
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("Couldn't delete", ex.Message);
            return;
        }

        OnPhotoDeleted(item.Path);

        int i = _photos.IndexOf(item);
        if (i < 0) return;
        _suppressSelection = true;
        _photos.RemoveAt(i);
        _suppressSelection = false;

        if (_photos.Count == 0) ShowGallery();
        else await ShowAsync(Math.Min(i, _photos.Count - 1));
    }

    private void OpenLocation_Click(object sender, RoutedEventArgs e)
    {
        if (_index < 0) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_photos[_index].Path}\"") { UseShellExecute = true });
    }

    private void FullScreen_Click(object sender, RoutedEventArgs e) => SetFullScreen(!_isFullScreen);

    private void SetFullScreen(bool on)
    {
        if (on && _index < 0) return;
        _isFullScreen = on;
        AppWindow.SetPresenter(on ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Overlapped);

        var vis = on ? Visibility.Collapsed : Visibility.Visible;
        AppTitleBar.Visibility = vis;
        Toolbar.Visibility = vis;
        TitleRow.Height = new GridLength(on ? 0 : 40);
        Root.Background = on
            ? new Microsoft.UI.Xaml.Media.SolidColorBrush(Colors.Black)
            : (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["ViewerBackgroundBrush"];
        FullScreenIcon.Glyph = on ? "" : "";
        UpdateUi();

        _hideControlsTimer?.Stop();
        _overlayVisible = false;
        ExitFullScreenButton.Visibility = Visibility.Collapsed;
        UpdateUi();
    }

    // Full screen: the photo is never covered. The exit / previous / next buttons
    // appear only while the mouse is near the top or the left/right edge, and hide
    // again shortly after it leaves. Small "moves" are ignored, because WinUI also
    // reports pointer moves when the content under a still mouse changes.
    private const double EdgeZone = 120;

    private bool InOverlayZone(Windows.Foundation.Point p) =>
        p.Y < EdgeZone || p.X < EdgeZone || p.X > Root.ActualWidth - EdgeZone
        || (_slideshow && p.Y > Root.ActualHeight - 150); // slideshow controls at the bottom

    private void SetOverlayVisible(bool visible)
    {
        if (_overlayVisible == visible) return;
        _overlayVisible = visible;
        ExitFullScreenButton.Visibility = visible && _isFullScreen ? Visibility.Visible : Visibility.Collapsed;
        SlideshowBar.Visibility = visible && _slideshow ? Visibility.Visible : Visibility.Collapsed;
        UpdateUi();
    }

    private void Root_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(Root).Position;
        if (_lastPointer is { } last && Math.Abs(p.X - last.X) < 4 && Math.Abs(p.Y - last.Y) < 4) return;
        _lastPointer = p;
        OnPointerMovedForAutoHide();
        if (!_isFullScreen) return;

        if (InOverlayZone(p))
        {
            _hideControlsTimer?.Stop();
            SetOverlayVisible(true);
        }
        else if (_overlayVisible)
        {
            ScheduleOverlayHide(TimeSpan.FromSeconds(1.2));
        }
    }

    private void ScheduleOverlayHide(TimeSpan delay)
    {
        if (_hideControlsTimer == null)
        {
            _hideControlsTimer = DispatcherQueue.CreateTimer();
            _hideControlsTimer.IsRepeating = false;
            _hideControlsTimer.Tick += (_, _) =>
            {
                if (_lastPointer is { } lp && InOverlayZone(lp)) return;
                SetOverlayVisible(false);
            };
        }
        _hideControlsTimer.Interval = delay;
        _hideControlsTimer.Stop();
        _hideControlsTimer.Start();
    }

    private void ExitFullScreen_Click(object sender, RoutedEventArgs e)
    {
        if (_slideshow) StopSlideshow();
        else SetFullScreen(false);
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        if (_dialogOpen) return;
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Style = Application.Current.Resources["DefaultContentDialogStyle"] as Style,
            Title = title,
            Content = message,
            CloseButtonText = "OK",
        };
        _dialogOpen = true;
        await dialog.ShowAsync();
        _dialogOpen = false;
    }

    // ───────────────────────── Filmstrip ─────────────────────────

    private void Filmstrip_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection) return;
        int i = Filmstrip.SelectedIndex;
        if (i >= 0 && i != _index) RunSafe(() => ShowAsync(i));
    }

    private void Filmstrip_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        try { Thumbnails.Update(args); }
        catch (Exception ex) { CrashReporter.Log(ex, "Filmstrip thumbnail"); }
    }

    // ───────────────────────── Drag & drop ─────────────────────────

    private void Root_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "Open";
        }
    }

    private void Root_Drop(object sender, DragEventArgs e)
    {
        if (_editing || !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var data = e.DataView;
        RunSafe(() => DropAsync(data));
    }

    private async Task DropAsync(DataPackageView data)
    {
        var items = await data.GetStorageItemsAsync();

        var image = items.OfType<StorageFile>().FirstOrDefault(f => ImageFormats.IsSupported(f.Path));
        if (image != null) { await OpenPathAsync(image.Path); return; }

        var folder = items.OfType<StorageFolder>().FirstOrDefault();
        if (folder != null) await OpenFolderAsync(folder.Path);
    }

    // ───────────────────────── Safety ─────────────────────────

    /// <summary>
    /// Runs async work started from a UI event. In WinUI 3 an error escaping an "async void"
    /// handler closes the app at once (0xc000027b, no log), so every error is caught here,
    /// written to crash.log and shown, and the app keeps running.
    /// </summary>
    private async void RunSafe(Func<Task> work, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(work))] string where = "")
    {
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            CrashReporter.Report(ex, where);
        }
    }

    // ───────────────────────── Keyboard ─────────────────────────

    private void RegisterShortcuts()
    {
        // Viewer-only keys do nothing in the gallery (and are then left to the search box / grid).
        AddShortcut(VirtualKey.Left, VirtualKeyModifiers.None, () => RunSafe(() => GoAsync(-1)));
        AddShortcut(VirtualKey.Right, VirtualKeyModifiers.None, () => RunSafe(() => GoAsync(+1)));
        AddShortcut(VirtualKey.Home, VirtualKeyModifiers.None, () => RunSafe(() => ShowAsync(0)));
        AddShortcut(VirtualKey.End, VirtualKeyModifiers.None, () => RunSafe(() => ShowAsync(_photos.Count - 1)));

        AddShortcut(VirtualKey.Add, VirtualKeyModifiers.Control, () => ZoomStep(+1));
        AddShortcut((VirtualKey)187, VirtualKeyModifiers.Control, () => ZoomStep(+1));   // Ctrl + =/+
        AddShortcut(VirtualKey.Subtract, VirtualKeyModifiers.Control, () => ZoomStep(-1));
        AddShortcut((VirtualKey)189, VirtualKeyModifiers.Control, () => ZoomStep(-1));   // Ctrl + -
        AddShortcut(VirtualKey.Number0, VirtualKeyModifiers.Control, FitToWindow);
        AddShortcut(VirtualKey.Number1, VirtualKeyModifiers.Control, () => ZoomAt(1f));
        AddShortcutWhen(VirtualKey.R, VirtualKeyModifiers.Control, () => _viewerVisible, () =>
        {
            if (_editing) Commit(_editState.RotateRight());
            else RunSafe(() => RotateAsync());
        });
        AddShortcut(VirtualKey.Delete, VirtualKeyModifiers.None, () => RunSafe(() => DeleteCurrentAsync()));
        AddShortcut(VirtualKey.F, VirtualKeyModifiers.None, ToggleFavorite);
        AddShortcut(VirtualKey.F11, VirtualKeyModifiers.None, () =>
        {
            if (_slideshow) StopSlideshow();
            else SetFullScreen(!_isFullScreen);
        });
        AddShortcutWhen(VirtualKey.Escape, VirtualKeyModifiers.None, () => _viewerVisible || _settingsVisible, () =>
        {
            if (_settingsVisible) { ReturnFromSettings(); return; }
            if (_editing) RunSafe(CancelEditAsync);
            else if (_slideshow) StopSlideshow();
            else if (_isFullScreen) SetFullScreen(false);
            else if (_settings.EnableGallery) ShowGallery();
        });
        AddShortcut(VirtualKey.E, VirtualKeyModifiers.None, () => RunSafe(EnterEditAsync));

        // Editor
        AddShortcutWhen(VirtualKey.Z, VirtualKeyModifiers.Control, () => _editing, Undo);
        AddShortcutWhen(VirtualKey.Y, VirtualKeyModifiers.Control, () => _editing, Redo);
        AddShortcutWhen(VirtualKey.L, VirtualKeyModifiers.Control, () => _editing, () => Commit(_editState.RotateLeft()));
        AddShortcutWhen(VirtualKey.S, VirtualKeyModifiers.Control, () => _editing, () => RunSafe(SaveInPlaceAsync));
        AddShortcutWhen(VirtualKey.S, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => _editing, () => RunSafe(SaveCopyAsync));
        AddShortcut(VirtualKey.I, VirtualKeyModifiers.None, ToggleInfoPanel);
        AddShortcut(VirtualKey.Space, VirtualKeyModifiers.None, () =>
        {
            if (_slideshow) TogglePause();
            else RunSafe(() => GoAsync(+1));
        });

        // Everywhere
        AddShortcutWhen(VirtualKey.O, VirtualKeyModifiers.Control, () => !_editing, () => RunSafe(PickFileAsync));
        AddShortcutWhen((VirtualKey)188, VirtualKeyModifiers.Control, () => !_editing, ShowSettings); // Ctrl + ,
        AddShortcutWhen(VirtualKey.F5, VirtualKeyModifiers.None, () => !_editing, () =>
        {
            if (_viewerVisible) ToggleSlideshow();
            else RefreshGallery();
        });
        AddShortcut(VirtualKey.F, VirtualKeyModifiers.Control, () =>
        {
            if (!_viewerVisible) SearchBox.Focus(FocusState.Keyboard);
        }, viewerOnly: false);
    }

    /// <summary>
    /// A shortcut for the photo viewer (not the gallery, not while editing), or, with
    /// viewerOnly: false, for everywhere.
    /// </summary>
    private void AddShortcut(VirtualKey key, VirtualKeyModifiers modifiers, Action action, bool viewerOnly = true) =>
        AddShortcutWhen(key, modifiers, viewerOnly ? () => _viewerVisible && !_editing : () => true, action);

    /// <summary>One accelerator per key; <paramref name="when"/> decides if it applies right now.</summary>
    private void AddShortcutWhen(VirtualKey key, VirtualKeyModifiers modifiers, Func<bool> when, Action action)
    {
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        accelerator.Invoked += (_, args) =>
        {
            if (_dialogOpen || !when()) return; // not handled: the key goes on as normal
            args.Handled = true;
            action();
        };
        Root.KeyboardAccelerators.Add(accelerator);
    }
}
