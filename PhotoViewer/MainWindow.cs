using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PhotoViewer
{
    /// The window: one of four screens at a time (gallery, viewer, editor, settings).
    sealed class MainWindow : Window
    {
        readonly Grid root = new Grid();
        GalleryView gallery;
        ViewerView viewer;
        EditorView editor;
        SettingsView settings;
        FrameworkElement current, beforeSettings;
        bool full;
        WindowState fullWasState;

        public MainWindow(string file)
        {
            var s = Program.Settings;
            Title = "Photo Viewer";
            Background = Ui.R("Bg");
            Foreground = Ui.R("Text");
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            FontSize = 14;
            MinWidth = 640; MinHeight = 420;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            // never larger than the screen's free area (small or scaled screens), so the title bar stays reachable
            var work = SystemParameters.WorkArea;
            Width = Math.Min(Math.Max(MinWidth, s.WinW), work.Width); Height = Math.Min(Math.Max(MinHeight, s.WinH), work.Height);
            if (s.WinX >= 0 && s.WinY >= 0 && OnScreen(s.WinX, s.WinY, s.WinW, s.WinH)) { WindowStartupLocation = WindowStartupLocation.Manual; Left = s.WinX; Top = s.WinY; }
            else WindowStartupLocation = WindowStartupLocation.CenterScreen;
            if (s.WinMax) WindowState = WindowState.Maximized;
            Content = root;
            AllowDrop = true;
            SourceInitialized += (o, e) => Ui.TitleBar(this);
            Ui.NoFlash(this);
            PreviewKeyDown += OnKey;
            Drop += OnDrop;
            Closing += (o, e) => SavePlacement();

            if (file != null) OpenFile(file);
            else if (s.EnableGallery) ShowGallery();
            else { Viewer.ShowEmpty(); Show(viewer); }
        }

        static bool OnScreen(int x, int y, int w, int h)
        {
            return x + 100 < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth && y + 50 < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight
                && x + w > SystemParameters.VirtualScreenLeft + 100 && y > SystemParameters.VirtualScreenTop - 20;
        }

        void SavePlacement()
        {
            var s = Program.Settings;
            if (full) { WindowStyle = WindowStyle.SingleBorderWindow; WindowState = fullWasState; }
            s.WinMax = WindowState == WindowState.Maximized;
            var r = s.WinMax ? RestoreBounds : new Rect(Left, Top, Width, Height);
            if (!r.IsEmpty) { s.WinX = (int)r.X; s.WinY = (int)r.Y; s.WinW = (int)r.Width; s.WinH = (int)r.Height; }
            s.Save();
        }

        public ViewerView Viewer { get { if (viewer == null) viewer = new ViewerView(this); return viewer; } }

        void Show(FrameworkElement view)
        {
            if (current == view) return;
            if (!root.Children.Contains(view)) root.Children.Add(view);
            foreach (UIElement c in root.Children) c.Visibility = c == view ? Visibility.Visible : Visibility.Collapsed;
            current = view;
            view.Focus();
            Keyboard.Focus(view);
        }

        public bool InViewer { get { return current == viewer && viewer != null; } }

        public void ShowGallery()
        {
            if (!Program.Settings.EnableGallery) return;
            if (viewer != null) viewer.Leave();
            if (gallery == null) gallery = new GalleryView(this);
            Show(gallery);
            Title = "Photo Viewer";
            gallery.Shown();
        }

        /// Opens one photo with the others of its folder.
        public void OpenFile(string file)
        {
            var list = Library.Siblings(file);
            int i = list.FindIndex(p => string.Equals(p.Path, file, StringComparison.OrdinalIgnoreCase));
            Viewer.Open(list, Math.Max(0, i), false);
            Show(viewer);
        }

        /// Opens a photo of the gallery, with the gallery's list.
        public void OpenFromGallery(List<Photo> list, int index)
        {
            Viewer.Open(list, index, true);
            Show(viewer);
        }

        public void BackToViewer()
        {
            if (viewer != null && viewer.HasPhoto) Show(viewer);
            else if (Program.Settings.EnableGallery) ShowGallery();
            else { Viewer.ShowEmpty(); Show(viewer); }
        }

        public void OpenEditor(string path)
        {
            if (!Program.Settings.EnableEditor) return;
            if (full) ToggleFullScreen();
            if (editor == null) editor = new EditorView(this);
            Show(editor);
            editor.Open(path);
        }

        /// After the editor saved: the viewer shows the new file.
        public void EditorDone(string savedPath)
        {
            if (savedPath != null)
            {
                Thumbs.Forget(savedPath);
                ExifDate.Forget(savedPath);
                if (viewer != null) viewer.Saved(savedPath);
            }
            BackToViewer();
        }

        public void OpenSettings()
        {
            if (full) ToggleFullScreen();
            if (current != settings) beforeSettings = current;
            if (settings == null) settings = new SettingsView(this);
            settings.Fill();
            Show(settings);
        }

        public void CloseSettings()
        {
            if (beforeSettings == gallery && gallery != null && Program.Settings.EnableGallery) ShowGallery();
            else BackToViewer();
        }

        /// A feature was switched on or off in Settings.
        public void FeaturesChanged()
        {
            if (viewer != null) viewer.FeaturesChanged();
            if (gallery != null) gallery.FeaturesChanged();
        }

        public void FoldersChanged() { if (gallery != null) gallery.Reload(true); }

        public bool IsFull { get { return full; } }

        public void ToggleFullScreen()
        {
            if (!full)
            {
                fullWasState = WindowState;
                WindowStyle = WindowStyle.None;
                if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;   // let the next line cover the taskbar
                WindowState = WindowState.Maximized;
                full = true;
            }
            else
            {
                WindowStyle = WindowStyle.SingleBorderWindow;
                WindowState = fullWasState;
                full = false;
            }
            if (viewer != null) viewer.FullScreenChanged(full);
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F11) { if (current == viewer) ToggleFullScreen(); e.Handled = true; return; }
            if (Keyboard.FocusedElement is TextBox && e.Key != Key.Escape) return;
            if (current == viewer && viewer != null) viewer.Key(e);
            else if (current == editor && editor != null) editor.Key(e);
            else if (current == gallery && gallery != null) gallery.Key(e);
            else if (current == settings && e.Key == Key.Escape) { CloseSettings(); e.Handled = true; }
            if (!e.Handled && e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control && current != editor) { PickFile(); e.Handled = true; }
        }

        public void PickFile()
        {
            var d = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Open a photo",
                Filter = "Photos|" + string.Join(";", Formats.Extensions.Select(x => "*" + x)) + "|All files|*.*"
            };
            if (d.ShowDialog(this) == true) OpenFile(d.FileName);
        }

        void OnDrop(object sender, DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return;
            string f = files.FirstOrDefault(x => File.Exists(x) && Formats.IsPhoto(x));
            if (f != null) OpenFile(f);
        }
    }
}
