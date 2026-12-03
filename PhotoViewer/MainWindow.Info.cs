using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage;

namespace PhotoViewer;

// Info panel: date taken, camera / lens / exposure, histogram, size, folder and GPS location.
public sealed partial class MainWindow
{
    private int _infoVersion;
    private bool _infoShown;

    private static readonly SolidColorBrush ActiveToolBrush = new(Microsoft.UI.ColorHelper.FromArgb(255, 0x3A, 0x3A, 0x3A));
    private static readonly SolidColorBrush TransparentBrush = new(Microsoft.UI.Colors.Transparent);
    private static readonly SolidColorBrush AccentBrush = new(Microsoft.UI.ColorHelper.FromArgb(255, 0x60, 0xCD, 0xFF));

    private static readonly string[] ExtraPhotoProperties =
    {
        "System.Photo.FNumber",
        "System.Photo.ExposureTime",
        "System.Photo.ISOSpeed",
        "System.Photo.FocalLength",
        "System.Photo.LensManufacturer",
        "System.Photo.LensModel",
    };

    private void Info_Click(object sender, RoutedEventArgs e) => ToggleInfoPanel();

    private void ToggleInfoPanel()
    {
        if (!_settings.EnableInfoPanel) return;
        _settings.InfoPanelOpen = !_settings.InfoPanelOpen;
        SettingsStore.Save(_settings);
        UpdateInfoPanelVisibility();
    }

    /// <summary>Shown when switched on, in the normal (not full screen) viewer, with a photo open.</summary>
    private void UpdateInfoPanelVisibility()
    {
        bool open = _settings.InfoPanelOpen && _settings.EnableInfoPanel;
        bool show = open && !_isFullScreen && _index >= 0 && _index < _photos.Count;
        InfoPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;

        // Just appeared (opened, or back from full screen): fill it for the current photo.
        if (show && !_infoShown)
        {
            var current = _photos[_index];
            RunSafe(() => LoadInfoAsync(current));
        }
        _infoShown = show;

        InfoButton.Background = open ? ActiveToolBrush : TransparentBrush;
        if (open) InfoIcon.Foreground = AccentBrush;
        else InfoIcon.ClearValue(IconElement.ForegroundProperty);
    }

    private void ClearInfo()
    {
        InfoDate.Text = "—";
        InfoCamera.Text = string.Empty;
        InfoLens.Text = string.Empty;
        InfoAperture.Text = InfoShutter.Text = InfoIso.Text = InfoFocal.Text = "—";
        InfoCameraCard.Visibility = Visibility.Collapsed;
        HistogramShape.Points = new PointCollection();
        InfoDimensions.Text = InfoSize.Text = InfoType.Text = InfoFolder.Text = string.Empty;
        InfoLocationSection.Visibility = Visibility.Collapsed;
    }

