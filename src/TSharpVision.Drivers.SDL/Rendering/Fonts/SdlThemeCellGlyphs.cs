using System.Runtime.InteropServices;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using Glyph = TSharpVision.Drivers.SDL.Rendering.Fonts.SdlCellGlyphRasterizer.Glyph;

namespace TSharpVision.Drivers.SDL.Rendering.Fonts;

/// <summary>
/// The glyph source of a theme's cell font (<c>typography.cellFont</c>), over the built-in source. The
/// cell, its baseline and its cap height are the built-in font's: the theme's face is fitted into them, so nothing of
/// the grid can follow a theme.
/// <para>
/// A cmap entry does not make a glyph usable: retro fonts store pictures at the code points of text. Only a face that
/// is shown to be a text font supplies characters beyond printable ASCII; the built-in source draws the rest, byte for
/// byte, generated CP437 included:
/// <list type="bullet">
/// <item>A <em>standard</em> fixed-pitch face (all of ASCII distinct, a blank U+00A0, one advance) supplies all of
/// ASCII and every other one-cell character (<see cref="CellGlyphRepertoire.IsSingleCellText"/>) that it has with
/// ink: Latin-1 and Latin Extended, Greek, Cyrillic, signs, currency, arrows, mathematical symbols, the replacement
/// character. Each is decided on its first use, never per frame.</item>
/// <item>A standard proportional face supplies all of ASCII and the Latin letters U+00C0-017F that it has.</item>
/// <item>Another fixed-pitch face is a computer font of its own character set: it leaves <see cref="Repurposed"/> to
/// the built-in font.</item>
/// <item>Another proportional face is a display face: it supplies letters and digits. Its signs are often logos, or
/// too fine to tell apart in a cell (a comma becomes a period).</item>
/// <item>Of characters that look the same, as designed or in this cell, one keeps the glyph: a letter, else the lower
/// code point. When one digit comes from the built-in font all do, so that a number never mixes two faces.</item>
/// </list>
/// Cell graphics (U+2500-259F) follow the theme's <see cref="StyledGraphicGlyphs"/>. Built-in by default. Otherwise
/// a standard fixed-pitch face supplies those it has with ink, its line box (ascent to descent by the advance) fitted
/// to the whole cell, so that lines reach the cell edges and join. Other faces never supply graphics.
/// </para>
/// Not thread-safe: one rendering thread, like SDL_ttf. It holds no file open.
/// </summary>
internal sealed class SdlThemeCellGlyphs : IGpuGlyphSource, IDisposable
{
    /// <summary>The ASCII positions at which computer character sets keep signs of their own.</summary>
    internal const string Repurposed = "^`{}~";

    private const char FirstAscii = '!', LastAscii = '~', NoBreakSpace = ' ';
    private const char FirstLatin = 'À', LastLatin = 'ſ';
    private const int ProbeSize = 64;                 // at which the glyphs are compared and the size is estimated
    private const int BitmapEm = 8;                   // a square fixed-pitch face is taken for an 8x8 bitmap design
    private const float LeastSnappedShare = 0.75f;    // of the estimated size, below which that design is not snapped
    private const float MinSize = 4f;
    private const byte CrispCoverage = 128;
    private const string Digits = "0123456789";

    // Letters first, then by code point: the first of two that look the same keeps its glyph.
    private static readonly char[] s_ascii = Enumerable.Range(FirstAscii, LastAscii - FirstAscii + 1)
        .Select(code => (char)code).OrderBy(c => char.IsAsciiLetter(c) ? 0 : 1).ToArray();

    private readonly IGpuGlyphSource _builtIn;
    private readonly int _cellWidth, _cellHeight, _baseline;
    private readonly bool _crisp;
    private readonly bool[] _supplied = new bool[LastLatin + 1];
    // Decided on first use, beyond the eager range and for graphics.
    private readonly Dictionary<char, bool> _decided = new();
    private readonly Dictionary<char, byte[]?> _masks = new();
    private readonly Dictionary<char, byte[]?> _graphics = new();   // the face's own graphic masks, null: none
    private IntPtr _font, _bytes;
    private int _horizontalDpi = SdlFontCellPlacement.NativeDpi;
    private int _pen, _probeAdvance;

