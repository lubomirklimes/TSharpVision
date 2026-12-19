using System.Globalization;
using System.Runtime.InteropServices;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Rendering.Fonts;

/// <summary>Per-OS proportional UI fonts for the styled presentation (system files only; nothing is bundled).</summary>
internal static class SdlUiFontLocator
{
    /// <summary>Overrides the UI font: <c>regular-path[;semibold-path]</c>.</summary>
    internal const string EnvironmentVariable = "TSHARPVISION_SDL_UI_FONT";

    /// <summary>The (regular, semibold) UI font paths of this machine; semibold may be null; both null when none exists.</summary>
    internal static (string? Regular, string? Semibold) Probe()
    {
        string? overrideValue = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(overrideValue))
        {
            string[] parts = overrideValue.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            string? regular = parts.Length > 0 && File.Exists(parts[0]) ? parts[0] : null;
            string? bold = parts.Length > 1 && File.Exists(parts[1]) ? parts[1] : null;
            if (regular != null) return (regular, bold);
        }
        foreach ((string regular, string? bold) in Candidates())
            if (File.Exists(regular)) return (regular, bold != null && File.Exists(bold) ? bold : null);
        return SdlFontFolders.Applies ? SdlFontFolders.UiFont(SdlFontFolders.Installed()) : (null, null);
    }

    private static IEnumerable<(string, string?)> Candidates()
    {
        if (OperatingSystem.IsWindows())
        {
            string fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            yield return (Path.Combine(fonts, "segoeui.ttf"), Path.Combine(fonts, "seguisb.ttf"));
            yield return (Path.Combine(fonts, "arial.ttf"), Path.Combine(fonts, "arialbd.ttf"));
        }
        else if (OperatingSystem.IsMacOS())
        {
            yield return ("/System/Library/Fonts/SFNS.ttf", null);
            yield return ("/System/Library/Fonts/Helvetica.ttc", null);
        }
        else
        {
            yield return ("/usr/share/fonts/truetype/noto/NotoSans-Regular.ttf", "/usr/share/fonts/truetype/noto/NotoSans-SemiBold.ttf");
            yield return ("/usr/share/fonts/noto/NotoSans-Regular.ttf", "/usr/share/fonts/noto/NotoSans-SemiBold.ttf");
            yield return ("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf");
            yield return ("/usr/share/fonts/TTF/DejaVuSans.ttf", "/usr/share/fonts/TTF/DejaVuSans-Bold.ttf");
        }
    }
}

/// <summary>
/// UI text runs over SDL_ttf: a whole run is split into grapheme clusters (.NET extended grapheme clusters), each
/// cluster is resolved to ONE font (the proportional UI font, then the fallback chain — CJK, symbol, the monospace
/// base font — with emoji-presentation clusters going to the emoji font), consecutive clusters with the same font form a
/// segment, and each segment is shaped and rendered as a whole through <c>TTF_RenderText_Blended</c> (HarfBuzz: kerning,
/// combining marks, ZWJ sequences inside the emoji segment). SDL_ttf's own fallback list is never attached (it splits ZWJ
/// sequences, see <see cref="SdlClusterRasterizer"/>). Segments are placed side by side on one baseline; colour (emoji)
/// segments are reported as <see cref="StyledColorSpan"/>s, every other pixel is white coverage.
/// <para>
/// Fitting: the UI fonts are sized so a line fits the drawable cell height; the emoji font is fitted to the line. A run
/// wider than its box is cut at a cluster boundary and ends in "…". Not thread-safe: one rendering thread, like SDL_ttf.
/// Nothing here logs or keeps the text beyond the caller's atlas.
/// </para>
/// <para>
/// A theme's own font file only (pixel fonts are often square, re-encoded and ASCII-only): a fixed-pitch
/// face wider than a cell is condensed horizontally to one cell; a face that draws ink for U+00A0, which Unicode
/// defines as blank, carries symbols of its own above ASCII, so those characters come from the fallback chain; and a
/// face without accented Latin gets a line box that also holds the fallback face, within the cell height.
/// </para>
/// <para>
/// A theme's <c>.tvf</c> is a face too (<see cref="SdlTvfTextFace"/>). It covers what its Unicode map
/// names and measures at a fixed advance, its bold is never synthesized, and its line box always holds the cell font
/// beside it, which draws what it does not map.
/// </para>
/// </summary>
internal sealed class SdlUiTextRasterizer : IStyledTextRasterizer, IDisposable
{
    private const string Ellipsis = "…";
    private static readonly SDL3.SDL.Color White = new() { R = 255, G = 255, B = 255, A = 255 };

