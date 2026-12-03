using System.Text.Json;

namespace PhotoViewer;

/// <summary>Everything the app remembers between runs (saved as JSON).</summary>
public sealed class AppSettings
{
    /// <summary>Folders shown in the gallery sidebar (scanned with their sub-folders).</summary>
    public List<string> Folders { get; set; } = new();

    /// <summary>False until the default folders (Pictures, Downloads…) have been added once.</summary>
    public bool FoldersInitialized { get; set; }

    public List<string> Favorites { get; set; } = new();

    /// <summary>DateDesc, DateAsc or Name.</summary>
    public string Sort { get; set; } = "DateDesc";

    public WindowPlacement? Window { get; set; }

    /// <summary>The viewer's info panel was open when the app was last used.</summary>
    public bool InfoPanelOpen { get; set; }

    public int SlideshowSeconds { get; set; } = 5;
    public bool SlideshowShuffle { get; set; }
    public bool SlideshowLoop { get; set; } = true;

    /// <summary>Ask before "Save" replaces the original photo.</summary>
    public bool ConfirmOverwrite { get; set; } = true;

    /// <summary>Ask before a photo is moved to the Recycle Bin.</summary>
    public bool ConfirmDelete { get; set; } = true;

    /// <summary>"Scroll" (Ctrl+wheel zooms) or "Navigate" (wheel goes to the next / previous photo).</summary>
    public string WheelAction { get; set; } = "Scroll";

    /// <summary>"Fit" (fit to window) or "Actual" (100 %) when a photo opens.</summary>
    public string DefaultZoom { get; set; } = "Fit";

    public bool ShowFilmstrip { get; set; } = true;

    /// <summary>The viewer's toolbar and filmstrip float over the photo and hide when the mouse rests.</summary>
    public bool AutoHideControls { get; set; }

    // ───── Features that can be switched off (Settings › Features) ─────

    /// <summary>Off: the app opens straight to the viewer and never scans folders.</summary>
    public bool EnableGallery { get; set; } = true;
    public bool EnableEditor { get; set; } = true;
    public bool EnableSlideshow { get; set; } = true;
    public bool EnableInfoPanel { get; set; } = true;
    public bool EnableFavorites { get; set; } = true;
}

public sealed class WindowPlacement
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Maximized { get; set; }
}

/// <summary>Loads and saves <see cref="AppSettings"/> in %LocalAppData%\PhotoViewer\settings.json.</summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string FolderPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhotoViewer");

    public static string FilePath => Path.Combine(FolderPath, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options);
                if (s != null)
                {
                    s.Folders ??= new();
                    s.Favorites ??= new();
                    s.Sort ??= "DateDesc";
                    return s;
                }
            }
        }
        catch
        {
            // Corrupt file: start fresh rather than crash.
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(FolderPath);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
            File.Move(tmp, FilePath, overwrite: true); // atomic-ish: never leaves a half-written file
        }
        catch
        {
            // Not critical; the app keeps working without saved settings.
        }
    }

    /// <summary>Pictures, Pictures\Screenshots and Downloads, if they exist.</summary>
    public static List<string> DefaultFolders()
    {
        var list = new List<string>();
        string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

        if (Directory.Exists(pictures)) list.Add(pictures);
        if (Directory.Exists(Path.Combine(pictures, "Screenshots"))) list.Add(Path.Combine(pictures, "Screenshots"));
        if (Directory.Exists(downloads)) list.Add(downloads);
        return list;
    }
}
