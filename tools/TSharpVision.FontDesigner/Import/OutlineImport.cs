using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.InteropServices;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Import;

/// <summary>How an outline becomes one-bit pixels.</summary>
internal enum OutlineRendering
{
    /// <summary>The font's monochrome hinting.</summary>
    Crisp,
    /// <summary>Normal hinting, then half coverage is ink.</summary>
    Threshold,
    /// <summary>No hinting, then a quarter coverage is ink: thin strokes stay.</summary>
    KeepThin,
}

/// <summary>The settings of a TrueType or OpenType conversion.</summary>
/// <param name="Cell">Width, height and baseline of the target; the count is not used.</param>
/// <param name="PointSize">Pixels per em, or 0 for the largest size whose letters fit.</param>
/// <param name="Rendering">The rasterization mode.</param>
/// <param name="Ranges">Hexadecimal scalars and ranges, for example <c>20-7E,10C,10D</c>.</param>
internal sealed record OutlineOptions(ImportShape Cell, float PointSize, OutlineRendering Rendering, string Ranges)
{
    public const string DefaultRanges = "20-7E,A0-FF,10C-11B,147,148,158-161,164,165,16E,16F,17D,17E";
}

/// <param name="Font">The converted font.</param>
/// <param name="PointSize">The size that was used.</param>
/// <param name="Missing">Selected characters the source does not have.</param>
/// <param name="Clipped">Glyphs that did not fit the cell and were cut.</param>
internal sealed record OutlineResult(TvfFont Font, float PointSize, int Missing, int Clipped);

/// <summary>Converts a finite selection of an outline font to bitmaps through SDL_ttf, which the driver already ships.</summary>
internal static class OutlineImport
{
    public const int MaxScalars = 4096;
    public const int MaxSourceBytes = 32 * 1024 * 1024;
    private const string FitProbe = "HMgjy";

    private static readonly SemaphoreSlim s_oneAtATime = new(1, 1);
    private static readonly SDL3.SDL.Color s_white = new() { R = 255, G = 255, B = 255, A = 255 };

    /// <exception cref="FontImportException">A bad range.</exception>
    public static int[] ParseRanges(string text)
    {
        var found = new SortedSet<int>();
        foreach (string part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] ends = part.Split('-');
            if (ends.Length > 2 || !TryHex(ends[0], out int first) || !TryHex(ends[^1], out int last) || last < first)
                throw new FontImportException($"'{part}' is not a hexadecimal code point or range.");
            if (last - first >= MaxScalars) throw new FontImportException($"At most {MaxScalars} characters can be selected.");
            for (int scalar = first; scalar <= last; scalar++)
            {
                if (!TvfFormat.IsScalar(scalar)) throw new FontImportException($"U+{scalar:X4} is not a Unicode scalar.");
                found.Add(scalar);
                if (found.Count > MaxScalars) throw new FontImportException($"At most {MaxScalars} characters can be selected.");
            }
        }
        return found.Count > 0 ? [.. found] : throw new FontImportException("Select at least one character.");