    /// <param name="bytes">The font file's content. It is copied.</param>
    /// <param name="builtIn">What draws every character that the face does not supply.</param>
    /// <param name="cell">The built-in cell font's rasterizer: cell, baseline and cap height.</param>
    /// <param name="rendering">The theme's text rendering: crisp is one-bit coverage.</param>
    /// <exception cref="InvalidOperationException">The bytes do not open as a font, or have no usable glyph.</exception>
    /// <param name="graphics">Where cell graphics come from.</param>
    /// <param name="pixels">The theme's pixel scaling and the face's declared native grid.</param>
    public SdlThemeCellGlyphs(byte[] bytes, IGpuGlyphSource builtIn, SdlCellGlyphRasterizer cell, StyledTextRendering rendering,
        StyledGraphicGlyphs graphics = StyledGraphicGlyphs.BuiltIn, SdlPixelPolicy pixels = default)
    {
        _builtIn = builtIn;
        Graphics = graphics;
        Pixels = pixels;
        _cellWidth = cell.CellWidth;
        _cellHeight = cell.CellHeight;
        _baseline = cell.TextBaseline;
        _crisp = rendering == StyledTextRendering.Crisp;
        try
        {
            Open(bytes);
            Classify();
            Fit(CapRows(cell.Rasterize('H'), cell.CellWidth));
            PreparePixels(bytes);
            DropLookAlikes();
            KeepDigitsTogether();
            if (SuppliesExtended) ClassifyLatin(); // signs too, once the size is known
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>All of ASCII distinct and a blank U+00A0 (see the class remarks).</summary>
    public bool IsStandard { get; private set; }

    public bool IsFixedPitch { get; private set; }

    public float PointSize { get; private set; }

    /// <summary>Where cell graphics come from.</summary>
    public StyledGraphicGlyphs Graphics { get; }

    /// <summary>The theme's pixel scaling and declared grid.</summary>
    public SdlPixelPolicy Pixels { get; }

    /// <summary>
    /// How glyphs are fitted: whole factors of the declared grid when <see cref="PixelFace"/> is set, else the
    /// continuous fit to the built-in cap height (with the reason when whole factors were asked for).
    /// </summary>
    public SdlPixelFit PixelFit { get; private set; }

    /// <summary>The face as the pixel font it was made from, while whole-pixel scaling is in effect. Tests.</summary>
    internal SdlTtfPixelFace? PixelFace => _pixelFace;

    private SdlTtfPixelFace? _pixelFace;

    /// <summary>
    /// True when the face is a text font with one advance, so that it may draw every one-cell character and, by
    /// choice, the graphics: a standard fixed-pitch face.
    /// </summary>
    public bool SuppliesExtended => IsStandard && IsFixedPitch;

    /// <summary>The whole face's horizontal scale in DPI (72 = as designed). Diagnostics.</summary>
    public int HorizontalDpi => _horizontalDpi;

    /// <summary>
    /// True when this face, not the built-in font, draws <paramref name="ch"/>. Under
    /// <see cref="StyledGraphicGlyphs.FontOnly"/> every graphic is the face's: its own glyph, its replacement glyph, or
    /// blank.
    /// </summary>
    public bool Supplies(char ch)
    {
        if (CellGlyphRepertoire.IsGraphic(ch))
            return Graphics switch
            {
                StyledGraphicGlyphs.BuiltIn => false,
                StyledGraphicGlyphs.FontPreferred => HasGraphic(ch),
                _ => _font != IntPtr.Zero,
            };
        if (ch < _supplied.Length) return _supplied[ch];
        if (!SuppliesExtended || !CellGlyphRepertoire.IsSingleCellText(ch)) return false;
        if (!_decided.TryGetValue(ch, out bool supplied)) _decided[ch] = supplied = _font != IntPtr.Zero && Has(ch);
        return supplied;
    }

    /// <summary>
    /// True when the face has a glyph of the graphic <paramref name="ch"/> that it may draw and that leaves ink in the
    /// cell (a validated pixel face: that it maps, blank included, as a TVF). Decided by the mask that would be drawn,
    /// so that the decision and the drawing never disagree.
    /// </summary>
    public bool HasGraphic(char ch) => OwnGraphic(ch) != null;

    private byte[]? OwnGraphic(char ch)
    {
        if (!SuppliesExtended || _font == IntPtr.Zero || !CellGlyphRepertoire.IsGraphic(ch)) return null;
        if (!_graphics.TryGetValue(ch, out byte[]? own)) _graphics[ch] = own = RasterizeGraphic(ch);
        return own;
    }

    public GpuGlyphKey CreateKey(char ch, GlyphPhase phase) => _builtIn.CreateKey(ch, phase);

    public GlyphPhase PhaseForCell(int column, int row, int cellWidth, int cellHeight) =>
        _builtIn.PhaseForCell(column, row, cellWidth, cellHeight);

    public byte[]? GetAlpha(GpuGlyphKey key)
    {
        char ch = key.Character;
        // Supplies first: a glyph measured while classifying can still have been given back (digits kept together).
        if (_font == IntPtr.Zero || !Supplies(ch)) return _builtIn.GetAlpha(key);
        if (!_masks.TryGetValue(ch, out byte[]? mask))
        {
            mask = CellGlyphRepertoire.IsGraphic(ch) ? GraphicMask(ch) : Rasterize(ch);
            Cache(ch, mask);
        }
        return mask ?? _builtIn.GetAlpha(key);
    }

    // A graphic the face supplies: its own glyph over the whole cell. Font only and none: the replacement glyph in the
    // text box, else blank; never null, so that the built-in graphic never stands in.
    private byte[] GraphicMask(char ch)
    {
        if (OwnGraphic(ch) is { } own) return own;
        char replacement = CellGlyphRepertoire.Replacement;
        if (Supplies(replacement))
        {
            if (!_masks.TryGetValue(replacement, out byte[]? shown)) Cache(replacement, shown = Rasterize(replacement));
            if (shown != null) return shown;
        }
        return new byte[_cellWidth * _cellHeight];
    }

    // TV20-R1f: the masks are bounded like a TVF's (SdlTvfCellMasks): each is the cell's size and is asked for only on
    // an atlas miss, but text that walks the whole BMP would otherwise keep up to 65,536 of them for the theme's life.
    // Past the limit all are dropped and rasterised again when asked for (deterministic, so nothing changes on screen).
    internal const int MostMasks = 4096;

    /// <summary>The limit in effect: <see cref="MostMasks"/>; smaller only in tests.</summary>
    internal int MaskLimit { get; init; } = MostMasks;

    /// <summary>Masks kept now (tests and diagnostics).</summary>
    internal int MaskCount => _masks.Count;

    /// <summary>Times the masks were dropped at <see cref="MostMasks"/> (tests and diagnostics).</summary>
    internal int MaskResets { get; private set; }

    private void Cache(char ch, byte[]? mask)
    {
        if (_masks.Count >= MaskLimit && !_masks.ContainsKey(ch))
        {
            _masks.Clear();
            MaskResets++;
        }
        _masks[ch] = mask;
    }

    private void Open(byte[] bytes)
    {
        if (bytes.Length == 0) throw new InvalidOperationException("the file is empty");
        _bytes = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, _bytes, bytes.Length);
        IntPtr stream = SDL3.SDL.IOFromConstMem(_bytes, (UIntPtr)bytes.Length);
        // closeio: the stream closes with the font, also when opening fails. No fallback font is ever attached.
        SdlNativeCalls.Record("TTF_OpenFontIO");
        if (stream != IntPtr.Zero) _font = SDL3.TTF.OpenFontIO(stream, true, ProbeSize);
        if (_font == IntPtr.Zero) throw new InvalidOperationException(SDL3.SDL.GetError());
        SDL3.TTF.SetFontHinting(_font, SDL3.TTF.HintingFlags.None);
    }

    // ── Which characters the face supplies ───────────────────────────────────────────────────────────────────────

    private void Classify()
    {
        var shapes = new Dictionary<string, char>(StringComparer.Ordinal);
        bool whole = true;
        foreach (char ch in s_ascii)
        {
            if (Inked(ch) is { } glyph && shapes.TryAdd(Shape(glyph), ch)) _supplied[ch] = true;
            else whole = false;
        }
        if (shapes.Count == 0) throw new InvalidOperationException("it has no printable ASCII glyph");

        int advance = 0;
        IsFixedPitch = true;
        foreach (char ch in s_ascii)
        {
            if (!char.IsAsciiLetterOrDigit(ch) || !_supplied[ch]) continue;
            int width = Advance(ch);
            if (advance == 0) advance = width;
            else if (width != advance) IsFixedPitch = false;
        }
        if (advance == 0 || (SDL3.TTF.FontHasGlyph(_font, ' ') && Advance(' ') != advance)) IsFixedPitch = false;
        _probeAdvance = advance;

        IsStandard = whole && SDL3.TTF.FontHasGlyph(_font, ' ') && SDL3.TTF.FontHasGlyph(_font, NoBreakSpace)
            && Inked(NoBreakSpace) == null;
        if (!IsStandard)
        {
            foreach (char ch in s_ascii)
                if (IsFixedPitch ? Repurposed.Contains(ch) : !char.IsAsciiLetterOrDigit(ch))
                    _supplied[ch] = false;
            return;
        }
        for (char ch = FirstLatin; ch <= LastLatin; ch++)
            _supplied[ch] = char.IsLetter(ch) && Inked(ch) != null;
    }

    // A standard fixed-pitch face: every one-cell character of U+00A1-017F that it has, letters or signs.
    private void ClassifyLatin()
    {
        for (char ch = (char)(LastAscii + 1); ch <= LastLatin; ch++)
            _supplied[ch] = CellGlyphRepertoire.IsSingleCellText(ch) && Has(ch);
    }

    // Beyond ASCII, whether the face has the character. An outline face: a glyph with ink (a blank glyph cannot be told
    // from a placeholder). A validated pixel face (TV20-R1f): every character its cmap maps, blank ones included, as a
    // TVF maps them; an intentionally blank glyph is drawn blank and does not fall back to the built-in font.
    private bool Has(char ch) => _pixelFace?.Maps(ch) ?? Inked(ch) != null;

    // What is distinct as designed can still be one picture in a small cell.
    private void DropLookAlikes()
    {
        var drawn = new HashSet<string>(StringComparer.Ordinal);
        foreach (char ch in s_ascii)
        {
            if (!_supplied[ch]) continue;
            if (Rasterize(ch) is { } mask && Array.Exists(mask, a => a != 0) && drawn.Add(Convert.ToBase64String(mask)))
                _masks[ch] = mask;
            else
                _supplied[ch] = false;
        }
    }

    private void KeepDigitsTogether()
    {
        if (Digits.All(Supplies)) return;
        foreach (char ch in Digits) _supplied[ch] = false;
    }

    private Glyph? Inked(char ch) =>
        SDL3.TTF.FontHasGlyph(_font, ch) && SdlCellGlyphRasterizer.Render(_font, ch) is { Ink.Height: > 0 } glyph ? glyph : null;

    // The ink alone, with its height above the baseline (an apostrophe is no comma), without the side bearing.
    private static string Shape(Glyph glyph)
    {
        SdlGlyphInk ink = glyph.Ink;
        var pixels = new byte[ink.Width * ink.Height];
        for (int y = 0; y < ink.Height; y++)
        {
            int row = (y + ink.Top + glyph.BaselineRow) * glyph.Width + ink.Left - glyph.OriginX;
            glyph.Alpha.AsSpan(row, ink.Width).CopyTo(pixels.AsSpan(y * ink.Width));
        }
        return $"{ink.Top}:{ink.Width}:{Convert.ToBase64String(pixels)}";
    }

    // ── Size and pitch ───────────────────────────────────────────────────────────────────────────────────────────

    private void Fit(int builtInCapRows)
    {
        char[] text = s_ascii.Where(c => char.IsAsciiLetterOrDigit(c) && _supplied[c]).ToArray();
        int capRows = _supplied['H'] && Inked('H') is { } cap ? cap.Ink.Height : ProbeSize * 7 / 10;
        float size = builtInCapRows > 0 ? (float)ProbeSize * builtInCapRows / capRows : _cellHeight * 0.75f;
        size = Math.Max(MinSize, MathF.Round(Math.Min(size, _cellHeight * 2) * 2f) / 2f);
        if (_crisp && IsFixedPitch && _probeAdvance == ProbeSize)
        {
            float whole = MathF.Floor(size / BitmapEm) * BitmapEm;
            if (whole >= size * LeastSnappedShare) size = whole;
        }

        // Letters and digits share one size that fits above and below the baseline; a taller sign is fitted alone.
        SDL3.TTF.SetFontSize(_font, size);
        while (size > MinSize && text.Any(ch => Inked(ch) is { } glyph && OverflowsVertically(glyph.Ink)))
        {
            size -= 0.5f;
            SDL3.TTF.SetFontSize(_font, size);
        }
        PointSize = size;

        if (IsFixedPitch && text.Length > 0)
        {
            // The whole face, so that its pitch and its pixel columns stay common.
            int width = Advance(text[0]);
            while (width > _cellWidth && _horizontalDpi > 1)
            {
                _horizontalDpi = Math.Clamp(_horizontalDpi * _cellWidth / width, 1, _horizontalDpi - 1);
                SDL3.TTF.SetFontSizeDPI(_font, size, _horizontalDpi, SdlFontCellPlacement.NativeDpi);
                width = Advance(text[0]);
            }
            _pen = SdlFontCellPlacement.CentredPen(_cellWidth, width);
        }
        SetHinting(_horizontalDpi, SdlFontCellPlacement.NativeDpi);
    }

    // Whole-pixel scaling: the declared grid, checked against the outlines; whatever fails keeps the continuous fit.
    private void PreparePixels(byte[] bytes)
    {
        int advance = Advance('0') > 0 ? Advance('0') : _probeAdvance;
        SdlPixelFit continuous(string? why) => SdlPixelFit.Continuous(Pixels.Scaling, Math.Min(advance, _cellWidth),
            Math.Min(SDL3.TTF.GetFontHeight(_font), _cellHeight), SDL3.TTF.GetFontAscent(_font), why);
        if (!Pixels.IsPixel) { PixelFit = continuous(null); return; }
        string? problem = Pixels.TrueTypeProblem;
        SdlTtfPixelFace? face = problem == null ? SdlTtfPixelFace.TryOpen(bytes, Pixels.GridWidth, Pixels.GridHeight, out problem) : null;
        if (face != null)
        {
            SdlPixelFit fit = SdlPixelFitting.Cell(Pixels.Scaling, face.Width, face.Height, face.Baseline, _cellWidth, _cellHeight, _baseline);
            if (fit.IsPixel)
            {
                (_pixelFace, PixelFit) = (face, fit);
                return;
            }
            problem = fit.Fallback;
            face.Dispose();
        }
        PixelFit = continuous(problem);
    }

    // Whole-pixel scaling: the native bitmap times whole factors, at the fitted place. Null when the face does not map
    // the character; a mapped blank glyph is a blank mask, as in a TVF (TV20-R1f).
    private byte[]? PixelMask(char ch, bool graphic)
    {
        if (_pixelFace!.Glyph(ch) is not { } glyph) return null;
        var mask = new byte[_cellWidth * _cellHeight];
        if (glyph.IsBlank) return mask;
        if (graphic) SdlPixelFitting.DrawGraphic(PixelFit, glyph, mask, _cellWidth, _cellHeight, CellGlyphRepertoire.IsShade(ch));
        else PixelFit.Scale.Draw(glyph, mask, _cellWidth, pixelBytes: 1, PixelFit.Left, PixelFit.Top);
        return mask;
    }

    private int Advance(char ch) =>
        SDL3.TTF.GetGlyphMetrics(_font, ch, out _, out _, out _, out _, out int advance) ? advance : 0;

    private bool OverflowsVertically(SdlGlyphInk ink) =>
        _baseline + ink.Top < 0 || _baseline + ink.Bottom > _cellHeight;

    // Hinting rounds the strokes of condensed outlines away, as in the UI text path.
    private void SetHinting(int horizontal, int vertical)
    {
        bool condensed = horizontal < SdlFontCellPlacement.NativeDpi || vertical < SdlFontCellPlacement.NativeDpi;
        SDL3.TTF.SetFontHinting(_font, condensed ? SDL3.TTF.HintingFlags.None
            : _crisp ? SDL3.TTF.HintingFlags.Mono : SDL3.TTF.HintingFlags.Normal);
    }

    private static int CapRows(byte[]? mask, int width)
    {
        if (mask == null) return 0;
        int first = -1, last = -1;
        for (int i = 0; i < mask.Length; i++)
        {
            if (mask[i] < CrispCoverage) continue;
            if (first < 0) first = i / width;
            last = i / width;
        }
        return first < 0 ? 0 : last - first + 1;
    }

    // ── One glyph ────────────────────────────────────────────────────────────────────────────────────────────────

    // Never wider or taller than the cell: what overflows is condensed on that axis only, so cap heights stay equal.
    private byte[]? Rasterize(char ch)
    {
        if (_pixelFace != null) return PixelMask(ch, graphic: false);
        // Between proportional letters that were condensed to the cell one column stays free.
        int widest = IsFixedPitch ? _cellWidth : _cellWidth - Math.Max(1, _cellWidth / 12);
        int horizontal = _horizontalDpi, vertical = SdlFontCellPlacement.NativeDpi;
        try
        {
            while (Draw(ch) is { Ink.Height: > 0 } glyph)
            {
                SdlGlyphInk ink = glyph.Ink;
                bool tooWide = ink.Width > widest && horizontal > 1;
                bool tooTall = OverflowsVertically(ink) && vertical > 1;
                if (!tooWide && !tooTall)
                {
                    int pen = IsFixedPitch ? _pen : (_cellWidth - ink.Width) / 2 - ink.Left;
                    pen = SdlFontCellPlacement.PlaceText(ink, _cellWidth, _cellHeight, _baseline, pen) ?? pen;
                    var mask = new byte[_cellWidth * _cellHeight];
                    glyph.CopyTo(mask, _cellWidth, _cellHeight, pen, _baseline);
                    return mask;
                }
                if (tooWide) horizontal = Math.Clamp(horizontal * widest / ink.Width, 1, horizontal - 1);
                if (tooTall)
                {
                    float above = ink.Top < 0 ? (float)_baseline / -ink.Top : 1f;
                    float below = ink.Bottom > 0 ? (float)(_cellHeight - _baseline) / ink.Bottom : 1f;
                    vertical = Math.Clamp((int)(vertical * Math.Min(above, below)), 1, vertical - 1);
                }
                SDL3.TTF.SetFontSizeDPI(_font, PointSize, horizontal, vertical);
                SetHinting(horizontal, vertical);
            }
            return null;
        }
        finally
        {
            if (horizontal != _horizontalDpi || vertical != SdlFontCellPlacement.NativeDpi)
            {
                SDL3.TTF.SetFontSizeDPI(_font, PointSize, _horizontalDpi, SdlFontCellPlacement.NativeDpi);
                SetHinting(_horizontalDpi, SdlFontCellPlacement.NativeDpi);
            }
        }
    }

    // ── One graphic ─────────────────────────────────────────────────────────────────────────────────────────────

    private const int GraphicOversampling = 8;   // rows of the probe per row of the cell
    private const float MostGraphicSize = 1024f;

    // The line box of the face (ascent to descent, by the glyph's advance) fitted to the whole cell by area
    // averaging, from a probe that is several times larger: the strokes that reach the box's edge reach the cell's.
    private byte[]? RasterizeGraphic(char ch)
    {
        if (_pixelFace != null) return PixelMask(ch, graphic: true);
        try
        {
            SDL3.TTF.SetFontSizeDPI(_font, ProbeSize, SdlFontCellPlacement.NativeDpi, SdlFontCellPlacement.NativeDpi);
            SDL3.TTF.SetFontHinting(_font, SDL3.TTF.HintingFlags.None);
            int probeLine = SDL3.TTF.GetFontAscent(_font) - SDL3.TTF.GetFontDescent(_font);
            if (probeLine <= 0) return null;
            float size = Math.Clamp((float)ProbeSize * _cellHeight * GraphicOversampling / probeLine, MinSize, MostGraphicSize);
            SDL3.TTF.SetFontSize(_font, size);
            int ascent = SDL3.TTF.GetFontAscent(_font), line = ascent - SDL3.TTF.GetFontDescent(_font);
            if (line <= 0 || SdlCellGlyphRasterizer.Render(_font, ch) is not { Ink.Height: > 0 } glyph) return null;
            int advance = glyph.Advance > 0 ? glyph.Advance : glyph.Width;
            var mask = new byte[_cellWidth * _cellHeight];
            bool inked = false;
            for (int cy = 0; cy < _cellHeight; cy++)
            {
                int y0 = cy * line / _cellHeight, y1 = Math.Max(y0 + 1, (cy + 1) * line / _cellHeight);
                for (int cx = 0; cx < _cellWidth; cx++)
                {
                    int x0 = cx * advance / _cellWidth, x1 = Math.Max(x0 + 1, (cx + 1) * advance / _cellWidth);
                    int sum = 0;
                    for (int y = y0; y < y1; y++)
                    {
                        int sy = y - ascent + glyph.BaselineRow;      // the line box's row in the glyph's surface
                        if ((uint)sy >= (uint)glyph.Height) continue;
                        for (int x = x0; x < x1; x++)
                        {
                            int sx = x - glyph.OriginX;
                            if ((uint)sx < (uint)glyph.Width) sum += glyph.Alpha[sy * glyph.Width + sx];
                        }
                    }
                    int alpha = sum / ((y1 - y0) * (x1 - x0));
                    mask[cy * _cellWidth + cx] = (byte)alpha;
                    inked |= alpha != 0;
                }
            }
            if (!inked) return null;
            return _crisp ? CrispGraphic(mask, _cellWidth, _cellHeight) : mask;
        }
        finally
        {
            SDL3.TTF.SetFontSizeDPI(_font, PointSize, _horizontalDpi, SdlFontCellPlacement.NativeDpi);
            SetHinting(_horizontalDpi, SdlFontCellPlacement.NativeDpi);
        }
    }

    private static readonly byte[] s_bayer = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];
    private const int EvenTone = 24;     // the most a neighbour of a pixel in an even tone differs from it

