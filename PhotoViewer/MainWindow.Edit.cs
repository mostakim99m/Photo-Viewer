using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Security.Cryptography;
using Windows.Storage;

namespace PhotoViewer;

// Editor: crop / rotate / flip, brightness · contrast · saturation · warmth, filters, undo/redo.
// The preview works on a copy of the photo scaled to at most 1600 px; saving redoes the same
// edits on the full-size photo (see MainWindow.Save.cs).
public sealed partial class MainWindow
{
    private const int PreviewMaxSide = 1600;

    private bool _editing;
    private PhotoItem? _editItem;
    private byte[]? _workPx;            // upright preview copy, BGRA straight alpha
    private int _workW, _workH;
    private EditState _editState = EditState.Original;
    private readonly List<EditState> _undo = new();
    private readonly List<EditState> _redo = new();
    private string? _mergeKey;          // successive slider moves become one undo step
    private long _mergeTime;
    private string _editTab = "adjust";
    private bool _syncingSliders;

    // preview rendering
    private bool _renderBusy, _renderPending;
    private SoftwareBitmapSource? _previewSource;
    private SoftwareBitmap? _previewBitmap;
    private int _previewW, _previewH;   // size of what EditImage currently shows

    // crop dragging
    private enum CropDrag { None, Move, TopLeft, TopRight, BottomLeft, BottomRight }
    private CropDrag _cropDrag;
    private Point _dragStart;
    private EditState _dragStartState = EditState.Original;
    private double? _aspect;            // width / height in pixels, null = free
    private string _aspectTag = "free";

    private readonly List<(Button Button, string Filter)> _filterButtons = new();
    private readonly List<SoftwareBitmapSource> _filterThumbs = new();
    private readonly List<SoftwareBitmap> _filterBitmaps = new();

    // ───────────────────────── Enter / leave ─────────────────────────

    private void Edit_Click(object sender, RoutedEventArgs e) => RunSafe(EnterEditAsync);

    private async Task EnterEditAsync()
    {
        if (!_settings.EnableEditor || _editing || _index < 0 || _index >= _photos.Count) return;
        if (_slideshow) StopSlideshow();
        if (_isFullScreen) SetFullScreen(false);

        _editItem = _photos[_index];
        _editing = true;
        ViewerRoot.Visibility = Visibility.Collapsed;
        EditRoot.Visibility = Visibility.Visible;
        TitleText.Text = $"Photos — Editing {_editItem.Name}";
        EditImage.Source = null;
        EditLoading.IsActive = true;

        _editState = EditState.Original;
        _undo.Clear();
        _redo.Clear();
        _mergeKey = null;
        _aspect = null;
        _aspectTag = "free";
        SetEditTab("adjust");

        try
        {
            var file = await StorageFile.GetFileFromPathAsync(_editItem.Path);
            var (px, w, h) = await DecodeForEditAsync(file, PreviewMaxSide);
            if (!_editing) return;
            _workPx = px;
            _workW = w;
            _workH = h;
        }
        catch (Exception ex)
        {
            ExitEdit();
            await ShowMessageAsync("Can't edit this photo", ex.Message);
            return;
        }
        finally
        {
            EditLoading.IsActive = false;
        }

        BuildFilterButtons();
        OnEditStateChanged();
    }

