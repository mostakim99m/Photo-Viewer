using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace PhotoViewer
{
    /// A line of the gallery: a month heading or a row of photos (so only the rows on screen are made).
    sealed class GalleryRow
    {
        public string Header { get; set; }
        public List<Tile> Tiles { get; set; }
        public double Size { get; set; }
        public Visibility HeaderVis { get { return Header != null ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility TilesVis { get { return Tiles != null ? Visibility.Visible : Visibility.Collapsed; } }
    }

    /// Photos of the chosen folders, newest first and grouped by month; favourites; search and sort.
    sealed class GalleryView : Grid
    {
        readonly MainWindow main;
        readonly ListBox nav = new ListBox();
        readonly ListBox grid = new ListBox();
        readonly TextBlock title, subtitle, message;
        readonly TextBox search = new TextBox { Width = 220 };
        readonly ComboBox sort = new ComboBox { Width = 150, Margin = new Thickness(8, 0, 0, 0) };
        readonly ProgressBar busy = new ProgressBar { IsIndeterminate = true, Height = 3, VerticalAlignment = VerticalAlignment.Top, BorderThickness = new Thickness(0), Visibility = Visibility.Collapsed };
        readonly Button addFolderBig;
        List<Photo> shown = new List<Photo>();
        List<Photo> source = new List<Photo>();
        string place = "all";   // all, fav, or a folder path
        int serial;
        double lastWidth;
        bool loaded;

        public GalleryView(MainWindow m)
        {
            main = m;
            Focusable = true; FocusVisualStyle = null;
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            ColumnDefinitions.Add(new ColumnDefinition());

            // ---- sidebar ----
            var side = new DockPanel { Background = Ui.R("Bar") };
            var top = new StackPanel { Margin = new Thickness(16, 16, 16, 8) };
            top.Children.Add(Ui.Text("Photo Viewer", 18, true, "Text"));
            DockPanel.SetDock(top, Dock.Top);
            side.Children.Add(top);
            var bottom = new StackPanel { Margin = new Thickness(8) };
            var open = new Button { Style = Ui.S("Flat"), Content = Ui.IconLabel(G.Open, "Open a photo"), HorizontalContentAlignment = HorizontalAlignment.Left, ToolTip = "Ctrl+O" };
            open.Click += (s, e) => main.PickFile();
            var settings = new Button { Style = Ui.S("Flat"), Content = Ui.IconLabel(G.Settings, "Settings"), HorizontalContentAlignment = HorizontalAlignment.Left };
            settings.Click += (s, e) => main.OpenSettings();
            foreach (var b in new[] { open, settings }) { b.HorizontalAlignment = HorizontalAlignment.Stretch; ((StackPanel)b.Content).HorizontalAlignment = HorizontalAlignment.Left; bottom.Children.Add(b); }
            DockPanel.SetDock(bottom, Dock.Bottom);
            side.Children.Add(bottom);
            nav.ItemContainerStyle = (Style)XamlReader.Parse(@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ListBoxItem'>
                <Setter Property='Foreground' Value='" + Theme.Text + @"'/><Setter Property='Cursor' Value='Hand'/><Setter Property='FocusVisualStyle' Value='{x:Null}'/>
                <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'>
                  <Border x:Name='b' Background='Transparent' CornerRadius='6' Padding='12,8' Margin='8,1'><ContentPresenter/></Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='" + Theme.Hover + @"'/></Trigger>
                    <Trigger Property='IsSelected' Value='True'><Setter TargetName='b' Property='Background' Value='" + Theme.Hover + @"'/><Setter Property='FontWeight' Value='SemiBold'/></Trigger>
                    <Trigger Property='IsEnabled' Value='False'><Setter Property='Foreground' Value='" + Theme.Sub + @"'/></Trigger>
                  </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>");
            ScrollViewer.SetHorizontalScrollBarVisibility(nav, ScrollBarVisibility.Disabled);
            nav.SelectionChanged += (s, e) =>
            {
                var it = nav.SelectedItem as ListBoxItem;
                if (it == null || !(it.Tag is string)) return;
                place = (string)it.Tag;
                Reload(false);
            };
            side.Children.Add(nav);
            Children.Add(side);

            // ---- main area ----
            var body = new Grid { Background = Ui.R("Bg") };
            Grid.SetColumn(body, 1);
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition());
            var head = new Grid { Margin = new Thickness(24, 16, 24, 8) };
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var names = new StackPanel();
            title = Ui.Text("All photos", 24, true, "Text");
            subtitle = Ui.Text("", 13, false, "Sub");
            names.Children.Add(title); names.Children.Add(subtitle);
            head.Children.Add(names);
            var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var searchHost = new Grid();
            searchHost.Children.Add(search);
            var hint = new TextBlock { Text = "Search by name", Foreground = Ui.R("Sub"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            searchHost.Children.Add(hint);
            search.TextChanged += (s, e) => { hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Apply(); };
            tools.Children.Add(searchHost);
            sort.Items.Add("Newest first"); sort.Items.Add("Oldest first"); sort.Items.Add("Name");
            sort.SelectedIndex = Program.Settings.Sort == "DateAsc" ? 1 : Program.Settings.Sort == "Name" ? 2 : 0;
            sort.SelectionChanged += (s, e) =>
            {
                Program.Settings.Sort = sort.SelectedIndex == 1 ? "DateAsc" : sort.SelectedIndex == 2 ? "Name" : "DateDesc";
                Program.Settings.Save();
                Apply();
            };
            tools.Children.Add(sort);
            var refresh = Ui.Icon(G.Refresh, "Look for new photos (F5)", () => Reload(true));
            refresh.Margin = new Thickness(6, 0, 0, 0);
            tools.Children.Add(refresh);
            Grid.SetColumn(tools, 1);
            head.Children.Add(tools);
            body.Children.Add(head);

            grid.ItemTemplate = (DataTemplate)XamlReader.Parse(@"<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
              <Grid>
                <TextBlock Text='{Binding Header}' Visibility='{Binding HeaderVis}' FontSize='16' FontWeight='SemiBold' Margin='4,18,0,8' Foreground='" + Theme.Text + @"'/>
                <ItemsControl ItemsSource='{Binding Tiles}' Visibility='{Binding TilesVis}'>
                  <ItemsControl.ItemsPanel><ItemsPanelTemplate><StackPanel Orientation='Horizontal'/></ItemsPanelTemplate></ItemsControl.ItemsPanel>
                  <ItemsControl.ItemTemplate><DataTemplate>
                    <Border Width='{Binding TileSize}' Height='{Binding TileSize}' Margin='2' CornerRadius='6' Background='" + Theme.Card + @"' Cursor='Hand' ToolTip='{Binding Name}'>
                      <Grid>
                        <Image Source='{Binding Thumb}' Stretch='UniformToFill'/>
                        <TextBlock Text='&#xEB52;' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' Foreground='IndianRed' FontSize='14' Margin='6' HorizontalAlignment='Right' VerticalAlignment='Bottom' Visibility='{Binding FavVis}'/>
                      </Grid></Border>
                  </DataTemplate></ItemsControl.ItemTemplate>
                </ItemsControl></Grid></DataTemplate>");
            grid.ItemContainerStyle = (Style)XamlReader.Parse(@"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ListBoxItem'>
                <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'><ContentPresenter/></ControlTemplate></Setter.Value></Setter></Style>");
            VirtualizingPanel.SetIsVirtualizing(grid, true);
            VirtualizingPanel.SetVirtualizationMode(grid, VirtualizationMode.Recycling);
            VirtualizingPanel.SetScrollUnit(grid, ScrollUnit.Pixel);
            ScrollViewer.SetHorizontalScrollBarVisibility(grid, ScrollBarVisibility.Disabled);
            grid.Margin = new Thickness(20, 0, 8, 0);
            grid.Focusable = false;
            grid.PreviewMouseLeftButtonUp += (s, e) =>
            {
                var fe = e.OriginalSource as FrameworkElement;
                while (fe != null && !(fe.DataContext is Tile)) fe = VisualTreeHelper.GetParent(fe) as FrameworkElement;
                if (fe == null) return;
                var t = (Tile)fe.DataContext;
                int i = shown.IndexOf(t.Photo);
                if (i >= 0) main.OpenFromGallery(shown, i);
            };
            grid.SizeChanged += (s, e) => { if (Math.Abs(grid.ActualWidth - lastWidth) > 8) Rows(); };
            grid.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) => { if (Math.Abs(e.VerticalChange) > 0) Thumbs.Trim(240); }));
            Grid.SetRow(grid, 1);
            body.Children.Add(grid);

            var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            message = new TextBlock { Foreground = Ui.R("Sub"), FontSize = 15, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
            addFolderBig = Ui.TextButton("Add a folder", "AccentButton", () => AddFolder());
            addFolderBig.Margin = new Thickness(0, 14, 0, 0); addFolderBig.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(message); empty.Children.Add(addFolderBig);
            Grid.SetRow(empty, 1);
            body.Children.Add(empty);
            Grid.SetRowSpan(busy, 2);
            body.Children.Add(busy);
            Children.Add(body);

            if (!Program.Settings.FoldersInitialized)
            {
                Program.Settings.Folders = AppSettings.DefaultFolders();
                Program.Settings.FoldersInitialized = true;
                Program.Settings.Save();
            }
            FillNav();
        }

        void FillNav()
        {
            nav.Items.Clear();
            nav.Items.Add(new ListBoxItem { Content = Ui.IconLabel(G.Photos, "All photos"), Tag = "all" });
            if (Program.Settings.EnableFavorites) nav.Items.Add(new ListBoxItem { Content = Ui.IconLabel(G.Heart, "Favourites"), Tag = "fav" });
            nav.Items.Add(new ListBoxItem { Content = new TextBlock { Text = "Folders", Foreground = Ui.R("Sub"), FontSize = 12 }, IsEnabled = false, Margin = new Thickness(0, 12, 0, 0) });
            foreach (string f in Program.Settings.Folders)
            {
                string folder = f;
                var item = new ListBoxItem { Content = Ui.IconLabel(G.Folder, Path.GetFileName(f.TrimEnd('\\')) == "" ? f : Path.GetFileName(f.TrimEnd('\\'))), Tag = f, ToolTip = f };
                var menu = new ContextMenu();
                var rm = new MenuItem { Header = "Remove from the gallery" };
                rm.Click += (s, e) => RemoveFolder(folder);
                var ex = new MenuItem { Header = "Open in File Explorer" };
                ex.Click += (s, e) => { try { System.Diagnostics.Process.Start("explorer.exe", "\"" + folder + "\""); } catch { } };
                menu.Items.Add(ex); menu.Items.Add(rm);
                item.ContextMenu = menu;
                nav.Items.Add(item);
            }
            var add = new ListBoxItem { Content = Ui.IconLabel(G.Add, "Add a folder"), Tag = null };
            add.PreviewMouseLeftButtonUp += (s, e) => { e.Handled = true; AddFolder(); };
            nav.Items.Add(add);
            foreach (ListBoxItem it in nav.Items) if (it.Tag is string && (string)it.Tag == place) { nav.SelectedItem = it; return; }
            place = "all";
            nav.SelectedIndex = 0;
        }

        public void Shown()
        {
            if (!loaded) { loaded = true; Reload(false); }
            Focus();
        }

        public void FeaturesChanged() { FillNav(); Rows(); }

        void AddFolder()
        {
            using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = "Choose a folder with photos. Its sub-folders are included.", ShowNewFolderButton = false })
            {
                if (d.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                string f = d.SelectedPath;
                if (!Program.Settings.Folders.Contains(f, StringComparer.OrdinalIgnoreCase)) { Program.Settings.Folders.Add(f); Program.Settings.Save(); }
                place = f;
                FillNav();
                Reload(false);
            }
        }

        void RemoveFolder(string f)
        {
            Program.Settings.Folders.RemoveAll(x => string.Equals(x, f, StringComparison.OrdinalIgnoreCase));
            Program.Settings.Save();
            Library.Forget(f);
            if (string.Equals(place, f, StringComparison.OrdinalIgnoreCase)) place = "all";
            FillNav();
            Reload(false);
        }

        /// Finds the photos (in the background) and shows them.
        public void Reload(bool refresh)
        {
            if (refresh) FillNav();
            int my = ++serial;
            string where = place;
            var folders = Program.Settings.Folders.ToList();
            var favs = Program.Settings.Favorites.ToList();
            title.Text = where == "all" ? "All photos" : where == "fav" ? "Favourites" : Path.GetFileName(where.TrimEnd('\\'));
            subtitle.Text = "Looking for photos\u2026";
            busy.Visibility = Visibility.Visible;
            message.Text = ""; addFolderBig.Visibility = Visibility.Collapsed;
            Task.Factory.StartNew(() =>
            {
                if (where == "fav") return favs.Where(File.Exists).Select(p => new Photo(p, ExifDate.Get(p))).ToList();
                if (where == "all") return Library.All(folders, refresh);
                return Library.Folder(where, refresh).ToList();
            }).ContinueWith(t =>
            {
                if (my != serial) return;
                busy.Visibility = Visibility.Collapsed;
                source = t.Exception == null ? t.Result : new List<Photo>();
                Apply();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// Search and sort.
        void Apply()
        {
            IEnumerable<Photo> q = source;
            string s = search.Text.Trim();
            if (s.Length > 0) q = q.Where(p => p.Name.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0);
            if (Program.Settings.Sort == "DateAsc") q = q.OrderBy(p => p.Date);
            else if (Program.Settings.Sort == "Name") q = q.OrderBy(p => p.Name, Natural.Instance);
            else q = q.OrderByDescending(p => p.Date);
            shown = q.ToList();
            subtitle.Text = shown.Count == 1 ? "1 photo" : shown.Count.ToString("N0") + " photos";
            if (shown.Count == 0)
            {
                bool noFolders = Program.Settings.Folders.Count == 0 && place == "all";
                message.Text = noFolders ? "Add a folder to see its photos here." : place == "fav" ? "No favourites yet. Press F or the heart on a photo to add it." : s.Length > 0 ? "No photo names match \"" + s + "\"." : "No photos here.";
                addFolderBig.Visibility = noFolders ? Visibility.Visible : Visibility.Collapsed;
            }
            else { message.Text = ""; addFolderBig.Visibility = Visibility.Collapsed; }
            Rows();
        }

        /// Cuts the photos into rows that fill the width (and month headings when sorted by date).
        void Rows()
        {
            double width = grid.ActualWidth - 24;
            if (width < 100) width = 900;
            lastWidth = grid.ActualWidth;
            int cols = Math.Max(2, (int)(width / 184));
            double size = Math.Floor(width / cols) - 4;
            var rows = new List<GalleryRow>();
            bool byDate = Program.Settings.Sort != "Name";
            string month = null;
            var row = new List<Tile>();
            Action flush = () => { if (row.Count > 0) { rows.Add(new GalleryRow { Tiles = row, Size = size }); row = new List<Tile>(); } };
            for (int i = 0; i < shown.Count; i++)
            {
                Photo p = shown[i];
                if (byDate)
                {
                    string m = p.Date.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
                    if (m != month) { flush(); month = m; rows.Add(new GalleryRow { Header = m }); }
                }
                row.Add(new GalleryTile(p, i, size));
                if (row.Count == cols) flush();
            }
            flush();
            grid.ItemsSource = rows;
        }

        public void Key(KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.F5) { Reload(true); e.Handled = true; }
            else if (e.Key == System.Windows.Input.Key.F && Keyboard.Modifiers == ModifierKeys.Control) { search.Focus(); e.Handled = true; }
            else if (e.Key == System.Windows.Input.Key.Escape && search.Text.Length > 0) { search.Text = ""; e.Handled = true; }
        }
    }

    /// A gallery photo: a tile with a size and a favourite mark.
    sealed class GalleryTile : Tile
    {
        public double TileSize { get; private set; }
        public GalleryTile(Photo p, int i, double size) : base(p, i) { TileSize = size; }
        public Visibility FavVis { get { return Favorite ? Visibility.Visible : Visibility.Collapsed; } }
    }
}
