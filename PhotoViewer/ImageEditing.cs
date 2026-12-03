using System.Runtime.InteropServices;

namespace PhotoViewer;

/// <summary>
/// Everything the user has changed in the editor. Immutable, so undo/redo is just a list of states.
/// Geometry: the photo is first turned <see cref="Rotation"/> degrees clockwise, then mirrored
/// left-right if <see cref="FlipH"/>; the crop rectangle is in that turned view, as fractions 0..1.
/// Colour values run from -100 to 100.
/// </summary>
public sealed record EditState(
    int Rotation = 0,
    bool FlipH = false,
    double CropX = 0, double CropY = 0, double CropW = 1, double CropH = 1,
    int Brightness = 0, int Contrast = 0, int Saturation = 0, int Warmth = 0,
    string Filter = "Original")
{
    public static readonly EditState Original = new();

    public bool HasCrop => CropX > 0.0005 || CropY > 0.0005 || CropW < 0.9995 || CropH < 0.9995;
    public bool HasGeometry => Rotation % 360 != 0 || FlipH || HasCrop;
    public bool HasColor => Brightness != 0 || Contrast != 0 || Saturation != 0 || Warmth != 0 || Filter != "Original";
    public bool IsOriginal => !HasGeometry && !HasColor;

    // ───── View operations (they keep the crop on the same part of the photo) ─────

    public EditState RotateRight() => this with
    {
        Rotation = Norm(Rotation + (FlipH ? 270 : 90)),
        CropX = R(1 - (CropY + CropH)), CropY = CropX, CropW = CropH, CropH = CropW,
    };

    public EditState RotateLeft() => this with
    {
        Rotation = Norm(Rotation + (FlipH ? 90 : 270)),
        CropX = CropY, CropY = R(1 - (CropX + CropW)), CropW = CropH, CropH = CropW,
    };

    public EditState FlipHorizontal() => this with { FlipH = !FlipH, CropX = R(1 - (CropX + CropW)) };

    public EditState FlipVertical() => this with
    {
        FlipH = !FlipH, Rotation = Norm(Rotation + 180), CropY = R(1 - (CropY + CropH)),
    };

    public EditState WithCrop(double x, double y, double w, double h) => this with
    {
        CropX = R(x), CropY = R(y), CropW = R(w), CropH = R(h),
    };

    public EditState ResetCrop() => WithCrop(0, 0, 1, 1);

    private static int Norm(int degrees) => ((degrees % 360) + 360) % 360;

    /// <summary>Rounds away floating-point noise so turning 4× gives exactly the same state.</summary>
    private static double R(double v) => Math.Round(v, 9);
}

/// <summary>Pixel operations on 32-bit BGRA buffers (straight alpha). Pure .NET, no UI.</summary>
public static class ImageOps
{
    public static readonly string[] Filters = { "Original", "Vivid", "Mono", "Warm", "Cool", "Fade" };

    /// <summary>Applies <paramref name="state"/> to a copy of <paramref name="src"/>.</summary>
    /// <param name="applyCrop">False while the crop tool is open, so the whole photo stays visible.</param>
    public static (byte[] Pixels, int Width, int Height) Apply(byte[] src, int width, int height, EditState state, bool applyCrop = true)
    {
        var (px, w, h) = Orient(src, width, height, state.Rotation, state.FlipH);
        if (applyCrop && state.HasCrop) (px, w, h) = Crop(px, w, h, state);
        if (state.HasColor) ApplyColor(px, w, h, state);
        return (px, w, h);
    }

    /// <summary>Turns clockwise by 0/90/180/270, then mirrors left-right. Always returns a new buffer.</summary>
    public static (byte[] Pixels, int Width, int Height) Orient(byte[] src, int w, int h, int rotation, bool flipH)
    {
        rotation = ((rotation % 360) + 360) % 360;
        bool swap = rotation == 90 || rotation == 270;
        int ow = swap ? h : w, oh = swap ? w : h;
        var dst = new byte[ow * oh * 4];

        Parallel.For(0, oh, y =>
        {
            var s = MemoryMarshal.Cast<byte, uint>(src.AsSpan());
            var d = MemoryMarshal.Cast<byte, uint>(dst.AsSpan(y * ow * 4, ow * 4));
            for (int x = 0; x < ow; x++)
            {
                int vx = flipH ? ow - 1 - x : x; // position in the turned (not yet mirrored) view
                int sx, sy;
                switch (rotation)
                {
                    case 90: sx = y; sy = h - 1 - vx; break;
                    case 180: sx = w - 1 - vx; sy = h - 1 - y; break;
                    case 270: sx = w - 1 - y; sy = vx; break;
                    default: sx = vx; sy = y; break;
                }
                d[x] = s[sy * w + sx];
            }
        });
        return (dst, ow, oh);
    }

