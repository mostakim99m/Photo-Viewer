using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PhotoViewer
{
    static class Formats
    {
        public static readonly string[] Extensions = {
            ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".bmp", ".gif", ".tif", ".tiff",
            ".webp", ".heic", ".heif", ".avif", ".ico", ".jxr", ".wdp", ".dng" };
        static readonly HashSet<string> set = new HashSet<string>(Extensions, StringComparer.OrdinalIgnoreCase);
        public static bool IsPhoto(string path) { return set.Contains(Path.GetExtension(path)); }

        public static string Kind(string path)
        {
            string e = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
            if (e == "JPG" || e == "JPEG" || e == "JPE" || e == "JFIF") return "JPEG";
            if (e == "TIF") return "TIFF";
            if (e == "HEIF") return "HEIC";
            return e;
        }
    }

    /// Sorts names the way File Explorer does (IMG_2 before IMG_10).
    sealed class Natural : IComparer<string>
    {
        public static readonly Natural Instance = new Natural();
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int StrCmpLogicalW(string a, string b);
        public int Compare(string x, string y) { return StrCmpLogicalW(x ?? "", y ?? ""); }
    }

    /// One photo: its path and the date it was taken (EXIF), or the file date.
    sealed class Photo
    {
        public readonly string Path;
        public readonly DateTime Date;
        public Photo(string path, DateTime date) { Path = path; Date = date; }
        public string Name { get { return System.IO.Path.GetFileName(Path); } }
    }

    /// The date a photo was taken, from the EXIF of a JPEG (fast: reads only the start of the file).
    static class ExifDate
    {
        static readonly ConcurrentDictionary<string, DateTime> cache = new ConcurrentDictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        public static DateTime Get(string path) { return cache.GetOrAdd(path, Read); }
        public static void Forget(string path) { DateTime d; cache.TryRemove(path, out d); }

        static DateTime Read(string path)
        {
            string ext = Formats.Kind(path);
            if (ext == "JPEG")
            {
                DateTime? d = FromJpeg(path);
                if (d.HasValue) return d.Value;
            }
            try { return File.GetLastWriteTime(path); } catch { return DateTime.MinValue; }
        }

        static DateTime? FromJpeg(string path)
        {
            try
            {
                byte[] b;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096))
                {
                    int len = (int)Math.Min(fs.Length, 128 * 1024);
                    b = new byte[len];
                    int read = 0, n;
                    while (read < len && (n = fs.Read(b, read, len - read)) > 0) read += n;
                    if (read < len) Array.Resize(ref b, read);
                }
                if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8) return null;
                int pos = 2;
                while (pos + 4 <= b.Length)
                {
                    if (b[pos] != 0xFF) return null;
                    byte marker = b[pos + 1];
                    if (marker == 0xD9 || marker == 0xDA) return null;
                    int seg = (b[pos + 2] << 8) | b[pos + 3];
                    if (seg < 2) return null;
                    if (marker == 0xE1 && pos + 10 <= b.Length && b[pos + 4] == 'E' && b[pos + 5] == 'x' && b[pos + 6] == 'i' && b[pos + 7] == 'f')
                        return Tiff(b, pos + 10, Math.Min(b.Length, pos + 2 + seg));
                    pos += 2 + seg;
                }
            }
            catch { }
            return null;
        }

        static DateTime? Tiff(byte[] b, int t, int end)
        {
            if (t + 8 > end) return null;
            bool le = b[t] == 'I';
            if (!le && b[t] != 'M') return null;
            Func<int, int> u16 = o => le ? b[o] | b[o + 1] << 8 : b[o] << 8 | b[o + 1];
            Func<int, int> u32 = o => le ? b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24 : b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3];
            Func<int, DateTime?> date = e =>
            {
                if (u32(e + 4) < 19) return null;
                int off = t + u32(e + 8);
                if (off < t || off + 19 > end) return null;
                DateTime dt;
                return DateTime.TryParseExact(Encoding.ASCII.GetString(b, off, 19), "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt) && dt.Year > 1900 ? dt : (DateTime?)null;
            };
            DateTime? fallback = null; int exif = -1;
            int ifd = t + u32(t + 4);
            if (ifd < t || ifd + 2 > end) return null;
            for (int i = 0, c = u16(ifd); i < c; i++)
            {
                int e = ifd + 2 + i * 12; if (e + 12 > end) break;
                int tag = u16(e);
                if (tag == 0x8769) exif = u32(e + 8); else if (tag == 0x0132) fallback = date(e);
            }
            if (exif > 0 && t + exif + 2 <= end)
            {
                int s = t + exif; DateTime? orig = null;
                for (int i = 0, c = u16(s); i < c; i++)
                {
                    int e = s + 2 + i * 12; if (e + 12 > end) break;
                    int tag = u16(e);
                    if (tag == 0x9003 || (tag == 0x9004 && orig == null)) { var d = date(e); if (d.HasValue) orig = d; }
                }
                if (orig.HasValue) return orig;
            }
            return fallback;
        }
    }

    /// Finds the photos in the gallery folders (with their sub-folders), once per folder until refreshed.
    static class Library
    {
        static readonly ConcurrentDictionary<string, List<Photo>> scans = new ConcurrentDictionary<string, List<Photo>>(StringComparer.OrdinalIgnoreCase);

        public static List<Photo> Folder(string folder, bool refresh)
        {
            List<Photo> l;
            if (!refresh && scans.TryGetValue(folder, out l)) return l;
            l = Scan(folder);
            scans[folder] = l;
            return l;
        }

        public static List<Photo> All(IEnumerable<string> folders, bool refresh)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var all = new List<Photo>();
            foreach (string f in folders)
                foreach (Photo p in Folder(f, refresh))
                    if (seen.Add(p.Path)) all.Add(p);
            return all;
        }

        public static void Remove(string path)
        {
            foreach (var l in scans.Values) lock (l) l.RemoveAll(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase));
        }

        public static void Forget(string folder) { List<Photo> l; scans.TryRemove(folder, out l); }

        /// The photos in one folder (not its sub-folders), in Explorer's name order: the viewer's list for a photo opened from a file.
        public static List<Photo> Siblings(string file)
        {
            var list = new List<Photo>();
            try
            {
                string dir = Path.GetDirectoryName(file);
                foreach (string f in Directory.EnumerateFiles(dir))
                    if (Formats.IsPhoto(f) && (File.GetAttributes(f) & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                        list.Add(new Photo(f, DateTime.MinValue));
                list.Sort((a, b) => Natural.Instance.Compare(a.Name, b.Name));
            }
            catch { }
            if (!list.Any(p => string.Equals(p.Path, file, StringComparison.OrdinalIgnoreCase))) list.Insert(0, new Photo(file, DateTime.MinValue));
            return list;
        }

        static List<Photo> Scan(string root)
        {
            var result = new List<Photo>();
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                string dir = stack.Pop();
                try
                {
                    foreach (string f in Directory.EnumerateFiles(dir))
                        if (Formats.IsPhoto(f)) result.Add(new Photo(f, ExifDate.Get(f)));
                    foreach (string d in Directory.EnumerateDirectories(dir))
                    {
                        var a = File.GetAttributes(d);
                        if ((a & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) == 0) stack.Push(d);
                    }
                }
                catch { }   // a folder that cannot be read
            }
            return result;
        }
    }

    /// Opens photos with the decoders Windows has (WIC): JPEG, PNG, GIF, BMP, TIFF, ICO, JPEG XR always;
    /// WebP, HEIC, AVIF and RAW when their Windows extensions are installed.
    static class Images
    {
        /// The EXIF orientation as a turn (0/90/180/270) and a left-right mirror.
        public static void Orientation(BitmapMetadata m, out int turn, out bool flip)
        {
            turn = 0; flip = false;
            if (m == null) return;
            int o = 1;
            try
            {
                object v = m.GetQuery("System.Photo.Orientation");
                if (v != null) o = Convert.ToInt32(v);
            }
            catch { }
            switch (o)
            {
                case 2: flip = true; break;
                case 3: turn = 180; break;
                case 4: turn = 180; flip = true; break;
                case 5: turn = 270; flip = true; break;   // mirrored, then turned (transpose)
                case 6: turn = 90; break;
                case 7: turn = 90; flip = true; break;    // transverse
                case 8: turn = 270; break;
            }
        }

        /// A photo, decoded (at most maxSide pixels on its long side when maxSide > 0) and turned upright. Frozen, so any thread may use it.
        public static BitmapSource Load(string path, int maxSide, out BitmapMetadata meta, out int fullW, out int fullH)
        {
            meta = null; fullW = 0; fullH = 0;
            byte[] data = File.ReadAllBytes(path);
            int turn; bool flip;
            int pw, ph;
            using (var ms = new MemoryStream(data, false))
            {
                var frame = BitmapFrame.Create(ms, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                try { meta = frame.Metadata as BitmapMetadata; if (meta != null) meta = meta.Clone(); } catch { meta = null; }
                pw = frame.PixelWidth; ph = frame.PixelHeight;
            }
            Orientation(meta, out turn, out flip);
            fullW = turn == 90 || turn == 270 ? ph : pw;
            fullH = turn == 90 || turn == 270 ? pw : ph;

            var bi = new BitmapImage();
            bi.BeginInit();
            bi.StreamSource = new MemoryStream(data, false);
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.PreservePixelFormat;
            if (maxSide > 0 && Math.Max(pw, ph) > maxSide)
            {
                if (pw >= ph) bi.DecodePixelWidth = maxSide; else bi.DecodePixelHeight = maxSide;
            }
            bi.EndInit();
            BitmapSource src = bi;
            if (turn != 0 || flip)
            {
                var tg = new TransformGroup();
                if (flip) tg.Children.Add(new ScaleTransform(-1, 1));
                if (turn != 0) tg.Children.Add(new RotateTransform(turn));
                src = new TransformedBitmap(bi, tg);
            }
            src.Freeze();
            return src;
        }

        /// A small picture for the gallery and the filmstrip.
        public static BitmapSource Thumb(string path, int size)
        {
            BitmapMetadata m; int w, h;
            return Load(path, size, out m, out w, out h);
        }

        /// 32-bit BGRA pixels of a picture.
        public static byte[] Pixels(BitmapSource s, out int w, out int h)
        {
            if (s.Format != PixelFormats.Bgra32) s = new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0);
            w = s.PixelWidth; h = s.PixelHeight;
            var px = new byte[w * h * 4];
            s.CopyPixels(px, w * 4, 0);
            return px;
        }

        public static BitmapSource FromPixels(byte[] px, int w, int h)
        {
            var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
            b.Freeze();
            return b;
        }
    }

    /// Small pictures, made in the background (newest requests first) and kept while there is room.
    static class Thumbs
    {
        public const int Size = 320;
        static readonly Dictionary<string, BitmapSource> cache = new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);
        static readonly LinkedList<string> order = new LinkedList<string>();
        static readonly List<KeyValuePair<string, Action<BitmapSource>>> wanted = new List<KeyValuePair<string, Action<BitmapSource>>>();
        static readonly object lk = new object();
        static int workers;
        const int MaxCached = 1500, MaxWorkers = 3;

        public static BitmapSource Cached(string path)
        {
            lock (lk) { BitmapSource b; return cache.TryGetValue(path, out b) ? b : null; }
        }

        /// done runs on the UI thread with the picture (null if the file cannot be opened).
        public static void Get(string path, Action<BitmapSource> done)
        {
            var disp = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            Action<BitmapSource> onUi = b => disp.BeginInvoke(new Action(() => done(b)), System.Windows.Threading.DispatcherPriority.Background);
            lock (lk)
            {
                BitmapSource b;
                if (cache.TryGetValue(path, out b)) { done(b); return; }
                wanted.Add(new KeyValuePair<string, Action<BitmapSource>>(path, onUi));
                if (workers >= MaxWorkers) return;
                workers++;
            }
            ThreadPool.QueueUserWorkItem(_ => Work());
        }

        /// Forget requests that are no longer on screen (keeps the newest n).
        public static void Trim(int keep)
        {
            lock (lk) if (wanted.Count > keep) wanted.RemoveRange(0, wanted.Count - keep);
        }

        public static void Forget(string path) { lock (lk) cache.Remove(path); }

        static void Work()
        {
            while (true)
            {
                KeyValuePair<string, Action<BitmapSource>> job;
                lock (lk)
                {
                    if (wanted.Count == 0) { workers--; return; }
                    job = wanted[wanted.Count - 1];
                    wanted.RemoveAt(wanted.Count - 1);
                    BitmapSource have;
                    if (cache.TryGetValue(job.Key, out have)) { job.Value(have); continue; }
                }
                BitmapSource b = null;
                try { b = Images.Thumb(job.Key, Size); } catch { }
                lock (lk)
                {
                    if (b != null)
                    {
                        cache[job.Key] = b; order.AddLast(job.Key);
                        while (order.Count > MaxCached) { cache.Remove(order.First.Value); order.RemoveFirst(); }
                    }
                }
                job.Value(b);
            }
        }
    }

    /// Camera and file details for the info panel.
    sealed class Details
    {
        public string Camera, Lens, Exposure, Aperture, Shutter, Iso, Focal;
        public DateTime? Taken;
        public double? Lat, Lon;

        public static Details Read(BitmapMetadata m)
        {
            var d = new Details();
            if (m == null) return d;
            try
            {
                string make = Q(m, "System.Photo.CameraManufacturer") as string, model = Q(m, "System.Photo.CameraModel") as string;
                if (!string.IsNullOrEmpty(model)) d.Camera = !string.IsNullOrEmpty(make) && !model.StartsWith(make, StringComparison.OrdinalIgnoreCase) ? make.Trim() + " " + model.Trim() : model.Trim();
                d.Lens = Q(m, "System.Photo.LensModel") as string;
                double v;
                if (Num(Q(m, "System.Photo.FNumber"), out v) && v > 0) d.Aperture = "f/" + v.ToString("0.#", CultureInfo.InvariantCulture);
                if (Num(Q(m, "System.Photo.ExposureTime"), out v) && v > 0) d.Shutter = v >= 1 ? v.ToString("0.#", CultureInfo.InvariantCulture) + " s" : "1/" + Math.Round(1 / v) + " s";
                object iso = Q(m, "System.Photo.ISOSpeed");
                if (iso != null) d.Iso = "ISO " + iso;
                if (Num(Q(m, "System.Photo.FocalLength"), out v) && v > 0) d.Focal = v.ToString("0.#", CultureInfo.InvariantCulture) + " mm";
                if (Num(Q(m, "System.Photo.ExposureBias"), out v)) d.Exposure = (v > 0 ? "+" : "") + v.ToString("0.#", CultureInfo.InvariantCulture) + " EV";
                string taken = m.DateTaken;
                DateTime dt;
                if (!string.IsNullOrEmpty(taken) && DateTime.TryParse(taken, out dt)) d.Taken = dt;
                double[] lat = Q(m, "System.GPS.Latitude") as double[], lon = Q(m, "System.GPS.Longitude") as double[];
                string latRef = Q(m, "System.GPS.LatitudeRef") as string, lonRef = Q(m, "System.GPS.LongitudeRef") as string;
                if (lat != null && lat.Length == 3 && lon != null && lon.Length == 3)
                {
                    double la = lat[0] + lat[1] / 60 + lat[2] / 3600, lo = lon[0] + lon[1] / 60 + lon[2] / 3600;
                    if (latRef == "S") la = -la;
                    if (lonRef == "W") lo = -lo;
                    if (Math.Abs(la) > 0.0001 || Math.Abs(lo) > 0.0001) { d.Lat = la; d.Lon = lo; }
                }
            }
            catch { }
            return d;
        }

        static object Q(BitmapMetadata m, string q) { try { return m.GetQuery(q); } catch { return null; } }
        static bool Num(object o, out double v)
        {
            v = 0;
            if (o == null) return false;
            try { v = Convert.ToDouble(o, CultureInfo.InvariantCulture); return true; } catch { return false; }
        }
    }
}