    // One-bit coverage of a fitted graphic. An even tone (a shade, whose pattern is finer than the cell's pixels) is
    // dithered to its coverage, so it stays a shade instead of turning solid or empty. Elsewhere a pixel at least half
    // covered is ink, and so is a ridge: a stroke one pixel thick that the fit splits between two rows (or columns)
    // covers each about half and would otherwise vanish or break at random, so a pixel of a quarter or more that is no
    // less covered than either neighbour across, and more than one, is kept. Null when nothing is left to show.
    internal static byte[]? CrispGraphic(byte[] smooth, int width, int height)
    {
        var crisp = new byte[smooth.Length];
        bool inked = false;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x, a = smooth[i];
                int up = y > 0 ? smooth[i - width] : a, down = y < height - 1 ? smooth[i + width] : a;
                int left = x > 0 ? smooth[i - 1] : a, right = x < width - 1 ? smooth[i + 1] : a;
                bool ink;
                if (a is >= EvenTone and < 256 - EvenTone && Math.Abs(up - a) <= EvenTone && Math.Abs(down - a) <= EvenTone
                    && Math.Abs(left - a) <= EvenTone && Math.Abs(right - a) <= EvenTone)
                    ink = a * 16 > s_bayer[(y & 3) * 4 + (x & 3)] * 256 + 128;
                else
                    ink = a >= CrispCoverage || (a >= CrispCoverage / 2
                        && ((a >= up && a >= down && (a > up || a > down)) || (a >= left && a >= right && (a > left || a > right))));
                if (ink) { crisp[i] = 255; inked = true; }
            }
        return inked ? crisp : null;
    }

    private Glyph? Draw(char ch)
    {
        Glyph? drawn = SdlCellGlyphRasterizer.Render(_font, ch);
        if (drawn is not { } glyph || !_crisp) return drawn;
        byte[] alpha = glyph.Alpha;
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
        for (int y = 0; y < glyph.Height; y++)
            for (int x = 0; x < glyph.Width; x++)
            {
                int i = y * glyph.Width + x;
                alpha[i] = alpha[i] >= CrispCoverage ? (byte)255 : (byte)0;
                if (alpha[i] == 0) continue;
                (x0, x1) = (Math.Min(x0, x), Math.Max(x1, x));
                (y0, y1) = (Math.Min(y0, y), Math.Max(y1, y));
            }
        SdlGlyphInk ink = x1 < 0 ? default : new SdlGlyphInk(x0 + glyph.OriginX, y0 - glyph.BaselineRow,
            x1 + 1 + glyph.OriginX, y1 + 1 - glyph.BaselineRow);
        return glyph with { Ink = ink };
    }

    public void Dispose()
    {
        SdlNativeCalls.Record("TTF_CloseFont");
        if (_font != IntPtr.Zero) SDL3.TTF.CloseFont(_font);
        _font = IntPtr.Zero;
        if (_bytes != IntPtr.Zero) Marshal.FreeHGlobal(_bytes); // after the font that reads it
        _bytes = IntPtr.Zero;
        _masks.Clear();
        _decided.Clear();
        _graphics.Clear();
        _pixelFace?.Dispose();
        _pixelFace = null;
    }
}
