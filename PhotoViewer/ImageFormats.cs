using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Globalization;
using System.Text;

namespace PhotoViewer;

/// <summary>Which files the app treats as photos.</summary>
internal static class ImageFormats
{
    public static readonly string[] Extensions =
    {
        ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".bmp", ".gif", ".tif", ".tiff",
        ".webp", ".heic", ".heif", ".avif", ".ico", ".jxr", ".dng",
    };

    private static readonly HashSet<string> Set = new(Extensions, StringComparer.OrdinalIgnoreCase);

    public static bool IsSupported(string path) => Set.Contains(Path.GetExtension(path));
}

/// <summary>
/// Reads "date taken" (EXIF DateTimeOriginal) straight from a JPEG header.
/// Much faster than the Windows property system when scanning thousands of files.
/// </summary>
internal static class ExifDate
{
    private const int MaxHeaderBytes = 128 * 1024;

    /// <summary>Date taken, or the file's last-modified time if there is none.</summary>
    public static DateTime Get(string path)
    {
        string ext = Path.GetExtension(path);
        if (ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".jpe", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".jfif", StringComparison.OrdinalIgnoreCase))
        {
            var taken = TryReadJpeg(path);
            if (taken.HasValue) return taken.Value;
        }

        try { return File.GetLastWriteTime(path); }
        catch { return DateTime.MinValue; }
    }

    private static DateTime? TryReadJpeg(string path)
    {
        try
        {
            byte[] buf;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096))
            {
                int len = (int)Math.Min(fs.Length, MaxHeaderBytes);
                buf = new byte[len];
                int read = 0;
                while (read < len)
                {
                    int n = fs.Read(buf, read, len - read);
                    if (n <= 0) break;
                    read += n;
                }
                if (read < len) Array.Resize(ref buf, read);
            }

            if (buf.Length < 4 || buf[0] != 0xFF || buf[1] != 0xD8) return null;

            int pos = 2;
            while (pos + 4 <= buf.Length)
            {
                if (buf[pos] != 0xFF) return null;
                byte marker = buf[pos + 1];
                if (marker == 0xD9 || marker == 0xDA) return null; // end of image / start of scan
                int segLen = (buf[pos + 2] << 8) | buf[pos + 3];
                if (segLen < 2) return null;

                if (marker == 0xE1 && pos + 10 <= buf.Length &&
                    buf[pos + 4] == (byte)'E' && buf[pos + 5] == (byte)'x' && buf[pos + 6] == (byte)'i' &&
                    buf[pos + 7] == (byte)'f' && buf[pos + 8] == 0 && buf[pos + 9] == 0)
                {
                    int tiff = pos + 10;
                    int end = Math.Min(buf.Length, pos + 2 + segLen);
                    return ReadTiff(buf, tiff, end);
                }
                pos += 2 + segLen;
            }
        }
        catch
        {
            // unreadable or unusual file
        }
        return null;
    }

    private static DateTime? ReadTiff(byte[] b, int tiff, int end)
    {
        if (tiff + 8 > end) return null;
        bool le;
        if (b[tiff] == (byte)'I' && b[tiff + 1] == (byte)'I') le = true;
        else if (b[tiff] == (byte)'M' && b[tiff + 1] == (byte)'M') le = false;
        else return null;

        ushort U16(int o) => le ? BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(o, 2)) : BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(o, 2));
        uint U32(int o) => le ? BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o, 4)) : BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(o, 4));

        DateTime? fallback = null;   // IFD0 DateTime (0x0132)
        int exifIfd = -1;

        int ifd0 = tiff + (int)U32(tiff + 4);
        if (!ScanIfd(ifd0)) return null;

        if (exifIfd > 0)
        {
            DateTime? original = null;
            int start = tiff + exifIfd;
            if (start + 2 <= end)
            {
                int count = U16(start);
                for (int i = 0; i < count; i++)
                {
                    int e = start + 2 + i * 12;
                    if (e + 12 > end) break;
                    ushort tag = U16(e);
                    if (tag == 0x9003 || tag == 0x9004) // DateTimeOriginal, DateTimeDigitized
                    {
                        var d = ReadAsciiDate(e);
                        if (d.HasValue && (tag == 0x9003 || original == null)) original = d;
                    }
                }
            }
            if (original.HasValue) return original;
        }
        return fallback;

        bool ScanIfd(int start)
        {
            if (start < tiff || start + 2 > end) return false;
            int count = U16(start);
            for (int i = 0; i < count; i++)
            {
                int e = start + 2 + i * 12;
                if (e + 12 > end) break;
                ushort tag = U16(e);
                if (tag == 0x8769) exifIfd = (int)U32(e + 8);
                else if (tag == 0x0132) fallback = ReadAsciiDate(e);
            }
            return true;
        }

        DateTime? ReadAsciiDate(int entry)
        {
            // type 2 (ASCII), count 20, value stored at an offset
            uint count = U32(entry + 4);
            if (count < 19) return null;
            int off = tiff + (int)U32(entry + 8);
            if (off < tiff || off + 19 > end) return null;
            string s = Encoding.ASCII.GetString(b, off, 19); // "YYYY:MM:DD HH:MM:SS"
            if (DateTime.TryParseExact(s, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                && dt.Year > 1900)
                return dt;
            return null;
        }
    }
}

/// <summary>Sorts file names the same way File Explorer does (IMG_2 before IMG_10).</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StrCmpLogicalW(string a, string b);

    public int Compare(string? x, string? y) => StrCmpLogicalW(x ?? string.Empty, y ?? string.Empty);
}
