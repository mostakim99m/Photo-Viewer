using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace PhotoViewer;

// Saving edits: the same edits are redone on the full-size photo, encoded in the file's own
// format (JPEG quality 92 %), with date / camera / exposure / GPS copied over.
// "Save" replaces the original after putting a backup of it in the Recycle Bin;
// "Save a copy" writes "<name> (edited).<ext>" next to it.
public sealed partial class MainWindow
{
    private bool _saving;

    /// <summary>Photo properties copied from the original into the saved file (when the format has them).</summary>
    private static readonly string[] KeptMetadata =
    {
        "System.Photo.DateTaken",
        "System.Photo.CameraManufacturer",
        "System.Photo.CameraModel",
        "System.Photo.LensManufacturer",
        "System.Photo.LensModel",
        "System.Photo.FNumber",
        "System.Photo.ExposureTime",
        "System.Photo.ISOSpeed",
        "System.Photo.FocalLength",
        "System.Photo.Flash",
        "System.GPS.Latitude",
        "System.GPS.LatitudeRef",
        "System.GPS.Longitude",
        "System.GPS.LongitudeRef",
        "System.GPS.Altitude",
        "System.GPS.AltitudeRef",
        "System.Author",
        "System.Copyright",
        "System.Title",
        "System.Keywords",
    };

    private static Guid? EncoderFor(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" or ".jpe" or ".jfif" => BitmapEncoder.JpegEncoderId,
        ".png" => BitmapEncoder.PngEncoderId,
        ".bmp" => BitmapEncoder.BmpEncoderId,
        ".tif" or ".tiff" => BitmapEncoder.TiffEncoderId,
        _ => null, // GIF (animation), HEIC, WebP, AVIF, RAW…: only "Save a copy" (as JPEG)
    };

    private static bool CanSaveInPlace(string path) => EncoderFor(path) != null;

    private void EditSave_Click(object sender, RoutedEventArgs e) => RunSafe(SaveInPlaceAsync);
    private void EditSaveCopy_Click(object sender, RoutedEventArgs e) => RunSafe(SaveCopyAsync);

