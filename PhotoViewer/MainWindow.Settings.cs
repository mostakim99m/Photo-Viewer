using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace PhotoViewer;

// Settings page: mouse wheel, starting zoom, filmstrip, confirmations, folders, about.
public sealed partial class MainWindow
{
    private bool _settingsVisible;
    private bool _loadingSettings;
    private int _wheelAccumulator;

    private bool _settingsFromViewer; // where "Back" returns to

    private void OpenSettings_Click(object sender, RoutedEventArgs e) => ShowSettings();
    private void SettingsBack_Click(object sender, RoutedEventArgs e) => ReturnFromSettings();

    /// <summary>Back to the viewer (if that's where Settings was opened, or there's no gallery), else the gallery.</summary>
    private void ReturnFromSettings()
    {
        if (_settingsFromViewer || !_settings.EnableGallery)
        {
            ShowViewer();
            if (_index >= 0 && _index < _photos.Count)
            {
                TitleText.Text = $"Photos — {_photos[_index].Name}";
                Title = $"{_photos[_index].Name} - Photos";
            }
            UpdateUi();
        }
        else
        {
            ShowGallery();
        }
    }

    private void ShowSettings()
    {
        if (_editing || _settingsVisible) return;
        if (_slideshow) StopSlideshow();
        if (_isFullScreen) SetFullScreen(false);

        _settingsFromViewer = _viewerVisible;
        _viewerVisible = false;
        _settingsVisible = true;
        GalleryRoot.Visibility = Visibility.Collapsed;
        ViewerRoot.Visibility = Visibility.Collapsed;
        SettingsRoot.Visibility = Visibility.Visible;
        TitleText.Text = "Photos — Settings";
        Title = "Settings - Photos";

        _loadingSettings = true;
        WheelBox.SelectedIndex = _settings.WheelAction == "Navigate" ? 1 : 0;
        ZoomBox.SelectedIndex = _settings.DefaultZoom == "Actual" ? 1 : 0;
        FilmstripSwitch.IsOn = _settings.ShowFilmstrip;
        AutoHideSwitch.IsOn = _settings.AutoHideControls;
        ConfirmDeleteSwitch.IsOn = _settings.ConfirmDelete;
        ConfirmOverwriteSwitch.IsOn = _settings.ConfirmOverwrite;
        GalleryFeatureSwitch.IsOn = _settings.EnableGallery;
        EditorFeatureSwitch.IsOn = _settings.EnableEditor;
        SlideshowFeatureSwitch.IsOn = _settings.EnableSlideshow;
        InfoFeatureSwitch.IsOn = _settings.EnableInfoPanel;
        FavoritesFeatureSwitch.IsOn = _settings.EnableFavorites;
        UpdateFolderSettingsVisibility();
        SettingsFolderList.ItemsSource = _folders;
        var version = typeof(MainWindow).Assembly.GetName().Version;
        AboutVersion.Text = $"Photo Viewer {version?.ToString(3)}";
        _loadingSettings = false;
    }

    /// <summary>Called by ShowGallery / ShowViewer when another page takes over.</summary>
    private void HideSettings()
    {
        _settingsVisible = false;
        SettingsRoot.Visibility = Visibility.Collapsed;
    }

    private void SettingSelectionChanged(object sender, SelectionChangedEventArgs e) => SaveSettingsFromPage();
    private void SettingToggled(object sender, RoutedEventArgs e) => SaveSettingsFromPage();

