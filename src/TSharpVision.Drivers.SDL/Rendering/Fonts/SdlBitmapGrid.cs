using System.Globalization;

namespace TSharpVision.Drivers.SDL.Rendering.Fonts;

/// <summary>
/// A terminal cell owned by a bitmap font: the font's native box times whole logical factors. Used for a bitmap base
/// font (<c>[graphics] fontName</c> naming a <c>.tvf</c>) and for a theme cell font that owns the grid
/// (<c>typography.cellGrid: font</c>).
/// <para>
/// The density is applied once, to the factor: the physical factor per axis is
/// <c>K = clamp(round(k x density), 1, <see cref="MaxCellPixels"/> / native)</c> and the drawable cell is exactly
/// <c>native x K</c>, so every source pixel is a whole rectangle of device pixels at any density. The logical cell
/// (<c>native x k</c>) only sizes the window and the coordinates of pixel graphics.
/// </para>
/// </summary>
/// <param name="NativeWidth">Source pixels across a glyph box (1-64).</param>
/// <param name="NativeHeight">Source rows of a glyph box (1-64).</param>
/// <param name="NativeBaseline">Source rows above the baseline.</param>
/// <param name="ScaleX">Whole logical factor across (1-<see cref="MaxScale"/>).</param>
/// <param name="ScaleY">Whole logical factor down (1-<see cref="MaxScale"/>).</param>
internal readonly record struct SdlBitmapGrid(int NativeWidth, int NativeHeight, int NativeBaseline, int ScaleX, int ScaleY)
{
    /// <summary>The largest logical factor.</summary>
    public const int MaxScale = 16;

    /// <summary>The largest side of a drawable cell, in device pixels (atlas and overflow protection).</summary>
    public const int MaxCellPixels = 256;

    /// <summary>Line height in logical pixels per point of <c>fontSize</c> (96 / 72): a bitmap font about as tall as a TrueType line.</summary>
    public const float PixelsPerPoint = 4f / 3f;

    /// <summary>A grid with its factors clamped into range.</summary>
    public static SdlBitmapGrid Create(int nativeWidth, int nativeHeight, int nativeBaseline, int scaleX, int scaleY)
    {
        nativeWidth = Math.Clamp(nativeWidth, 1, MaxCellPixels);
        nativeHeight = Math.Clamp(nativeHeight, 1, MaxCellPixels);
        return new(nativeWidth, nativeHeight, Math.Clamp(nativeBaseline, 0, nativeHeight),
            Math.Clamp(scaleX, 1, MaxScale), Math.Clamp(scaleY, 1, MaxScale));
    }

    /// <summary>
    /// The base grid of a bitmap font when no explicit scale is configured: one factor whose line is nearest to
    /// <c>fontSize x 4/3</c> logical pixels, at least 1.
    /// </summary>
    public static SdlBitmapGrid ForFontSize(int nativeWidth, int nativeHeight, int nativeBaseline, int fontSize)
    {
        int k = (int)MathF.Round(Math.Max(1, fontSize) * PixelsPerPoint / Math.Max(1, nativeHeight), MidpointRounding.AwayFromZero);
        return Create(nativeWidth, nativeHeight, nativeBaseline, k, k);
    }

    /// <summary>
    /// The grid of a font that takes over a reference cell (logical pixels): <paramref name="independent"/> factors
    /// nearest to the reference on each axis, else one factor nearest to the reference's height (the line is kept).
    /// </summary>
    public static SdlBitmapGrid Nearest(int nativeWidth, int nativeHeight, int nativeBaseline,
        int referenceWidth, int referenceHeight, bool independent)
    {
        int ky = NearestFactor(referenceHeight, nativeHeight);
        int kx = independent ? NearestFactor(referenceWidth, nativeWidth) : ky;
        return Create(nativeWidth, nativeHeight, nativeBaseline, kx, ky);
    }

    private static int NearestFactor(int reference, int native) =>
        Math.Max(1, (int)MathF.Round(Math.Max(1, reference) / (float)Math.Max(1, native), MidpointRounding.AwayFromZero));

    /// <summary>Logical cell width (native x factor).</summary>
    public int LogicalWidth => NativeWidth * ScaleX;

    /// <summary>Logical cell height (native x factor).</summary>
    public int LogicalHeight => NativeHeight * ScaleY;

    /// <summary>The whole device-pixel factors at <paramref name="density"/>.</summary>
    public (int X, int Y) PixelFactors(float density)
    {
        density = SdlDisplayScale.NormalizeDensity(density);
        return (Factor(ScaleX, density, NativeWidth), Factor(ScaleY, density, NativeHeight));
    }

    private static int Factor(int k, float density, int native) =>
        Math.Clamp((int)MathF.Round(k * density, MidpointRounding.AwayFromZero), 1, Math.Max(1, MaxCellPixels / Math.Max(1, native)));

    /// <summary>The cell metrics at <paramref name="density"/>: the drawable cell is exactly native x whole factors.</summary>
    public SdlCellMetrics Metrics(float density)
    {
        density = SdlDisplayScale.NormalizeDensity(density);
        (int kx, int ky) = PixelFactors(density);
        return new SdlCellMetrics(LogicalWidth, LogicalHeight, density, NativeWidth * kx, NativeHeight * ky);
    }

    /// <summary>The baseline row in the drawable cell at <paramref name="density"/>.</summary>
    public int PixelBaseline(float density) => NativeBaseline * PixelFactors(density).Y;

    /// <summary>One diagnostics fragment. Stable enough to grep.</summary>
    public string Describe(float density)
    {
        (int kx, int ky) = PixelFactors(density);
        return string.Create(CultureInfo.InvariantCulture,
            $"native={NativeWidth}x{NativeHeight} baseline={NativeBaseline} scale={ScaleX}x{ScaleY} pixelScale={kx}x{ky} " +
            $"cell={NativeWidth * kx}x{NativeHeight * ky} cellBaseline={NativeBaseline * ky}");
    }
}
