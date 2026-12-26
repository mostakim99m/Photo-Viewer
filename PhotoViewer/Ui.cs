using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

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

        /// Keeps a window off the screen (DWM cloak) from its creation until its first frame is drawn:
        /// a new WPF window otherwise shows white for a moment, which flashes in the dark theme.
        public static void NoFlash(Window w)
        {
            w.SourceInitialized += (s, e) => { try { int on = 1; DwmSetWindowAttribute(new WindowInteropHelper(w).Handle, 13, ref on, 4); } catch { } };
            w.ContentRendered += (s, e) => { try { int off = 0; DwmSetWindowAttribute(new WindowInteropHelper(w).Handle, 13, ref off, 4); } catch { } };
        }

        /// A simple question box in the app's colours. Returns true for the first button.
        public static bool Ask(Window owner, string title, string text, string yes, string no)
        {
            var w = new Window
            {
                Owner = owner, Title = title, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = R("Bg"), MaxWidth = 460
            };
            w.SourceInitialized += (s, e) => TitleBar(w);
            NoFlash(w);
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

    /// Open and closed hand pointers for moving a photo (Windows has no grab cursor of its own).
    static class Hands
    {
        static Cursor open, closed;
        public static Cursor Open { get { return open ?? (open = Make(false)); } }
        public static Cursor Closed { get { return closed ?? (closed = Make(true)); } }

        static Cursor Make(bool grab)
        {
            try
            {
                const int n = 32;
                var g = new GeometryGroup { FillRule = FillRule.Nonzero };
                // fingers (x, top, width), long when open, folded when grabbing
                double[,] f = grab ? new double[,] { { 9, 12, 4.4 }, { 13.6, 11, 4.4 }, { 18.2, 12, 4.4 }, { 22.8, 14, 4 } }
                                   : new double[,] { { 9, 5, 4.4 }, { 13.6, 3, 4.4 }, { 18.2, 5, 4.4 }, { 22.8, 9, 4 } };
                for (int i = 0; i < 4; i++) g.Children.Add(new RectangleGeometry(new Rect(f[i, 0], f[i, 1], f[i, 2], 19 - f[i, 1]), f[i, 2] / 2, f[i, 2] / 2));
                var thumb = new RectangleGeometry(new Rect(4, grab ? 15 : 13, 4.4, grab ? 8 : 11), 2.2, 2.2) { Transform = new RotateTransform(-35, 6, 18) };
                g.Children.Add(thumb);
                g.Children.Add(new RectangleGeometry(new Rect(8.6, 14, 18.2, 15), 5, 5));
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    // drawn at about 70%, around the hot spot: full size looked larger than Windows' own pointers
                    dc.PushTransform(new ScaleTransform(0.7, 0.7, 16, 18));
                    dc.DrawGeometry(null, new Pen(Brushes.Black, 2.3) { LineJoin = PenLineJoin.Round }, g);
                    dc.DrawGeometry(Brushes.White, null, g);
                    var line = new Pen(new SolidColorBrush(Color.FromRgb(90, 90, 90)), 1.3);
                    for (int i = 1; i < 4; i++) { double x = f[i, 0] - 0.1; dc.DrawLine(line, new Point(x, f[i, 1] + (grab ? 1 : 4)), new Point(x, 18)); }
                    dc.Pop();
                }
                var rtb = new RenderTargetBitmap(n, n, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(dv);
                var px = new byte[n * n * 4];
                rtb.CopyPixels(px, n * 4, 0);
                // .cur file: one 32x32 32-bit image, hot spot in the middle of the palm
                var ms = new System.IO.MemoryStream();
                var w = new System.IO.BinaryWriter(ms);
                int dib = 40 + n * n * 4 + n * n / 8;
                w.Write((short)0); w.Write((short)2); w.Write((short)1);
                w.Write((byte)n); w.Write((byte)n); w.Write((byte)0); w.Write((byte)0);
                w.Write((short)16); w.Write((short)18); w.Write(dib); w.Write(22);
                w.Write(40); w.Write(n); w.Write(n * 2); w.Write((short)1); w.Write((short)32); w.Write(0); w.Write(n * n * 4 + n * n / 8); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
                for (int y = n - 1; y >= 0; y--)
                    for (int x = 0; x < n; x++)
                    {
                        int i = (y * n + x) * 4; byte a = px[i + 3];
                        // straight (not premultiplied) colours
                        for (int c = 0; c < 3; c++) w.Write(a == 0 ? (byte)0 : (byte)Math.Min(255, px[i + c] * 255 / a));
                        w.Write(a);
                    }
                w.Write(new byte[n * n / 8]);
                ms.Position = 0;
                return new Cursor(ms);
            }
            catch { return grab ? Cursors.SizeAll : Cursors.Hand; }
        }
    }

    /// Icon names (Segoe Fluent Icons on Windows 11, Segoe MDL2 Assets on Windows 10).
    static class G
    {
        public const string Back = "\uE72B", ZoomOut = "\uE71F", ZoomIn = "\uE8A3", Fit = "\uE9A6", Rotate = "\uE7AD", Delete = "\uE74D",
            Play = "\uE768", Pause = "\uE769", Info = "\uE946", Heart = "\uEB51", HeartFill = "\uEB52", Folder = "\uE838",
            FullScreen = "\uE740", ExitFull = "\uE73F", Settings = "\uE713", Prev = "\uE76B", Next = "\uE76C", Shuffle = "\uE8B1",
            Loop = "\uE8EE", Clock = "\uE916", Search = "\uE721", Add = "\uE710", Crop = "\uE7A8", Undo = "\uE7A7", Redo = "\uE7A6",
            Save = "\uE74E", Photos = "\uE91B", Filter = "\uE71C", Adjust = "\uE706", Flip = "\uE8AB", Remove = "\uE711",
            Refresh = "\uE72C", Open = "\uE8E5", Close = "\uE711", Edit = "\uE70F", Pen = "\uE70F", Marker = "\uE7E6", TextTool = "\uE8D2", Markup = "\uE790", Map = "\uE707", Camera = "\uE722", RotateLeft = "\uE80C";
    }
}
