using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace PhotoViewer;

// Gallery: sidebar (All photos / Favorites / Folders), month-grouped thumbnail grid,
// search, sort, and switching between the gallery and the viewer.
public sealed partial class MainWindow
{
    private const string ViewAll = "all";
    private const string ViewFavorites = "favorites";

    private readonly AppSettings _settings = SettingsStore.Load();
    private readonly PhotoLibrary _library = new();
    private readonly HashSet<string> _favorites = new(StringComparer.OrdinalIgnoreCase);
    private readonly ObservableCollection<FolderEntry> _folders = new();
    private readonly CollectionViewSource _groupedPhotos = new() { IsSourceGrouped = true };

    private string _currentView = ViewAll;          // "all", "favorites" or a folder path
    private List<PhotoEntry> _viewEntries = new();   // everything in the current view (before search)
    private List<PhotoItem> _galleryItems = new();   // what the grid shows, in order
    private bool _galleryLoaded;
    private bool _galleryNeedsReload;
    private bool _viewerVisible;
    private bool _navSyncing;
    private bool _sortInitializing;
    private int _galleryVersion;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _searchTimer;

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    private void InitGallery()
    {
        foreach (var f in _settings.Favorites) _favorites.Add(f);

        if (!_settings.FoldersInitialized)
        {
            _settings.Folders = SettingsStore.DefaultFolders();
            _settings.FoldersInitialized = true;
            SettingsStore.Save(_settings);
        }
        foreach (var f in _settings.Folders) _folders.Add(new FolderEntry(f));
        FolderList.ItemsSource = _folders;

        _sortInitializing = true;
        SortBox.SelectedIndex = _settings.Sort switch { "DateAsc" => 1, "Name" => 2, _ => 0 };
        _sortInitializing = false;
    }

    // ───────────────────────── Switching views ─────────────────────────

    private void ShowGallery()
    {
        if (!_settings.EnableGallery)
        {
            // No gallery: the viewer is the home screen (empty "Open a photo" when nothing is open).
            if (_slideshow) StopSlideshow();
            ShowViewer();
            if (_index < 0 || _index >= _photos.Count) ClearViewer();
            UpdateUi();
            return;
        }

        if (_slideshow) StopSlideshow();
        if (_isFullScreen) SetFullScreen(false);

        _viewerVisible = false;
        HideSettings();
        ViewerRoot.Visibility = Visibility.Collapsed;
        GalleryRoot.Visibility = Visibility.Visible;
        TitleText.Text = "Photos";
        Title = "Photos";

        // Free the big decoded photo and the filmstrip while browsing.
        SetPhotos(Enumerable.Empty<PhotoItem>());
        ClearViewer();

        if (!_galleryLoaded)
        {
            if (ReferenceEquals(NavList.SelectedItem, NavAll)) RunSafe(() => LoadViewAsync(ViewAll));
            else NavList.SelectedItem = NavAll; // triggers LoadViewAsync
        }
        else if (_galleryNeedsReload)
        {
            RunSafe(() => LoadViewAsync(_currentView));
        }
    }

    private void ShowViewer()
    {
        _viewerVisible = true;
        HideSettings();
        GalleryRoot.Visibility = Visibility.Collapsed;
        ViewerRoot.Visibility = Visibility.Visible;
        if (_settings.AutoHideControls) { SetControlsShown(true); ScheduleAutoHide(); }
    }

    private void Back_Click(object sender, RoutedEventArgs e) => ShowGallery();

    // ───────────────────────── Sidebar ─────────────────────────