    private sealed class Face
    {
        public required string Path;
        public required SdlFallbackFontRole? Role;   // null: a UI face
        public IntPtr Handle;
        public bool Failed;
        public int Ascent, Height;
        /// <summary>Above ASCII the face's code points do not mean what Unicode says (see the class remarks).</summary>
        public bool AsciiOnly;
        /// <summary>Set for a <c>.tvf</c> face, and for a pixel TrueType face (which owns <see cref="PixelFont"/>), with no <see cref="Handle"/>.</summary>
        public SdlTvfTextFace? Bitmap;
        /// <summary>A TrueType face drawn as its declared pixel grid (whole-pixel scaling).</summary>
        public SdlTtfPixelFace? PixelFont;
        public bool IsOpen => Handle != IntPtr.Zero || Bitmap != null;
    }

    private const int LogicalDpi = 72; // at which SDL_ttf's point is a pixel
    private readonly int _themeFontCellWidth; // 0: not a theme's own font file

    private readonly Face _regular;
    private readonly Face _semibold;
    private readonly Face? _title;           // The theme's title face (null = titles use the UI faces)
    private readonly Face[] _chain;          // CJK / symbol / base mono / emoji, in chain order
    private readonly float _pointSize;
    private readonly float _sizeScale;
    private readonly int _cellHeight;
    private readonly bool _crisp;
    private readonly SdlPixelPolicy _pixels;
    private readonly StyledBoldSynthesis _boldSynthesis;
    private bool _disposed;
    // Faces whose "path" is an identity of bytes in memory, and the native copies SDL_ttf reads while they
    // are open.
    private readonly IReadOnlyDictionary<string, byte[]>? _memoryFonts;
    private readonly Dictionary<string, IntPtr> _memory = new(StringComparer.Ordinal);

