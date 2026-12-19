using TSharpVision.Drivers.SDL.Gpu;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-2: measures painted bands in a real GPU capture (device pixels). Used to compare a window's title band with a
/// selected list row and to report the text ink inside each. Pure pixel analysis: no renderer state is read.
/// </summary>
internal static class TitleBandMeasurement
{
    internal readonly record struct Band(int Top, int Bottom)
    {
        public int Height => Bottom - Top;
        public bool IsEmpty => Bottom <= Top;
        public override string ToString() => IsEmpty ? "none" : $"rows {Top}..{Bottom - 1} ({Height} px)";
    }

    internal static (int R, int G, int B) Rgb(uint rgba) => ((int)(rgba >> 24 & 0xFF), (int)(rgba >> 16 & 0xFF), (int)(rgba >> 8 & 0xFF));

    internal static bool Near(GpuFrameCapture c, int x, int y, (int R, int G, int B) color, int tolerance)
    {
        if ((uint)x >= (uint)c.Width || (uint)y >= (uint)c.Height) return false;
        int i = (y * c.Width + x) * 4;
        return Math.Abs(c.Rgba[i] - color.R) + Math.Abs(c.Rgba[i + 1] - color.G) + Math.Abs(c.Rgba[i + 2] - color.B) <= tolerance;
    }

    /// <summary>
    /// The longest vertical run of rows in [y0, y1) where at least <paramref name="minFraction"/> of the columns
    /// [x0, x1) have <paramref name="color"/> (text and icons inside the band do not break it).
    /// </summary>
    internal static Band FillBand(GpuFrameCapture c, int x0, int x1, int y0, int y1, uint color, double minFraction = 0.5, int tolerance = 6)
    {
        var rgb = Rgb(color);
        int bestTop = 0, bestBottom = 0, top = -1;
        for (int y = y0; y <= y1; y++)
        {
            bool hit = false;
            if (y < y1)
            {
                int n = 0;
                for (int x = x0; x < x1; x++) if (Near(c, x, y, rgb, tolerance)) n++;
                hit = n >= (x1 - x0) * minFraction;
            }
            if (hit && top < 0) top = y;
            else if (!hit && top >= 0)
            {
                if (y - top > bestBottom - bestTop) { bestTop = top; bestBottom = y; }
                top = -1;
            }
        }
        return new Band(bestTop, bestBottom);
    }

    /// <summary>Rows in [y0, y1) where some pixel of [x0, x1) is near <paramref name="ink"/>: the ink extent of a text run.</summary>
    internal static Band InkBand(GpuFrameCapture c, int x0, int x1, int y0, int y1, uint ink, int tolerance = 60)
    {
        var rgb = Rgb(ink);
        int top = -1, bottom = -1;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                if (Near(c, x, y, rgb, tolerance)) { if (top < 0) top = y; bottom = y + 1; break; }
        return top < 0 ? new Band(0, 0) : new Band(top, bottom);
    }

    /// <summary>A crop of the capture (RGBA rows).</summary>
    internal static byte[] Crop(GpuFrameCapture c, int x0, int y0, int w, int h)
    {
        var o = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            int sy = Math.Clamp(y0 + y, 0, c.Height - 1);
            for (int x = 0; x < w; x++)
            {
                int sx = Math.Clamp(x0 + x, 0, c.Width - 1);
                Array.Copy(c.Rgba, (sy * c.Width + sx) * 4, o, (y * w + x) * 4, 4);
            }
        }
        return o;
    }

    /// <summary>Two equal-size crops side by side with a 4 px neutral gap (same resolution, no scaling).</summary>
    internal static byte[] SideBySide(byte[] a, byte[] b, int w, int h, out int width)
    {
        width = 2 * w + 4;
        var o = new byte[width * h * 4];
        for (int i = 0; i < o.Length; i += 4) { o[i] = 128; o[i + 1] = 128; o[i + 2] = 128; o[i + 3] = 255; }
        for (int y = 0; y < h; y++)
        {
            Array.Copy(a, y * w * 4, o, y * width * 4, w * 4);
            Array.Copy(b, y * w * 4, o, (y * width + w + 4) * 4, w * 4);
        }
        return o;
    }
}