    /// <summary>Upright (EXIF applied), sRGB, BGRA straight alpha; scaled to fit maxSide (0 = full size).</summary>
    private static async Task<(byte[] Pixels, int Width, int Height)> DecodeForEditAsync(StorageFile file, int maxSide)
    {
        using var stream = await file.OpenReadAsync();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var transform = new BitmapTransform();
        if (maxSide > 0)
        {
            double scale = Math.Min(1.0, (double)maxSide / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
            if (scale < 1)
            {
                transform.ScaledWidth = Math.Max(1u, (uint)(decoder.PixelWidth * scale));
                transform.ScaledHeight = Math.Max(1u, (uint)(decoder.PixelHeight * scale));
                transform.InterpolationMode = BitmapInterpolationMode.Fant;
            }
        }
        using var bitmap = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
        return (ToBytes(bitmap), bitmap.PixelWidth, bitmap.PixelHeight);
    }

    private static byte[] ToBytes(SoftwareBitmap bitmap)
    {
        uint size = (uint)(bitmap.PixelWidth * bitmap.PixelHeight * 4);
        var buffer = new Windows.Storage.Streams.Buffer(size) { Length = size };
        bitmap.CopyToBuffer(buffer);
        CryptographicBuffer.CopyToByteArray(buffer, out byte[] bytes);
        return bytes;
    }

    /// <summary>BGRA straight bytes → premultiplied SoftwareBitmap that an Image can show.</summary>
    private static SoftwareBitmap ToDisplayBitmap(byte[] px, int w, int h)
    {
        using var straight = SoftwareBitmap.CreateCopyFromBuffer(
            CryptographicBuffer.CreateFromByteArray(px), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Straight);
        return SoftwareBitmap.Convert(straight, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
    }

    private void ExitEdit()
    {
        _editing = false;
        EditRoot.Visibility = Visibility.Collapsed;
        ViewerRoot.Visibility = Visibility.Visible;
        CropOverlay.Visibility = Visibility.Collapsed;

        EditImage.Source = null;
        _previewBitmap?.Dispose();
        _previewBitmap = null;
        _previewSource?.Dispose();
        _previewSource = null;
        FilterGrid.Children.Clear(); // detach the images before freeing what they show
        _filterButtons.Clear();
        DisposeFilterThumbs();
        _workPx = null;
        _editItem = null;

        if (_index >= 0 && _index < _photos.Count) TitleText.Text = $"Photos — {_photos[_index].Name}";
        UpdateUi();
    }

    private void EditCancel_Click(object sender, RoutedEventArgs e) => RunSafe(CancelEditAsync);

    private async Task CancelEditAsync()
    {
        if (!_editing) return;
        if (!_editState.IsOriginal)
        {
            var dialog = new ContentDialog
            {
                XamlRoot = Root.XamlRoot,
                Style = Application.Current.Resources["DefaultContentDialogStyle"] as Style,
                Title = "Discard your changes?",
                Content = "The photo stays as it was.",
                PrimaryButtonText = "Discard",
                CloseButtonText = "Keep editing",
                DefaultButton = ContentDialogButton.Close,
            };
            if (_dialogOpen) return;
            _dialogOpen = true;
            var result = await dialog.ShowAsync();
            _dialogOpen = false;
            if (result != ContentDialogResult.Primary) return;
        }
        ExitEdit();
    }

    // ───────────────────────── State, undo / redo ─────────────────────────

    /// <summary>Makes <paramref name="next"/> the current state as one undo step.</summary>
    private void Commit(EditState next, string? mergeKey = null)
    {
        if (next == _editState) return;
        long now = Environment.TickCount64;
        bool merge = mergeKey != null && mergeKey == _mergeKey && now - _mergeTime < 1200 && _undo.Count > 0;
        if (!merge) _undo.Add(_editState);
        _redo.Clear();
        _editState = next;
        _mergeKey = mergeKey;
        _mergeTime = now;
        OnEditStateChanged();
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Undo();
    private void Redo_Click(object sender, RoutedEventArgs e) => Redo();

    private void Undo()
    {
        if (!_editing || _undo.Count == 0) return;
        _redo.Add(_editState);
        _editState = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _mergeKey = null;
        OnEditStateChanged();
    }

    private void Redo()
    {
        if (!_editing || _redo.Count == 0) return;
        _undo.Add(_editState);
        _editState = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _mergeKey = null;
        OnEditStateChanged();
    }

    private void OnEditStateChanged()
    {
        UndoButton.IsEnabled = _undo.Count > 0;
        RedoButton.IsEnabled = _redo.Count > 0;

        bool changed = !_editState.IsOriginal;
        bool inPlace = _editItem != null && CanSaveInPlace(_editItem.Path);
        EditSaveButton.IsEnabled = changed && inPlace;
        EditSaveCopyButton.IsEnabled = changed;
        EditSaveNote.Text = inPlace
            ? "Save replaces the original photo (a backup goes to the Recycle Bin). Date, camera and GPS info are kept."
            : "This file type can't be saved directly. Use Save a copy to get a JPEG.";

        _syncingSliders = true;
        SliderBrightness.Value = _editState.Brightness;
        SliderContrast.Value = _editState.Contrast;
        SliderSaturation.Value = _editState.Saturation;
        SliderWarmth.Value = _editState.Warmth;
        _syncingSliders = false;

        foreach (var (button, filter) in _filterButtons)
        {
            bool selected = filter == _editState.Filter;
            button.BorderBrush = selected ? AccentBrush : TransparentBrush;
        }

        RequestRender();
    }

    // ───────────────────────── Tabs ─────────────────────────

    private void EditTab_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string tab) SetEditTab(tab);
    }

    private void SetEditTab(string tab)
    {
        _editTab = tab;
        CropPanel.Visibility = tab == "crop" ? Visibility.Visible : Visibility.Collapsed;
        AdjustPanel.Visibility = tab == "adjust" ? Visibility.Visible : Visibility.Collapsed;
        FilterPanel.Visibility = tab == "filter" ? Visibility.Visible : Visibility.Collapsed;
        CropOverlay.Visibility = tab == "crop" ? Visibility.Visible : Visibility.Collapsed;

        foreach (var (button, name) in new[] { (EditTabCrop, "crop"), (EditTabAdjust, "adjust"), (EditTabFilter, "filter") })
        {
            button.Background = name == tab ? ActiveToolBrush : TransparentBrush;
            button.FontWeight = name == tab ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        }
        UpdateAspectButtons();
        RequestRender(); // the crop tool shows the whole photo, the others show the cropped result
    }

    // ───────────────────────── Preview ─────────────────────────

    private void RequestRender()
    {
        if (!_editing || _workPx == null) return;
        if (_renderBusy) { _renderPending = true; return; }
        RunSafe(RenderLoopAsync);
    }

    private async Task RenderLoopAsync()
    {
        _renderBusy = true;
        try
        {
            do
            {
                _renderPending = false;
                var src = _workPx;
                if (!_editing || src == null) return;
                var state = _editState;
                int w = _workW, h = _workH;
                bool cropping = _editTab == "crop";

                var (px, pw, ph) = await Task.Run(() => ImageOps.Apply(src, w, h, state, applyCrop: !cropping));
                if (!_editing) return;

                var bitmap = await Task.Run(() => ToDisplayBitmap(px, pw, ph));
                _previewSource ??= new SoftwareBitmapSource();
                await _previewSource.SetBitmapAsync(bitmap);
                if (!_editing) { bitmap.Dispose(); return; }
                if (!ReferenceEquals(EditImage.Source, _previewSource)) EditImage.Source = _previewSource;
                _previewBitmap?.Dispose();
                _previewBitmap = bitmap;
                _previewW = pw;
                _previewH = ph;
                UpdateCropOverlay();
            }
            while (_renderPending);
        }
        finally
        {
            _renderBusy = false;
        }
    }

    private void EditCanvasHost_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateCropOverlay();

    /// <summary>Where the preview is drawn inside the canvas (Stretch=Uniform, 40 px margin).</summary>
    private Rect PreviewRect()
    {
        double aw = EditCanvasHost.ActualWidth - 80, ah = EditCanvasHost.ActualHeight - 80;
        if (_previewW <= 0 || _previewH <= 0 || aw <= 0 || ah <= 0) return Rect.Empty;
        double scale = Math.Min(aw / _previewW, ah / _previewH);
        double w = _previewW * scale, h = _previewH * scale;
        return new Rect((EditCanvasHost.ActualWidth - w) / 2, (EditCanvasHost.ActualHeight - h) / 2, w, h);
    }

    // ───────────────────────── Crop box ─────────────────────────

    private void UpdateCropOverlay()
    {
        if (CropOverlay.Visibility != Visibility.Visible) return;
        var r = PreviewRect();
        if (r.IsEmpty) return;

        var s = _editState;
        double cx = r.X + s.CropX * r.Width, cy = r.Y + s.CropY * r.Height;
        double cw = s.CropW * r.Width, ch = s.CropH * r.Height;

        Place(CropDimTop, r.X, r.Y, r.Width, cy - r.Y);
        Place(CropDimBottom, r.X, cy + ch, r.Width, r.Bottom - (cy + ch));
        Place(CropDimLeft, r.X, cy, cx - r.X, ch);
        Place(CropDimRight, cx + cw, cy, r.Right - (cx + cw), ch);
        Place(CropBorder, cx, cy, cw, ch);
        Place(CropLineV1, cx + cw / 3, cy, 1, ch);
        Place(CropLineV2, cx + cw * 2 / 3, cy, 1, ch);
        Place(CropLineH1, cx, cy + ch / 3, cw, 1);
        Place(CropLineH2, cx, cy + ch * 2 / 3, cw, 1);
        Place(CropHandleTL, cx - 7, cy - 7, 14, 14);
        Place(CropHandleTR, cx + cw - 7, cy - 7, 14, 14);
        Place(CropHandleBL, cx - 7, cy + ch - 7, 14, 14);
        Place(CropHandleBR, cx + cw - 7, cy + ch - 7, 14, 14);
    }

    private static void Place(FrameworkElement e, double x, double y, double w, double h)
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        e.Width = Math.Max(0, w);
        e.Height = Math.Max(0, h);
    }

