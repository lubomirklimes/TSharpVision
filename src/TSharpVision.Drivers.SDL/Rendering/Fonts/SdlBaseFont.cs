using System.Globalization;
using TSharpVision.Config;
using TSharpVision.Drivers.SDL.Config;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Rendering.Fonts;

/// <summary>
/// The base font settings of both SDL drivers. <c>[graphics] fontName</c> names a TrueType font as before, or a
/// <c>.tvf</c> bitmap font; <c>[sdl] fontScale</c> and <c>[sdl] graphicGlyphs</c> apply to a bitmap base font only.
/// Each has an environment override (<see cref="FontVariable"/>, <see cref="ScaleVariable"/>,
/// <see cref="GraphicsVariable"/>) for launch profiles and one-off runs.
/// </summary>
/// <param name="FontName">The configured font name or path (TrueType or .tvf), or null for the default.</param>
/// <param name="FontSize">The configured point size, or null (the driver default).</param>
/// <param name="Scale">An explicit whole bitmap scale (across, down), or null.</param>
/// <param name="Graphics">Where a bitmap base font's cell graphics come from.</param>
internal sealed record SdlBaseFontOptions(
    string? FontName,
    int? FontSize = null,
    (int X, int Y)? Scale = null,
    StyledGraphicGlyphs Graphics = StyledGraphicGlyphs.BuiltIn)
{
    internal const string FontVariable = "TSHARPVISION_SDL_FONT";
    internal const string ScaleVariable = "TSHARPVISION_SDL_FONT_SCALE";
    internal const string GraphicsVariable = "TSHARPVISION_SDL_GRAPHIC_GLYPHS";

    /// <summary>The settings from the environment, then <paramref name="sdl"/> and <paramref name="graphics"/>.</summary>
    public static SdlBaseFontOptions From(GraphicsDriverConfiguration? graphics, SdlDriverConfiguration? sdl, TextWriter? warnings = null)
    {
        warnings ??= Console.Error;
        string? name = Environment.GetEnvironmentVariable(FontVariable);
        return new SdlBaseFontOptions(
            string.IsNullOrWhiteSpace(name) ? graphics?.FontName : name.Trim(),
            graphics?.FontSize,
            ParseScale(Environment.GetEnvironmentVariable(ScaleVariable) ?? sdl?.FontScale, warnings),
            ParseGraphics(Environment.GetEnvironmentVariable(GraphicsVariable) ?? sdl?.GraphicGlyphs, warnings));
    }

    /// <summary><c>N</c> or <c>NxM</c>, whole numbers 1-16; anything else warns and is ignored.</summary>
    internal static (int X, int Y)? ParseScale(string? value, TextWriter? warnings = null)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string[] parts = value.Trim().ToLowerInvariant().Split('x');
        if (parts.Length is 1 or 2
            && int.TryParse(parts[0].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int x)
            && x is >= 1 and <= SdlBitmapGrid.MaxScale)
        {
            int y = x;
            if (parts.Length == 1
                || (int.TryParse(parts[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out y) && y is >= 1 and <= SdlBitmapGrid.MaxScale))
                return (x, y);
        }
        (warnings ?? Console.Error).WriteLine(
            $"[SDL] Ignoring fontScale '{value.Trim()}': expected a whole number 1-{SdlBitmapGrid.MaxScale} or two joined by 'x' (for example 2 or 2x3).");
        return null;
    }

    /// <summary><c>builtIn</c> | <c>fontPreferred</c> | <c>fontOnly</c> (case-insensitive); anything else warns and is <c>builtIn</c>.</summary>
    internal static StyledGraphicGlyphs ParseGraphics(string? value, TextWriter? warnings = null)
    {
        if (string.IsNullOrWhiteSpace(value)) return StyledGraphicGlyphs.BuiltIn;
        switch (value.Trim().ToLowerInvariant())
        {
            case "builtin": return StyledGraphicGlyphs.BuiltIn;
            case "fontpreferred": return StyledGraphicGlyphs.FontPreferred;
            case "fontonly": return StyledGraphicGlyphs.FontOnly;
        }
        (warnings ?? Console.Error).WriteLine(
            $"[SDL] Ignoring graphicGlyphs '{value.Trim()}': expected builtIn, fontPreferred or fontOnly; using builtIn.");
        return StyledGraphicGlyphs.BuiltIn;
    }
}

/// <summary>
/// The resolved base font of an SDL renderer: a bitmap font and the cell it owns (<see cref="Bitmap"/>,
/// <see cref="Grid"/>), or none, when the base font is TrueType (the renderers' legacy path, unchanged). A TrueType
/// face is still used beside a bitmap font: it draws what the bitmap font does not map (the outline fallback).
/// </summary>
internal sealed class SdlBaseFont
{
    private SdlBaseFont(TvfFont? bitmap, string? path, SdlBitmapGrid? grid, string? problem, string? note)
    {
        Bitmap = bitmap;
        BitmapPath = path;
        Grid = grid;
        Problem = problem;
        ScaleNote = note;
    }

