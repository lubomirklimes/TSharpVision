using System.Globalization;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Rendering.Fonts;

/// <summary>
/// A theme's pixel scaling and the native grid it declares for its TrueType faces (<c>typography.pixelScaling</c>,
/// <c>pixelGridWidth</c>, <c>pixelGridHeight</c>). Part of the identity of every font object built from it.
/// </summary>
internal readonly record struct SdlPixelPolicy(StyledPixelScaling Scaling, int GridWidth = 0, int GridHeight = 0)
{
    /// <summary>Whether whole-pixel scaling is asked for.</summary>
    public bool IsPixel => Scaling != StyledPixelScaling.Fit;

    /// <summary>Whether both sides of the grid are declared.</summary>
    public bool HasGrid => GridWidth > 0 && GridHeight > 0;

    public static SdlPixelPolicy Of(StyledTypography typography) =>
        new(typography.PixelScaling, typography.PixelGridWidth ?? 0, typography.PixelGridHeight ?? 0);

    /// <summary>Why a TrueType face of this policy is no pixel face, or null when it can be one.</summary>
    public string? TrueTypeProblem => !IsPixel ? null
        : HasGrid ? null
        : GridWidth > 0 || GridHeight > 0 ? "the pixel grid is incomplete (pixelGridWidth and pixelGridHeight are both needed)"
        : "no pixel grid is declared (pixelGridWidth, pixelGridHeight)";
}

/// <summary>
/// Where a pixel font's glyph box lands: in a cell (<see cref="SdlPixelFitting.Cell"/>) or in UI text
/// (<see cref="SdlPixelFitting.Text"/>), with the scaling that was asked for and the one that was used. Whole-pixel
/// scaling (<see cref="StyledPixelScaling.Uniform"/>, <see cref="StyledPixelScaling.Independent"/>) is reported only
/// when the box really is the native box times whole factors; otherwise <see cref="Effective"/> is
/// <see cref="StyledPixelScaling.Fit"/> and <see cref="Fallback"/> says why.
/// </summary>
/// <param name="Requested">The theme's scaling.</param>
/// <param name="Effective">The scaling used.</param>
/// <param name="NativeWidth">Source pixels across; 0 for an outline face sized continuously.</param>
/// <param name="NativeHeight">Source pixel rows.</param>
/// <param name="NativeBaseline">Source rows above the baseline.</param>
/// <param name="Width">The glyph box in device pixels.</param>
/// <param name="Height">The glyph box in device pixel rows.</param>
/// <param name="Baseline">Device rows of the box above the baseline.</param>
/// <param name="Left">Column of the box in the cell (UI text: 0).</param>
/// <param name="Top">Row of the box in the cell (UI text: 0).</param>
/// <param name="Fallback">Why whole-pixel scaling was not used, or null.</param>
internal readonly record struct SdlPixelFit(
    StyledPixelScaling Requested,
    StyledPixelScaling Effective,
    int NativeWidth,
    int NativeHeight,
    int NativeBaseline,
    int Width,
    int Height,
    int Baseline,
    int Left,
    int Top,
    string? Fallback)
{
    /// <summary>Device pixels per source pixel across (NaN for an outline face).</summary>
    public float ScaleX => NativeWidth > 0 ? (float)Width / NativeWidth : float.NaN;

    /// <summary>Device rows per source row (NaN for an outline face).</summary>
    public float ScaleY => NativeHeight > 0 ? (float)Height / NativeHeight : float.NaN;

    /// <summary>True when every source pixel is a whole rectangle of device pixels of one size.</summary>
    public bool IsWhole => NativeWidth > 0 && NativeHeight > 0 && Width % NativeWidth == 0 && Height % NativeHeight == 0;

    /// <summary>True when whole-pixel scaling is in effect.</summary>
    public bool IsPixel => Effective != StyledPixelScaling.Fit;

    /// <summary>The drawing rule of the box.</summary>
    public SdlTvfScale Scale => new(Width, Height, Baseline);

    /// <summary>One diagnostics fragment. Stable enough to grep.</summary>
    public string Describe()
    {
        var c = CultureInfo.InvariantCulture;
        string scale = NativeWidth > 0
            ? string.Create(c, $"native={NativeWidth}x{NativeHeight} baseline={NativeBaseline} scale={ScaleX:0.###}x{ScaleY:0.###}{(IsWhole ? " whole" : " fractional")}")
            : "native=none scale=continuous";
        string place = string.Create(c, $"glyph={Width}x{Height} glyphBaseline={Baseline} at={Left},{Top}");
        string mode = Requested == Effective ? Name(Effective) : $"{Name(Requested)}->{Name(Effective)}";
        return $"pixelScaling={mode} {scale} {place}" + (Fallback != null ? $" fallback=\"{Fallback}\"" : "");
    }

    public static string Name(StyledPixelScaling scaling) => scaling switch
    {
        StyledPixelScaling.Uniform => "uniform",
        StyledPixelScaling.Independent => "independent",
        _ => "fit",
    };

    /// <summary>An outline face sized continuously (no native grid): only the box is known.</summary>
    public static SdlPixelFit Continuous(StyledPixelScaling requested, int width, int height, int baseline, string? fallback) =>
        new(requested, StyledPixelScaling.Fit, 0, 0, 0, width, height, baseline, 0, 0,
            requested == StyledPixelScaling.Fit ? null : fallback);
}