        static bool TryHex(string value, out int result)
        {
            if (value.StartsWith("U+", StringComparison.OrdinalIgnoreCase)) value = value[2..];
            return int.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out result)
                && result is >= 0 and <= 0x10FFFF;
        }
    }

    /// <exception cref="FontImportException">Bad settings, or a file SDL_ttf cannot use.</exception>
    public static OutlineResult Import(string path, OutlineOptions options) =>
        Import(FontSource.ReadBytes(path, MaxSourceBytes), Path.GetFileName(path), options);

    /// <summary>
    /// The conversion of a snapshot. It may run on a worker: the font is created, used and closed on that thread, as
    /// SDL_ttf asks, and one conversion runs at a time.
    /// </summary>
    /// <exception cref="FontImportException">Bad settings, or data SDL_ttf cannot use.</exception>
    public static OutlineResult Import(byte[] bytes, string name, OutlineOptions options, CancellationToken cancel = default)
    {
        (int width, int height, _, int baseline) = options.Cell;
        if (width is < 1 or > TvfFormat.MaxSide || height is < 1 or > TvfFormat.MaxSide)
            throw new FontImportException($"Width and height must be 1-{TvfFormat.MaxSide}.");
        if (baseline < 1 || baseline > height) throw new FontImportException($"The baseline must be 1-{height}.");
        if (options.PointSize != 0 && options.PointSize is not (>= 4 and <= 128))
            throw new FontImportException("The size must be 4-128 pixels per em, or 0 for automatic.");
        int[] scalars = ParseRanges(options.Ranges);
        if (bytes.Length is 0 or > MaxSourceBytes) throw new FontImportException("The font file is empty or larger than 32 MiB.");

        s_oneAtATime.Wait(cancel);
        try { return Rasterize(bytes, name, options, scalars, cancel); }
        finally { s_oneAtATime.Release(); }
    }

    private static OutlineResult Rasterize(byte[] bytes, string name, OutlineOptions options, int[] scalars, CancellationToken cancel)
    {
        (int width, int height, _, int baseline) = options.Cell;
        // SDL itself must be loaded before SDL_ttf. The packaged SDL_ttf finds its SDL dependency (libSDL3.so.0,
        // @rpath/libSDL3.0.dylib) only as a library already in the process: it carries no search path to the folder
        // beside it. The driver always starts SDL first; an import may run before any driver, as in the tests.
        // Windows resolves the DLL beside it, so the order only matters on Linux and macOS.
        _ = SDL3.SDL.GetVersion();
        // Counted by SDL_ttf: this does not disturb the driver's own initialization.
        if (!SDL3.TTF.Init()) throw new FontImportException($"SDL_ttf is not available: {SDL3.SDL.GetError()}");
        IntPtr memory = Marshal.AllocHGlobal(bytes.Length);
        IntPtr font = IntPtr.Zero;
        try
        {
            Marshal.Copy(bytes, 0, memory, bytes.Length);
            IntPtr stream = SDL3.SDL.IOFromConstMem(memory, (UIntPtr)bytes.Length);
            float size = options.PointSize > 0 ? options.PointSize : height * 1.5f;
            // closeio: the stream closes with the font, also when opening fails.
            if (stream != IntPtr.Zero) font = SDL3.TTF.OpenFontIO(stream, true, size);
            if (font == IntPtr.Zero) throw new FontImportException($"This is not a usable outline font: {SDL3.SDL.GetError()}");
            SDL3.TTF.SetFontHinting(font, options.Rendering switch
            {
                OutlineRendering.Crisp => SDL3.TTF.HintingFlags.Mono,
                OutlineRendering.Threshold => SDL3.TTF.HintingFlags.Normal,
                _ => SDL3.TTF.HintingFlags.None,
            });
            byte threshold = options.Rendering == OutlineRendering.KeepThin ? (byte)64 : (byte)128;

            if (options.PointSize == 0)
            {
                while (size > 4 && FitProbe.Any(c => !Fits(Render(font, c, threshold), width, height, baseline)))
                {
                    cancel.ThrowIfCancellationRequested();
                    size -= 0.5f;
                    SDL3.TTF.SetFontSize(font, size);
                }
            }

            var glyphs = ImmutableSortedDictionary.CreateBuilder<int, TvfGlyph>();
            var unicode = ImmutableSortedDictionary.CreateBuilder<int, int>();
            int missing = 0, clipped = 0;
            foreach (int scalar in scalars)
            {
                cancel.ThrowIfCancellationRequested();
                if (!SDL3.TTF.FontHasGlyph(font, (uint)scalar))
                {
                    missing++;
                    continue;
                }
                List<(int X, int Y)> ink = Render(font, scalar, threshold);
                if (!Fits(ink, width, height, baseline)) clipped++;
                var cell = new bool[width * height];
                if (ink.Count > 0)
                {
                    // Centered as a whole: a fixed cell has no side bearings.
                    int left = ink.Min(p => p.X), right = ink.Max(p => p.X);
                    int shift = (int)Math.Floor((width - (right - left + 1)) / 2.0) - left;
                    foreach ((int x, int y) in ink)
                    {
                        int cx = x + shift, cy = y + baseline;
                        if ((uint)cx < (uint)width && (uint)cy < (uint)height) cell[cy * width + cx] = true;
                    }
                }
                int id = glyphs.Count;
                glyphs.Add(id, TvfGlyph.Create(width, height, (x, y) => cell[y * width + x]));
                unicode.Add(scalar, id);
            }
            if (glyphs.Count == 0) throw new FontImportException("The font has none of the selected characters.");

            return new OutlineResult(new TvfFont
            {
                Width = width, Height = height, Baseline = baseline,
                Metadata = new TvfMetadata(BitmapImport.FamilyFrom(name),
                    Description: "A bitmap conversion of an outline font.",
                    Source: string.Create(CultureInfo.InvariantCulture, $"Rasterized at {size} px ({options.Rendering})")),
                Glyphs = glyphs.ToImmutable(), Unicode = unicode.ToImmutable(),
            }, size, missing, clipped);
        }
        finally
        {
            if (font != IntPtr.Zero) SDL3.TTF.CloseFont(font);
            Marshal.FreeHGlobal(memory); // after the font that reads it
            SDL3.TTF.Quit();
        }
    }

    private static bool Fits(List<(int X, int Y)> ink, int width, int height, int baseline) =>
        ink.Count == 0 || (ink.Max(p => p.X) - ink.Min(p => p.X) < width
            && ink.Min(p => p.Y) >= -baseline && ink.Max(p => p.Y) < height - baseline);

    // The ink as pixels relative to the pen and the baseline.
    private static List<(int X, int Y)> Render(IntPtr font, int scalar, byte threshold)
    {
        var ink = new List<(int X, int Y)>();
        int ascent = SDL3.TTF.GetFontAscent(font);
        if (!SDL3.TTF.GetGlyphMetrics(font, (uint)scalar, out int minX, out _, out _, out int maxY, out _))
            (minX, maxY) = (0, ascent);
        IntPtr surface = SDL3.TTF.RenderGlyphBlended(font, (uint)scalar, s_white);
        if (surface == IntPtr.Zero) return ink; // a glyph without outlines, such as the space
        IntPtr argb = SDL3.SDL.ConvertSurface(surface, SDL3.SDL.PixelFormat.ARGB8888);
        SDL3.SDL.DestroySurface(surface);
        if (argb == IntPtr.Zero) return ink;
        try
        {
            SDL3.SDL.Surface s = Marshal.PtrToStructure<SDL3.SDL.Surface>(argb);
            var pixels = new byte[s.Pitch * s.Height];
            Marshal.Copy(s.Pixels, pixels, 0, pixels.Length);
            int originX = Math.Min(0, minX), baselineRow = Math.Max(ascent, maxY);
            for (int y = 0; y < s.Height; y++)
                for (int x = 0; x < s.Width; x++)
                    if (pixels[y * s.Pitch + x * 4 + 3] >= threshold) // B, G, R, A in memory
                        ink.Add((x + originX, y - baselineRow));
            return ink;
        }
        finally { SDL3.SDL.DestroySurface(argb); }
    }
}