    private void CropOverlay_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var r = PreviewRect();
        if (r.IsEmpty) return;
        var p = e.GetCurrentPoint(CropOverlay).Position;
        var s = _editState;
        double l = r.X + s.CropX * r.Width, t = r.Y + s.CropY * r.Height;
        double rr = l + s.CropW * r.Width, b = t + s.CropH * r.Height;
        const double grab = 18;

        bool Near(double x, double y) => Math.Abs(p.X - x) <= grab && Math.Abs(p.Y - y) <= grab;
        _cropDrag = Near(l, t) ? CropDrag.TopLeft
                  : Near(rr, t) ? CropDrag.TopRight
                  : Near(l, b) ? CropDrag.BottomLeft
                  : Near(rr, b) ? CropDrag.BottomRight
                  : p.X > l && p.X < rr && p.Y > t && p.Y < b ? CropDrag.Move
                  : CropDrag.None;
        if (_cropDrag == CropDrag.None) return;

        _dragStart = p;
        _dragStartState = _editState;
        CropOverlay.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void CropOverlay_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_cropDrag == CropDrag.None) return;
        var r = PreviewRect();
        if (r.IsEmpty) return;
        var p = e.GetCurrentPoint(CropOverlay).Position;
        double dx = (p.X - _dragStart.X) / r.Width, dy = (p.Y - _dragStart.Y) / r.Height;
        var s = _dragStartState;

        if (_cropDrag == CropDrag.Move)
        {
            double x = Math.Clamp(s.CropX + dx, 0, 1 - s.CropW);
            double y = Math.Clamp(s.CropY + dy, 0, 1 - s.CropH);
            _editState = s.WithCrop(x, y, s.CropW, s.CropH);
        }
        else
        {
            double minW = Math.Max(0.03, 32 / r.Width), minH = Math.Max(0.03, 32 / r.Height);
            bool left = _cropDrag is CropDrag.TopLeft or CropDrag.BottomLeft;
            bool top = _cropDrag is CropDrag.TopLeft or CropDrag.TopRight;

            // The opposite corner stays put.
            double ax = left ? s.CropX + s.CropW : s.CropX;
            double ay = top ? s.CropY + s.CropH : s.CropY;
            double mx = Math.Clamp((left ? s.CropX : s.CropX + s.CropW) + dx, 0, 1);
            double my = Math.Clamp((top ? s.CropY : s.CropY + s.CropH) + dy, 0, 1);
            // Size from the anchor to the pointer (never inside-out, never smaller than the minimum).
            double w = Math.Max(minW, left ? ax - mx : mx - ax);
            double h = Math.Max(minH, top ? ay - my : my - ay);
            double maxW = left ? ax : 1 - ax, maxH = top ? ay : 1 - ay;
            w = Math.Min(w, maxW);
            h = Math.Min(h, maxH);

            if (_aspect is double aspect && _previewW > 0 && _previewH > 0)
            {
                double rn = aspect * _previewH / _previewW; // ratio in 0..1 units
                if (w / h > rn) w = h * rn; else h = w / rn;
                if (w > maxW) { w = maxW; h = w / rn; }
                if (h > maxH) { h = maxH; w = h * rn; }
            }

            double x = left ? ax - w : ax;
            double y = top ? ay - h : ay;
            _editState = s.WithCrop(x, y, w, h);
        }
        UpdateCropOverlay();
        e.Handled = true;
    }

    private void CropOverlay_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        CropOverlay.ReleasePointerCapture(e.Pointer);
        FinishCropDrag();
    }

    private void CropOverlay_PointerCaptureLost(object sender, PointerRoutedEventArgs e) => FinishCropDrag();

    private void FinishCropDrag()
    {
        if (_cropDrag == CropDrag.None) return;
        _cropDrag = CropDrag.None;
        var final = _editState;
        _editState = _dragStartState; // so the whole drag becomes one undo step
        Commit(final);
    }

    private void Aspect_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string tag || _previewW <= 0) return;
        _aspectTag = tag;
        bool portrait = _previewH > _previewW;
        _aspect = tag switch
        {
            "free" => null,
            "original" => (double)_previewW / _previewH,
            "1:1" => 1.0,
            "4:3" => portrait ? 3.0 / 4 : 4.0 / 3,
            "3:2" => portrait ? 2.0 / 3 : 3.0 / 2,
            "16:9" => portrait ? 9.0 / 16 : 16.0 / 9,
            _ => null,
        };
        UpdateAspectButtons();

        if (_aspect is double aspect)
        {
            // Largest centred box with that shape.
            double rn = aspect * _previewH / _previewW;
            double w = 1, h = 1 / rn;
            if (h > 1) { h = 1; w = rn; }
            Commit(_editState.WithCrop((1 - w) / 2, (1 - h) / 2, w, h));
        }
    }

    private void UpdateAspectButtons()
    {
        foreach (var child in AspectGrid.Children)
            if (child is Button b)
                b.BorderBrush = (b.Tag as string) == _aspectTag ? AccentBrush : TransparentBrush;
    }

    private void RotateLeft_Click(object sender, RoutedEventArgs e) => Commit(_editState.RotateLeft());
    private void RotateRight_Click(object sender, RoutedEventArgs e) => Commit(_editState.RotateRight());
    private void FlipH_Click(object sender, RoutedEventArgs e) => Commit(_editState.FlipHorizontal());
    private void FlipV_Click(object sender, RoutedEventArgs e) => Commit(_editState.FlipVertical());

    private void ResetCrop_Click(object sender, RoutedEventArgs e)
    {
        _aspect = null;
        _aspectTag = "free";
        UpdateAspectButtons();
        Commit(_editState.ResetCrop());
    }

    // ───────────────────────── Adjust & filters ─────────────────────────

    private void Slider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_syncingSliders || !_editing || (sender as FrameworkElement)?.Tag is not string key) return;
        int v = (int)Math.Round(e.NewValue);
        var next = key switch
        {
            "Brightness" => _editState with { Brightness = v },
            "Contrast" => _editState with { Contrast = v },
            "Saturation" => _editState with { Saturation = v },
            "Warmth" => _editState with { Warmth = v },
            _ => _editState,
        };
        Commit(next, mergeKey: key);
    }

    private void ResetAdjust_Click(object sender, RoutedEventArgs e) =>
        Commit(_editState with { Brightness = 0, Contrast = 0, Saturation = 0, Warmth = 0 });

    private void BuildFilterButtons()
    {
        FilterGrid.Children.Clear();
        _filterButtons.Clear();
        DisposeFilterThumbs();
        if (_workPx == null) return;

        var (small, sw, sh) = ImageOps.Shrink(_workPx, _workW, _workH, 120);
        for (int i = 0; i < ImageOps.Filters.Length; i++)
        {
            string filter = ImageOps.Filters[i];
            var image = new Image { Stretch = Stretch.UniformToFill, Height = 64 };
            var button = new Button
            {
                Tag = filter,
                Padding = new Thickness(4),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                BorderThickness = new Thickness(2),
                BorderBrush = TransparentBrush,
                Content = new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        new Border { CornerRadius = new CornerRadius(4), Child = image },
                        new TextBlock { Text = filter, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center },
                    },
                },
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, $"{filter} filter");
            button.Click += (_, _) => Commit(_editState with { Filter = filter });
            Grid.SetRow(button, i / 3);
            Grid.SetColumn(button, i % 3);
            FilterGrid.Children.Add(button);
            _filterButtons.Add((button, filter));

            var source = new SoftwareBitmapSource();
            _filterThumbs.Add(source);
            image.Source = source;
            RunSafe(async () =>
            {
                var (px, w, h) = await Task.Run(() => ImageOps.Apply(small, sw, sh, new EditState(Filter: filter)));
                var bitmap = await Task.Run(() => ToDisplayBitmap(px, w, h));
                if (!_editing) { bitmap.Dispose(); return; }
                _filterBitmaps.Add(bitmap); // kept alive while shown, freed when the editor closes
                await source.SetBitmapAsync(bitmap);
            });
        }
    }

    private void DisposeFilterThumbs()
    {
        foreach (var t in _filterThumbs) t.Dispose();
        _filterThumbs.Clear();
        foreach (var b in _filterBitmaps) b.Dispose();
        _filterBitmaps.Clear();
    }
}
