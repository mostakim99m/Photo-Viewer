using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace PhotoViewer
{
    /// Everything changed in the editor. Never changed in place, so undo / redo is a list of states.
    /// The photo is turned Rotation degrees clockwise, then mirrored if FlipH; the crop (fractions 0..1) is in that view.
    /// A pen or highlighter line, or a text, drawn on the photo. Points are fractions of the whole turned photo
    /// (the same frame as the crop), so turning and cropping keep them in place; Size is a fraction of its shorter side.
    sealed class Mark
    {
        public string Kind;            // pen, marker, text
        public Color Color;
        public double Size;
        public List<Point> Points = new List<Point>();
        public string Text;
        public Mark Map(Func<Point, Point> f) { var m = (Mark)MemberwiseClone(); m.Points = Points.Select(f).ToList(); return m; }
    }

    sealed class EditState
    {
        public List<Mark> Marks = new List<Mark>();   // never changed in place: a change makes a new list
        public int Rotation; public bool FlipH;
        public double CropX, CropY, CropW = 1, CropH = 1;
        public int Brightness, Contrast, Saturation, Warmth;
        public string Filter = "Original";

        public EditState Copy() { return (EditState)MemberwiseClone(); }
        public bool HasCrop { get { return CropX > 0.0005 || CropY > 0.0005 || CropW < 0.9995 || CropH < 0.9995; } }
        public bool HasColor { get { return Brightness != 0 || Contrast != 0 || Saturation != 0 || Warmth != 0 || Filter != "Original"; } }
        public bool HasMarks { get { return Marks.Count > 0; } }
        public bool IsOriginal { get { return Rotation % 360 == 0 && !FlipH && !HasCrop && !HasColor && !HasMarks; } }

        static int Norm(int d) { return ((d % 360) + 360) % 360; }
        static double R(double v) { return Math.Round(v, 9); }

        public EditState RotateRight() { var s = MapMarks(p => new Point(1 - p.Y, p.X)); s.Rotation = Norm(Rotation + (FlipH ? 270 : 90)); s.CropX = R(1 - (CropY + CropH)); s.CropY = CropX; s.CropW = CropH; s.CropH = CropW; return s; }
        public EditState RotateLeft() { var s = MapMarks(p => new Point(p.Y, 1 - p.X)); s.Rotation = Norm(Rotation + (FlipH ? 90 : 270)); s.CropX = CropY; s.CropY = R(1 - (CropX + CropW)); s.CropW = CropH; s.CropH = CropW; return s; }
        public EditState FlipHorizontal() { var s = MapMarks(p => new Point(1 - p.X, p.Y)); s.FlipH = !FlipH; s.CropX = R(1 - (CropX + CropW)); return s; }
        public EditState FlipVertical() { var s = MapMarks(p => new Point(p.X, 1 - p.Y)); s.FlipH = !FlipH; s.Rotation = Norm(Rotation + 180); s.CropY = R(1 - (CropY + CropH)); return s; }
        public EditState MapMarks(Func<Point, Point> f) { var s = Copy(); s.Marks = Marks.Select(m => m.Map(f)).ToList(); return s; }
        public EditState WithMark(Mark m) { var s = Copy(); s.Marks = new List<Mark>(Marks) { m }; return s; }
        public EditState WithMarkAt(int i, Mark m) { var s = Copy(); s.Marks = new List<Mark>(Marks); s.Marks[i] = m; return s; }
        public EditState WithoutMarkAt(int i) { var s = Copy(); s.Marks = new List<Mark>(Marks); s.Marks.RemoveAt(i); return s; }
        public EditState NoMarks() { var s = Copy(); s.Marks = new List<Mark>(); return s; }
        public EditState WithCrop(double x, double y, double w, double h) { var s = Copy(); s.CropX = R(x); s.CropY = R(y); s.CropW = R(w); s.CropH = R(h); return s; }
    }

    /// Pixel work on 32-bit BGRA buffers.
    static class ImageOps
    {
        public static readonly string[] Filters = { "Original", "Vivid", "Mono", "Warm", "Cool", "Fade" };

        public static byte[] Apply(byte[] src, int w, int h, EditState st, bool crop, out int ow, out int oh)
        {
            byte[] px = Orient(src, w, h, st.Rotation, st.FlipH, out ow, out oh);
            if (crop && st.HasCrop) { int cw, ch; px = Crop(px, ow, oh, st, out cw, out ch); ow = cw; oh = ch; }
            if (st.HasColor) Color(px, ow, oh, st);
            return px;
        }

        public static byte[] Orient(byte[] src, int w, int h, int rot, bool flip, out int ow, out int oh)
        {
            rot = ((rot % 360) + 360) % 360;
            bool swap = rot == 90 || rot == 270;
            int W = swap ? h : w, H = swap ? w : h;
            ow = W; oh = H;
            if (rot == 0 && !flip) return (byte[])src.Clone();
            var dst = new byte[W * H * 4];
            Parallel.For(0, H, y =>
            {
                for (int x = 0; x < W; x++)
                {
                    int vx = flip ? W - 1 - x : x, sx, sy;
                    switch (rot)
                    {
                        case 90: sx = y; sy = h - 1 - vx; break;
                        case 180: sx = w - 1 - vx; sy = h - 1 - y; break;
                        case 270: sx = w - 1 - y; sy = vx; break;
                        default: sx = vx; sy = y; break;
                    }
                    Buffer.BlockCopy(src, (sy * w + sx) * 4, dst, (y * W + x) * 4, 4);
                }
            });
            return dst;
        }

        public static Int32Rect CropRect(int w, int h, EditState s)
        {
            int x = Clamp((int)Math.Round(s.CropX * w), 0, w - 1), y = Clamp((int)Math.Round(s.CropY * h), 0, h - 1);
            int cw = Clamp((int)Math.Round(s.CropW * w), 1, w - x), ch = Clamp((int)Math.Round(s.CropH * h), 1, h - y);
            return new Int32Rect(x, y, cw, ch);
        }

        public static byte[] Crop(byte[] src, int w, int h, EditState s, out int cw, out int ch)
        {
            var r = CropRect(w, h, s);
            cw = r.Width; ch = r.Height;
            var dst = new byte[cw * ch * 4];
            for (int row = 0; row < ch; row++) Buffer.BlockCopy(src, ((r.Y + row) * w + r.X) * 4, dst, row * cw * 4, cw * 4);
            return dst;
        }

        /// Brightness, contrast, warmth (tone curves per channel) and saturation, in place.
        public static void Color(byte[] px, int w, int h, EditState st)
        {
            double b = st.Brightness / 100.0, c = st.Contrast / 100.0, s = st.Saturation / 100.0, t = st.Warmth / 100.0, lift = 0;
            switch (st.Filter)
            {
                case "Vivid": s += 0.35; c += 0.15; break;
                case "Mono": s = -1; break;
                case "Warm": t += 0.35; s += 0.05; break;
                case "Cool": t -= 0.35; break;
                case "Fade": c -= 0.25; s -= 0.15; lift = 0.10; break;
            }
            s = Math.Max(-1, Math.Min(1, s));
            byte[] lr = Curve(b, c, lift, 1 + t * 0.12), lg = Curve(b, c, lift, 1 + t * 0.03), lb = Curve(b, c, lift, 1 - t * 0.12);
            int sat = (int)Math.Round((1 + s) * 256);
            Parallel.For(0, h, y =>
            {
                int end = (y + 1) * w * 4;
                for (int i = y * w * 4; i < end; i += 4)
                {
                    int bl = lb[px[i]], g = lg[px[i + 1]], r = lr[px[i + 2]];
                    if (sat != 256)
                    {
                        int l = (r * 54 + g * 183 + bl * 19) >> 8;
                        r = l + (((r - l) * sat) >> 8); g = l + (((g - l) * sat) >> 8); bl = l + (((bl - l) * sat) >> 8);
                    }
                    px[i] = B(bl); px[i + 1] = B(g); px[i + 2] = B(r);
                }
            });
        }

        static byte[] Curve(double brightness, double contrast, double lift, double gain)
        {
            var lut = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                double v = i / 255.0;
                v = brightness >= 0 ? v + (1 - v) * brightness * 0.6 : v * (1 + brightness * 0.6);
                v = (v - 0.5) * (1 + contrast) + 0.5;
                v = lift + v * (1 - lift);
                v *= gain;
                lut[i] = B((int)Math.Round(v * 255));
            }
            return lut;
        }

        /// Draws the marks on the finished picture. full: size of the whole turned photo; crop: the part kept.
        public static BitmapSource Burn(BitmapSource img, List<Mark> marks, int fullW, int fullH, Int32Rect crop)
        {
            BitmapSource result = null; Exception error = null;
            // WPF drawing needs an STA thread; saving runs on a worker
            var t = new Thread(() =>
            {
                try
                {
                    var dv = new DrawingVisual();
                    using (var dc = dv.RenderOpen())
                    {
                        dc.DrawImage(img, new Rect(0, 0, crop.Width, crop.Height));
                        dc.PushClip(new RectangleGeometry(new Rect(0, 0, crop.Width, crop.Height)));
                        DrawMarks(dc, marks, new Rect(-crop.X, -crop.Y, fullW, fullH));
                        dc.Pop();
                    }
                    var rtb = new RenderTargetBitmap(crop.Width, crop.Height, 96, 96, PixelFormats.Pbgra32);
                    rtb.Render(dv);
                    var bgra = new FormatConvertedBitmap(rtb, PixelFormats.Bgra32, null, 0);
                    bgra.Freeze();
                    result = bgra;
                }
                catch (Exception e) { error = e; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start(); t.Join();
            if (error != null) throw error;
            return result;
        }

        public static readonly Typeface TextFace = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        static FormattedText TextOf(Mark m, double unit)
        {
            return new FormattedText(m.Text ?? "", System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, TextFace, Math.Max(1, m.Size * unit), new SolidColorBrush(m.Color), 1.0);
        }

        /// Where a text mark is, in the same space as full.
        public static Rect TextBounds(Mark m, Rect full)
        {
            var ft = TextOf(m, Math.Min(full.Width, full.Height));
            var c = new Point(full.X + m.Points[0].X * full.Width, full.Y + m.Points[0].Y * full.Height);
            return new Rect(c.X - ft.Width / 2, c.Y - ft.Height / 2, ft.Width, ft.Height);
        }

        /// Draws marks into full, the rectangle the whole turned photo takes (the same for the preview and the saved file).
        public static void DrawMarks(DrawingContext dc, IEnumerable<Mark> marks, Rect full)
        {
            double unit = Math.Min(full.Width, full.Height);
            foreach (var m in marks)
            {
                if (m.Points.Count == 0) continue;
                var pts = m.Points.Select(p => new Point(full.X + p.X * full.Width, full.Y + p.Y * full.Height)).ToList();
                if (m.Kind == "text")
                {
                    var ft = TextOf(m, unit);
                    dc.DrawText(ft, new Point(pts[0].X - ft.Width / 2, pts[0].Y - ft.Height / 2));
                    continue;
                }
                var c = m.Color;
                if (m.Kind == "marker") c = System.Windows.Media.Color.FromArgb(110, c.R, c.G, c.B);
                var pen = new Pen(new SolidColorBrush(c), Math.Max(0.5, m.Size * unit)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                if (pts.Count == 1) { dc.DrawEllipse(pen.Brush, null, pts[0], pen.Thickness / 2, pen.Thickness / 2); continue; }
                var g = new StreamGeometry();
                using (var gc = g.Open()) { gc.BeginFigure(pts[0], false, false); gc.PolyLineTo(pts.Skip(1).ToList(), true, true); }
                dc.DrawGeometry(null, pen, g);
            }
        }

        static byte B(int v) { return (byte)(v < 0 ? 0 : v > 255 ? 255 : v); }
        static int Clamp(int v, int a, int b) { return v < a ? a : v > b ? b : v; }
    }

    /// Crop, turn, adjust and filter one photo; save over it or as a copy, keeping its details (EXIF).
    sealed class EditorView : Grid
    {
        readonly MainWindow main;
        string path;
        byte[] basePx; int baseW, baseH;   // preview-size pixels of the upright photo
        readonly List<EditState> history = new List<EditState>();
        int at;
        EditState live;                    // while a slider or the crop is being dragged
        string tab = "crop";
        double aspect;                     // 0 = free
        int renderSerial;

        readonly Canvas canvas = new Canvas { ClipToBounds = true };
        readonly Image view = new Image { Stretch = Stretch.Fill };
        readonly Rectangle dimT = Dim(), dimB = Dim(), dimL = Dim(), dimR = Dim();
        readonly Rectangle border = new Rectangle { Stroke = Brushes.White, StrokeThickness = 1.5, IsHitTestVisible = false };
        readonly Rectangle[] handles = new Rectangle[4];
        Rect shown;                        // the picture's place on the canvas
        bool shownCropped;                 // the shown picture is the cropped part (all tabs but Crop)
        int viewW, viewH;
        readonly Button undoBtn, redoBtn, saveBtn, copyBtn;
        readonly Button[] tabs = new Button[4];
        readonly MarksLayer marksLayer = new MarksLayer();
        readonly StackPanel markPanel = new StackPanel();
        readonly WrapPanel toolRow = new WrapPanel(), colorRow = new WrapPanel();
        readonly TextBox markText = new TextBox { Margin = new Thickness(0, 0, 0, 6) };
        readonly Slider markSize = new Slider { Minimum = 1, Maximum = 10, Value = 3, IsSnapToTickEnabled = true, TickFrequency = 1, Margin = new Thickness(0, 0, 0, 6) };
        string tool = "pen"; Color ink = Color.FromRgb(0xE5, 0x39, 0x35);
        Mark drawing;
        int picked = -1;                   // the text being moved or corrected (index in Marks), -1 none
        bool movingText, textMoved; Point moveFrom, moveStartAt;
        bool fillingText;
        readonly StackPanel cropPanel = new StackPanel(), adjustPanel = new StackPanel(), filterPanel = new StackPanel();
        readonly Dictionary<string, Slider> sliders = new Dictionary<string, Slider>();
        readonly Dictionary<string, TextBlock> sliderValues = new Dictionary<string, TextBlock>();
        readonly WrapPanel filterGrid = new WrapPanel();
        readonly TextBlock note, titleText;
        readonly ProgressBar busy = new ProgressBar { IsIndeterminate = true, Height = 3, VerticalAlignment = VerticalAlignment.Top, BorderThickness = new Thickness(0), Visibility = Visibility.Collapsed };
        bool saving;

        static Rectangle Dim() { return new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)), IsHitTestVisible = false }; }

        EditState State { get { return live ?? history[at]; } }

        public EditorView(MainWindow m)
        {
            main = m;
            Focusable = true; FocusVisualStyle = null;
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });

            // ---- toolbar ----
            var bar = new Grid { Background = Ui.R("Bar") };
            Grid.SetColumnSpan(bar, 2);
            bar.ColumnDefinitions.Add(new ColumnDefinition());
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition());
            var left = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8) };
            left.Children.Add(Ui.Icon(G.Back, "Leave without saving (Esc)", () => Cancel()));
            titleText = Ui.Text("Edit", 15, true, "Text");
            titleText.Margin = new Thickness(10, 0, 0, 0);
            left.Children.Add(titleText);
            bar.Children.Add(left);
            var mid = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            string[] names = { "Crop", "Adjust", "Filters", "Markup" }, glyphs = { G.Crop, G.Adjust, G.Filter, G.Markup }, keys = { "crop", "adjust", "filter", "markup" };
            for (int i = 0; i < 4; i++)
            {
                string k = keys[i];
                tabs[i] = new Button { Style = Ui.S("Flat"), Content = Ui.IconLabel(glyphs[i], names[i]), Margin = new Thickness(2, 0, 2, 0), Tag = k };
                tabs[i].Click += (s, e) => SetTab(k);
                mid.Children.Add(tabs[i]);
            }
            var midCard = new Border { Child = mid, Background = Ui.R("Card"), CornerRadius = new CornerRadius(8), Padding = new Thickness(4, 2, 4, 2), Margin = new Thickness(8) };
            Grid.SetColumn(midCard, 1);
            bar.Children.Add(midCard);
            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8) };
            undoBtn = Ui.Icon(G.Undo, "Undo (Ctrl+Z)", () => Undo());
            redoBtn = Ui.Icon(G.Redo, "Redo (Ctrl+Y)", () => Redo());
            copyBtn = Ui.TextButton("Save a copy", "CardButton", () => Save(true));
            copyBtn.ToolTip = "Ctrl+Shift+S"; copyBtn.Margin = new Thickness(8, 0, 0, 0); copyBtn.Padding = new Thickness(14, 7, 14, 7);
            saveBtn = Ui.TextButton("Save", "AccentButton", () => Save(false));
            saveBtn.ToolTip = "Ctrl+S"; saveBtn.Margin = new Thickness(8, 0, 0, 0);
            foreach (var b in new UIElement[] { undoBtn, redoBtn, copyBtn, saveBtn }) right.Children.Add(b);
            Grid.SetColumn(right, 2);
            bar.Children.Add(right);
            Children.Add(bar);

            // ---- picture ----
            var host = new Grid { Background = Ui.R("Bg") };
            Grid.SetRow(host, 1);
            RenderOptions.SetBitmapScalingMode(view, BitmapScalingMode.HighQuality);
            canvas.Children.Add(view);
            canvas.Children.Add(marksLayer);
            foreach (var r in new[] { dimT, dimB, dimL, dimR }) canvas.Children.Add(r);
            canvas.Children.Add(border);
            for (int i = 0; i < 4; i++)
            {
                handles[i] = new Rectangle { Width = 16, Height = 16, Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 0.5, RadiusX = 3, RadiusY = 3, Cursor = i == 0 || i == 3 ? Cursors.SizeNWSE : Cursors.SizeNESW, Tag = i };
                canvas.Children.Add(handles[i]);
            }
            canvas.SizeChanged += (s, e) => Layout();
            canvas.MouseLeftButtonDown += CropDown;
            canvas.MouseMove += CropMove;
            canvas.MouseLeftButtonUp += CropUp;
            canvas.Margin = new Thickness(24);
            host.Children.Add(canvas);
            host.Children.Add(busy);
            Children.Add(host);

            // ---- side panels ----
            var side = new ScrollViewer { Background = Ui.R("Bar"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(side, 1); Grid.SetColumn(side, 1);
            var sideStack = new StackPanel { Margin = new Thickness(16) };
            sideStack.Children.Add(cropPanel); sideStack.Children.Add(adjustPanel); sideStack.Children.Add(filterPanel); sideStack.Children.Add(markPanel);
            note = new TextBlock { Foreground = Ui.R("Sub"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 18, 0, 0) };
            sideStack.Children.Add(note);
            side.Content = sideStack;
            Children.Add(side);

            // crop
            cropPanel.Children.Add(Head("Turn and flip"));
            var turnRow = new WrapPanel();
            turnRow.Children.Add(ToolButton(G.RotateLeft, "Left", () => Commit(State.RotateLeft())));
            turnRow.Children.Add(ToolButton(G.Rotate, "Right", () => Commit(State.RotateRight())));
            turnRow.Children.Add(ToolButton(G.Flip, "Mirror", () => Commit(State.FlipHorizontal())));
            var flipV = ToolButton(G.Flip, "Flip", () => Commit(State.FlipVertical()));
            ((FrameworkElement)((StackPanel)flipV.Content).Children[0]).LayoutTransform = new RotateTransform(90);
            turnRow.Children.Add(flipV);
            cropPanel.Children.Add(turnRow);
            cropPanel.Children.Add(Head("Shape"));
            var aspects = new WrapPanel();
            foreach (var a in new[] { "Free", "Original", "Square", "4:3", "3:2", "16:9", "3:4", "9:16" })
            {
                string name = a;
                var b = Ui.TextButton(a, "CardButton", () => SetAspect(name));
                b.Margin = new Thickness(0, 0, 6, 6); b.MinWidth = 76;
                aspects.Children.Add(b);
            }
            cropPanel.Children.Add(aspects);
            var resetCrop = Ui.TextButton("Reset the crop", "CardButton", () => { aspect = 0; Commit(State.WithCrop(0, 0, 1, 1)); });
            resetCrop.Margin = new Thickness(0, 10, 0, 0); resetCrop.HorizontalAlignment = HorizontalAlignment.Left;
            cropPanel.Children.Add(resetCrop);

            // adjust
            adjustPanel.Children.Add(Head("Light and colour"));
            foreach (var n in new[] { "Brightness", "Contrast", "Saturation", "Warmth" }) adjustPanel.Children.Add(MakeSlider(n));
            var resetAdj = Ui.TextButton("Reset", "CardButton", () => { var s = State.Copy(); s.Brightness = s.Contrast = s.Saturation = s.Warmth = 0; Commit(s); });
            resetAdj.Margin = new Thickness(0, 10, 0, 0); resetAdj.HorizontalAlignment = HorizontalAlignment.Left;
            adjustPanel.Children.Add(resetAdj);

            // filters
            filterPanel.Children.Add(Head("Filters"));
            filterPanel.Children.Add(filterGrid);

            // markup
            markPanel.Children.Add(Head("Draw"));
            string[] tn = { "Pen", "Marker", "Text" }, tg = { G.Pen, G.Marker, G.TextTool }, tk = { "pen", "marker", "text" };
            for (int i = 0; i < 3; i++)
            {
                string k = tk[i];
                var b = ToolButton(tg[i], tn[i], () => SetTool(k));
                b.Tag = k;
                toolRow.Children.Add(b);
            }
            markPanel.Children.Add(toolRow);
            markPanel.Children.Add(Head("Colour"));
            foreach (int c in new[] { 0xE53935, 0xFB8C00, 0xFDD835, 0x43A047, 0x1E88E5, 0x8E24AA, 0xFFFFFF, 0x000000 })
            {
                var col = Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);
                var dot = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(col), BorderBrush = Ui.R("Line"), BorderThickness = new Thickness(1) };
                var ring = new Border { Child = dot, Padding = new Thickness(2), CornerRadius = new CornerRadius(15), BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent };
                var b = new Button { Style = Ui.S("Flat"), Content = ring, Padding = new Thickness(2), Margin = new Thickness(0, 0, 2, 2), Tag = col };
                b.Click += (s, e) =>
                {
                    ink = col; MarkButtons();
                    var pm = PickedMark; if (pm != null) { var n = pm.Map(o => o); n.Color = col; Commit(State.WithMarkAt(picked, n)); }
                };
                colorRow.Children.Add(b);
            }
            markPanel.Children.Add(colorRow);
            markPanel.Children.Add(Head("Size"));
            markPanel.Children.Add(markSize);
            markPanel.Children.Add(Head("Text"));
            markPanel.Children.Add(markText);
            markPanel.Children.Add(new TextBlock { Text = "Text: click the photo to add one, then type here. Drag a text to move it; click it to change its words, colour or size; Delete removes it.", Foreground = Ui.R("Sub"), FontSize = 12, TextWrapping = TextWrapping.Wrap });
            var clearMarks = Ui.TextButton("Remove all markup", "CardButton", () => { if (State.HasMarks) Commit(State.NoMarks()); });
            clearMarks.Margin = new Thickness(0, 16, 0, 0); clearMarks.HorizontalAlignment = HorizontalAlignment.Left; clearMarks.Padding = new Thickness(14, 7, 14, 7);
            markPanel.Children.Add(clearMarks);
            markText.GotKeyboardFocus += (s, e) => SetTool("text");
            // typing changes the picked text at once; one undo step when done
            markText.TextChanged += (s, e) =>
            {
                var pm = PickedMark; if (pm == null || fillingText) return;
                var n = pm.Map(o => o); n.Text = markText.Text.Length > 0 ? markText.Text : " ";
                live = (live ?? history[at]).WithMarkAt(picked, n);
                DrawMarks();
            };
            markText.LostKeyboardFocus += (s, e) => CommitText();
            markText.KeyDown += (s, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Enter || e.Key == System.Windows.Input.Key.Escape) { CommitText(); Focus(); e.Handled = true; }
            };
            markSize.ValueChanged += (s, e) =>
            {
                var pm = PickedMark; if (pm == null || fillingText) return;
                var n = pm.Map(o => o); n.Size = MarkSize;
                live = (live ?? history[at]).WithMarkAt(picked, n);
                DrawMarks();
            };
            markSize.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((s, e) => CommitText()));
            markSize.PreviewMouseLeftButtonUp += (s, e) => CommitText();
            MarkButtons();
        }

        void SetTool(string t) { tool = t; if (t != "text") Pick(-1); MarkButtons(); }

        Mark PickedMark
        {
            get { var l = State.Marks; return picked >= 0 && picked < l.Count && l[picked].Kind == "text" ? l[picked] : null; }
        }

        /// Picks a text to move or correct, or none: the panel shows its words, colour and size.
        void Pick(int i)
        {
            CommitText();
            picked = i;
            var m = PickedMark;
            fillingText = true;
            if (m != null)
            {
                markText.Text = m.Text.Trim();
                ink = m.Color;
                markSize.Value = Math.Max(1, Math.Min(10, Math.Round(m.Size / 0.02)));
            }
            else markText.Text = "";
            fillingText = false;
            MarkButtons(); DrawMarks();
        }

        void CommitText() { if (live != null && tab == "markup") CommitLive(); }

        int TextAt(Point p)
        {
            var f = FullOnCanvas; var l = State.Marks;
            for (int i = l.Count - 1; i >= 0; i--)
                if (l[i].Kind == "text") { var r = ImageOps.TextBounds(l[i], f); r.Inflate(6, 4); if (r.Contains(p)) return i; }
            return -1;
        }

        void MarkButtons()
        {
            foreach (Button b in toolRow.Children) b.Background = (string)b.Tag == tool ? Ui.R("Hover") : Brushes.Transparent;
            foreach (Button b in colorRow.Children) ((Border)b.Content).BorderBrush = (Color)b.Tag == ink ? Ui.R("Accent") : Brushes.Transparent;
        }

        /// The marks over the picture in the editor, drawn the same way as in the saved file.
        sealed class MarksLayer : FrameworkElement
        {
            public IEnumerable<Mark> Marks = new Mark[0];
            public Rect Full, Area, Picked = Rect.Empty;
            public MarksLayer() { IsHitTestVisible = false; }
            protected override void OnRender(DrawingContext dc)
            {
                if (Area.Width <= 0) return;
                dc.PushClip(new RectangleGeometry(Area));
                ImageOps.DrawMarks(dc, Marks, Full);
                if (!Picked.IsEmpty)
                {
                    var r = Picked; r.Inflate(6, 4);
                    dc.DrawRectangle(null, new Pen(Brushes.Black, 3), r);
                    dc.DrawRectangle(null, new Pen(Brushes.White, 1.5) { DashStyle = DashStyles.Dash }, r);
                }
                dc.Pop();
            }
        }

        static TextBlock Head(string t) { return new TextBlock { Text = t, Foreground = Ui.R("Sub"), FontSize = 12, Margin = new Thickness(0, 4, 0, 10) }; }

        static Button ToolButton(string glyph, string text, Action click)
        {
            var p = new StackPanel { Width = 50 };
            p.Children.Add(Ui.Glyph(glyph, 18));
            p.Children.Add(new TextBlock { Text = text, FontSize = 11, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
            var b = new Button { Style = Ui.S("Flat"), Content = p, Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(4, 8, 4, 6) };
            b.Click += (s, e) => click();
            return b;
        }

        FrameworkElement MakeSlider(string name)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Children.Add(new TextBlock { Text = name, Foreground = Ui.R("Text") });
            var val = new TextBlock { Text = "0", Foreground = Ui.R("Sub") };
            Grid.SetColumn(val, 1);
            g.Children.Add(val);
            var sl = new Slider { Minimum = -100, Maximum = 100, Value = 0, IsSnapToTickEnabled = true, TickFrequency = 1, Margin = new Thickness(0, 4, 0, 0) };
            Grid.SetRow(sl, 1); Grid.SetColumnSpan(sl, 2);
            g.Children.Add(sl);
            sliders[name] = sl; sliderValues[name] = val;
            bool filling = false;
            sl.Tag = (Action<bool>)(f => filling = f);
            sl.ValueChanged += (s, e) =>
            {
                val.Text = ((int)sl.Value).ToString();
                if (filling || history.Count == 0) return;
                var st = (live ?? history[at]).Copy();
                Set(st, name, (int)sl.Value);
                live = st;
                Render();
            };
            sl.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((s, e) => CommitLive()));
            sl.PreviewMouseLeftButtonUp += (s, e) => CommitLive();
            sl.PreviewKeyUp += (s, e) => CommitLive();
            sl.MouseDoubleClick += (s, e) => { sl.Value = 0; CommitLive(); };
            return g;
        }

        static void Set(EditState s, string name, int v)
        {
            if (name == "Brightness") s.Brightness = v; else if (name == "Contrast") s.Contrast = v; else if (name == "Saturation") s.Saturation = v; else s.Warmth = v;
        }
        static int Get(EditState s, string name)
        {
            return name == "Brightness" ? s.Brightness : name == "Contrast" ? s.Contrast : name == "Saturation" ? s.Saturation : s.Warmth;
        }

        // ---------- opening ----------
        public void Open(string file)
        {
            path = file;
            titleText.Text = "Edit \u00B7 " + System.IO.Path.GetFileName(file);
            history.Clear(); history.Add(new EditState()); at = 0; live = null; aspect = 0;
            picked = -1; drawing = null; movingText = false; fillingText = true; markText.Text = ""; fillingText = false;
            basePx = null; view.Source = null;
            busy.Visibility = Visibility.Visible;
            bool canSaveOver = Encoder(file) != null;
            saveBtn.IsEnabled = false; copyBtn.IsEnabled = false;
            note.Text = canSaveOver ? "Save replaces the photo; Save a copy keeps it. The camera details are kept." : "Windows cannot write this kind of file, so changes are saved as a JPEG copy.";
            saveBtn.Visibility = canSaveOver ? Visibility.Visible : Visibility.Collapsed;
            SetTab("crop");
            Task.Factory.StartNew(() =>
            {
                BitmapMetadata m; int w, h;
                var b = Images.Load(file, 1600, out m, out w, out h);
                int pw, ph;
                return Tuple.Create(Images.Pixels(b, out pw, out ph), pw, ph);
            }).ContinueWith(t =>
            {
                busy.Visibility = Visibility.Collapsed;
                if (t.Exception != null) { Ui.Tell(main, "Couldn't open the photo", t.Exception.InnerException.Message); main.EditorDone(null); return; }
                basePx = t.Result.Item1; baseW = t.Result.Item2; baseH = t.Result.Item3;
                copyBtn.IsEnabled = true;
                FilterPreviews();
                Render();
                Buttons();
            }, TaskScheduler.FromCurrentSynchronizationContext());
            Focus();
        }

        void SetTab(string t)
        {
            if (tab == "markup" && t != "markup") { CommitText(); picked = -1; markText.Text = ""; }
            tab = t;
            cropPanel.Visibility = t == "crop" ? Visibility.Visible : Visibility.Collapsed;
            adjustPanel.Visibility = t == "adjust" ? Visibility.Visible : Visibility.Collapsed;
            filterPanel.Visibility = t == "filter" ? Visibility.Visible : Visibility.Collapsed;
            markPanel.Visibility = t == "markup" ? Visibility.Visible : Visibility.Collapsed;
            foreach (var b in tabs) b.Background = (string)b.Tag == t ? Ui.R("Hover") : Brushes.Transparent;
            Render();
        }

        // ---------- history ----------
        void Commit(EditState s)
        {
            if (history.Count == 0) return;
            live = null;
            history.RemoveRange(at + 1, history.Count - at - 1);
            history.Add(s);
            at = history.Count - 1;
            Render(); Buttons(); SyncSliders();
            if (picked >= 0 && PickedMark == null) picked = -1;
        }

        void CommitLive() { if (live != null) Commit(live); }
        void Undo() { if (at > 0) { at--; live = null; picked = -1; markText.Text = ""; Render(); Buttons(); SyncSliders(); } }
        void Redo() { if (at < history.Count - 1) { at++; live = null; picked = -1; markText.Text = ""; Render(); Buttons(); SyncSliders(); } }

        void Buttons()
        {
            undoBtn.IsEnabled = at > 0;
            redoBtn.IsEnabled = at < history.Count - 1;
            saveBtn.IsEnabled = basePx != null && !history[at].IsOriginal && !saving;
            copyBtn.IsEnabled = basePx != null && !saving;
        }

        void SyncSliders()
        {
            foreach (var kv in sliders)
            {
                var fill = (Action<bool>)kv.Value.Tag;
                fill(true); kv.Value.Value = Get(State, kv.Key); fill(false);
                sliderValues[kv.Key].Text = Get(State, kv.Key).ToString();
            }
            foreach (Button b in filterGrid.Children) ((Border)((StackPanel)b.Content).Children[0]).BorderBrush = (string)b.Tag == State.Filter ? Ui.R("Accent") : Brushes.Transparent;
        }

        // ---------- the picture ----------
        /// Draws the photo with the changes (the whole photo while cropping, so the crop can grow again).
        void Render()
        {
            if (basePx == null) return;
            var st = State.Copy();
            bool cropping = tab == "crop";
            int my = ++renderSerial;
            byte[] src = basePx; int w = baseW, h = baseH;
            Task.Factory.StartNew(() => { int ow, oh; var px = ImageOps.Apply(src, w, h, st, !cropping, out ow, out oh); return Images.FromPixels(px, ow, oh); })
                .ContinueWith(t =>
                {
                    if (my != renderSerial || t.Exception != null) return;
                    view.Source = t.Result; shownCropped = !cropping; viewW = t.Result.PixelWidth; viewH = t.Result.PixelHeight;
                    Layout();
                }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void Layout()
        {
            if (viewW == 0 || canvas.ActualWidth < 10) return;
            double s = Math.Min(canvas.ActualWidth / viewW, canvas.ActualHeight / viewH);
            double w = viewW * s, h = viewH * s;
            shown = new Rect((canvas.ActualWidth - w) / 2, (canvas.ActualHeight - h) / 2, w, h);
            view.Width = w; view.Height = h;
            Canvas.SetLeft(view, shown.X); Canvas.SetTop(view, shown.Y);
            Overlay();
            DrawMarks();
        }

        /// Where the whole turned photo is on the canvas: the picture itself while cropping, larger than it otherwise.
        Rect FullOnCanvas
        {
            get
            {
                if (shownCropped == false) return shown;
                var s = State; double fw = shown.Width / s.CropW, fh = shown.Height / s.CropH;
                return new Rect(shown.X - s.CropX * fw, shown.Y - s.CropY * fh, fw, fh);
            }
        }

        void DrawMarks()
        {
            var list = State.Marks.AsEnumerable();
            if (drawing != null) list = list.Concat(new[] { drawing });
            marksLayer.Width = canvas.ActualWidth; marksLayer.Height = canvas.ActualHeight;
            marksLayer.Marks = list.ToList(); marksLayer.Full = FullOnCanvas; marksLayer.Area = shown;
            var pm = tab == "markup" ? PickedMark : null;
            marksLayer.Picked = pm != null ? ImageOps.TextBounds(pm, FullOnCanvas) : Rect.Empty;
            marksLayer.InvalidateVisual();
        }

        Rect CropOnCanvas
        {
            get { var s = State; return new Rect(shown.X + s.CropX * shown.Width, shown.Y + s.CropY * shown.Height, s.CropW * shown.Width, s.CropH * shown.Height); }
        }

        void Overlay()
        {
            bool on = tab == "crop" && viewW > 0;
            foreach (var r in new Shape[] { dimT, dimB, dimL, dimR, border }) r.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            foreach (var r in handles) r.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (!on) return;
            Rect c = CropOnCanvas;
            Place(dimT, shown.X, shown.Y, shown.Width, c.Y - shown.Y);
            Place(dimB, shown.X, c.Bottom, shown.Width, shown.Bottom - c.Bottom);
            Place(dimL, shown.X, c.Y, c.X - shown.X, c.Height);
            Place(dimR, c.Right, c.Y, shown.Right - c.Right, c.Height);
            Place(border, c.X, c.Y, c.Width, c.Height);
            Point[] corners = { c.TopLeft, c.TopRight, c.BottomLeft, c.BottomRight };
            for (int i = 0; i < 4; i++) Place(handles[i], corners[i].X - 8, corners[i].Y - 8, 16, 16);
        }

        static void Place(FrameworkElement e, double x, double y, double w, double h)
        {
            Canvas.SetLeft(e, x); Canvas.SetTop(e, y);
            e.Width = Math.Max(0, w); e.Height = Math.Max(0, h);
        }

        // ---------- crop dragging ----------
        int dragHandle = -2;   // -2 none, -1 move, 0..3 corners
        Point dragStart; EditState dragFrom;

        Point ToPhoto(Point p) { var f = FullOnCanvas; return new Point((p.X - f.X) / f.Width, (p.Y - f.Y) / f.Height); }

        double MarkSize { get { return tool == "text" ? markSize.Value * 0.02 : tool == "marker" ? markSize.Value * 0.01 : markSize.Value * 0.003; } }

        void CropDown(object sender, MouseButtonEventArgs e)
        {
            if (tab == "markup" && viewW > 0)
            {
                Point at = e.GetPosition(canvas);
                if (!shown.Contains(at)) return;
                int hit = TextAt(at);
                if (hit >= 0)
                {
                    // a text: pick it, and drag to move it
                    if (tool != "text") { tool = "text"; MarkButtons(); }
                    if (hit != picked) Pick(hit); else CommitText();
                    movingText = true; textMoved = false; moveFrom = at; moveStartAt = State.Marks[hit].Points[0];
                    canvas.CaptureMouse();
                }
                else if (tool == "text")
                {
                    if (picked >= 0) { Pick(-1); Focus(); }   // a click beside the text lets it go
                    else
                    {
                        // a new text where clicked; the box is ready for its words
                        string words = markText.Text.Trim().Length > 0 ? markText.Text.Trim() : "Text";
                        var m = new Mark { Kind = "text", Color = ink, Size = MarkSize, Text = words };
                        m.Points.Add(ToPhoto(at));
                        Commit(State.WithMark(m));
                        Pick(State.Marks.Count - 1);
                        markText.Focus(); markText.SelectAll();
                    }
                }
                else
                {
                    drawing = new Mark { Kind = tool, Color = ink, Size = MarkSize };
                    drawing.Points.Add(ToPhoto(at));
                    canvas.CaptureMouse();
                    DrawMarks();
                }
                e.Handled = true;
                return;
            }
            if (tab != "crop" || viewW == 0) return;
            Point p = e.GetPosition(canvas);
            dragHandle = -2;
            var hr = e.OriginalSource as Rectangle;
            if (hr != null && hr.Tag is int) dragHandle = (int)hr.Tag;
            else if (CropOnCanvas.Contains(p)) dragHandle = -1;
            if (dragHandle == -2) return;
            dragStart = p; dragFrom = State.Copy();
            canvas.CaptureMouse();
            e.Handled = true;
        }

        void CropMove(object sender, MouseEventArgs e)
        {
            if (tab == "markup")
            {
                Point mp = e.GetPosition(canvas);
                if (movingText)
                {
                    var m = PickedMark; if (m == null) return;
                    var f0 = FullOnCanvas;
                    double nx = moveStartAt.X + (mp.X - moveFrom.X) / f0.Width, ny = moveStartAt.Y + (mp.Y - moveFrom.Y) / f0.Height;
                    if (!textMoved && Math.Abs(mp.X - moveFrom.X) + Math.Abs(mp.Y - moveFrom.Y) < 3) return;
                    textMoved = true;
                    var n = m.Map(o => new Point(nx, ny));
                    live = history[at].WithMarkAt(picked, n);
                    DrawMarks();
                    return;
                }
                canvas.Cursor = !shown.Contains(mp) ? Cursors.Arrow : TextAt(mp) >= 0 ? Cursors.SizeAll : tool == "text" ? Cursors.IBeam : Cursors.Pen;
                if (drawing == null) return;
                Point q = ToPhoto(e.GetPosition(canvas)), last = drawing.Points[drawing.Points.Count - 1];
                var f = FullOnCanvas;
                if (Math.Abs(q.X - last.X) * f.Width + Math.Abs(q.Y - last.Y) * f.Height < 1.5) return;
                drawing.Points.Add(q);
                DrawMarks();
                return;
            }
            if (dragHandle == -2) { canvas.Cursor = tab == "crop" && CropOnCanvas.Contains(e.GetPosition(canvas)) ? Cursors.SizeAll : Cursors.Arrow; return; }
            Point p = e.GetPosition(canvas);
            double dx = (p.X - dragStart.X) / shown.Width, dy = (p.Y - dragStart.Y) / shown.Height;
            double x = dragFrom.CropX, y = dragFrom.CropY, w = dragFrom.CropW, h = dragFrom.CropH;
            const double min = 0.03;
            if (dragHandle == -1)
            {
                x = Math.Max(0, Math.Min(1 - w, x + dx)); y = Math.Max(0, Math.Min(1 - h, y + dy));
            }
            else
            {
                double l = x, t = y, r = x + w, b = y + h;
                if (dragHandle == 0 || dragHandle == 2) l = Math.Max(0, Math.Min(r - min, l + dx)); else r = Math.Min(1, Math.Max(l + min, r + dx));
                if (dragHandle == 0 || dragHandle == 1) t = Math.Max(0, Math.Min(b - min, t + dy)); else b = Math.Min(1, Math.Max(t + min, b + dy));
                if (aspect > 0)
                {
                    // keep the shape: the height follows the width (in pixels of the turned photo)
                    double pw = (r - l) * viewW, ph = pw / aspect, hf = ph / viewH;
                    if (dragHandle == 0 || dragHandle == 1) t = b - hf; else b = t + hf;
                    if (t < 0 || b > 1) { if (t < 0) t = 0; if (b > 1) b = 1; hf = b - t; double wf = hf * viewH * aspect / viewW; if (dragHandle == 0 || dragHandle == 2) l = r - wf; else r = l + wf; }
                }
                x = l; y = t; w = r - l; h = b - t;
            }
            live = dragFrom.WithCrop(x, y, w, h);
            Overlay();
        }

        void CropUp(object sender, MouseButtonEventArgs e)
        {
            if (movingText)
            {
                movingText = false;
                canvas.ReleaseMouseCapture();
                if (textMoved) CommitLive();
                return;
            }
            if (drawing != null)
            {
                var m = drawing; drawing = null;
                canvas.ReleaseMouseCapture();
                Commit(State.WithMark(m));
                return;
            }
            if (dragHandle == -2) return;
            dragHandle = -2;
            canvas.ReleaseMouseCapture();
            CommitLive();
        }

        void SetAspect(string name)
        {
            if (viewW == 0) return;
            double a = 0;
            switch (name)
            {
                case "Original": a = (double)viewW / viewH; break;
                case "Square": a = 1; break;
                case "4:3": a = 4.0 / 3; break;
                case "3:2": a = 1.5; break;
                case "16:9": a = 16.0 / 9; break;
                case "3:4": a = 0.75; break;
                case "9:16": a = 9.0 / 16; break;
            }
            aspect = a;
            if (a == 0) return;
            // the largest crop of that shape, centred on the current one
            var s = State;
            double cw = s.CropW * viewW, ch = s.CropH * viewH, cx = (s.CropX + s.CropW / 2) * viewW, cy = (s.CropY + s.CropH / 2) * viewH;
            double w = viewW, h = w / a;
            if (h > viewH) { h = viewH; w = h * a; }
            if (cw / ch > a) { if (ch < h) { h = ch; w = h * a; } } else if (cw < w) { w = cw; h = w / a; }
            double x = Math.Max(0, Math.Min(viewW - w, cx - w / 2)), y = Math.Max(0, Math.Min(viewH - h, cy - h / 2));
            Commit(s.WithCrop(x / viewW, y / viewH, w / viewW, h / viewH));
        }

        // ---------- filters ----------
        void FilterPreviews()
        {
            filterGrid.Children.Clear();
            int w = baseW, h = baseH;
            double sc = Math.Min(1.0, 120.0 / Math.Max(w, h));
            int sw = Math.Max(1, (int)(w * sc)), sh = Math.Max(1, (int)(h * sc));
            var small = new byte[sw * sh * 4];
            for (int y = 0; y < sh; y++)
                for (int x = 0; x < sw; x++)
                    Buffer.BlockCopy(basePx, (Math.Min(h - 1, (int)(y / sc)) * w + Math.Min(w - 1, (int)(x / sc))) * 4, small, (y * sw + x) * 4, 4);
            foreach (string f in ImageOps.Filters)
            {
                string filter = f;
                var px = (byte[])small.Clone();
                ImageOps.Color(px, sw, sh, new EditState { Filter = f });
                var img = new Image { Source = Images.FromPixels(px, sw, sh), Width = 76, Height = 76, Stretch = Stretch.UniformToFill };
                var frame = new Border { Child = img, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(2), BorderBrush = f == "Original" ? Ui.R("Accent") : Brushes.Transparent, Width = 80, Height = 80, ClipToBounds = true };
                var p = new StackPanel();
                p.Children.Add(frame);
                p.Children.Add(new TextBlock { Text = f, FontSize = 12, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
                var b = new Button { Style = Ui.S("Flat"), Content = p, Tag = f, Padding = new Thickness(2), Margin = new Thickness(0, 0, 4, 6) };
                b.Click += (s, e) => { var st = State.Copy(); st.Filter = filter; Commit(st); };
                filterGrid.Children.Add(b);
            }
        }

        // ---------- saving ----------
        static BitmapEncoder Encoder(string file)
        {
            switch (Formats.Kind(file))
            {
                case "JPEG": return new JpegBitmapEncoder { QualityLevel = 95 };
                case "PNG": return new PngBitmapEncoder();
                case "BMP": return new BmpBitmapEncoder();
                case "TIFF": return new TiffBitmapEncoder();
                case "GIF": return new GifBitmapEncoder();
                case "JXR": case "WDP": return new WmpBitmapEncoder();
                default: return null;
            }
        }

        void Save(bool copy)
        {
            if (basePx == null || saving) return;
            string target = path;
            bool asJpeg = Encoder(path) == null;
            if (copy || asJpeg) target = CopyName(path, asJpeg ? ".jpg" : System.IO.Path.GetExtension(path));
            else if (Program.Settings.ConfirmOverwrite && !Ui.Ask(main, "Replace the photo?", "\"" + System.IO.Path.GetFileName(path) + "\" will be replaced with the edited photo. This cannot be undone.", "Replace", "Cancel")) return;
            saving = true; Buttons(); busy.Visibility = Visibility.Visible;
            var st = history[at].Copy();
            string src = path;
            Task.Factory.StartNew(() => Write(src, target, st)).ContinueWith(t =>
            {
                saving = false; busy.Visibility = Visibility.Collapsed; Buttons();
                if (t.Exception != null) { Ui.Tell(main, "Couldn't save", t.Exception.InnerException.Message); return; }
                main.EditorDone(target);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// The full-size photo with the changes, written with the original's camera details (turned upright, so orientation 1).
        static void Write(string src, string target, EditState st)
        {
            BitmapMetadata meta; int fw, fh;
            var full = Images.Load(src, 0, out meta, out fw, out fh);
            int w, h, ow, oh;
            byte[] px = Images.Pixels(full, out w, out h);
            bool swap = st.Rotation % 180 != 0;
            int turnedW = swap ? h : w, turnedH = swap ? w : h;
            px = ImageOps.Apply(px, w, h, st, true, out ow, out oh);
            BitmapSource outBmp = Images.FromPixels(px, ow, oh);
            if (st.HasMarks)
            {
                var crop = st.HasCrop ? ImageOps.CropRect(turnedW, turnedH, st) : new Int32Rect(0, 0, turnedW, turnedH);
                outBmp = ImageOps.Burn(outBmp, st.Marks, turnedW, turnedH, crop);
            }
            BitmapEncoder enc = Encoder(target);
            BitmapMetadata m = null;
            if (meta != null && enc is JpegBitmapEncoder && Formats.Kind(src) == "JPEG")
            {
                try { m = meta.Clone(); m.SetQuery("System.Photo.Orientation", (ushort)1); } catch { m = null; }
            }
            BitmapSource toWrite = outBmp;
            if (enc is JpegBitmapEncoder || enc is BmpBitmapEncoder) toWrite = new FormatConvertedBitmap(outBmp, PixelFormats.Bgr24, null, 0);
            string tmp = target + ".saving";
            Action write = () =>
            {
                var e2 = Encoder(target);
                e2.Frames.Add(m != null ? BitmapFrame.Create(toWrite, null, m, null) : BitmapFrame.Create(toWrite));
                using (var fs = File.Create(tmp)) e2.Save(fs);
            };
            try { write(); }
            catch { m = null; write(); }   // details that the encoder refuses: save the picture alone
            if (File.Exists(target))
            {
                DateTime created = File.GetCreationTime(target);
                File.Replace(tmp, target, null);
                try { File.SetCreationTime(target, created); } catch { }
            }
            else File.Move(tmp, target);
        }

        static string CopyName(string file, string ext)
        {
            string dir = System.IO.Path.GetDirectoryName(file), name = System.IO.Path.GetFileNameWithoutExtension(file);
            for (int i = 1; ; i++)
            {
                string p = System.IO.Path.Combine(dir, name + (i == 1 ? " (edited)" : " (edited " + i + ")") + ext);
                if (!File.Exists(p)) return p;
            }
        }

        void Cancel()
        {
            if (saving) return;
            if (history.Count > 1 && !history[at].IsOriginal && !Ui.Ask(main, "Leave without saving?", "Your changes to this photo will be lost.", "Leave", "Keep editing")) return;
            main.EditorDone(null);
        }

        public void Key(KeyEventArgs e)
        {
            var mod = Keyboard.Modifiers;
            e.Handled = true;
            if (e.Key == System.Windows.Input.Key.Escape && markText.IsKeyboardFocusWithin) { CommitText(); Focus(); }
            else if (e.Key == System.Windows.Input.Key.Escape && PickedMark != null && tab == "markup") Pick(-1);
            else if (e.Key == System.Windows.Input.Key.Escape) Cancel();
            else if (e.Key == System.Windows.Input.Key.Delete && tab == "markup" && PickedMark != null) { CommitText(); int i = picked; picked = -1; markText.Text = ""; Commit(State.WithoutMarkAt(i)); }
            else if (mod == ModifierKeys.Control && e.Key == System.Windows.Input.Key.Z) Undo();
            else if (mod == ModifierKeys.Control && e.Key == System.Windows.Input.Key.Y) Redo();
            else if (mod == ModifierKeys.Control && e.Key == System.Windows.Input.Key.R) Commit(State.RotateRight());
            else if (mod == ModifierKeys.Control && e.Key == System.Windows.Input.Key.L) Commit(State.RotateLeft());
            else if (mod == ModifierKeys.Control && e.Key == System.Windows.Input.Key.S) { if (saveBtn.Visibility == Visibility.Visible && saveBtn.IsEnabled) Save(false); }
            else if (mod == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == System.Windows.Input.Key.S) Save(true);
            else e.Handled = false;
        }
    }
}