/// <summary>
/// The one fitting contract of pixel fonts, shared by TVF and by TrueType faces with a declared grid, by cells and by UI
/// text. See <c>docs/styled-themes.md</c> (Pixel fonts) for the rules in words.
/// <list type="bullet">
/// <item>Target: the drawable cell (device pixels, density included). UI text: a box of the cell's height and, for a
/// theme's own font, the cell's width.</item>
/// <item>Uniform: <c>k = min(floor(cellW / W), floor(cellH / H))</c>, both axes <c>k</c>. Independent:
/// <c>kx = floor(cellW / W)</c>, <c>ky = floor(cellH / H)</c>. A factor below 1 cannot fit without clipping: the
/// legacy fit is used instead and reported.</item>
/// <item>Cell placement: centred across (<c>left = floor((cellW - kx W) / 2)</c>); the glyph baseline
/// (<c>ky B</c> rows) on the cell's text baseline, clamped so that the whole box stays in the cell.</item>
/// <item>UI text below a size scale of 1: the whole factor nearest to <c>k x sizeScale</c> by ratio, at least 1 and
/// at most <c>k</c>, per axis for independent scaling, one factor for uniform.</item>
/// </list>
/// The density is already in the cell, so it is never applied again, and a fractional density only changes the size
/// of the cell that the whole factors fit into.
/// </summary>
internal static class SdlPixelFitting
{
    /// <summary>A glyph box of <paramref name="width"/> x <paramref name="height"/> (baseline rows above) in a cell.</summary>
    public static SdlPixelFit Cell(StyledPixelScaling requested, int width, int height, int baseline,
        int cellWidth, int cellHeight, int cellBaseline)
    {
        string? fallback = null;
        if (requested != StyledPixelScaling.Fit)
        {
            (int kx, int ky) = Whole(requested, width, height, cellWidth, cellHeight);
            if (kx >= 1 && ky >= 1)
                return Place(requested, requested, width, height, baseline, kx * width, ky * height, ky * baseline,
                    cellWidth, cellHeight, cellBaseline, null);
            fallback = Unfit(width, height, cellWidth, cellHeight);
        }
        SdlTvfScale legacy = SdlTvfScale.Fit(width, height, baseline, cellWidth, cellHeight);
        return Place(requested, StyledPixelScaling.Fit, width, height, baseline, legacy.Width, legacy.Height, legacy.Baseline,
            cellWidth, cellHeight, cellBaseline, fallback);
    }

    /// <summary>A glyph box for UI text in a box of <paramref name="boxWidth"/> x <paramref name="boxHeight"/>.</summary>
    public static SdlPixelFit Text(StyledPixelScaling requested, int width, int height, int baseline,
        int boxWidth, int boxHeight, float sizeScale)
    {
        string? fallback = null;
        if (requested != StyledPixelScaling.Fit)
        {
            (int kx, int ky) = Whole(requested, width, height, boxWidth, boxHeight);
            if (kx >= 1 && ky >= 1)
            {
                if (sizeScale < 1f)
                {
                    if (requested == StyledPixelScaling.Uniform) kx = ky = Nearest(kx, sizeScale);
                    else (kx, ky) = (Nearest(kx, sizeScale), Nearest(ky, sizeScale));
                }
                return new SdlPixelFit(requested, requested, width, height, baseline, kx * width, ky * height, ky * baseline,
                    0, 0, null);
            }
            fallback = Unfit(width, height, boxWidth, boxHeight);
        }
        SdlTvfScale legacy = SdlTvfScale.FitText(width, height, baseline, boxWidth, boxHeight, sizeScale);
        return new SdlPixelFit(requested, StyledPixelScaling.Fit, width, height, baseline, legacy.Width, legacy.Height,
            legacy.Baseline, 0, 0, fallback);
    }

