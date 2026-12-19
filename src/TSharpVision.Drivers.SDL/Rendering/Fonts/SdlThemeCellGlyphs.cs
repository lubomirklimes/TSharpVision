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
/// A cmap entry does not make a glyph usable: retro fonts store pictures at the code points of text. Outside printable
/// ASCII the built-in source draws, byte for byte, box drawing and generated CP437 included. Inside it:
/// <list type="bullet">
/// <item>A <em>standard</em> face (all of ASCII distinct, a blank U+00A0) supplies all of it, and the Latin letters
/// U+00C0-017F that it has.</item>
/// <item>Another fixed-pitch face is a computer font of its own character set: it leaves <see cref="Repurposed"/> to
/// the built-in font.</item>
/// <item>Another proportional face is a display face: it supplies letters and digits. Its signs are often logos, or
/// too fine to tell apart in a cell (a comma becomes a period).</item>
/// <item>Of characters that look the same, as designed or in this cell, one keeps the glyph: a letter, else the lower
/// code point. When one digit comes from the built-in font all do, so that a number never mixes two faces.</item>
/// </list>
/// </para>
/// Not thread-safe: one rendering thread, like SDL_ttf. It holds no file open.
/// </summary>
internal sealed class SdlThemeCellGlyphs : IGpuGlyphSource, IDisposable
{
    /// <summary>The ASCII positions at which computer character sets keep signs of their own (ATASCII: pictures).</summary>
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
    private readonly Dictionary<char, byte[]?> _masks = new();
    private IntPtr _font, _bytes;
    private int _horizontalDpi = SdlFontCellPlacement.NativeDpi;
    private int _pen, _probeAdvance;

    /// <param name="bytes">The font file's content. It is copied.</param>
    /// <param name="builtIn">What draws every character that the face does not supply.</param>
    /// <param name="cell">The built-in cell font's rasterizer: cell, baseline and cap height.</param>
    /// <param name="rendering">The theme's text rendering: crisp is one-bit coverage.</param>
    /// <exception cref="InvalidOperationException">The bytes do not open as a font, or have no usable glyph.</exception>
    public SdlThemeCellGlyphs(byte[] bytes, IGpuGlyphSource builtIn, SdlCellGlyphRasterizer cell, StyledTextRendering rendering)
    {
        _builtIn = builtIn;
        _cellWidth = cell.CellWidth;
        _cellHeight = cell.CellHeight;
        _baseline = cell.TextBaseline;
        _crisp = rendering == StyledTextRendering.Crisp;
        try
        {
            Open(bytes);
            Classify();
            Fit(CapRows(cell.Rasterize('H'), cell.CellWidth));
            DropLookAlikes();
            KeepDigitsTogether();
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

    /// <summary>The whole face's horizontal scale in DPI (72 = as designed). Diagnostics.</summary>
    public int HorizontalDpi => _horizontalDpi;

    /// <summary>True when this face, not the built-in font, draws <paramref name="ch"/>.</summary>
    public bool Supplies(char ch) => ch < _supplied.Length && _supplied[ch];

    public GpuGlyphKey CreateKey(char ch, GlyphPhase phase) => _builtIn.CreateKey(ch, phase);

    public GlyphPhase PhaseForCell(int column, int row, int cellWidth, int cellHeight) =>
        _builtIn.PhaseForCell(column, row, cellWidth, cellHeight);

    public byte[]? GetAlpha(GpuGlyphKey key)
    {
        char ch = key.Character;
        if (_font == IntPtr.Zero || !Supplies(ch)) return _builtIn.GetAlpha(key);
        if (!_masks.TryGetValue(ch, out byte[]? mask)) _masks[ch] = mask = Rasterize(ch);
        return mask ?? _builtIn.GetAlpha(key);
    }

    private void Open(byte[] bytes)
    {
        if (bytes.Length == 0) throw new InvalidOperationException("the file is empty");
        _bytes = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, _bytes, bytes.Length);
        IntPtr stream = SDL3.SDL.IOFromConstMem(_bytes, (UIntPtr)bytes.Length);
        // closeio: the stream closes with the font, also when opening fails. No fallback font is ever attached.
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
        if (_font != IntPtr.Zero) SDL3.TTF.CloseFont(_font);
        _font = IntPtr.Zero;
        if (_bytes != IntPtr.Zero) Marshal.FreeHGlobal(_bytes); // after the font that reads it
        _bytes = IntPtr.Zero;
        _masks.Clear();
    }
}