    private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_navSyncing || NavList.SelectedItem is not ListViewItem item) return;
        _navSyncing = true;
        FolderList.SelectedItem = null;
        _navSyncing = false;
        RunSafe(() => LoadViewAsync((string)item.Tag));
    }

    private void FolderList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_navSyncing || FolderList.SelectedItem is not FolderEntry folder) return;
        _navSyncing = true;
        NavList.SelectedItem = null;
        _navSyncing = false;
        RunSafe(() => LoadViewAsync(folder.Path));
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e) => RunSafe(AddFolderAsync);

    private async Task AddFolderAsync()
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));

        var folder = await picker.PickSingleFolderAsync();
        if (folder == null) return;

        var existing = _folders.FirstOrDefault(f => string.Equals(f.Path, folder.Path, StringComparison.OrdinalIgnoreCase));
        if (existing == null)
        {
            existing = new FolderEntry(folder.Path);
            _folders.Add(existing);
            _settings.Folders.Add(folder.Path);
            SettingsStore.Save(_settings);
        }
        FolderList.SelectedItem = existing; // shows the folder
    }

    private void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string path) return;

        var entry = _folders.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
        if (entry != null) _folders.Remove(entry);
        _settings.Folders.RemoveAll(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
        SettingsStore.Save(_settings);
        _library.Forget(path);

        if (string.Equals(_currentView, path, StringComparison.OrdinalIgnoreCase) || _currentView == ViewAll)
        {
            if (ReferenceEquals(NavList.SelectedItem, NavAll)) RunSafe(() => LoadViewAsync(ViewAll));
            else NavList.SelectedItem = NavAll;
        }
    }

    private void ShowFolder_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string path && Directory.Exists(path))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    // ───────────────────────── Loading a view ─────────────────────────

    private async Task LoadViewAsync(string view, bool refresh = false)
    {
        _currentView = view;
        int version = ++_galleryVersion;

        GalleryTitle.Text = view switch
        {
            ViewAll => "All photos",
            ViewFavorites => "Favorites",
            _ => new FolderEntry(view).Name,
        };
        GallerySubtitle.Text = string.Empty;
        Thumbnails.CancelPending();
        GalleryGrid.ItemsSource = null;
        _galleryItems = new List<PhotoItem>();
        SetGalleryStatus(loading: true, message: "Looking for photos…");

        List<PhotoEntry> entries;
        try
        {
            entries = view switch
            {
                ViewAll => await _library.GetAllAsync(_settings.Folders.ToList(), refresh),
                ViewFavorites => await _library.GetFilesAsync(_favorites.ToList()),
                _ => (await _library.GetFolderAsync(view, refresh)).ToList(),
            };
        }
        catch (Exception ex)
        {
            if (version != _galleryVersion) return;
            SetGalleryStatus(loading: false, message: $"Couldn't read photos.\n{ex.Message}");
            return;
        }

        if (version != _galleryVersion) return; // the user switched views meanwhile
        _viewEntries = entries;
        _galleryLoaded = true;
        _galleryNeedsReload = false;
        try
        {
            RebuildGallery();
        }
        catch (Exception ex)
        {
            CrashReporter.Log(ex, "Building the gallery");
            SetGalleryStatus(loading: false, message: $"Couldn't show these photos.\n{ex.Message}");
        }
    }

    /// <summary>Applies search + sort to the current view and groups it by month.</summary>
    private void RebuildGallery()
    {
        string query = SearchBox.Text.Trim();
        IEnumerable<PhotoEntry> items = _viewEntries;
        if (query.Length > 0)
            items = items.Where(p => p.Name.Contains(query, StringComparison.OrdinalIgnoreCase));

        string sort = _settings.Sort;
        items = sort switch
        {
            "DateAsc" => items.OrderBy(p => p.Date),
            "Name" => items.OrderBy(p => p.Name, NaturalComparer.Instance),
            _ => items.OrderByDescending(p => p.Date),
        };

        Thumbnails.CancelPending(); // thumbnails of the previous result are no longer needed
        var photos = items.Select(p => new PhotoItem(p)).ToList();

        List<PhotoGroup> groups;
        if (sort == "Name")
        {
            groups = new List<PhotoGroup>();
            if (photos.Count > 0) groups.Add(new PhotoGroup("A–Z", photos));
        }
        else
        {
            groups = photos
                .GroupBy(p => p.Date == DateTime.MinValue ? DateTime.MinValue : new DateTime(p.Date.Year, p.Date.Month, 1))
                .Select(g => new PhotoGroup(
                    g.Key == DateTime.MinValue ? "Unknown date" : g.Key.ToString("MMMM yyyy", English), g))
                .ToList();
        }

        _galleryItems = photos;
        _groupedPhotos.Source = groups;
        GalleryGrid.ItemsSource = _groupedPhotos.View;

        GallerySubtitle.Text = query.Length > 0
            ? $"{photos.Count:N0} of {_viewEntries.Count:N0} photos match “{query}”"
            : _viewEntries.Count == 1 ? "1 photo" : $"{_viewEntries.Count:N0} photos";

        if (photos.Count > 0)
        {
            SetGalleryStatus(loading: false, message: null);
        }
        else if (query.Length > 0)
        {
            SetGalleryStatus(loading: false, message: $"No photos match “{query}”.");
        }
        else if (_currentView == ViewAll && _settings.Folders.Count == 0)
        {
            SetGalleryStatus(loading: false, message: "Add a folder to see your photos here.", showAddFolder: true);
        }
        else if (_currentView == ViewFavorites)
        {
            SetGalleryStatus(loading: false, message: "No favorites yet.\nOpen a photo and press the heart (or F) to add it here.");
        }
        else
        {
            SetGalleryStatus(loading: false, message: "No photos found here.");
        }

        // Tile size depends on the panel, which exists only after the items are applied.
        QueueTileResize();
    }

    private void SetGalleryStatus(bool loading, string? message, bool showAddFolder = false)
    {
        bool show = loading || message != null;
        GalleryStatus.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        GalleryLoading.IsActive = loading;
        GalleryLoading.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        GalleryMessage.Text = message ?? string.Empty;
        GalleryAddFolderButton.Visibility = showAddFolder ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshGallery();

    private void RefreshGallery()
    {
        if (_viewerVisible) return;
        RunSafe(() => LoadViewAsync(_currentView, refresh: true));
    }

    // ───────────────────────── Search & sort ─────────────────────────

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_galleryLoaded) return;
        if (_searchTimer == null)
        {
            _searchTimer = DispatcherQueue.CreateTimer();
            _searchTimer.Interval = TimeSpan.FromMilliseconds(250);
            _searchTimer.IsRepeating = false;
            _searchTimer.Tick += (_, _) => RebuildGallery();
        }
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    private void SortBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_sortInitializing || SortBox.SelectedItem is not ComboBoxItem item) return;
        _settings.Sort = (string)item.Tag;
        SettingsStore.Save(_settings);
        if (_galleryLoaded) RebuildGallery();
    }

    // ───────────────────────── Grid ─────────────────────────

    private void GalleryGrid_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        try { Thumbnails.Update(args); }
        catch (Exception ex) { CrashReporter.Log(ex, "Gallery thumbnail"); }
    }

    private bool _tileResizeQueued;

    private void GalleryGrid_SizeChanged(object sender, SizeChangedEventArgs e) => QueueTileResize();

    // Changing the tile size inside a layout pass can cause a "layout cycle" crash in WinUI,
    // so it is done afterwards, once, on the next UI tick.
    private void QueueTileResize()
    {
        if (_tileResizeQueued) return;
        _tileResizeQueued = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _tileResizeQueued = false;
            try { AdjustTileSize(GalleryGrid.ActualWidth); }
            catch (Exception ex) { CrashReporter.Log(ex, "Tile resize"); }
        });
    }

    /// <summary>Stretches the tiles so the columns fill the whole width (about 180 px each).</summary>
    private void AdjustTileSize(double width)
    {
        if (GalleryGrid.ItemsPanelRoot is not ItemsWrapGrid panel || width <= 0) return;
        double available = width - GalleryGrid.Padding.Left - GalleryGrid.Padding.Right - 20; // room for the scrollbar
        int columns = Math.Max(1, (int)(available / 180));
        double tile = Math.Floor(available / columns);
        if (Math.Abs(panel.ItemWidth - tile) < 2) return; // ignore tiny changes
        panel.ItemWidth = tile;
        panel.ItemHeight = Math.Floor(tile * 0.75);
    }

    private void GalleryGrid_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not PhotoItem clicked) return;
        // Let the grid finish handling the click before it gets hidden, then open the viewer.
        DispatcherQueue.TryEnqueue(() => RunSafe(() => OpenFromGalleryAsync(clicked)));
    }

    private async Task OpenFromGalleryAsync(PhotoItem clicked)
    {
        int index = _galleryItems.IndexOf(clicked);
        if (index < 0) return;

        // The viewer gets its own items, so its filmstrip can free thumbnails independently.
        SetPhotos(_galleryItems.Select(p => new PhotoItem(p.Path, p.Date)));
        ShowViewer();
        await ShowAsync(index);
    }

    // ───────────────────────── Favorites ─────────────────────────

    private void Favorite_Click(object sender, RoutedEventArgs e) => ToggleFavorite();

    private void ToggleFavorite()
    {
        if (!_settings.EnableFavorites || _index < 0 || _index >= _photos.Count) return;
        string path = _photos[_index].Path;

        if (!_favorites.Remove(path)) _favorites.Add(path);
        _settings.Favorites = _favorites.ToList();
        SettingsStore.Save(_settings);

        if (_currentView == ViewFavorites) _galleryNeedsReload = true;
        UpdateFavoriteIcon();
    }

    private void UpdateFavoriteIcon()
    {
        bool fav = _index >= 0 && _index < _photos.Count && _favorites.Contains(_photos[_index].Path);
        FavoriteIcon.Glyph = fav ? "" : "";
        if (fav) FavoriteIcon.Foreground = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, 0xFF, 0x6B, 0x6B));
        else FavoriteIcon.ClearValue(IconElement.ForegroundProperty);
        string tip = fav ? "Remove from favorites (F)" : "Add to favorites (F)";
        ToolTipService.SetToolTip(FavoriteButton, tip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(FavoriteButton, tip);
    }

    /// <summary>Called after a photo is deleted in the viewer.</summary>
    private void OnPhotoDeleted(string path)
    {
        _library.Remove(path);
        if (_favorites.Remove(path))
        {
            _settings.Favorites = _favorites.ToList();
            SettingsStore.Save(_settings);
        }
        _galleryNeedsReload = true;
    }
}