    // `rendering` Crisp = monochrome hinting and one-bit coverage. `titleScale` set: titles
    // (StyledFontWeight.Title) use their own face at this fraction of the UI size, in `titleWeight`, on the UI line's
    // baseline (so a title raster is exactly as tall as any UI run and the atlas shelves stay uniform).
    public SdlUiTextRasterizer(string? regularPath, string? semiboldPath, string monoPath, float pointSize, int maxLineHeight,
        IReadOnlyList<SdlFallbackFont> chain, StyledTextRendering rendering = StyledTextRendering.Smooth, float? titleScale = null,
        StyledTitleWeight titleWeight = StyledTitleWeight.Semibold, int themeFontCellWidth = 0,
        IReadOnlyDictionary<string, byte[]>? memoryFonts = null, float sizeScale = 1f, SdlPixelPolicy pixels = default,
        StyledBoldSynthesis boldSynthesis = StyledBoldSynthesis.Auto)
    {
        _memoryFonts = memoryFonts;
        _pixels = pixels;
        _boldSynthesis = boldSynthesis;
        _sizeScale = sizeScale;
        _cellHeight = maxLineHeight;
        _crisp = rendering == StyledTextRendering.Crisp;
        _themeFontCellWidth = themeFontCellWidth;
        string regular = regularPath ?? monoPath;
        _regular = new Face { Path = regular, Role = null };
        _semibold = new Face { Path = semiboldPath ?? regular, Role = null };
        var faces = new List<Face>();
        foreach (SdlFallbackFont f in chain) faces.Add(new Face { Path = f.Path, Role = f.Role });
        faces.Add(new Face { Path = monoPath, Role = SdlFallbackFontRole.Base });
        _chain = faces.ToArray();

        // Largest size (0.5 pt steps) at which the regular and semibold faces fit the cell height.
        float size = Math.Max(4f, pointSize);
        if (!Open(_regular, size, sizeScale))
        {
            string reason = _openProblem ?? SDL3.SDL.GetError();
            FreeMemoryFonts();
            throw new InvalidOperationException($"[SDL] Could not open UI font '{regular}': {reason}");
        }
        while (_regular.Bitmap == null && size > 4f && SDL3.TTF.GetFontHeight(_regular.Handle) > maxLineHeight)
        {
            size -= 0.5f;
            SDL3.TTF.SetFontSize(_regular.Handle, size);
        }
        _pointSize = size;
        AdaptThemeFace(_regular, size);
        Measure(_regular);
        bool sameFile = ReferenceEquals(_semibold.Path, _regular.Path) || string.Equals(_semibold.Path, _regular.Path, StringComparison.OrdinalIgnoreCase);
        if (!Open(_semibold, size, sizeScale)) { _semibold = _regular; SemiboldKind = "regular face (semibold did not open)"; }
        else if (_semibold.Bitmap != null)
        {
            Measure(_semibold); // bitmaps are never emboldened
            SemiboldKind = sameFile ? "regular bitmap (never emboldened)" : "own bitmap file";
        }
        else
        {
            AdaptThemeFace(_semibold, size);
            // The weight policy: a same-file semibold is emboldened only under boldSynthesis auto.
            if (sameFile && _boldSynthesis == StyledBoldSynthesis.Auto) SDL3.TTF.SetFontStyle(_semibold.Handle, SDL3.TTF.FontStyleFlags.Bold);
            SemiboldKind = !sameFile ? "own file" : _boldSynthesis == StyledBoldSynthesis.Auto ? "synthetic bold" : "regular face (no synthesis)";
            Measure(_semibold);
        }
        TextLineHeight = Math.Min(maxLineHeight, Math.Max(_regular.Height, _semibold.Height));
        TextBaseline = Math.Min(_regular.Ascent, TextLineHeight);
        if (_regular.Bitmap != null || _semibold.Bitmap != null) (TextLineHeight, TextBaseline) = FitBitmapLine(maxLineHeight);
        else if (_themeFontCellWidth > 0 && !(HasAll(_regular, "Á") && HasAll(_regular, "Č")))
        {
            Face fallback = Resolve("Č", _regular);
            if (!ReferenceEquals(fallback, _regular) && EnsureOpen(fallback))
            {
                // Room for the fallback's accents; when the cell is too low, the theme face keeps its descenders.
                int below = TextLineHeight - TextBaseline;
                int above = Math.Max(TextBaseline, fallback.Ascent);
                TextBaseline = Math.Min(above, maxLineHeight - below);
                TextLineHeight = Math.Min(maxLineHeight, TextBaseline + Math.Max(below, fallback.Height - fallback.Ascent));
            }
        }
        RegularPath = _regular.Path;
        SemiboldPath = _semibold.Path;
        TextCapTop = CapTop(_regular, TextBaseline);

        TitleCapTop = TextCapTop;
        TitlePointSize = _pointSize;
        if (titleScale is float ts)
        {
            Face source = titleWeight == StyledTitleWeight.Semibold ? _semibold : _regular;
            var title = new Face { Path = source.Path, Role = null };
            float titleSize = Math.Max(4f, MathF.Round(_pointSize * Math.Clamp(ts, StyledTypography.MinTitleScale, StyledTypography.MaxTitleScale) * 2f) / 2f);
            if (Open(title, titleSize, sizeScale * ts))
            {
                AdaptThemeFace(title, titleSize);
                // A semibold title on a face without a bold file is synthesised, as the UI semibold is, unless the
                // theme turns synthesis off.
                bool synthesize = _boldSynthesis == StyledBoldSynthesis.Auto && title.Bitmap == null && titleWeight == StyledTitleWeight.Semibold;
                if (synthesize && !ReferenceEquals(_semibold, _regular)
                    && string.Equals(_semibold.Path, _regular.Path, StringComparison.OrdinalIgnoreCase))
                    SDL3.TTF.SetFontStyle(title.Handle, SDL3.TTF.FontStyleFlags.Bold);
                else if (synthesize && ReferenceEquals(_semibold, _regular))
                    SDL3.TTF.SetFontStyle(title.Handle, SDL3.TTF.FontStyleFlags.Bold);
                Measure(title);
                _title = title;
                TitlePointSize = titleSize;
                TitleCapTop = CapTop(title, TextBaseline);
            }
        }
    }

    // The line holds the bitmap faces whole and as much of the cell font as the cell then allows.
    private (int Height, int Baseline) FitBitmapLine(int maxLineHeight)
    {
        int above = Math.Max(_regular.Ascent, _semibold.Ascent);
        int below = Math.Max(_regular.Height - _regular.Ascent, _semibold.Height - _semibold.Ascent);
        Face fallback = _chain[^1];
        int wantedAbove = above, wantedBelow = below;
        if (EnsureOpen(fallback))
        {
            wantedAbove = Math.Max(above, fallback.Ascent);
            wantedBelow = Math.Max(below, fallback.Height - fallback.Ascent);
        }
        int baseline = Math.Max(Math.Min(above, maxLineHeight), Math.Min(wantedAbove, maxLineHeight - below));
        return (Math.Min(maxLineHeight, baseline + wantedBelow), baseline);
    }

    // The row of the cap-height top ("H") in a raster whose baseline is at row `baseline`; used to centre a
    // caption optically (cap height centred in a band) independently of the face's ascent/descent padding.
    private int CapTop(Face face, int baseline)
    {
        // A bitmap face without an H has no cap height of its own.
        if (face.Bitmap is { } bitmap && !bitmap.Covers("H")) return Math.Max(0, baseline - face.Ascent);
        Surface? h = RenderText(face, "H");
        if (h == null) return Math.Max(0, baseline - face.Ascent);
        for (int y = 0; y < h.Height; y++)
            for (int x = 0; x < h.Width; x++)
                if (h.Rgba[(y * h.Width + x) * 4 + 3] >= 128) return Math.Clamp(baseline - face.Ascent + y, 0, baseline);
        return Math.Max(0, baseline - face.Ascent);
    }

