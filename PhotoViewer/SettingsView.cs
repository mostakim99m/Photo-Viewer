using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PhotoViewer
{
    /// Settings: features that can be switched off, viewing, folders, about.
    sealed class SettingsView : Grid
    {
        readonly MainWindow main;
        readonly StackPanel body = new StackPanel { Margin = new Thickness(32, 8, 32, 32), MaxWidth = 760 };

        public SettingsView(MainWindow m)
        {
            main = m;
            Focusable = true; FocusVisualStyle = null;
            Background = Ui.R("Bg");
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8) };
            bar.Children.Add(Ui.Icon(G.Back, "Back (Esc)", () => main.CloseSettings()));
            var t = Ui.Text("Settings", 22, true, "Text");
            t.Margin = new Thickness(12, 0, 0, 0);
            bar.Children.Add(t);
            Children.Add(bar);
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body };
            Grid.SetRow(sv, 1);
            Children.Add(sv);
        }

        public void Fill()
        {
            var s = Program.Settings;
            body.Children.Clear();

            Section("Features", "Switch off what you don't use for a smaller, faster viewer.");
            Switch("Gallery", "Your folders by month. Off: the app opens straight to the viewer.", s.EnableGallery, v => { s.EnableGallery = v; Changed(true); });
            Switch("Editor", "Crop, turn, light and colour, filters.", s.EnableEditor, v => { s.EnableEditor = v; Changed(true); });
            Switch("Slideshow", null, s.EnableSlideshow, v => { s.EnableSlideshow = v; Changed(true); });
            Switch("Details panel", "Camera, histogram, file and location.", s.EnableInfoPanel, v => { s.EnableInfoPanel = v; Changed(true); });
            Switch("Favourites", null, s.EnableFavorites, v => { s.EnableFavorites = v; Changed(true); });

            Section("Viewing", null);
            Choice("Mouse wheel", new[] { "Zooms", "Goes to the next or previous photo (Ctrl+wheel zooms)" }, s.WheelAction == "Navigate" ? 1 : 0, i => { s.WheelAction = i == 1 ? "Navigate" : "Scroll"; Changed(false); });
            Choice("A photo opens", new[] { "Fitted to the window", "At its real size" }, s.DefaultZoom == "Actual" ? 1 : 0, i => { s.DefaultZoom = i == 1 ? "Actual" : "Fit"; Changed(false); });
            Choice("Theme", new[] { "Follow Windows", "Light", "Dark" }, s.ThemeMode == "Light" ? 1 : s.ThemeMode == "Dark" ? 2 : 0, i =>
            {
                s.ThemeMode = i == 1 ? "Light" : i == 2 ? "Dark" : "System";
                Changed(false);
                Ui.Tell(main, "Theme", "The new theme is used the next time Photo Viewer opens.");
            });
            Switch("Filmstrip", "Small pictures of the other photos under the viewer.", s.ShowFilmstrip, v => { s.ShowFilmstrip = v; Changed(true); });
            Switch("Hide the controls while the mouse rests", null, s.AutoHideControls, v => { s.AutoHideControls = v; Changed(false); });
            Switch("Ask before deleting a photo", null, s.ConfirmDelete, v => { s.ConfirmDelete = v; Changed(false); });
            Switch("Ask before Save replaces a photo", null, s.ConfirmOverwrite, v => { s.ConfirmOverwrite = v; Changed(false); });

            if (s.EnableGallery)
            {
                Section("Gallery folders", "Photos in these folders and their sub-folders appear in the gallery.");
                var list = new StackPanel();
                foreach (string f in s.Folders)
                {
                    string folder = f;
                    var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
                    row.ColumnDefinitions.Add(new ColumnDefinition());
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var name = Ui.IconLabel(G.Folder, f);
                    ((TextBlock)name.Children[1]).Foreground = Ui.R("Text");
                    row.Children.Add(name);
                    var rm = Ui.Icon(G.Remove, "Remove from the gallery (the photos stay on disk)", () =>
                    {
                        s.Folders.RemoveAll(x => string.Equals(x, folder, StringComparison.OrdinalIgnoreCase));
                        Library.Forget(folder);
                        s.Save(); main.FoldersChanged(); Fill();
                    });
                    Grid.SetColumn(rm, 1);
                    row.Children.Add(rm);
                    list.Children.Add(row);
                }
                if (s.Folders.Count == 0) list.Children.Add(Ui.Text("No folders yet.", 13, false, "Sub"));
                var add = Ui.TextButton("Add a folder", "CardButton", () =>
                {
                    using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = "Choose a folder with photos. Its sub-folders are included.", ShowNewFolderButton = false })
                    {
                        if (d.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                        if (!s.Folders.Contains(d.SelectedPath, StringComparer.OrdinalIgnoreCase)) s.Folders.Add(d.SelectedPath);
                        s.Save(); main.FoldersChanged(); Fill();
                    }
                });
                add.HorizontalAlignment = HorizontalAlignment.Left; add.Margin = new Thickness(0, 8, 0, 0); add.Padding = new Thickness(14, 7, 14, 7);
                list.Children.Add(add);
                body.Children.Add(Ui.Card(list, new Thickness(16)));
            }

            Section("About", null);
            var about = new StackPanel();
            about.Children.Add(Ui.Text("Photo Viewer " + Program.Version, 16, true, "Text"));
            about.Children.Add(new TextBlock { Text = "A fast photo viewer with a gallery, editor and slideshow. Opens JPEG, PNG, GIF, BMP, TIFF and, with the Windows extensions installed, HEIC, WebP, AVIF and RAW.", TextWrapping = TextWrapping.Wrap, Foreground = Ui.R("Sub"), Margin = new Thickness(0, 6, 0, 10) });
            about.Children.Add(Ui.Text("Developed by Mostakim Alam", 14, true, "Accent"));
            body.Children.Add(Ui.Card(about, new Thickness(16)));
        }

        void Changed(bool features)
        {
            Program.Settings.Save();
            if (features) { main.FeaturesChanged(); Fill(); }
        }

        void Section(string title, string sub)
        {
            body.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Ui.R("Text"), Margin = new Thickness(0, 24, 0, sub == null ? 10 : 2) });
            if (sub != null) body.Children.Add(new TextBlock { Text = sub, Foreground = Ui.R("Sub"), FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        }

        void Switch(string label, string sub, bool on, Action<bool> set)
        {
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = label, Foreground = Ui.R("Text") });
            if (sub != null) text.Children.Add(new TextBlock { Text = sub, Foreground = Ui.R("Sub"), FontSize = 12, TextWrapping = TextWrapping.Wrap });
            var cb = new CheckBox { Style = Ui.S("Switch"), Content = text, IsChecked = on };
            cb.Checked += (s, e) => set(true);
            cb.Unchecked += (s, e) => set(false);
            body.Children.Add(Row(cb));
        }

        void Choice(string label, string[] options, int selected, Action<int> set)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new TextBlock { Text = label, Foreground = Ui.R("Text"), VerticalAlignment = VerticalAlignment.Center });
            var cb = new ComboBox { MinWidth = 220, MaxWidth = 380 };
            foreach (string o in options) cb.Items.Add(o);
            cb.SelectedIndex = selected;
            cb.SelectionChanged += (s, e) => set(cb.SelectedIndex);
            Grid.SetColumn(cb, 1);
            g.Children.Add(cb);
            body.Children.Add(Row(g));
        }

        static Border Row(UIElement child)
        {
            var b = Ui.Card(child, new Thickness(16, 12, 16, 12));
            b.Margin = new Thickness(0, 0, 0, 4);
            return b;
        }
    }
}