    /// <summary>The bitmap base font, or null for a TrueType base.</summary>
    public TvfFont? Bitmap { get; }

    /// <summary>The bitmap font's file.</summary>
    public string? BitmapPath { get; }

    /// <summary>The cell the bitmap font owns (logical factors), or null for a TrueType base.</summary>
    public SdlBitmapGrid? Grid { get; }

    /// <summary>Why a configured bitmap font was not used (the TrueType default is used instead), or null.</summary>
    public string? Problem { get; }

    /// <summary>Where the bitmap scale came from ("fontScale" or "fontSize N"), for diagnostics.</summary>
    public string? ScaleNote { get; }

    /// <summary>True when a bitmap font is the base font.</summary>
    public bool IsBitmap => Bitmap != null;

    /// <summary>A TrueType base font (nothing to resolve).</summary>
    public static readonly SdlBaseFont TrueType = new(null, null, null, null, null);

    /// <summary>True when <paramref name="name"/> names a bitmap font (by its extension, like a theme cellFont).</summary>
    public static bool IsBitmapName(string? name) => !string.IsNullOrWhiteSpace(name) && TvfFormat.IsTvfPath(name.Trim());

    /// <summary>
    /// Resolves <paramref name="options"/>: a TrueType name gives <see cref="TrueType"/>; a <c>.tvf</c> is read and
    /// validated; one that cannot be used gives <see cref="TrueType"/> with <see cref="Problem"/> set (the caller reports
    /// it and continues with the default TrueType font, the documented font-not-found behaviour).
    /// </summary>
    public static SdlBaseFont Resolve(SdlBaseFontOptions options, int defaultFontSize)
    {
        if (!IsBitmapName(options.FontName)) return TrueType;
        string name = options.FontName!.Trim();
        string? path = Locate(name);
        if (path == null)
            return Refused($"bitmap font '{name}' not found (looked for an absolute path, then under the application directory and the working directory)");
        TvfFont font;
        try { font = TvfFont.Load(SdlTvfFile.ReadBytes(path)); }
        catch (TvfException ex) { return Refused($"bitmap font '{path}' could not be used: {ex.Message}"); }
        if (font.Unicode.Count == 0)
            return Refused($"bitmap font '{path}' maps no Unicode character, so it can draw no text");
        SdlBitmapGrid grid;
        string note;
        if (options.Scale is (int sx, int sy))
        {
            grid = SdlBitmapGrid.Create(font.Width, font.Height, font.Baseline, sx, sy);
            note = "fontScale";
        }
        else
        {
            int size = options.FontSize ?? defaultFontSize;
            grid = SdlBitmapGrid.ForFontSize(font.Width, font.Height, font.Baseline, size);
            note = string.Create(CultureInfo.InvariantCulture, $"fontSize {size}");
        }
        return new SdlBaseFont(font, path, grid, null, note);

        static SdlBaseFont Refused(string why) => new(null, null, null, why, null);
    }

    /// <summary>
    /// The file a bitmap font name refers to: an absolute path, else the name under the application directory, else
    /// under the working directory; null when none exists.
    /// </summary>
    internal static string? Locate(string name)
    {
        try
        {
            if (Path.IsPathFullyQualified(name)) return File.Exists(name) ? Path.GetFullPath(name) : null;
            foreach (string root in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            {
                string candidate = Path.GetFullPath(Path.Combine(root, name));
                if (File.Exists(candidate)) return candidate;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>The cell masks of the bitmap base font in its own drawable cell at <paramref name="metrics"/>.</summary>
    public SdlTvfCellMasks CreateMasks(SdlCellMetrics metrics, StyledGraphicGlyphs graphics) =>
        new(Bitmap!, metrics.PixelWidth, metrics.PixelHeight, Grid!.Value.PixelBaseline(metrics.Density), graphics,
            new SdlPixelPolicy(StyledPixelScaling.Independent));

    /// <summary>
    /// The point size at which an outline face whose cell is <paramref name="outlineWidth"/> x
    /// <paramref name="outlineHeight"/> logical pixels at <paramref name="pointSize"/> fits a drawable cell of
    /// <paramref name="cellWidth"/> x <paramref name="cellHeight"/>: the configured size scaled by the smaller ratio.
    /// Glyphs that still overflow are fitted by the rasteriser's own rules.
    /// </summary>
    public static float FittedPointSize(int pointSize, int outlineWidth, int outlineHeight, int cellWidth, int cellHeight)
    {
        float ratio = Math.Min(cellWidth / (float)Math.Max(1, outlineWidth), cellHeight / (float)Math.Max(1, outlineHeight));
        return Math.Max(1f, pointSize * ratio);
    }
}
