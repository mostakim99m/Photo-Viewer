using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace PhotoViewer;

/// <summary>One photo shown in the gallery grid or the viewer filmstrip (plain data, no images).</summary>
public sealed class PhotoItem
{
    public PhotoItem(string path, DateTime? date = null)
    {
        Path = path;
        Name = System.IO.Path.GetFileName(path);
        Date = date ?? DateTime.MinValue;
    }

    public PhotoItem(PhotoEntry entry) : this(entry.Path, entry.Date) { }

    public string Path { get; }
    public string Name { get; }
    public DateTime Date { get; }
}

/// <summary>
/// Puts thumbnails into the Image of a grid / filmstrip tile (the pattern Microsoft recommends
/// for virtualized lists). Each tile keeps ONE BitmapImage for its whole life and only swaps
/// what it shows, so scrolling through thousands of photos creates no image objects that the
/// .NET garbage collector later has to release from its own thread (a known source of WinUI
/// "wrong thread" crashes). A late result is dropped if the tile has moved on to another photo.
/// </summary>
internal static class Thumbnails
{
    private sealed class TileState
    {
        public PhotoItem? Item;      // what the tile should show now
        public BitmapImage? Bitmap;  // created once, reused
        public bool Busy;            // a SetSourceAsync is running on Bitmap
    }

    // At most 4 thumbnails are fetched at once.
    private static readonly SemaphoreSlim Gate = new(4);
    private static int _generation;

    /// <summary>Drops all requests that haven't started yet (the gallery switched view).</summary>
    public static void CancelPending() => _generation++;

    /// <summary>Call from ContainerContentChanging (UI thread).</summary>
    public static void Update(ContainerContentChangingEventArgs args)
    {
        var image = FindImage(args.ItemContainer.ContentTemplateRoot);
        if (image == null) return;

        if (image.Tag is not TileState state)
        {
            state = new TileState();
            image.Tag = state;
        }

        if (args.InRecycleQueue || args.Item is not PhotoItem photo)
        {
            state.Item = null;
            image.Opacity = 0; // hide the old picture; the grey tile shows through
            return;
        }

        if (ReferenceEquals(state.Item, photo) && image.Opacity > 0) return; // already showing it
        state.Item = photo;
        image.Opacity = 0;
        _ = LoadAsync(image, state, photo);
    }

    private static async Task LoadAsync(Image image, TileState state, PhotoItem photo)
    {
        int generation = _generation;
        bool entered = false;
        try
        {
            await Gate.WaitAsync();
            entered = true;
            if (generation != _generation || !ReferenceEquals(state.Item, photo)) return; // scrolled away

            var file = await StorageFile.GetFileFromPathAsync(photo.Path);
            using var thumb = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, 256, ThumbnailOptions.ResizeThumbnail);
            if (thumb == null) return;

            // Only one SetSourceAsync at a time per tile.
            while (state.Busy)
            {
                await Task.Delay(15);
                if (!ReferenceEquals(state.Item, photo)) return;
            }
            if (!ReferenceEquals(state.Item, photo)) return;

            state.Busy = true;
            try
            {
                if (state.Bitmap == null)
                {
                    state.Bitmap = new BitmapImage();
                    image.Source = state.Bitmap;
                }
                await state.Bitmap.SetSourceAsync(thumb);
            }
            finally
            {
                state.Busy = false;
            }

            if (ReferenceEquals(state.Item, photo)) image.Opacity = 1;
        }
        catch
        {
            // Unreadable file: the tile keeps its grey placeholder.
        }
        finally
        {
            if (entered) Gate.Release();
        }
    }

    private static Image? FindImage(UIElement? root) => root switch
    {
        Image i => i,
        Border { Child: Image i } => i,
        Panel panel => panel.Children.OfType<Image>().FirstOrDefault(),
        _ => null,
    };
}

/// <summary>A month section in the gallery ("November 2026 · 42 items").</summary>
public sealed class PhotoGroup : List<PhotoItem>
{
    public PhotoGroup(string title, IEnumerable<PhotoItem> items) : base(items)
    {
        Title = title;
    }

    public string Title { get; }
    public string CountText => Count == 1 ? "  ·  1 item" : $"  ·  {Count:N0} items";
}

/// <summary>A library folder in the sidebar.</summary>
public sealed class FolderEntry
{
    public FolderEntry(string path)
    {
        Path = path;
        string name = System.IO.Path.GetFileName(path.TrimEnd('\\', '/'));
        Name = string.IsNullOrEmpty(name) ? path : name;
    }

    public string Path { get; }
    public string Name { get; }
}
