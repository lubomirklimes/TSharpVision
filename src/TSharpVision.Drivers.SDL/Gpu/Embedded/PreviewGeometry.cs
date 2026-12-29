using TSharpVision.Drivers.SDL.Rendering.Fonts;

namespace TSharpVision.Drivers.SDL.Gpu;

/// <summary>What became of a preview theme's <c>cellGrid</c>.</summary>
internal enum PreviewGridState
{
    /// <summary><c>cellGrid: base</c>: the base cell, as asked.</summary>
    NotRequested,
    /// <summary><c>cellGrid: font</c> and the font's grid is the preview's cell.</summary>
    Applied,
    /// <summary><c>cellGrid: font</c>, the TrueType pixel-face check has not answered: the base cell until it does.</summary>
    Pending,
    /// <summary><c>cellGrid: font</c> refused (no cell font, not a pixel face, unreadable): the base cell, with the reason.</summary>
    Refused,
    /// <summary>The styled presentation is unavailable, so no grid can be applied.</summary>
    Unavailable,
}

/// <summary>
/// The grid a preview theme gets, decided on the UI thread by the screen's own resolver
/// (<see cref="SDLGpuDriver.ResolvePreviewGrid"/>).
/// </summary>
/// <param name="Grid">The font-owned grid, or null for the base font's cell.</param>
/// <param name="State">Applied, pending, refused, ...</param>
/// <param name="Reason">Why the base cell is kept although the theme asked for its font's, or null.</param>
/// <param name="Source">What owns the cell: <c>base</c>, or the font's format and file name.</param>
internal readonly record struct PreviewGridDecision(SdlBitmapGrid? Grid, PreviewGridState State, string? Reason, string Source)
{
    public static readonly PreviewGridDecision Base = new(null, PreviewGridState.NotRequested, null, "base");
}

/// <summary>
/// The pixel geometry of one embedded preview, computed on the UI thread from the host's view rectangle, the
/// host's drawable cell and the preview's own cell. Immutable; equal
/// geometries need no new layout. All sizes are device pixels at <see cref="Density"/>.
/// </summary>
/// <param name="HostCellWidth">The host's drawable cell, which places the view (<c>hw</c>).</param>
/// <param name="HostCellHeight">(<c>hh</c>)</param>
/// <param name="Density">The density both cells are for.</param>
/// <param name="Grid">The preview's theme grid (null: the base font's cell).</param>
/// <param name="CellWidth">The preview's drawable cell (<c>pw</c>).</param>
/// <param name="CellHeight">(<c>ph</c>)</param>
/// <param name="Baseline">The preview cell's text baseline row when it is a bitmap grid, else null.</param>
/// <param name="Width">The view's width in device pixels (<c>W</c>), which is the surface texture's.</param>
/// <param name="Height">(<c>H</c>)</param>
/// <param name="Columns">Whole preview cells across (<c>N = floor(W / pw)</c>, bounded).</param>
/// <param name="Rows">(<c>M = floor(H / ph)</c>, bounded)</param>
internal sealed record PreviewGeometry(
    int HostCellWidth,
    int HostCellHeight,
    float Density,
    SdlBitmapGrid? Grid,
    int CellWidth,
    int CellHeight,
    int? Baseline,
    int Width,
    int Height,
    int Columns,
    int Rows)
{
    /// <summary>The largest side of a surface texture, in device pixels.</summary>
    public const int MaxSurfacePixels = 16384;

    /// <summary>
    /// The most pixels of a surface texture, 8192 x 4608: more than a preview over a whole 8K screen
    /// (7680 x 4320, or 8192 x 4320). At the 4 bytes per pixel of the SDR swapchain formats that is 144 MiB, and at most
    /// twice that while a new size replaces the old one. Without it the side limit alone allows 1 GiB. A larger view is
    /// refused with its reason (<see cref="SurfaceProblem"/>); nothing is scaled down.
    /// </summary>
    public const long MaxSurfaceArea = 8192L * 4608;

    /// <summary>The most preview columns or rows (a <see cref="ScreenBuffer"/> of the content root).</summary>
    public const int MaxCells = 1024;

    /// <summary>True when not one whole preview cell fits: nothing is composed or rendered.</summary>
    public bool IsEmpty => Columns < 1 || Rows < 1;

    /// <summary>Why no surface of this size is created, or null when it is within <see cref="MaxSurfaceArea"/>.</summary>
    public string? SurfaceProblem => (long)Width * Height <= MaxSurfaceArea ? null
        : string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"the preview is too large: {Width}x{Height} px, at most {MaxSurfaceArea / 1_000_000.0:0.0} million pixels are drawn; make its window smaller");

    /// <summary>Unused pixels right of the grid (the letterbox), <c>W - N x pw</c>.</summary>
    public int MarginX => Width - Columns * CellWidth;

    /// <summary>Unused pixel rows below the grid, <c>H - M x ph</c>.</summary>
    public int MarginY => Height - Rows * CellHeight;

    /// <summary>True when the preview's cell is the host's (every base-owned preview in a base-owned host).</summary>
    public bool SameCellAsHost => CellWidth == HostCellWidth && CellHeight == HostCellHeight;

    /// <summary>
    /// The geometry of a view of <paramref name="viewColumns"/> x <paramref name="viewRows"/> host cells of
    /// <paramref name="host"/> showing cells of <paramref name="cell"/>: whole cells only, anchored top-left; never
    /// negative, never larger than <see cref="MaxSurfacePixels"/> or <see cref="MaxCells"/>.
    /// </summary>
    public static PreviewGeometry Compute(int viewColumns, int viewRows, SdlCellMetrics host, SdlCellMetrics cell,
        SdlBitmapGrid? grid, int? baseline)
    {
        int hw = Math.Max(1, host.PixelWidth), hh = Math.Max(1, host.PixelHeight);
        int pw = Math.Max(1, cell.PixelWidth), ph = Math.Max(1, cell.PixelHeight);
        int width = (int)Math.Clamp((long)Math.Max(0, viewColumns) * hw, 0, MaxSurfacePixels);
        int height = (int)Math.Clamp((long)Math.Max(0, viewRows) * hh, 0, MaxSurfacePixels);
        int columns = Math.Min(width / pw, MaxCells), rows = Math.Min(height / ph, MaxCells);
        return new PreviewGeometry(hw, hh, host.Density, grid, pw, ph, baseline, width, height, columns, rows);
    }
}