    /// <summary>Cap-height top row of UI rasters (see <see cref="TitleCapTop"/>).</summary>
    public int TextCapTop { get; }

    /// <summary>Title rasters are as tall as UI rasters and share their baseline.</summary>
    public int TitleLineHeight => TextLineHeight;
    public int TitleBaseline => TextBaseline;
    /// <summary>Cap-height top row of title rasters (the "H" of the title face on the shared baseline).</summary>
    public int TitleCapTop { get; }
    public float TitlePointSize { get; }
    public bool Crisp => _crisp;

    public int TextLineHeight { get; }
    public int TextBaseline { get; }
    /// <summary>The point size of outline UI faces. A bitmap face (TVF or pixel TrueType) does not use it.</summary>
    public float PointSize => _pointSize;

    /// <summary>How semibold text is drawn (diagnostics).</summary>
    public string SemiboldKind { get; } = "own file";

    /// <summary>Why the theme's TrueType face is not drawn as a pixel font although whole-pixel scaling is set, or null.</summary>
    public string? PixelProblem { get; private set; }

    /// <summary>The first such reason (or a bitmap's box that does not fit) of each theme file, by path.</summary>
    public IReadOnlyList<(string Path, string Problem)> PixelProblems => _pixelProblems;

    private readonly List<(string Path, string Problem)> _pixelProblems = [];

    private void AddPixelProblem(string path, string? problem)
    {
        if (problem == null) return;
        PixelProblem ??= problem;
        if (!_pixelProblems.Exists(p => p.Path == path)) _pixelProblems.Add((path, problem));
    }

    /// <summary>The regular face's pixel fit when it is a bitmap face, else null (diagnostics, tests).</summary>
    public SdlPixelFit? RegularPixelFit => _regular.Bitmap?.Fit;

    /// <summary>True when the regular face is a TrueType face drawn as its pixel grid.</summary>
    public bool RegularIsPixelTrueType => _regular.PixelFont != null;

    /// <summary>One diagnostics line: the effective UI fonts, their metrics and the policies. Not per frame.</summary>
    public string Describe()
    {
        var c = CultureInfo.InvariantCulture;
        string kind = _regular.PixelFont != null ? "ttf-pixel" : _regular.Bitmap != null ? "tvf" : _themeFontCellWidth > 0 ? "ttf" : "system";
        string size = _regular.Bitmap is { } b ? b.Fit.Describe() : string.Create(c, $"size={_pointSize:0.#}pt pixelScaling=continuous");
        return string.Create(c,
            $"uiFont='{System.IO.Path.GetFileName(_regular.Path)}' format={kind} {size} line={TextLineHeight}px baseline={TextBaseline} capTop={TextCapTop} " +
            $"semibold='{System.IO.Path.GetFileName(_semibold.Path)}' weight=\"{SemiboldKind}\" boldSynthesis={(_boldSynthesis == StyledBoldSynthesis.None ? "none" : "auto")} " +
            $"sizeScale={_sizeScale:0.##}") + (PixelProblem != null ? $" pixelFallback=\"{PixelProblem}\"" : "");
    }
    public string RegularPath { get; }
    public string SemiboldPath { get; }

    /// <summary>Runs rasterised (diagnostics).</summary>
    public long Rasterized { get; private set; }

