using System.Runtime.InteropServices;

namespace PhotoViewer;

/// <summary>Writes crash.log and shows a message box, so a crash is never silent.</summary>
internal static class CrashReporter
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    private static bool _shown;

    /// <summary>Writes to crash.log only (no message box).</summary>
    public static string? Log(Exception? ex, string where)
    {
        string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] v{typeof(CrashReporter).Assembly.GetName().Version} {where}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}";
        return TryWrite(ExeFolder(), entry)
            ?? TryWrite(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhotoViewer"), entry);
    }

    public static void Report(Exception? ex, string where)
    {
        string? logPath = Log(ex, where);

        if (_shown) return;
        _shown = true;
        try
        {
            MessageBoxW(IntPtr.Zero,
                $"Photo Viewer ran into a problem ({where}).\n\n{ex?.GetType().Name}: {ex?.Message}\n\nDetails saved to:\n{logPath ?? "(could not write log)"}",
                "Photo Viewer", 0x10 /* MB_ICONERROR */);
        }
        catch
        {
            // nothing else we can do
        }
    }

    private static string? ExeFolder() =>
        Environment.ProcessPath is { } p ? Path.GetDirectoryName(p) : AppContext.BaseDirectory;

    private static string? TryWrite(string? folder, string text)
    {
        if (string.IsNullOrEmpty(folder)) return null;
        try
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "crash.log");
            File.AppendAllText(path, text);
            return path;
        }
        catch
        {
            return null;
        }
    }
}
