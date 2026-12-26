using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PhotoViewer
{
    /// A photo in a list (filmstrip, gallery) whose small picture is made when it comes on screen.
    class Tile : INotifyPropertyChanged
    {
        public readonly Photo Photo;
        public readonly int Index;
        BitmapSource thumb;
        bool asked;
        public event PropertyChangedEventHandler PropertyChanged;
        public Tile(Photo p, int i) { Photo = p; Index = i; }

        public BitmapSource Thumb
        {
            get
            {
                if (thumb == null && !asked)
                {
                    asked = true;
                    thumb = Thumbs.Cached(Photo.Path);
                    if (thumb == null) Thumbs.Get(Photo.Path, b => { thumb = b; if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("Thumb")); });
                }
                return thumb;
            }
        }
        public bool Favorite { get { return Program.Settings.EnableFavorites && Program.Settings.Favorites.Contains(Photo.Path, StringComparer.OrdinalIgnoreCase); } }
        public void Refresh() { asked = false; thumb = null; if (PropertyChanged != null) { PropertyChanged(this, new PropertyChangedEventArgs("Thumb")); PropertyChanged(this, new PropertyChangedEventArgs("Favorite")); } }
        public string Name { get { return Photo.Name; } }
    }

    /// One photo at a time: zoom, pan, filmstrip, details, slideshow.
    sealed class ViewerView : Grid
    {
        readonly MainWindow main;
        List<Photo> photos = new List<Photo>();
        int index = -1;
        bool fromGallery;

        // photo
        readonly Canvas area = new Canvas { ClipToBounds = true, Background = Brushes.Transparent };
        readonly Image img = new Image { Stretch = Stretch.Fill };
        BitmapSource bmp;
        int fullW, fullH;          // the photo's real size (the shown picture can be smaller for huge photos)
        double zoom = 1, ox, oy;   // zoom (1 = real size on screen) and the picture's top-left corner in the area
        bool fitted = true;
        int turn;                  // view-only rotation (Rotate button)
        Point dragFrom; double dragOx, dragOy; bool dragging;
        int loadSerial;
        readonly Dictionary<string, Decoded> preloaded = new Dictionary<string, Decoded>(StringComparer.OrdinalIgnoreCase);
        sealed class Decoded { public BitmapSource Bmp; public BitmapMetadata Meta; public int W, H; public string Error; }

        // controls
        readonly Grid toolbar = new Grid();
        readonly TextBlock fileName, fileDate, zoomText, emptyText, errorText;
        readonly Button backBtn, zoomOutBtn, zoomInBtn, fitBtn, rotateBtn, deleteBtn, slideBtn, infoBtn, favBtn, locBtn, fullBtn, editBtn, prevBtn, nextBtn;
        readonly TextBlock favIcon, fullIcon;
        readonly ListBox film = new ListBox();
        readonly Border filmHost;
        readonly ScrollViewer infoPanel = new ScrollViewer { Width = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        readonly StackPanel info = new StackPanel { Margin = new Thickness(16, 8, 16, 16) };
        readonly Grid photoHost = new Grid();
        readonly ProgressBar loading = new ProgressBar { IsIndeterminate = true, Height = 3, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed, BorderThickness = new Thickness(0) };

        // slideshow
        readonly DispatcherTimer slideTimer = new DispatcherTimer();
        readonly Border slideBar;
        readonly TextBlock playIcon, intervalText, shuffleIcon, loopIcon;
        bool slideshow, paused;
        readonly Random rnd = new Random();

        // controls that hide while the mouse rests (setting, and full screen)
        readonly DispatcherTimer idle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        Point lastMouse = new Point(-1, -1);
        Button exitFullBtn;
        bool infoBeforeSlides, infoBeforeFull;

        public ViewerView(MainWindow m)
        {
            main = m;
            Focusable = true;
            FocusVisualStyle = null;
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // ---- toolbar ----
            toolbar.Background = Ui.R("Bar");
            toolbar.ColumnDefinitions.Add(new ColumnDefinition());
            toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            toolbar.ColumnDefinitions.Add(new ColumnDefinition());
            var left = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 8, 8, 8) };
            backBtn = Ui.Icon(G.Back, "Back to the gallery (Esc)", () => main.ShowGallery());
            left.Children.Add(backBtn);
            var names = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            fileName = Ui.Text("", 15, true, "Text");
            fileDate = Ui.Text("", 12, false, "Sub");
            names.Children.Add(fileName); names.Children.Add(fileDate);
            left.Children.Add(names);
            toolbar.Children.Add(left);

            var mid = new StackPanel { Orientation = Orientation.Horizontal };
            zoomOutBtn = Ui.Icon(G.ZoomOut, "Zoom out (Ctrl+-)", () => ZoomStep(-1));
            zoomText = new TextBlock { Width = 52, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.R("Text") };
            zoomInBtn = Ui.Icon(G.ZoomIn, "Zoom in (Ctrl++)", () => ZoomStep(1));
            fitBtn = Ui.Icon(G.Fit, "Fit to window (Ctrl+0)", () => Fit());
            rotateBtn = Ui.Icon(G.Rotate, "Rotate (Ctrl+R) - the file is not changed", () => { turn = (turn + 90) % 360; ShowBitmap(true); });
            deleteBtn = Ui.Icon(G.Delete, "Delete (Del)", () => DeleteCurrent());
            mid.Children.Add(zoomOutBtn); mid.Children.Add(zoomText); mid.Children.Add(zoomInBtn); mid.Children.Add(fitBtn);
            mid.Children.Add(new Border { Width = 1, Margin = new Thickness(6, 8, 6, 8), Background = Ui.R("Line") });
            mid.Children.Add(rotateBtn); mid.Children.Add(deleteBtn);
            var midCard = new Border { Child = mid, Background = Ui.R("Card"), CornerRadius = new CornerRadius(8), Padding = new Thickness(4, 2, 4, 2), Margin = new Thickness(8), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(midCard, 1);
            toolbar.Children.Add(midCard);

            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8) };
            slideBtn = Ui.Icon(G.Play, "Slideshow (Space)", () => StartSlideshow());
            infoBtn = Ui.Icon(G.Info, "Details (I)", () => ToggleInfo());
            favBtn = Ui.Icon(G.Heart, "Favourite (F)", () => ToggleFavorite());
            favIcon = (TextBlock)favBtn.Content;
            locBtn = Ui.Icon(G.Folder, "Show in folder", () => ShowInFolder());
            fullBtn = Ui.Icon(G.FullScreen, "Full screen (F11)", () => main.ToggleFullScreen());
            fullIcon = (TextBlock)fullBtn.Content;
            var setBtn = Ui.Icon(G.Settings, "Settings", () => main.OpenSettings());
            editBtn = Ui.TextButton("Edit", "AccentButton", () => { if (HasPhoto) main.OpenEditor(photos[index].Path); });
            editBtn.ToolTip = "Edit (E)"; editBtn.Margin = new Thickness(8, 0, 0, 0);
            foreach (var b in new UIElement[] { slideBtn, infoBtn, favBtn, locBtn, fullBtn, setBtn, editBtn }) right.Children.Add(b);
            Grid.SetColumn(right, 2);
            toolbar.Children.Add(right);
            Children.Add(toolbar);

            // ---- photo, previous / next, empty and error text ----
            var middle = new Grid();
            middle.ColumnDefinitions.Add(new ColumnDefinition());
            middle.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetRow(middle, 1);
            photoHost.Background = Ui.R("Bg");
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            area.Children.Add(img);
            photoHost.Children.Add(area);
            emptyText = new TextBlock { Text = "Open a photo (Ctrl+O), or drop one here.", Foreground = Ui.R("Sub"), FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            errorText = new TextBlock { Foreground = Ui.R("Sub"), FontSize = 15, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            photoHost.Children.Add(emptyText);
            photoHost.Children.Add(errorText);
            prevBtn = new Button { Style = Ui.S("Round"), Content = Ui.Glyph(G.Prev, 14), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16), ToolTip = "Previous (Left)" };
            nextBtn = new Button { Style = Ui.S("Round"), Content = Ui.Glyph(G.Next, 14), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16), ToolTip = "Next (Right)" };
            prevBtn.Click += (s, e) => Go(-1);
            nextBtn.Click += (s, e) => Go(1);
            photoHost.Children.Add(prevBtn); photoHost.Children.Add(nextBtn);
            // full screen shows only this button (the toolbar stays away), like before
            exitFullBtn = new Button { Style = Ui.S("Round"), Content = Ui.Glyph(G.ExitFull, 14), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16), ToolTip = "Leave full screen (F11 or Esc)", Visibility = Visibility.Collapsed };
            exitFullBtn.Click += (s, e) => { if (main.IsFull) main.ToggleFullScreen(); };
            photoHost.Children.Add(exitFullBtn);
            photoHost.Children.Add(loading);
            middle.Children.Add(photoHost);

            infoPanel.Content = info;
            infoPanel.Background = Ui.R("Bar");
            infoPanel.Visibility = Visibility.Collapsed;
            Grid.SetColumn(infoPanel, 1);
            middle.Children.Add(infoPanel);
            Children.Add(middle);

            // ---- slideshow bar ----
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var play = Ui.Icon(G.Pause, "Pause / play (Space)", () => TogglePause());
            playIcon = (TextBlock)play.Content;
            var interval = new Button { Style = Ui.S("Flat"), ToolTip = "Seconds per photo" };
            var ip = new StackPanel { Orientation = Orientation.Horizontal };
            ip.Children.Add(Ui.Glyph(G.Clock, 15));
            intervalText = new TextBlock { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            ip.Children.Add(intervalText);
            interval.Content = ip;
            interval.Click += (s, e) => NextInterval();
            var shuffle = Ui.Icon(G.Shuffle, "Shuffle", () => { Program.Settings.SlideshowShuffle = !Program.Settings.SlideshowShuffle; SlideBarState(); });
            shuffleIcon = (TextBlock)shuffle.Content;
            var loop = Ui.Icon(G.Loop, "Start again at the end", () => { Program.Settings.SlideshowLoop = !Program.Settings.SlideshowLoop; SlideBarState(); });
            loopIcon = (TextBlock)loop.Content;
            var stop = Ui.Icon(G.Close, "End the slideshow (Esc)", () => StopSlideshow());
            foreach (var b in new UIElement[] { play, interval, shuffle, loop, stop }) sp.Children.Add(b);
            slideBar = new Border { Child = sp, Background = Ui.R("Card"), CornerRadius = new CornerRadius(10), Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 24), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed, BorderBrush = Ui.R("Line"), BorderThickness = new Thickness(1) };
            photoHost.Children.Add(slideBar);
            slideTimer.Tick += (s, e) => SlideNext();

            // ---- filmstrip ----
            film.ItemTemplate = (DataTemplate)XamlReader.Parse(@"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
                <Border Width='76' Height='56' CornerRadius='4' Background='" + Theme.Card + @"'>
                  <Border.Clip><RectangleGeometry Rect='0,0,76,56' RadiusX='4' RadiusY='4'/></Border.Clip>
                  <Image Source='{Binding Thumb}' Stretch='UniformToFill'/></Border></DataTemplate>");
            film.ItemContainerStyle = (Style)XamlReader.Parse(@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ListBoxItem'>
                <Setter Property='Padding' Value='0'/><Setter Property='Margin' Value='2'/><Setter Property='Cursor' Value='Hand'/>
                <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'>
                  <Border x:Name='b' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' BorderThickness='2' BorderBrush='Transparent' CornerRadius='6' Padding='1' Opacity='0.75'><ContentPresenter/></Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property='IsSelected' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='" + Theme.Accent + @"'/><Setter TargetName='b' Property='Opacity' Value='1'/></Trigger>
                    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='1'/></Trigger>
                  </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>");
            film.ItemsPanel = (ItemsPanelTemplate)XamlReader.Parse(@"<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><VirtualizingStackPanel Orientation='Horizontal'/></ItemsPanelTemplate>");
            VirtualizingPanel.SetIsVirtualizing(film, true);
            VirtualizingPanel.SetVirtualizationMode(film, VirtualizationMode.Recycling);
            ScrollViewer.SetHorizontalScrollBarVisibility(film, ScrollBarVisibility.Hidden);
            ScrollViewer.SetVerticalScrollBarVisibility(film, ScrollBarVisibility.Disabled);
            film.Height = 72;
            film.HorizontalAlignment = HorizontalAlignment.Center;
            film.SelectionChanged += (s, e) => { var t = film.SelectedItem as Tile; if (t != null && t.Index != index) Show(t.Index); };
            film.PreviewMouseWheel += (s, e) =>
            {
                var sv = FindScroll(film);
                if (sv != null) { sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta / 120.0 * 3); e.Handled = true; }
            };
            filmHost = new Border { Child = film, Background = Ui.R("Bar"), Padding = new Thickness(8, 4, 8, 6) };
            Grid.SetRow(filmHost, 2);
            Children.Add(filmHost);

            // ---- mouse ----
            area.SizeChanged += (s, e) => { if (fitted) Fit(); else Place(); };
            area.MouseWheel += OnWheel;
            area.MouseLeftButtonDown += OnDown;
            area.MouseMove += OnMove;
            area.MouseLeftButtonUp += (s, e) => { dragging = false; area.ReleaseMouseCapture(); UpdateCursor(); };
            MouseMove += (s, e) =>
            {
                Point at = PointToScreen(e.GetPosition(this));
                if (Math.Abs(at.X - lastMouse.X) < 2 && Math.Abs(at.Y - lastMouse.Y) < 2) return;
                lastMouse = at;
                Awake();
            };
            idle.Tick += (s, e) => { idle.Stop(); if (HidesControls && !IsMouseOverControls()) SetControls(false); };

            FeaturesChanged();
            if (Program.Settings.InfoPanelOpen && Program.Settings.EnableInfoPanel) infoPanel.Visibility = Visibility.Visible;
        }

        static ScrollViewer FindScroll(DependencyObject d)
        {
            if (d is ScrollViewer) return (ScrollViewer)d;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) { var r = FindScroll(VisualTreeHelper.GetChild(d, i)); if (r != null) return r; }
            return null;
        }

        public bool HasPhoto { get { return index >= 0 && index < photos.Count; } }
        Photo Current { get { return HasPhoto ? photos[index] : null; } }

        // ---------- opening ----------
        public void Open(List<Photo> list, int at, bool gallery)
        {
            StopSlideshow();
            photos = list.ToList();
            fromGallery = gallery;
            index = -1;
            preloaded.Clear();
            film.ItemsSource = photos.Select((p, i) => new Tile(p, i)).ToList();
            FeaturesChanged();
            Show(at);
        }

        public void ShowEmpty()
        {
            photos = new List<Photo>(); index = -1; film.ItemsSource = null;
            bmp = null; img.Source = null;
            fileName.Text = "Photo Viewer"; fileDate.Text = "";
            emptyText.Visibility = Visibility.Visible; errorText.Visibility = Visibility.Collapsed;
            UpdateButtons();
        }

        public void Leave() { StopSlideshow(); }

        void Show(int i)
        {
            if (photos.Count == 0) { ShowEmpty(); return; }
            i = Math.Max(0, Math.Min(photos.Count - 1, i));
            bool same = i == index;
            index = i;
            if (!same) turn = 0;
            emptyText.Visibility = Visibility.Collapsed;
            errorText.Visibility = Visibility.Collapsed;
            Photo p = photos[i];
            main.Title = p.Name + " - Photo Viewer";
            fileName.Text = p.Name;
            fileDate.Text = photos.Count > 1 ? (i + 1) + " of " + photos.Count : "";
            var tiles = film.ItemsSource as List<Tile>;
            if (tiles != null && i < tiles.Count && film.SelectedIndex != i) { film.SelectedIndex = i; film.ScrollIntoView(film.SelectedItem); }
            UpdateButtons();

            // a quick small picture first, when there is one
            var quick = Thumbs.Cached(p.Path);
            Decoded have;
            if (preloaded.TryGetValue(p.Path, out have) && have != null) { Apply(p, have); }
            else
            {
                if (quick != null) { bmp = quick; fullW = 0; ShowBitmap(false); }
                else { img.Source = null; }
                loading.Visibility = Visibility.Visible;
                int serial = ++loadSerial;
                string path = p.Path;
                Task.Factory.StartNew(() => LoadFile(path)).ContinueWith(t =>
                {
                    if (serial != loadSerial) return;
                    preloaded[path] = t.Result;
                    Apply(p, t.Result);
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
        }

        static Decoded LoadFile(string path)
        {
            var l = new Decoded();
            try { l.Bmp = Images.Load(path, 8192, out l.Meta, out l.W, out l.H); }
            catch (Exception ex) { l.Error = ex is NotSupportedException || ex is FileFormatException ? "This kind of photo needs a Windows extension (for example HEIF, WebP or Raw Image Extension from the Microsoft Store)." : ex.Message; }
            return l;
        }

        void Apply(Photo p, Decoded l)
        {
            if (Current != p) return;
            loading.Visibility = Visibility.Collapsed;
            if (l.Error != null)
            {
                bmp = null; img.Source = null;
                errorText.Text = "Couldn't open " + p.Name + "\n\n" + l.Error;
                errorText.Visibility = Visibility.Visible;
                FillInfo(p, null);
                return;
            }
            bmp = l.Bmp; fullW = l.W; fullH = l.H;
            ShowBitmap(false);
            FillInfo(p, l);
            Preload();
        }

        /// The next and previous photos are opened in the background, so moving on is instant.
        void Preload()
        {
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int d = -1; d <= 2; d++) { int j = index + d; if (j >= 0 && j < photos.Count) keep.Add(photos[j].Path); }
            foreach (var k in preloaded.Keys.ToList()) if (!keep.Contains(k)) preloaded.Remove(k);
            foreach (string path in keep)
            {
                if (preloaded.ContainsKey(path)) continue;
                string pth = path;
                preloaded[pth] = null;   // in progress
                Task.Factory.StartNew(() => LoadFile(pth)).ContinueWith(t => { if (preloaded.ContainsKey(pth)) preloaded[pth] = t.Result; }, TaskScheduler.FromCurrentSynchronizationContext());
            }
        }

        void ShowBitmap(bool keepView)
        {
            if (bmp == null) return;
            BitmapSource s = bmp;
            if (turn != 0) { s = new TransformedBitmap(bmp, new RotateTransform(turn)); s.Freeze(); }
            img.Source = s;
            if (keepView && !fitted) Place(); else if (Program.Settings.DefaultZoom == "Actual" && !keepView && fullW > 0) { fitted = false; SetZoom(1, null); } else Fit();
        }

        // ---------- zoom and pan ----------
        double Dpi { get { var src = PresentationSource.FromVisual(this); return src != null && src.CompositionTarget != null ? src.CompositionTarget.TransformToDevice.M11 : 1; } }

        /// The photo's size on screen at zoom 1 (one photo pixel per screen pixel), in WPF units.
        Size Natural
        {
            get
            {
                var s = img.Source as BitmapSource;
                if (s == null) return new Size(1, 1);
                double w = fullW > 0 ? fullW : s.PixelWidth, h = fullH > 0 ? fullH : s.PixelHeight;
                if (turn == 90 || turn == 270) { if (fullW > 0) { double t = w; w = h; h = t; } }
                return new Size(w / Dpi, h / Dpi);
            }
        }

        void Fit()
        {
            fitted = true;
            if (img.Source == null) return;   // nothing to fit (no photo open): the zoom read 56000%
            Size n = Natural;
            if (area.ActualWidth < 1 || n.Width < 1) return;
            zoom = Math.Min(area.ActualWidth / n.Width, area.ActualHeight / n.Height);
            if (fullW > 0) zoom = Math.Min(1, zoom);   // a small picture standing in for the photo is stretched like the photo will be
            ox = (area.ActualWidth - n.Width * zoom) / 2;
            oy = (area.ActualHeight - n.Height * zoom) / 2;
            Apply();
        }

        double FitZoom { get { Size n = Natural; return Math.Min(1, Math.Min(area.ActualWidth / n.Width, area.ActualHeight / n.Height)); } }

        void SetZoom(double z, Point? at)
        {
            Size n = Natural;
            z = Math.Max(Math.Min(FitZoom, 0.05), Math.Min(16, z));
            Point c = at ?? new Point(area.ActualWidth / 2, area.ActualHeight / 2);
            double px = (c.X - ox) / zoom, py = (c.Y - oy) / zoom;   // the photo point under c
            zoom = z;
            ox = c.X - px * zoom; oy = c.Y - py * zoom;
            fitted = Math.Abs(zoom - FitZoom) < 0.001;
            Place();
        }

        void ZoomStep(int dir)
        {
            if (img.Source == null) return;
            double[] steps = { 0.05, 0.1, 0.25, 0.33, 0.5, 0.67, 0.75, 1, 1.5, 2, 3, 4, 6, 8, 12, 16 };
            double z = zoom;
            double next = dir > 0 ? steps.FirstOrDefault(s => s > z * 1.01) : steps.LastOrDefault(s => s < z * 0.99);
            if (next == 0) next = dir > 0 ? 16 : Math.Min(FitZoom, 0.05);
            SetZoom(next, null);
        }

        /// Keeps the photo centred when smaller than the window and its edges inside when larger.
        void Place()
        {
            Size n = Natural;
            double w = n.Width * zoom, h = n.Height * zoom;
            ox = w <= area.ActualWidth ? (area.ActualWidth - w) / 2 : Math.Min(0, Math.Max(area.ActualWidth - w, ox));
            oy = h <= area.ActualHeight ? (area.ActualHeight - h) / 2 : Math.Min(0, Math.Max(area.ActualHeight - h, oy));
            Apply();
        }

        void Apply()
        {
            Size n = Natural;
            img.Width = Math.Max(1, n.Width * zoom);
            img.Height = Math.Max(1, n.Height * zoom);
            Canvas.SetLeft(img, Math.Round(ox));
            Canvas.SetTop(img, Math.Round(oy));
            zoomText.Text = img.Source != null && HasPhoto ? Math.Round(zoom * 100) + "%" : "";
            UpdateCursor();
        }

        bool CanPan { get { Size n = Natural; return n.Width * zoom > area.ActualWidth + 1 || n.Height * zoom > area.ActualHeight + 1; } }
        void UpdateCursor() { area.Cursor = dragging ? Hands.Closed : CanPan ? Hands.Open : Cursors.Arrow; }

        void OnWheel(object sender, MouseWheelEventArgs e)
        {
            bool navigate = Program.Settings.WheelAction == "Navigate" && Keyboard.Modifiers != ModifierKeys.Control;
            if (navigate) { Go(e.Delta > 0 ? -1 : 1); e.Handled = true; return; }
            if (img.Source == null) return;
            SetZoom(zoom * (e.Delta > 0 ? 1.2 : 1 / 1.2), e.GetPosition(area));
            e.Handled = true;
        }

        void OnDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                if (fitted) SetZoom(1, e.GetPosition(area)); else Fit();
                return;
            }
            if (!CanPan) return;
            dragging = true; dragFrom = e.GetPosition(area); dragOx = ox; dragOy = oy;
            area.CaptureMouse();
            UpdateCursor();
        }

        void OnMove(object sender, MouseEventArgs e)
        {
            if (!dragging) return;
            Point p = e.GetPosition(area);
            ox = dragOx + p.X - dragFrom.X; oy = dragOy + p.Y - dragFrom.Y;
            fitted = false;
            Place();
        }

        // ---------- moving through the photos ----------
        void Go(int d)
        {
            if (photos.Count == 0) return;
            int j = index + d;
            if (j < 0 || j >= photos.Count) return;
            Show(j);
        }

        void UpdateButtons()
        {
            bool has = HasPhoto;
            prevBtn.Visibility = has && index > 0 ? Visibility.Visible : Visibility.Collapsed;
            nextBtn.Visibility = has && index < photos.Count - 1 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var b in new Button[] { zoomOutBtn, zoomInBtn, fitBtn, rotateBtn, deleteBtn, slideBtn, favBtn, locBtn, editBtn, infoBtn }) b.IsEnabled = has;
            favIcon.Text = has && IsFavorite(Current.Path) ? G.HeartFill : G.Heart;
            favIcon.Foreground = has && IsFavorite(Current.Path) ? Brushes.IndianRed : Ui.R("Text");
            if (!has) zoomText.Text = "";
        }

        static bool IsFavorite(string p) { return Program.Settings.Favorites.Contains(p, StringComparer.OrdinalIgnoreCase); }

        void ToggleFavorite()
        {
            if (!HasPhoto || !Program.Settings.EnableFavorites) return;
            var f = Program.Settings.Favorites;
            string p = Current.Path;
            int at = f.FindIndex(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) f.RemoveAt(at); else f.Add(p);
            Program.Settings.Save();
            UpdateButtons();
        }

        void ShowInFolder()
        {
            if (!HasPhoto) return;
            try { Process.Start("explorer.exe", "/select,\"" + Current.Path + "\""); } catch { }
        }

        void DeleteCurrent()
        {
            if (!HasPhoto) return;
            StopSlideshow();
            Photo p = Current;
            if (Program.Settings.ConfirmDelete && !Ui.Ask(main, "Delete this photo?", "\"" + p.Name + "\" will be moved to the Recycle Bin.", "Delete", "Cancel")) return;
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(p.Path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { Ui.Tell(main, "Couldn't delete", ex.Message); return; }
            Library.Remove(p.Path);
            Thumbs.Forget(p.Path);
            preloaded.Remove(p.Path);
            int at = index;
            photos.RemoveAt(at);
            film.ItemsSource = photos.Select((x, i) => new Tile(x, i)).ToList();
            index = -1;
            if (photos.Count == 0) { if (fromGallery && Program.Settings.EnableGallery) main.ShowGallery(); else ShowEmpty(); return; }
            Show(Math.Min(at, photos.Count - 1));
        }

        /// The editor saved a file: show it (a copy is added next to the original).
        public void Saved(string path)
        {
            preloaded.Remove(path);
            int at = photos.FindIndex(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase));
            if (at < 0)
            {
                at = Math.Max(0, index + 1);
                photos.Insert(Math.Min(at, photos.Count), new Photo(path, DateTime.Now));
            }
            film.ItemsSource = photos.Select((x, i) => new Tile(x, i)).ToList();
            index = -1;
            Show(at);
        }

        // ---------- details ----------
        void ToggleInfo()
        {
            if (!Program.Settings.EnableInfoPanel) return;
            bool open = infoPanel.Visibility != Visibility.Visible;
            infoPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            Program.Settings.InfoPanelOpen = open;
            infoBeforeFull = false;   // opened or closed by hand in full screen: kept that way after
            Program.Settings.Save();
        }

        void FillInfo(Photo p, Decoded l)
        {
            info.Children.Clear();
            var d = Details.Read(l != null ? l.Meta : null);
            FileInfo fi = null;
            try { fi = new FileInfo(p.Path); } catch { }
            DateTime when = d.Taken ?? (fi != null ? fi.LastWriteTime : DateTime.MinValue);
            if (when > DateTime.MinValue)
            {
                fileDate.Text = when.ToString("dddd, d MMM yyyy \u00B7 h:mm tt") + (photos.Count > 1 ? "   \u00B7   " + (index + 1) + " of " + photos.Count : "");
                info.Children.Add(Head("Date taken"));
                info.Children.Add(InfoLine(when.ToString("dddd, d MMMM yyyy"), when.ToString("h:mm tt")));
            }
            if (d.Camera != null)
            {
                var cam = new StackPanel();
                cam.Children.Add(Ui.Text(d.Camera, 14, true, "Text"));
                if (!string.IsNullOrEmpty(d.Lens)) cam.Children.Add(Ui.Text(d.Lens, 12, false, "Sub"));
                var row = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
                foreach (string v in new[] { d.Aperture, d.Shutter, d.Iso, d.Focal, d.Exposure })
                    if (!string.IsNullOrEmpty(v)) row.Children.Add(new TextBlock { Text = v, Foreground = Ui.R("Text"), FontSize = 12, Margin = new Thickness(0, 0, 12, 2) });
                cam.Children.Add(row);
                info.Children.Add(Head("Camera"));
                info.Children.Add(Ui.Card(cam, new Thickness(12)));
            }
            if (l != null && l.Bmp != null)
            {
                info.Children.Add(Head("Histogram"));
                var hist = new System.Windows.Shapes.Path { Height = 70, Stretch = Stretch.Fill, Fill = Ui.R("Sub"), Opacity = 0.7 };
                info.Children.Add(Ui.Card(hist, new Thickness(8)));
                var src = Thumbs.Cached(p.Path) ?? l.Bmp;
                Task.Factory.StartNew(() => Histogram(src)).ContinueWith(t => hist.Data = t.Result, TaskScheduler.FromCurrentSynchronizationContext());
            }
            info.Children.Add(Head("File"));
            if (l != null && l.W > 0) info.Children.Add(InfoLine(l.W + " \u00D7 " + l.H, Math.Round(l.W * (double)l.H / 1e6, 1) + " MP"));
            if (fi != null && fi.Exists) info.Children.Add(InfoLine(SizeText(fi.Length), Formats.Kind(p.Path)));
            info.Children.Add(InfoLine(p.Name, null));
            var folder = new TextBlock { Text = System.IO.Path.GetDirectoryName(p.Path), Foreground = Ui.R("Accent"), TextWrapping = TextWrapping.Wrap, Cursor = Cursors.Hand, FontSize = 12, Margin = new Thickness(0, 2, 0, 0), ToolTip = "Show in folder" };
            folder.MouseLeftButtonUp += (s, e) => ShowInFolder();
            info.Children.Add(folder);
            if (d.Lat.HasValue)
            {
                info.Children.Add(Head("Location"));
                string ll = d.Lat.Value.ToString("0.00000", CultureInfo.InvariantCulture) + ", " + d.Lon.Value.ToString("0.00000", CultureInfo.InvariantCulture);
                info.Children.Add(InfoLine(ll, null));
                var map = new TextBlock { Text = "Open in maps", Foreground = Ui.R("Accent"), Cursor = Cursors.Hand, FontSize = 13, Margin = new Thickness(0, 2, 0, 0) };
                double la = d.Lat.Value, lo = d.Lon.Value;
                map.MouseLeftButtonUp += (s, e) =>
                {
                    try { Process.Start("https://www.openstreetmap.org/?mlat=" + la.ToString(CultureInfo.InvariantCulture) + "&mlon=" + lo.ToString(CultureInfo.InvariantCulture) + "#map=15/" + la.ToString(CultureInfo.InvariantCulture) + "/" + lo.ToString(CultureInfo.InvariantCulture)); } catch { }
                };
                info.Children.Add(map);
            }
        }

        static TextBlock Head(string t) { return new TextBlock { Text = t, Foreground = Ui.R("Sub"), FontSize = 12, Margin = new Thickness(0, 16, 0, 6) }; }

        static StackPanel InfoLine(string a, string b)
        {
            var p = new StackPanel();
            p.Children.Add(new TextBlock { Text = a, Foreground = Ui.R("Text"), TextWrapping = TextWrapping.Wrap });
            if (b != null) p.Children.Add(new TextBlock { Text = b, Foreground = Ui.R("Sub"), FontSize = 12 });
            p.Margin = new Thickness(0, 0, 0, 4);
            return p;
        }

        static string SizeText(long n)
        {
            if (n < 1024) return n + " bytes";
            if (n < 1024 * 1024) return (n / 1024.0).ToString("0.#") + " KB";
            return (n / 1048576.0).ToString("0.#") + " MB";
        }

        /// Brightness histogram as a filled shape.
        static Geometry Histogram(BitmapSource s)
        {
            int w, h;
            byte[] px = Images.Pixels(s, out w, out h);
            var bins = new int[64];
            int step = Math.Max(1, (w * h) / 200000) * 4;
            for (int i = 0; i + 2 < px.Length; i += step)
                bins[(px[i] * 19 + px[i + 1] * 183 + px[i + 2] * 54) >> 10]++;
            double max = Math.Max(1, bins.Max());
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(0, 100), true, true);
                for (int i = 0; i < 64; i++) c.LineTo(new Point(i, 100 - Math.Sqrt(bins[i] / max) * 100), true, false);
                c.LineTo(new Point(63, 100), true, false);
            }
            g.Freeze();
            return g;
        }

        // ---------- slideshow ----------
        void StartSlideshow()
        {
            if (!HasPhoto || !Program.Settings.EnableSlideshow) return;
            slideshow = true; paused = false;
            infoBeforeSlides = infoPanel.Visibility == Visibility.Visible;
            infoPanel.Visibility = Visibility.Collapsed;
            if (!main.IsFull) main.ToggleFullScreen();
            slideBar.Visibility = Visibility.Visible;
            SlideBarState();
            slideTimer.Interval = TimeSpan.FromSeconds(Program.Settings.SlideshowSeconds);
            slideTimer.Start();
            SetControls(false);
        }

        void StopSlideshow()
        {
            if (!slideshow) return;
            slideshow = false;
            slideTimer.Stop();
            slideBar.Visibility = Visibility.Collapsed;
            if (main.IsFull) main.ToggleFullScreen();
            if (infoBeforeSlides && Program.Settings.EnableInfoPanel) infoPanel.Visibility = Visibility.Visible;
            SetControls(true);
            Program.Settings.Save();
        }

        void TogglePause()
        {
            paused = !paused;
            if (paused) slideTimer.Stop(); else slideTimer.Start();
            SlideBarState();
        }

        void NextInterval()
        {
            int[] secs = { 2, 3, 5, 10, 20 };
            int at = Array.IndexOf(secs, Program.Settings.SlideshowSeconds);
            Program.Settings.SlideshowSeconds = secs[(at + 1) % secs.Length];
            slideTimer.Interval = TimeSpan.FromSeconds(Program.Settings.SlideshowSeconds);
            SlideBarState();
        }

        void SlideBarState()
        {
            playIcon.Text = paused ? G.Play : G.Pause;
            intervalText.Text = Program.Settings.SlideshowSeconds + " s";
            shuffleIcon.Foreground = Program.Settings.SlideshowShuffle ? Ui.R("Accent") : Ui.R("Sub");
            loopIcon.Foreground = Program.Settings.SlideshowLoop ? Ui.R("Accent") : Ui.R("Sub");
        }

        void SlideNext()
        {
            if (photos.Count < 2) { StopSlideshow(); return; }
            if (Program.Settings.SlideshowShuffle) { int j; do j = rnd.Next(photos.Count); while (j == index); Show(j); return; }
            if (index + 1 < photos.Count) Show(index + 1);
            else if (Program.Settings.SlideshowLoop) Show(0);
            else StopSlideshow();
        }

        // ---------- controls on and off ----------
        bool HidesControls { get { return slideshow || main.IsFull || Program.Settings.AutoHideControls; } }

        void Awake()
        {
            if (!HidesControls) return;
            if (!slideshow) SetControls(true);
            if (slideshow) slideBar.Visibility = Visibility.Visible;
            idle.Stop(); idle.Start();
        }

        bool IsMouseOverControls() { return toolbar.IsMouseOver || filmHost.IsMouseOver || slideBar.IsMouseOver || exitFullBtn.IsMouseOver; }

        void SetControls(bool on)
        {
            bool fullOnly = main.IsFull && !slideshow;   // full screen: no bars, only the exit button
            exitFullBtn.Visibility = fullOnly && on ? Visibility.Visible : Visibility.Collapsed;
            bool showBars = on && !slideshow && !fullOnly;
            toolbar.Visibility = showBars || (!HidesControls && !fullOnly) ? Visibility.Visible : Visibility.Collapsed;
            filmHost.Visibility = (showBars || (!HidesControls && !fullOnly)) && Program.Settings.ShowFilmstrip && photos.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            if (slideshow && !on) slideBar.Visibility = Visibility.Collapsed;
            prevBtn.Opacity = nextBtn.Opacity = on ? 1 : 0;
        }

        public void FullScreenChanged(bool full)
        {
            // the details panel steps aside in full screen, as in the slideshow, and comes back after
            if (full) { infoBeforeFull = infoPanel.Visibility == Visibility.Visible; infoPanel.Visibility = Visibility.Collapsed; }
            else if (infoBeforeFull && Program.Settings.EnableInfoPanel) { infoPanel.Visibility = Visibility.Visible; infoBeforeFull = false; }
            fullIcon.Text = full ? G.ExitFull : G.FullScreen;
            fullBtn.ToolTip = full ? "Leave full screen (F11)" : "Full screen (F11)";
            SetControls(true);
            if (full) { idle.Stop(); idle.Start(); }
        }

        public void FeaturesChanged()
        {
            var s = Program.Settings;
            backBtn.Visibility = s.EnableGallery ? Visibility.Visible : Visibility.Collapsed;
            slideBtn.Visibility = s.EnableSlideshow ? Visibility.Visible : Visibility.Collapsed;
            infoBtn.Visibility = s.EnableInfoPanel ? Visibility.Visible : Visibility.Collapsed;
            if (!s.EnableInfoPanel) infoPanel.Visibility = Visibility.Collapsed;
            favBtn.Visibility = s.EnableFavorites ? Visibility.Visible : Visibility.Collapsed;
            editBtn.Visibility = s.EnableEditor ? Visibility.Visible : Visibility.Collapsed;
            filmHost.Visibility = s.ShowFilmstrip && photos.Count > 1 && !main.IsFull ? Visibility.Visible : Visibility.Collapsed;
        }

        // ---------- keys ----------
        public void Key(KeyEventArgs e)
        {
            var mod = Keyboard.Modifiers;
            bool ctrl = mod == ModifierKeys.Control;
            e.Handled = true;
            switch (e.Key)
            {
                case System.Windows.Input.Key.Left: case System.Windows.Input.Key.PageUp: if (slideshow) SlideBack(); else Go(-1); break;
                case System.Windows.Input.Key.Right: case System.Windows.Input.Key.PageDown: if (slideshow) SlideNext(); else Go(1); break;
                case System.Windows.Input.Key.Home: Show(0); break;
                case System.Windows.Input.Key.End: Show(photos.Count - 1); break;
                case System.Windows.Input.Key.OemPlus: case System.Windows.Input.Key.Add: ZoomStep(1); break;
                case System.Windows.Input.Key.OemMinus: case System.Windows.Input.Key.Subtract: ZoomStep(-1); break;
                case System.Windows.Input.Key.D0: case System.Windows.Input.Key.NumPad0: if (ctrl) Fit(); else e.Handled = false; break;
                case System.Windows.Input.Key.D1: case System.Windows.Input.Key.NumPad1: if (ctrl) SetZoom(1, null); else e.Handled = false; break;
                case System.Windows.Input.Key.R: if (ctrl && HasPhoto) { turn = (turn + 90) % 360; ShowBitmap(true); } else e.Handled = false; break;
                case System.Windows.Input.Key.Delete: DeleteCurrent(); break;
                case System.Windows.Input.Key.F: if (mod == ModifierKeys.None) ToggleFavorite(); else e.Handled = false; break;
                case System.Windows.Input.Key.I: if (mod == ModifierKeys.None) ToggleInfo(); else e.Handled = false; break;
                case System.Windows.Input.Key.E: if (mod == ModifierKeys.None && HasPhoto) main.OpenEditor(Current.Path); else e.Handled = false; break;
                case System.Windows.Input.Key.Space: if (slideshow) TogglePause(); else StartSlideshow(); break;
                case System.Windows.Input.Key.Escape:
                    if (slideshow) StopSlideshow();
                    else if (main.IsFull) main.ToggleFullScreen();
                    else if (Program.Settings.EnableGallery) main.ShowGallery();
                    break;
                default: e.Handled = false; break;
            }
        }

        void SlideBack() { if (index > 0) Show(index - 1); }
    }
}
