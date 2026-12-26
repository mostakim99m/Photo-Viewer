using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace PhotoViewer
{
    /// Small builders so the screens read simply.
    static class Ui
    {
        public static Brush R(string key) { return (Brush)Application.Current.Resources[key]; }
        public static Style S(string key) { return (Style)Application.Current.Resources[key]; }

        public static TextBlock Glyph(string g, double size)
        {
            return new TextBlock { Text = g, FontFamily = new FontFamily(Theme.Icons), FontSize = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }

        public static TextBlock Text(string s, double size, bool bold, string brush)
        {
            var t = new TextBlock { Text = s, FontSize = size, Foreground = R(brush), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            if (bold) t.FontWeight = FontWeights.SemiBold;
            return t;
        }

        /// A flat icon button with a tooltip (and its shortcut, when there is one).
        public static Button Icon(string glyph, string tip, Action click)
        {
            var b = new Button { Style = S("Flat"), Content = Glyph(glyph, 16), ToolTip = tip, Width = 40, Height = 36, Padding = new Thickness(0) };
            b.Click += (s, e) => click();
            return b;
        }

        public static Button TextButton(string text, string style, Action click)
        {
            var b = new Button { Style = S(style), Content = new TextBlock { Text = text } };
            b.Click += (s, e) => click();
            return b;
        }

        /// An icon and a label side by side (sidebar entries, editor tools).
        public static StackPanel IconLabel(string glyph, string label)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            p.Children.Add(Glyph(glyph, 15));
            var t = new TextBlock { Text = label, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            p.Children.Add(t);
            return p;
        }

        public static Border Card(UIElement child, Thickness pad)
        {
            return new Border { Background = R("Card"), BorderBrush = R("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = pad, Child = child };
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        /// Title bar in the app's light or dark colours.
        public static void TitleBar(Window w)
        {
            try
            {
                IntPtr h = new WindowInteropHelper(w).EnsureHandle();
                int dark = Theme.Dark ? 1 : 0;
                if (DwmSetWindowAttribute(h, 20, ref dark, 4) != 0) DwmSetWindowAttribute(h, 19, ref dark, 4);
                int caption = ToColorRef(Theme.Bar);
                DwmSetWindowAttribute(h, 35, ref caption, 4);   // Windows 11: caption colour
            }
            catch { }
        }

        static int ToColorRef(Color c) { return c.R | c.G << 8 | c.B << 16; }

        /// A simple question box in the app's colours. Returns true for the first button.
        public static bool Ask(Window owner, string title, string text, string yes, string no)
        {
            var w = new Window
            {
                Owner = owner, Title = title, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = R("Bg"), MaxWidth = 460
            };
            w.SourceInitialized += (s, e) => TitleBar(w);
            var p = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
            p.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = R("Text"), Margin = new Thickness(0, 0, 0, 10) });
            p.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = R("Text"), FontSize = 14, Margin = new Thickness(0, 0, 0, 20) });
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            bool result = false;
            var ok = TextButton(yes, "AccentButton", () => { result = true; w.Close(); });
            ok.IsDefault = true;
            row.Children.Add(ok);
            if (no != null)
            {
                var cancel = TextButton(no, "CardButton", () => w.Close());
                cancel.IsCancel = true; cancel.Margin = new Thickness(8, 0, 0, 0); cancel.Padding = new Thickness(16, 7, 16, 7);
                row.Children.Add(cancel);
            }
            p.Children.Add(row);
            w.Content = p;
            w.ShowDialog();
            return result;
        }

        public static void Tell(Window owner, string title, string text) { Ask(owner, title, text, "OK", null); }
    }

    /// Icon names (Segoe Fluent Icons on Windows 11, Segoe MDL2 Assets on Windows 10).
    static class G
    {
        public const string Back = "\uE72B", ZoomOut = "\uE71F", ZoomIn = "\uE8A3", Fit = "\uE9A6", Rotate = "\uE7AD", Delete = "\uE74D",
            Play = "\uE768", Pause = "\uE769", Info = "\uE946", Heart = "\uEB51", HeartFill = "\uEB52", Folder = "\uE838",
            FullScreen = "\uE740", ExitFull = "\uE73F", Settings = "\uE713", Prev = "\uE76B", Next = "\uE76C", Shuffle = "\uE8B1",
            Loop = "\uE8EE", Clock = "\uE916", Search = "\uE721", Add = "\uE710", Crop = "\uE7A8", Undo = "\uE7A7", Redo = "\uE7A6",
            Save = "\uE74E", Photos = "\uE91B", Filter = "\uE71C", Adjust = "\uE706", Flip = "\uE8AB", Remove = "\uE711",
            Refresh = "\uE72C", Open = "\uE8E5", Close = "\uE711", Edit = "\uE70F", Map = "\uE707", Camera = "\uE722", RotateLeft = "\uE80C";
    }
}