    /// <summary>The crop rectangle of <paramref name="state"/> in pixels of a w×h image.</summary>
    public static (int X, int Y, int W, int H) CropRect(int w, int h, EditState state)
    {
        int x = Math.Clamp((int)Math.Round(state.CropX * w), 0, w - 1);
        int y = Math.Clamp((int)Math.Round(state.CropY * h), 0, h - 1);
        int cw = Math.Clamp((int)Math.Round(state.CropW * w), 1, w - x);
        int ch = Math.Clamp((int)Math.Round(state.CropH * h), 1, h - y);
        return (x, y, cw, ch);
    }

    public static (byte[] Pixels, int Width, int Height) Crop(byte[] src, int w, int h, EditState state)
    {
        var (x, y, cw, ch) = CropRect(w, h, state);
        var dst = new byte[cw * ch * 4];
        for (int row = 0; row < ch; row++)
            Buffer.BlockCopy(src, ((y + row) * w + x) * 4, dst, row * cw * 4, cw * 4);
        return (dst, cw, ch);
    }

    /// <summary>Brightness, contrast, warmth (per-channel tone curves) and saturation, in place.</summary>
    public static void ApplyColor(byte[] px, int w, int h, EditState state)
    {
        double b = state.Brightness / 100.0, c = state.Contrast / 100.0;
        double s = state.Saturation / 100.0, t = state.Warmth / 100.0, lift = 0;
        switch (state.Filter)
        {
            case "Vivid": s += 0.35; c += 0.15; break;
            case "Mono": s = -1; break;
            case "Warm": t += 0.35; s += 0.05; break;
            case "Cool": t -= 0.35; break;
            case "Fade": c -= 0.25; s -= 0.15; lift = 0.10; break;
        }
        s = Math.Clamp(s, -1, 1);

        byte[] lutR = Curve(b, c, lift, 1 + t * 0.12);
        byte[] lutG = Curve(b, c, lift, 1 + t * 0.03);
        byte[] lutB = Curve(b, c, lift, 1 - t * 0.12);
        int sat = (int)Math.Round((1 + s) * 256); // fixed point, 256 = unchanged

        Parallel.For(0, h, y =>
        {
            var row = px.AsSpan(y * w * 4, w * 4);
            for (int i = 0; i < row.Length; i += 4)
            {
                int bl = lutB[row[i]], g = lutG[row[i + 1]], r = lutR[row[i + 2]];
                if (sat != 256)
                {
                    int l = (r * 54 + g * 183 + bl * 19) >> 8; // Rec. 709 luma
                    r = l + (((r - l) * sat) >> 8);
                    g = l + (((g - l) * sat) >> 8);
                    bl = l + (((bl - l) * sat) >> 8);
                }
                row[i] = Clamp(bl);
                row[i + 1] = Clamp(g);
                row[i + 2] = Clamp(r);
            }
        });
    }

    private static byte[] Curve(double brightness, double contrast, double lift, double gain)
    {
        var lut = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            double v = i / 255.0;
            v = brightness >= 0 ? v + (1 - v) * brightness * 0.6 : v * (1 + brightness * 0.6);
            v = (v - 0.5) * (1 + contrast) + 0.5;
            v = lift + v * (1 - lift);
            v *= gain;
            lut[i] = Clamp((int)Math.Round(v * 255));
        }
        return lut;
    }

    private static byte Clamp(int v) => (byte)(v < 0 ? 0 : v > 255 ? 255 : v);

    /// <summary>Quick nearest-neighbour shrink (for the small filter previews).</summary>
    public static (byte[] Pixels, int Width, int Height) Shrink(byte[] src, int w, int h, int maxSide)
    {
        double scale = Math.Min(1.0, (double)maxSide / Math.Max(w, h));
        int ow = Math.Max(1, (int)(w * scale)), oh = Math.Max(1, (int)(h * scale));
        var dst = new byte[ow * oh * 4];
        var s = MemoryMarshal.Cast<byte, uint>(src.AsSpan());
        var d = MemoryMarshal.Cast<byte, uint>(dst.AsSpan());
        for (int y = 0; y < oh; y++)
        {
            int sy = Math.Min(h - 1, (int)(y / scale));
            for (int x = 0; x < ow; x++)
                d[y * ow + x] = s[sy * w + Math.Min(w - 1, (int)(x / scale))];
        }
        return (dst, ow, oh);
    }
}