    /// <summary>Fills the panel for <paramref name="item"/>. Only runs while the panel is open.</summary>
    private async Task LoadInfoAsync(PhotoItem item)
    {
        if (InfoPanel.Visibility != Visibility.Visible) return;
        int version = ++_infoVersion;
        ClearInfo();

        var file = await StorageFile.GetFileFromPathAsync(item.Path);
        var basic = await file.GetBasicPropertiesAsync();
        var image = await file.Properties.GetImagePropertiesAsync();

        IDictionary<string, object>? extra = null;
        try { extra = await file.Properties.RetrievePropertiesAsync(ExtraPhotoProperties); }
        catch { /* some formats have no photo properties */ }

        if (version != _infoVersion) return; // another photo was opened meanwhile

        // Date
        bool hasTaken = image.DateTaken.Year > 1900;
        DateTimeOffset when = hasTaken ? image.DateTaken : file.DateCreated;
        InfoDate.Text = when.ToLocalTime().ToString("dddd, d MMMM yyyy · h:mm tt", English)
                        + (hasTaken ? string.Empty : "  (file date)");

        // Camera
        string make = image.CameraManufacturer?.Trim() ?? string.Empty;
        string model = image.CameraModel?.Trim() ?? string.Empty;
        string camera = model.StartsWith(make, StringComparison.OrdinalIgnoreCase) ? model : $"{make} {model}".Trim();

        string lens = $"{Text(extra, "System.Photo.LensManufacturer")} {Text(extra, "System.Photo.LensModel")}".Trim();
        double? fNumber = Number(extra, "System.Photo.FNumber");
        double? exposure = Number(extra, "System.Photo.ExposureTime");
        double? iso = Number(extra, "System.Photo.ISOSpeed");
        double? focal = Number(extra, "System.Photo.FocalLength");

        bool hasCamera = camera.Length > 0 || fNumber.HasValue || exposure.HasValue || iso.HasValue || focal.HasValue;
        InfoCameraCard.Visibility = hasCamera ? Visibility.Visible : Visibility.Collapsed;
        InfoCamera.Text = camera.Length > 0 ? camera : "Unknown camera";
        InfoLens.Text = lens;
        InfoLens.Visibility = lens.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        InfoAperture.Text = fNumber is > 0 ? $"f/{fNumber.Value.ToString("0.#", English)}" : "—";
        InfoShutter.Text = exposure is > 0 ? FormatShutter(exposure.Value) : "—";
        InfoIso.Text = iso is > 0 ? $"ISO {iso.Value:0}" : "—";
        InfoFocal.Text = focal is > 0 ? $"{focal.Value.ToString("0.#", English)} mm" : "—";

        // File details
        // Prefer the decoded size (already turned upright); fall back to what the file says.
        var shown = ReferenceEquals(_photos.ElementAtOrDefault(_index), item) ? _currentBitmap : null;
        uint width = shown != null ? (uint)shown.PixelWidth : image.Width;
        uint height = shown != null ? (uint)shown.PixelHeight : image.Height;
        if (width > 0 && height > 0)
            InfoDimensions.Text = $"{width:N0} × {height:N0}  ({width * (double)height / 1_000_000:0.#} MP)";
        InfoSize.Text = FormatSize(basic.Size);
        InfoType.Text = System.IO.Path.GetExtension(item.Path).TrimStart('.').ToUpperInvariant();
        InfoFolder.Text = System.IO.Path.GetDirectoryName(item.Path) ?? string.Empty;

        // Location
        if (image.Latitude is double lat && image.Longitude is double lon && !(lat == 0 && lon == 0))
        {
            InfoLocation.Text = $"{Math.Abs(lat).ToString("0.00000", English)}° {(lat >= 0 ? "N" : "S")}, " +
                                $"{Math.Abs(lon).ToString("0.00000", English)}° {(lon >= 0 ? "E" : "W")}";
            string la = lat.ToString("0.000000", CultureInfo.InvariantCulture);
            string lo = lon.ToString("0.000000", CultureInfo.InvariantCulture);
            InfoMapLink.NavigateUri = new Uri($"https://www.openstreetmap.org/?mlat={la}&mlon={lo}#map=15/{la}/{lo}");
            InfoLocationSection.Visibility = Visibility.Visible;
        }

        // Histogram last (it decodes a small copy of the photo)
        int[]? bins = await ComputeHistogramAsync(file);
        if (version != _infoVersion || bins == null) return;
        DrawHistogram(bins);
    }

    private static string FormatShutter(double seconds)
    {
        if (seconds >= 1) return $"{seconds.ToString("0.#", English)} s";
        return $"1/{Math.Round(1 / seconds):0}";
    }

    private static string Text(IDictionary<string, object>? props, string key) =>
        props != null && props.TryGetValue(key, out var v) && v is string s ? s.Trim() : string.Empty;

    private static double? Number(IDictionary<string, object>? props, string key)
    {
        if (props == null || !props.TryGetValue(key, out var v) || v == null) return null;
        try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); }
        catch { return null; }
    }

    /// <summary>Brightness histogram (256 bins) from a copy of the photo scaled down to 256 px.</summary>
    private static async Task<int[]?> ComputeHistogramAsync(StorageFile file)
    {
        try
        {
            using var stream = await file.OpenReadAsync();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            uint w = decoder.PixelWidth, h = decoder.PixelHeight;
            if (w == 0 || h == 0) return null;

            double scale = Math.Min(1.0, 256.0 / Math.Max(w, h));
            var transform = new BitmapTransform
            {
                ScaledWidth = Math.Max(1u, (uint)(w * scale)),
                ScaledHeight = Math.Max(1u, (uint)(h * scale)),
                InterpolationMode = BitmapInterpolationMode.Linear,
            };
            var data = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, transform,
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb);
            byte[] px = data.DetachPixelData();

            return await Task.Run(() =>
            {
                var bins = new int[256];
                for (int i = 0; i + 3 < px.Length; i += 4)
                    bins[(px[i + 2] * 54 + px[i + 1] * 183 + px[i] * 19) >> 8]++; // Rec. 709 luma
                return bins;
            });
        }
        catch
        {
            return null; // format the decoder can't read: no histogram
        }
    }

    private void DrawHistogram(int[] bins)
    {
        // Scale to the tallest bin, ignoring pure black/white spikes; sqrt keeps small values visible.
        double max = 1;
        for (int i = 1; i < 255; i++) max = Math.Max(max, bins[i]);

        var points = new PointCollection { new Point(0, 100) };
        for (int i = 0; i < 256; i++)
        {
            double v = Math.Min(1.0, Math.Sqrt(bins[i] / max));
            points.Add(new Point(i, 100 - v * 100));
        }
        points.Add(new Point(255, 100));
        HistogramShape.Points = points;
    }
}
