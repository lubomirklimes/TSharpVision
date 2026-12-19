using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Rendering.Fonts;

/// <summary>
/// How a TVF bitmap becomes device pixels, with hard edges whatever the theme's rendering. Cell content
/// and UI text share this rule, so one font in both looks like one font.
/// <list type="bullet">
/// <item>Across: a whole scale when that covers three quarters of the cell's width, else the cell's width.</item>
/// <item>Down: a whole scale, at most half again the scale across (a square retro cell stands in a tall terminal
/// cell), unless that loses more than a quarter of the size: then the scale across, as far as the cell allows.</item>
/// <item>UI text at a size scale below 1 takes the nearest whole step, the full size included.</item>
/// </list>
/// Enlarging is nearest neighbor. Reducing keeps a pixel that has any ink, so a one pixel stroke does not vanish.
/// </summary>
internal readonly record struct SdlTvfScale(int Width, int Height, int Baseline)
{
    private const float MostStretch = 1.5f;
    private const float LeastSnapped = 0.75f;

    /// <summary>The largest size of the font in a box of a cell's width and height.</summary>
    public static SdlTvfScale Fit(TvfFont font, int boxWidth, int boxHeight) =>
        Fit(font.Width, font.Height, font.Baseline, boxWidth, boxHeight);

    /// <summary>As <see cref="Fit(TvfFont, int, int)"/> for a native box of <paramref name="w"/> x <paramref name="h"/>.</summary>
    public static SdlTvfScale Fit(int w, int h, int baseline, int boxWidth, int boxHeight)
    {
        int whole = boxWidth / w;
        int width = whole >= 1 && whole * w >= boxWidth * LeastSnapped ? whole * w : boxWidth;

        float across = (float)width / w, room = (float)boxHeight / h;
        int down = (int)MathF.Floor(Math.Min(room, across * MostStretch));
        int height = down >= 1 && down >= across * LeastSnapped
            ? down * h
            : Math.Clamp((int)MathF.Round(h * Math.Min(room, across)), 1, boxHeight);
        return Sized(h, baseline, width, height);
    }

    /// <summary>The step nearest to <paramref name="scale"/> of the full size, never larger than it.</summary>
    public static SdlTvfScale FitText(TvfFont font, int boxWidth, int boxHeight, float scale) =>
        FitText(font.Width, font.Height, font.Baseline, boxWidth, boxHeight, scale);

    /// <summary>As <see cref="FitText(TvfFont, int, int, float)"/> for a native box of <paramref name="w"/> x <paramref name="h"/>.</summary>
    public static SdlTvfScale FitText(int w, int h, int baseline, int boxWidth, int boxHeight, float scale)
    {
        SdlTvfScale full = Fit(w, h, baseline, boxWidth, boxHeight);
        if (scale >= 1f) return full;
        float wanted = full.Height * scale;
        float aspect = (float)full.Height / h / ((float)full.Width / w);
        SdlTvfScale best = full;
        for (int across = full.Width / w; across >= 1; across--)
        {
            int height = Math.Min(full.Height, Math.Max(1, (int)MathF.Round(across * aspect)) * h);
            if (Off(height) < Off(best.Height)) best = Sized(h, baseline, across * w, height);
        }
        return best;

        float Off(int height) => Math.Max(height / wanted, wanted / height);
    }

    /// <summary>Writes the ink as 255 with the top-left at (<paramref name="left"/>, <paramref name="top"/>), clipped.</summary>
    /// <param name="glyph">The bitmap.</param>
    /// <param name="target">The pixels.</param>
    /// <param name="stride">Bytes in a row of <paramref name="target"/>.</param>
    /// <param name="pixelBytes">Bytes in a pixel: every one is set to 255.</param>
    /// <param name="left">The column of the glyph's first pixel.</param>
    /// <param name="top">The row of the glyph's first pixel.</param>
    public void Draw(TvfGlyph glyph, Span<byte> target, int stride, int pixelBytes, int left, int top)
    {
        int columns = stride / pixelBytes, rows = target.Length / stride;
        for (int y = Math.Max(0, -top); y < Height && top + y < rows; y++)
        {
            (int y0, int y1) = Source(y, Height, glyph.Height);
            for (int x = Math.Max(0, -left); x < Width && left + x < columns; x++)
            {
                (int x0, int x1) = Source(x, Width, glyph.Width);
                if (AnyInk(glyph, x0, y0, x1, y1))
                    target.Slice((top + y) * stride + (left + x) * pixelBytes, pixelBytes).Fill(255);
            }
        }
    }

    private static SdlTvfScale Sized(int nativeHeight, int nativeBaseline, int width, int height) =>
        new(width, height, Math.Clamp((int)MathF.Round((float)nativeBaseline * height / nativeHeight), 1, height));

    // The source pixels of one target pixel: the nearest when enlarging, all it covers when reducing.
    private static (int From, int To) Source(int at, int target, int source)
    {
        if (target >= source)
        {
            int nearest = (2 * at + 1) * source / (2 * target);
            return (nearest, nearest + 1);
        }
        return (at * source / target, ((at + 1) * source + target - 1) / target);
    }

    private static bool AnyInk(TvfGlyph glyph, int x0, int y0, int x1, int y1)
    {
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                if (glyph[x, y]) return true;
        return false;
    }
}