    /// <summary>The whole factors of a scaling (0 when the native box does not fit once).</summary>
    public static (int X, int Y) Whole(StyledPixelScaling scaling, int width, int height, int boxWidth, int boxHeight)
    {
        int kx = boxWidth / Math.Max(1, width), ky = boxHeight / Math.Max(1, height);
        return scaling == StyledPixelScaling.Uniform ? (Math.Min(kx, ky), Math.Min(kx, ky)) : (kx, ky);
    }

    /// <summary>The whole factor from 1 to <paramref name="full"/> nearest by ratio to full x scale; a tie keeps the larger.</summary>
    public static int Nearest(int full, float scale)
    {
        float wanted = full * Math.Max(scale, 0.01f);
        int best = full;
        for (int k = full - 1; k >= 1; k--)
            if (Off(k) < Off(best)) best = k;
        return best;

        float Off(int k) => Math.Max(k / wanted, wanted / k);
    }

    private static string Unfit(int width, int height, int boxWidth, int boxHeight) =>
        $"the native {width}x{height} box does not fit the {boxWidth}x{boxHeight} box once";

    private static SdlPixelFit Place(StyledPixelScaling requested, StyledPixelScaling effective, int width, int height,
        int baseline, int w, int h, int b, int cellWidth, int cellHeight, int cellBaseline, string? fallback) =>
        new(requested, effective, width, height, baseline, w, h, b,
            (cellWidth - w) / 2, Math.Clamp(cellBaseline - b, 0, Math.Max(0, cellHeight - h)), fallback);

    // ── Cell graphics at whole factors ──────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A cell graphic at whole factors: the glyph drawn exactly as text is (every source pixel a whole rectangle), then
    /// the margin between the glyph box and the cell edges filled so that frames join: box drawing and blocks repeat
    /// their outermost row or column (a line that touches the box edge runs on to the cell edge, one that does not
    /// stays short), shades (U+2591-2593) continue their pattern periodically. Inside the box nothing is stretched;
    /// only the margin pixels are not native.
    /// </summary>
    public static void DrawGraphic(in SdlPixelFit fit, TvfGlyph glyph, byte[] mask, int cellWidth, int cellHeight, bool periodic)
    {
        fit.Scale.Draw(glyph, mask, cellWidth, pixelBytes: 1, fit.Left, fit.Top);
        Extend(mask, cellWidth, cellHeight, fit.Left, fit.Top, fit.Width, fit.Height, periodic);
    }

    /// <summary>Fills the margin around the box (<paramref name="left"/>, <paramref name="top"/>, size) of a cell mask.</summary>
    internal static void Extend(byte[] mask, int cellWidth, int cellHeight, int left, int top, int width, int height, bool periodic)
    {
        // Clip the box to the cell; an empty one leaves the mask as it is.
        int x0 = Math.Max(0, left), y0 = Math.Max(0, top);
        int x1 = Math.Min(cellWidth, left + width), y1 = Math.Min(cellHeight, top + height);
        if (x1 <= x0 || y1 <= y0) return;
        int w = x1 - x0, h = y1 - y0;
        for (int y = y0; y < y1; y++)
        {
            int row = y * cellWidth;
            for (int x = 0; x < x0; x++) mask[row + x] = mask[row + Source(x, x0, w)];
            for (int x = x1; x < cellWidth; x++) mask[row + x] = mask[row + Source(x, x0, w)];
        }
        for (int y = 0; y < cellHeight; y++)
        {
            if (y >= y0 && y < y1) continue;
            Array.Copy(mask, Source(y, y0, h) * cellWidth, mask, y * cellWidth, cellWidth);
        }

        int Source(int at, int from, int size) =>
            periodic ? from + (((at - from) % size) + size) % size : Math.Clamp(at, from, from + size - 1);
    }
}