    private async Task SaveInPlaceAsync()
    {
        if (!_editing || _saving || _editItem == null || _editState.IsOriginal) return;
        string original = _editItem.Path;
        if (!CanSaveInPlace(original)) { await SaveCopyAsync(); return; }

        if (_settings.ConfirmOverwrite && !await ConfirmOverwriteAsync()) return;

        await RunSaveAsync(async () =>
        {
            string dir = System.IO.Path.GetDirectoryName(original)!;
            string temp = System.IO.Path.Combine(dir, $".{System.IO.Path.GetFileName(original)}.{Guid.NewGuid():N}.tmp");
            try
            {
                // 1. Write the edited photo next to the original (nothing is touched if this fails).
                await RenderFullSizeToFileAsync(original, temp, EncoderFor(original)!.Value);

                // 2. Back up the original to the Recycle Bin.
                await BackUpToRecycleBinAsync(original);

                // 3. Put the edited photo in its place.
                File.Move(temp, original, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { /* ignore */ }
            }

            _library.ForgetContaining(original);
            _galleryNeedsReload = true;
            ExitEdit();
            await ShowAsync(_index); // show the saved result
        });
    }

    private async Task SaveCopyAsync()
    {
        if (!_editing || _saving || _editItem == null || _editState.IsOriginal) return;
        string original = _editItem.Path;

        await RunSaveAsync(async () =>
        {
            var encoder = EncoderFor(original);
            string ext = encoder != null ? System.IO.Path.GetExtension(original) : ".jpg";
            string target = UniqueName(original, "edited", ext);

            await RenderFullSizeToFileAsync(original, target, encoder ?? BitmapEncoder.JpegEncoderId);

            _library.ForgetContaining(target);
            _galleryNeedsReload = true;

            // Show the new copy right after the original.
            int at = Math.Min(_index + 1, _photos.Count);
            _suppressSelection = true;
            _photos.Insert(at, new PhotoItem(target, DateTime.Now));
            _suppressSelection = false;
            ExitEdit();
            await ShowAsync(at);
        });
    }

    /// <summary>Runs a save with the busy indicator; errors are shown and the editor stays open.</summary>
    private async Task RunSaveAsync(Func<Task> save)
    {
        _saving = true;
        EditLoading.IsActive = true;
        EditSaveButton.IsEnabled = EditSaveCopyButton.IsEnabled = false;
        try
        {
            await save();
        }
        catch (Exception ex)
        {
            CrashReporter.Log(ex, "Saving an edited photo");
            await ShowMessageAsync("Couldn't save", ex.Message);
        }
        finally
        {
            _saving = false;
            EditLoading.IsActive = false;
            if (_editing) OnEditStateChanged();
        }
    }

    private async Task<bool> ConfirmOverwriteAsync()
    {
        if (_dialogOpen) return false;
        var dontAsk = new CheckBox { Content = "Don't ask again" };
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Style = Application.Current.Resources["DefaultContentDialogStyle"] as Style,
            Title = "Replace the original photo?",
            Content = new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    new TextBlock
                    {
                        Text = "The edited photo will replace the original. A backup of the original is put in the Recycle Bin, so you can restore it from there.",
                        TextWrapping = TextWrapping.Wrap,
                    },
                    dontAsk,
                },
            },
            PrimaryButtonText = "Save",
            SecondaryButtonText = "Save a copy instead",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };

        _dialogOpen = true;
        var result = await dialog.ShowAsync();
        _dialogOpen = false;

        if (result == ContentDialogResult.Secondary)
        {
            RunSafe(SaveCopyAsync);
            return false;
        }
        if (result != ContentDialogResult.Primary) return false;

        if (dontAsk.IsChecked == true)
        {
            _settings.ConfirmOverwrite = false;
            SettingsStore.Save(_settings);
        }
        return true;
    }

    /// <summary>Decodes the full-size original, applies the edits and encodes the result to <paramref name="target"/>.</summary>
    private async Task RenderFullSizeToFileAsync(string sourcePath, string target, Guid encoderId)
    {
        var state = _editState;
        var file = await StorageFile.GetFileFromPathAsync(sourcePath);

        var (src, w, h) = await DecodeForEditAsync(file, maxSide: 0);
        var (px, ow, oh) = await Task.Run(() => ImageOps.Apply(src, w, h, state));
        src = Array.Empty<byte>(); // let the full-size source go before encoding

        // Metadata from the original (each property separately: formats differ in what they support).
        var metadata = new List<KeyValuePair<string, BitmapTypedValue>>();
        double dpiX = 96, dpiY = 96;
        try
        {
            using var inStream = await file.OpenReadAsync();
            var decoder = await BitmapDecoder.CreateAsync(inStream);
            if (decoder.DpiX > 0) dpiX = decoder.DpiX;
            if (decoder.DpiY > 0) dpiY = decoder.DpiY;
            foreach (string key in KeptMetadata)
            {
                try
                {
                    var found = await decoder.BitmapProperties.GetPropertiesAsync(new[] { key });
                    if (found.TryGetValue(key, out var value) && value != null) metadata.Add(new(key, value));
                }
                catch
                {
                    // property not present / not supported
                }
            }
        }
        catch
        {
            // no metadata: save the pixels anyway
        }

        bool jpeg = encoderId == BitmapEncoder.JpegEncoderId;
        using var memory = new InMemoryRandomAccessStream();
        BitmapEncoder encoder = jpeg
            ? await BitmapEncoder.CreateAsync(encoderId, memory, new BitmapPropertySet
              {
                  { "ImageQuality", new BitmapTypedValue(0.92f, PropertyType.Single) },
              })
            : await BitmapEncoder.CreateAsync(encoderId, memory);

        encoder.SetPixelData(BitmapPixelFormat.Bgra8,
            jpeg ? BitmapAlphaMode.Ignore : BitmapAlphaMode.Straight,
            (uint)ow, (uint)oh, dpiX, dpiY, px);

        foreach (var item in metadata)
        {
            try { await encoder.BitmapProperties.SetPropertiesAsync(new[] { item }); }
            catch { /* this format can't hold that property */ }
        }

        await encoder.FlushAsync();

        // Copy the encoded bytes to disk.
        var bytes = new byte[memory.Size];
        using (var reader = new DataReader(memory.GetInputStreamAt(0)))
        {
            await reader.LoadAsync((uint)memory.Size);
            reader.ReadBytes(bytes);
        }
        await File.WriteAllBytesAsync(target, bytes);
    }

    /// <summary>Copies the file to "&lt;name&gt; (original).ext" and sends that copy to the Recycle Bin.</summary>
    private static async Task BackUpToRecycleBinAsync(string path)
    {
        string backup = UniqueName(path, "original", System.IO.Path.GetExtension(path));
        File.Copy(path, backup);
        try
        {
            var copy = await StorageFile.GetFileFromPathAsync(backup);
            await copy.DeleteAsync(StorageDeleteOption.Default); // Default = Recycle Bin
        }
        catch (Exception ex)
        {
            // Recycle Bin not available (e.g. network drive): keep the backup next to the photo.
            CrashReporter.Log(ex, $"Backup left at {backup}");
        }
    }

    /// <summary>"IMG_0142 (edited).jpg", or "(edited 2)", "(edited 3)"… if that exists.</summary>
    private static string UniqueName(string path, string label, string ext)
    {
        string dir = System.IO.Path.GetDirectoryName(path)!;
        string stem = System.IO.Path.GetFileNameWithoutExtension(path);
        for (int n = 1; ; n++)
        {
            string name = n == 1 ? $"{stem} ({label}){ext}" : $"{stem} ({label} {n}){ext}";
            string candidate = System.IO.Path.Combine(dir, name);
            if (!File.Exists(candidate)) return candidate;
        }
    }
}