    public StyledTextRaster? RasterizeText(string text, StyledFontWeight weight, int maxWidth, int hotkeyOffset, int hotkeyLength)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrEmpty(text)) return null;
        Rasterized++;
        Face ui = weight switch
        {
            StyledFontWeight.Semibold => _semibold,
            StyledFontWeight.Title => _title ?? _semibold,
            _ => _regular,
        };

        // Cluster boundaries and fonts.
        var starts = new List<int>();
        var faces = new List<Face>();
        for (int i = 0; i < text.Length;)
        {
            int len = StringInfo.GetNextTextElementLength(text, i);
            if (len <= 0) len = 1;
            starts.Add(i);
            faces.Add(Resolve(text.AsSpan(i, len), ui));
            i += len;
        }
        starts.Add(text.Length);

        int clusters = faces.Count;
        int keep = clusters;
        bool ellipsized = false;
        Face ellipsisFace = ui;
        if (maxWidth > 0 && MeasureClusters(text, starts, faces, clusters, null) > maxWidth)
        {
            ellipsisFace = Resolve(Ellipsis, ui); // like any cluster: the UI face may have no ellipsis
            int ellipsisWidth = MeasureString(ellipsisFace, Ellipsis);
            int lo = 0, hi = clusters;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (MeasureClusters(text, starts, faces, mid, null) + ellipsisWidth <= maxWidth) lo = mid; else hi = mid - 1;
            }
            keep = lo;
            ellipsized = true;
            // Do not leave a trailing space before the ellipsis.
            while (keep > 0 && char.IsWhiteSpace(text[starts[keep - 1]])) keep--;
        }

        // Segments: consecutive clusters of one face.
        var segments = new List<(Face Face, string Text)>();
        for (int c = 0; c < keep;)
        {
            int e = c + 1;
            while (e < keep && ReferenceEquals(faces[e], faces[c])) e++;
            segments.Add((faces[c], text[starts[c]..starts[e]]));
            c = e;
        }
        if (ellipsized) segments.Add((ellipsisFace, Ellipsis));

        int hk0 = -1, hk1 = -1;
        if (hotkeyOffset >= 0 && hotkeyLength > 0)
        {
            int c0 = starts.IndexOf(hotkeyOffset), c1 = starts.IndexOf(hotkeyOffset + hotkeyLength);
            if (c0 >= 0 && c1 > c0 && c1 <= keep)
            {
                hk0 = MeasureClusters(text, starts, faces, c0, null);
                hk1 = MeasureClusters(text, starts, faces, c1, null);
            }
        }

        var rendered = new List<(Surface S, Face Face)>();
        int width = 0;
        foreach ((Face face, string segment) in segments)
        {
            Surface? s = RenderText(face, segment);
            if (s == null) continue;
            rendered.Add((s, face));
            width += s.Width;
        }
        if (width <= 0) return null;
        if (maxWidth > 0) width = Math.Min(width, maxWidth);

        int height = TextLineHeight;
        var canvas = new byte[width * height * 4];
        var spans = new List<StyledColorSpan>();
        int x = 0;
        foreach ((Surface s, Face face) in rendered)
        {
            bool emoji = face.Role == SdlFallbackFontRole.Emoji;
            int dy = emoji ? (height - s.Height) / 2 : TextBaseline - face.Ascent;
            Blit(s, canvas, width, height, x, dy);
            if (emoji && SdlClusterRasterizer.IsColor(s.Rgba)) spans.Add(new StyledColorSpan(x, Math.Min(width, x + s.Width)));
            x += s.Width;
        }
        // Monochrome pixels become pure coverage (exact tinting); colour spans keep their colours.
        for (int py = 0; py < height; py++)
            for (int px = 0; px < width; px++)
            {
                int o = (py * width + px) * 4;
                if (canvas[o + 3] == 0 || InSpan(spans, px)) continue;
                canvas[o] = canvas[o + 1] = canvas[o + 2] = 255;
                // Crisp: one-bit coverage, the bitmap-font look (colour glyph spans keep their pixels).
                if (_crisp) canvas[o + 3] = canvas[o + 3] >= 112 ? (byte)255 : (byte)0;
            }
        return new StyledTextRaster(canvas, width, height, TextBaseline, spans.ToArray(),
            hk0 >= 0 && hk1 <= width ? hk0 : -1, hk0 >= 0 && hk1 <= width ? hk1 : -1, ellipsized);
    }

    private static bool InSpan(List<StyledColorSpan> spans, int x)
    {
        foreach (StyledColorSpan s in spans) if (x >= s.X0 && x < s.X1) return true;
        return false;
    }

    // --- Fonts ---------------------------------------------------------------

    private Face Resolve(ReadOnlySpan<char> cluster, Face ui)
    {
        bool emojiPresentation = false;
        int first = -1;
        for (int i = 0; i < cluster.Length;)
        {
            int scalar = char.IsSurrogatePair(cluster[i], i + 1 < cluster.Length ? cluster[i + 1] : '\0')
                ? char.ConvertToUtf32(cluster[i], cluster[i + 1]) : cluster[i];
            if (first < 0) first = scalar;
            if (scalar is 0xFE0F or 0x200D || scalar >= 0x1F000 && scalar <= 0x1FAFF) emojiPresentation = true;
            i += scalar > 0xFFFF ? 2 : 1;
        }
        if (emojiPresentation)
            foreach (Face f in _chain)
                if (f.Role == SdlFallbackFontRole.Emoji && Has(f, first)) return f;
        if (HasAll(ui, cluster)) return ui;
        // What a theme's face lacks of Latin and punctuation comes from the cell font, not from the first
        // CJK font that happens to have some of it: "á", "č" and "…" then share one face.
        if (_themeFontCellWidth > 0 && (first < 0x250 || first is >= 0x2000 and < 0x2070) && HasAll(_chain[^1], cluster))
            return _chain[^1];
        foreach (Face f in _chain)
            if (f.Role != SdlFallbackFontRole.Emoji && HasAll(f, cluster)) return f;
        foreach (Face f in _chain)
            if (f.Role == SdlFallbackFontRole.Emoji && HasAll(f, cluster)) return f;
        // No font has it: the UI font draws its .notdef, unless it would draw one of its own symbols instead.
        if ((ui.AsciiOnly || ui.Bitmap != null) && EnsureOpen(_chain[^1])) return _chain[^1];
        return ui;
    }

    private bool HasAll(Face face, ReadOnlySpan<char> cluster)
    {
        if (face.Bitmap is { } bitmap) return bitmap.Covers(cluster);
        for (int i = 0; i < cluster.Length;)
        {
            int scalar = char.IsSurrogatePair(cluster[i], i + 1 < cluster.Length ? cluster[i + 1] : '\0')
                ? char.ConvertToUtf32(cluster[i], cluster[i + 1]) : cluster[i];
            i += scalar > 0xFFFF ? 2 : 1;
            // Joiners and variation selectors are not glyphs of their own.
            if (scalar is 0x200C or 0x200D || scalar >= 0xFE00 && scalar <= 0xFE0F || scalar >= 0xE0100 && scalar <= 0xE01EF) continue;
            if (!Has(face, scalar)) return false;
        }
        return true;
    }

    private bool Has(Face face, int scalar) =>
        !(face.AsciiOnly && scalar > 0x7E) && EnsureOpen(face) && SDL3.TTF.FontHasGlyph(face.Handle, (uint)scalar);

    // See the class remarks. Before a synthetic bold, which would widen the advance that is fitted.
    private void AdaptThemeFace(Face face, float size)
    {
        if (_themeFontCellWidth <= 0 || face.Bitmap != null) return;

        if (SDL3.TTF.FontHasGlyph(face.Handle, 0xA0) && RenderText(face, "\u00A0") is { } blank)
            for (int i = 3; i < blank.Rgba.Length && !face.AsciiOnly; i += 4)
                face.AsciiOnly = blank.Rgba[i] != 0;

        int advance = FixedAdvance(face.Handle);
        if (advance <= _themeFontCellWidth) return;
        // Condensed pixels are no longer whole ones: hinting would round a stroke away (a "5" reads as a "6"). Crisp
        // coverage of the plain outline keeps every stroke and every gap.
        if (_crisp) SDL3.TTF.SetFontHinting(face.Handle, SDL3.TTF.HintingFlags.None);
        for (int dpi = Math.Max(1, LogicalDpi * _themeFontCellWidth / advance); dpi > 0; dpi--)
        {
            if (!SDL3.TTF.SetFontSizeDPI(face.Handle, size, dpi, LogicalDpi)) return;
            if (FixedAdvance(face.Handle) <= _themeFontCellWidth) return; // rounded up to more than a cell: one step narrower
        }
    }

    // The advance of a fixed-pitch face, or 0. The post table's flag is often wrong in hobby fonts, so this measures.
    private static int FixedAdvance(IntPtr font)
    {
        int common = 0;
        foreach (char c in "iMW.")
        {
            if (!SDL3.TTF.GetGlyphMetrics(font, c, out _, out _, out _, out _, out int advance) || advance <= 0) return 0;
            if (common != 0 && advance != common) return 0;
            common = advance;
        }
        return common;
    }

    private bool EnsureOpen(Face face)
    {
        if (face.IsOpen) return true;
        if (face.Failed) return false;
        if (!Open(face, _pointSize)) return false;
        if (face.Role == SdlFallbackFontRole.Emoji && !FitEmoji(face))
        {
            // Opens but cannot be drawn (Noto Color Emoji on Linux): the next font has to stand in, as in the cells.
            SDL3.TTF.CloseFont(face.Handle);
            face.Handle = IntPtr.Zero;
            face.Failed = true;
            return false;
        }
        Measure(face);
        return true;
    }

    private string? _openProblem;

    private bool Open(Face face, float size, float sizeScale = 1f)
    {
        // Only a theme's own faces can be bitmaps; the system and fallback chains hold outline fonts.
        if (face.Role == null && TvfFormat.IsTvfPath(face.Path)) return OpenBitmap(face, sizeScale);
        // A held face whose file could not be read (the caller holds it as no bytes) fails as a missing file does.
        if (_memoryFonts != null && _memoryFonts.TryGetValue(face.Path, out byte[]? unread) && unread.Length == 0)
        {
            _openProblem = "the font file could not be read";
            face.Failed = true;
            return false;
        }
        // A theme's own TrueType face with a declared grid, under whole-pixel scaling, is drawn as that pixel font.
        if (face.Role == null && _themeFontCellWidth > 0 && _pixels.IsPixel && OpenPixelTrueType(face, sizeScale)) return true;
        SdlNativeCalls.Record("TTF_OpenFont");
        face.Handle = _memoryFonts != null && _memoryFonts.TryGetValue(face.Path, out byte[]? bytes)
            ? OpenFromMemory(face.Path, bytes, size)
            : SDL3.TTF.OpenFont(face.Path, size);
        if (face.Handle == IntPtr.Zero) { face.Failed = true; return false; }
        if (_crisp) SDL3.TTF.SetFontHinting(face.Handle, SDL3.TTF.HintingFlags.Mono);
        return true;
    }

    private bool OpenBitmap(Face face, float sizeScale)
    {
        try
        {
            byte[] bytes = _memoryFonts != null && _memoryFonts.TryGetValue(face.Path, out byte[]? held)
                ? held
                : SdlTvfFile.ReadBytes(face.Path);
            int cellWidth = _themeFontCellWidth > 0 ? _themeFontCellWidth : _cellHeight / 2;
            face.Bitmap = new SdlTvfTextFace(TvfFont.Load(bytes), cellWidth, _cellHeight, sizeScale, _pixels.Scaling);
            AddPixelProblem(face.Path, face.Bitmap.Fit.Fallback);
            return true;
        }
        catch (TvfException ex)
        {
            _openProblem = ex.Message;
            face.Failed = true;
            return false;
        }
    }

    // The face as its declared pixel grid; false (with the reason kept) when it is none, so it opens as an outline.
    private bool OpenPixelTrueType(Face face, float sizeScale)
    {
        string? problem = _pixels.TrueTypeProblem;
        SdlTtfPixelFace? pixel = null;
        if (problem == null)
        {
            byte[]? bytes = null;
            try
            {
                bytes = _memoryFonts != null && _memoryFonts.TryGetValue(face.Path, out byte[]? held) ? held : File.ReadAllBytes(face.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problem = ex.Message;
            }
            if (bytes != null) pixel = SdlTtfPixelFace.TryOpen(bytes, _pixels.GridWidth, _pixels.GridHeight, out problem);
        }
        if (pixel != null)
        {
            // As for an outline theme face: ink at U+00A0 means its code points above ASCII are not Unicode's.
            face.AsciiOnly = pixel.Glyph(0xA0) is { IsBlank: false };
            ISdlPixelGlyphs glyphs = face.AsciiOnly ? new AsciiOnlyGlyphs(pixel) : pixel;
            var bitmap = new SdlTvfTextFace(glyphs, _themeFontCellWidth, _cellHeight, sizeScale, _pixels.Scaling);
            if (bitmap.Fit.IsPixel)
            {
                (face.Bitmap, face.PixelFont) = (bitmap, pixel);
                return true;
            }
            problem = bitmap.Fit.Fallback;
            pixel.Dispose();
            face.AsciiOnly = false;
        }
        AddPixelProblem(face.Path, problem);
        return false;
    }

    // A pixel face whose code points above ASCII are its own: only ASCII is taken from it.
    private sealed class AsciiOnlyGlyphs(ISdlPixelGlyphs inner) : ISdlPixelGlyphs
    {
        public int Width => inner.Width;
        public int Height => inner.Height;
        public int Baseline => inner.Baseline;
        public bool Maps(int scalar) => scalar <= 0x7E && inner.Maps(scalar);
        public TvfGlyph? Glyph(int scalar) => Maps(scalar) ? inner.Glyph(scalar) : null;
    }

    private IntPtr OpenFromMemory(string identity, byte[] bytes, float size)
    {
        if (bytes.Length == 0) return IntPtr.Zero;
        if (!_memory.TryGetValue(identity, out IntPtr copy))
        {
            copy = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, copy, bytes.Length);
            _memory[identity] = copy;
        }
        IntPtr io = SDL3.SDL.IOFromConstMem(copy, (UIntPtr)bytes.Length);
        // closeio: SDL_ttf closes the stream with the font, also when opening fails.
        return io == IntPtr.Zero ? IntPtr.Zero : SDL3.TTF.OpenFontIO(io, true, size);
    }

    private void FreeMemoryFonts()
    {
        foreach (IntPtr copy in _memory.Values) Marshal.FreeHGlobal(copy);
        _memory.Clear();
    }

    private static void Measure(Face face)
    {
        if (face.Bitmap is { } bitmap)
        {
            (face.Ascent, face.Height) = (bitmap.Scale.Baseline, bitmap.Scale.Height);
            return;
        }
        face.Ascent = SDL3.TTF.GetFontAscent(face.Handle);
        face.Height = SDL3.TTF.GetFontHeight(face.Handle);
    }

    // The emoji font at the text size overflows the line: fit the reference emoji's height to the line.
    // False: the font has the reference emoji but cannot draw it.
    private bool FitEmoji(Face face)
    {
        if (!SDL3.TTF.FontHasGlyph(face.Handle, 0x1F600)) return true;
        for (float size = _pointSize; size >= _pointSize / 2; size -= 0.5f)
        {
            SDL3.TTF.SetFontSize(face.Handle, size);
            Surface? s = RenderText(face, "\U0001F600");
            if (s == null) return false;
            if (s.Height <= TextLineHeightFor(face)) return true;
        }
        return true;
    }

    private int TextLineHeightFor(Face _) => Math.Max(1, _regular.Height);

    private int MeasureClusters(string text, List<int> starts, List<Face> faces, int count, Face? _)
    {
        int width = 0;
        for (int c = 0; c < count;)
        {
            int e = c + 1;
            while (e < count && ReferenceEquals(faces[e], faces[c])) e++;
            width += MeasureString(faces[c], text[starts[c]..starts[e]]);
            c = e;
        }
        return width;
    }

    private static int MeasureString(Face face, string s)
    {
        if (s.Length == 0) return 0;
        if (face.Bitmap is { } bitmap) return bitmap.Measure(s);
        if (face.Handle == IntPtr.Zero) return 0;
        SdlNativeCalls.Record("TTF_GetStringSize");
        return SDL3.TTF.GetStringSize(face.Handle, s, 0, out int w, out _) ? w : 0;
    }

    // --- Raster helpers (as SdlClusterRasterizer) -----------------------------

    private sealed class Surface
    {
        public required byte[] Rgba;
        public int Width, Height;
    }

    private static Surface? RenderText(Face face, string text)
    {
        if (face.Bitmap is not { } bitmap) return RenderText(face.Handle, text);
        return bitmap.Render(text) is { } run ? new Surface { Rgba = run.Rgba, Width = run.Width, Height = run.Height } : null;
    }

    private static Surface? RenderText(IntPtr font, string text)
    {
        if (font == IntPtr.Zero) return null;
        SdlNativeCalls.Record("TTF_RenderText_Blended");
        IntPtr surface = SDL3.TTF.RenderTextBlended(font, text, 0, White);
        if (surface == IntPtr.Zero) return null;
        IntPtr argb = SDL3.SDL.ConvertSurface(surface, SDL3.SDL.PixelFormat.ARGB8888);
        SDL3.SDL.DestroySurface(surface);
        if (argb == IntPtr.Zero) return null;
        try
        {
            SDL3.SDL.Surface s = Marshal.PtrToStructure<SDL3.SDL.Surface>(argb);
            int w = s.Width, h = s.Height, pitch = s.Pitch;
            var raw = new byte[pitch * h];
            Marshal.Copy(s.Pixels, raw, 0, raw.Length);
            var rgba = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    // ARGB8888 on little-endian: memory order B, G, R, A.
                    int si = y * pitch + x * 4, di = (y * w + x) * 4;
                    byte a = raw[si + 3];
                    if (a == 0) continue;
                    rgba[di] = raw[si + 2];
                    rgba[di + 1] = raw[si + 1];
                    rgba[di + 2] = raw[si];
                    rgba[di + 3] = a;
                }
            return new Surface { Rgba = rgba, Width = w, Height = h };
        }
        finally
        {
            SDL3.SDL.DestroySurface(argb);
        }
    }

    private static void Blit(Surface s, byte[] canvas, int width, int height, int dx, int dy)
    {
        for (int y = 0; y < s.Height; y++)
        {
            int cy = y + dy;
            if ((uint)cy >= (uint)height) continue;
            for (int x = 0; x < s.Width; x++)
            {
                int cx = x + dx;
                if ((uint)cx >= (uint)width) continue;
                int si = (y * s.Width + x) * 4;
                if (s.Rgba[si + 3] == 0) continue;
                s.Rgba.AsSpan(si, 4).CopyTo(canvas.AsSpan((cy * width + cx) * 4));
            }
        }
    }

    /// <summary>Font handles held open (leak checks).</summary>
    public int OpenFonts =>
        (_regular.Handle != IntPtr.Zero ? 1 : 0) + (!ReferenceEquals(_semibold, _regular) && _semibold.Handle != IntPtr.Zero ? 1 : 0)
        + (_title is { Handle: not 0 } ? 1 : 0) + _chain.Count(f => f.Handle != IntPtr.Zero)
        + new[] { _regular, _semibold, _title }.Distinct().Count(f => f?.PixelFont != null);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SdlNativeCalls.Record("TTF_CloseFont");
        foreach (Face f in _chain.Append(_regular).Append(_semibold).Concat(_title != null ? [_title] : []).Distinct())
        {
            if (f.Handle != IntPtr.Zero) SDL3.TTF.CloseFont(f.Handle);
            f.Handle = IntPtr.Zero;
            f.PixelFont?.Dispose();
            f.PixelFont = null;
        }
        FreeMemoryFonts(); // after every face that reads it
    }
}