    private void SaveSettingsFromPage()
    {
        if (_loadingSettings) return;
        _settings.WheelAction = (WheelBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "Scroll";
        _settings.DefaultZoom = (ZoomBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "Fit";
        _settings.ShowFilmstrip = FilmstripSwitch.IsOn;
        bool autoHideChanged = _settings.AutoHideControls != AutoHideSwitch.IsOn;
        _settings.AutoHideControls = AutoHideSwitch.IsOn;
        _settings.ConfirmDelete = ConfirmDeleteSwitch.IsOn;
        _settings.ConfirmOverwrite = ConfirmOverwriteSwitch.IsOn;

        bool featuresChanged =
            _settings.EnableGallery != GalleryFeatureSwitch.IsOn || _settings.EnableEditor != EditorFeatureSwitch.IsOn ||
            _settings.EnableSlideshow != SlideshowFeatureSwitch.IsOn || _settings.EnableInfoPanel != InfoFeatureSwitch.IsOn ||
            _settings.EnableFavorites != FavoritesFeatureSwitch.IsOn;
        _settings.EnableGallery = GalleryFeatureSwitch.IsOn;
        _settings.EnableEditor = EditorFeatureSwitch.IsOn;
        _settings.EnableSlideshow = SlideshowFeatureSwitch.IsOn;
        _settings.EnableInfoPanel = InfoFeatureSwitch.IsOn;
        _settings.EnableFavorites = FavoritesFeatureSwitch.IsOn;

        SettingsStore.Save(_settings);
        if (autoHideChanged) ApplyViewerLayout();
        if (featuresChanged) ApplyFeatures();
    }

    /// <summary>Shows / hides the buttons of features that were switched on or off.</summary>
    private void ApplyFeatures()
    {
        if (!_settings.EnableSlideshow && _slideshow) StopSlideshow();
        NavFavorites.Visibility = _settings.EnableFavorites ? Visibility.Visible : Visibility.Collapsed;
        if (!_settings.EnableFavorites && _currentView == ViewFavorites)
        {
            _galleryLoaded = false; // the gallery reopens on "All photos"
            NavList.SelectedItem = null;
        }
        UpdateFolderSettingsVisibility();
        UpdateUi(); // toolbar buttons, info panel
    }

    private void UpdateFolderSettingsVisibility()
    {
        // Library folders only matter for the gallery.
        var vis = _settings.EnableGallery ? Visibility.Visible : Visibility.Collapsed;
        FoldersHeader.Visibility = vis;
        FoldersCard.Visibility = vis;
    }

    // ───────── Auto-hide toolbar & filmstrip ─────────

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _autoHideTimer;
    private bool _controlsShown = true;

    private static readonly Microsoft.UI.Xaml.Media.SolidColorBrush FloatingChromeBrush =
        new(Microsoft.UI.ColorHelper.FromArgb(0xE6, 0x20, 0x20, 0x20));

    private bool AutoHideActive => _settings.AutoHideControls && _viewerVisible && !_editing && !_isFullScreen;

    /// <summary>
    /// Normal: toolbar, photo and filmstrip in rows. Auto-hide: the photo fills the window and the
    /// toolbar / filmstrip float on top of it, so showing or hiding them never moves the photo.
    /// </summary>
    private void ApplyViewerLayout()
    {
        bool overlay = _settings.AutoHideControls;
        Grid.SetRow(PhotoHost, overlay ? 0 : 1);
        Grid.SetRowSpan(PhotoHost, overlay ? 3 : 1);

        var chrome = overlay
            ? FloatingChromeBrush
            : (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["ChromeBackgroundBrush"];
        Toolbar.Background = chrome;
        BottomBar.Background = chrome;
        Toolbar.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(180) };
        BottomBar.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(180) };
        InfoPanel.Padding = overlay ? new Thickness(0, 56, 0, 96) : new Thickness(0); // keep the panel clear of the bars

        SetControlsShown(true);
        if (overlay) ScheduleAutoHide();
    }

    private void SetControlsShown(bool shown)
    {
        _controlsShown = shown;
        Toolbar.Opacity = shown ? 1 : 0;
        Toolbar.IsHitTestVisible = shown;
        BottomBar.Opacity = shown ? 1 : 0;
        BottomBar.IsHitTestVisible = shown;
    }

    /// <summary>Called on every real mouse move: show the controls, hide them again after a pause.</summary>
    private void OnPointerMovedForAutoHide()
    {
        if (!AutoHideActive) return;
        if (!_controlsShown) SetControlsShown(true);
        ScheduleAutoHide();
    }

    private void ScheduleAutoHide()
    {
        if (_autoHideTimer == null)
        {
            _autoHideTimer = DispatcherQueue.CreateTimer();
            _autoHideTimer.Interval = TimeSpan.FromSeconds(2.5);
            _autoHideTimer.IsRepeating = false;
            _autoHideTimer.Tick += (_, _) =>
            {
                if (!AutoHideActive) return;
                // Keep them while the mouse rests on the toolbar or the filmstrip.
                if (_lastPointer is { } p &&
                    (p.Y < 40 + Toolbar.ActualHeight || p.Y > Root.ActualHeight - BottomBar.ActualHeight))
                {
                    ScheduleAutoHide();
                    return;
                }
                SetControlsShown(false);
            };
        }
        _autoHideTimer.Stop();
        _autoHideTimer.Start();
    }

    private void OpenSettingsFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(SettingsStore.FolderPath);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{SettingsStore.FolderPath}\"") { UseShellExecute = true });
    }

    // ───────── Mouse wheel = next / previous photo ─────────

    /// <summary>
    /// With "Next / previous photo" on, the wheel changes photo while the whole photo is visible
    /// (when zoomed in it still scrolls). Ctrl + wheel always zooms.
    /// </summary>
    private void Scroller_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (_settings.WheelAction != "Navigate" || _editing || _index < 0) return;
        var point = e.GetCurrentPoint(Scroller);
        if (point.Properties.IsHorizontalMouseWheel) return;
        if ((e.KeyModifiers & Windows.System.VirtualKeyModifiers.Control) != 0) return;
        if (Scroller.ScrollableHeight > 1 || Scroller.ScrollableWidth > 1) return; // zoomed in: scroll as usual

        // Touchpads send many small steps: act once per full wheel notch (120).
        _wheelAccumulator += point.Properties.MouseWheelDelta;
        if (Math.Abs(_wheelAccumulator) < 120) return;
        int direction = _wheelAccumulator > 0 ? -1 : +1; // wheel up = previous
        _wheelAccumulator = 0;
        e.Handled = true;
        RunSafe(() => GoAsync(direction));
    }
}
