using System.Collections.Concurrent;

namespace PhotoViewer;

/// <summary>A photo found on disk: path + date (taken, or modified).</summary>
public sealed record PhotoEntry(string Path, DateTime Date)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>
/// Scans library folders (including sub-folders) on a background thread and caches the result.
/// Pure .NET: no UI types, safe to call from any thread.
/// </summary>
public sealed class PhotoLibrary
{
    private readonly ConcurrentDictionary<string, Task<List<PhotoEntry>>> _scans = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTime> _dateCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>All photos in <paramref name="folder"/> and its sub-folders.</summary>
    public Task<List<PhotoEntry>> GetFolderAsync(string folder, bool refresh = false)
    {
        if (refresh) _scans.TryRemove(folder, out _);
        return _scans.GetOrAdd(folder, f => Task.Run(() => Scan(f)));
    }

    /// <summary>Photos from all folders, without duplicates (folders may be nested).</summary>
    public async Task<List<PhotoEntry>> GetAllAsync(IEnumerable<string> folders, bool refresh = false)
    {
        var lists = await Task.WhenAll(folders.Select(f => GetFolderAsync(f, refresh)));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var all = new List<PhotoEntry>();
        foreach (var list in lists)
            foreach (var p in list)
                if (seen.Add(p.Path)) all.Add(p);
        return all;
    }

    /// <summary>Entries for specific files (used for Favorites); missing files are skipped.</summary>
    public Task<List<PhotoEntry>> GetFilesAsync(IEnumerable<string> paths) =>
        Task.Run(() => paths.Where(File.Exists).Select(p => new PhotoEntry(p, DateOf(p))).ToList());

    /// <summary>Forget a deleted file in every cached folder scan.</summary>
    public void Remove(string path)
    {
        foreach (var task in _scans.Values)
        {
            if (task.IsCompletedSuccessfully)
            {
                var list = task.Result;
                lock (list) list.RemoveAll(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    public void Forget(string folder) => _scans.TryRemove(folder, out _);

    /// <summary>Rescan (next time) every library folder that contains <paramref name="filePath"/>.</summary>
    public void ForgetContaining(string filePath)
    {
        string dir = System.IO.Path.GetDirectoryName(filePath) ?? string.Empty;
        foreach (var folder in _scans.Keys)
        {
            string f = folder.TrimEnd('\\', '/');
            if (dir.Equals(f, StringComparison.OrdinalIgnoreCase) ||
                dir.StartsWith(f + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                _scans.TryRemove(folder, out _);
        }
    }

    private DateTime DateOf(string path) => _dateCache.GetOrAdd(path, ExifDate.Get);

    private List<PhotoEntry> Scan(string folder)
    {
        var result = new List<PhotoEntry>();
        if (!Directory.Exists(folder)) return result;

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        };

        try
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*", options))
            {
                if (ImageFormats.IsSupported(file))
                    result.Add(new PhotoEntry(file, DateOf(file)));
            }
        }
        catch
        {
            // Folder vanished or became unreadable mid-scan: keep what we found.
        }
        return result;
    }
}
