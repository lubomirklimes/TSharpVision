using System.Buffers.Binary;
using System.Runtime.InteropServices;
using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Rendering.Fonts;

/// <summary>
/// The native bitmaps of a pixel font: a <c>.tvf</c> (<see cref="SdlTvfPixelGlyphs"/>) or a TrueType face with a
/// declared grid (<see cref="SdlTtfPixelFace"/>). Both are drawn by the same rule (<see cref="SdlTvfScale"/>,
/// <see cref="SdlPixelFitting"/>), so equal bitmaps give equal pixels whichever file they come from.
/// </summary>
internal interface ISdlPixelGlyphs
{
    /// <summary>Source pixels across a glyph box.</summary>
    int Width { get; }

    /// <summary>Source rows of a glyph box.</summary>
    int Height { get; }

    /// <summary>Source rows above the baseline.</summary>
    int Baseline { get; }

    /// <summary>Whether the font maps <paramref name="scalar"/> (a blank glyph is mapped).</summary>
    bool Maps(int scalar);

    /// <summary>The bitmap of a mapped character, or null.</summary>
    TvfGlyph? Glyph(int scalar);
}

/// <summary>A TVF as <see cref="ISdlPixelGlyphs"/>.</summary>
internal sealed class SdlTvfPixelGlyphs(TvfFont font) : ISdlPixelGlyphs
{
    public TvfFont Font { get; } = font;
    public int Width => Font.Width;
    public int Height => Font.Height;
    public int Baseline => Font.Baseline;
    public bool Maps(int scalar) => Font.Unicode.ContainsKey(scalar);
    public TvfGlyph? Glyph(int scalar) => Font.GetGlyph(scalar);
}

/// <summary>
/// A TrueType face drawn as the pixel font it was made from, at a grid the theme declares
/// (<c>typography.pixelGridWidth</c> x <c>pixelGridHeight</c>). Nothing is guessed from the file name, the family or
/// the pitch: the declaration is checked against the outlines and refused when they do not lie on it.
/// <para>
/// The face is rasterized once per character at exactly one device pixel per source pixel (size =
/// <c>unitsPerEm x W / advance</c> at 72 DPI, no hinting), so each source pixel is a whole pixel of coverage, and kept
/// as a one-bit bitmap like a TVF glyph. Checks when opened: one advance for the letters, digits and space; ascent plus
/// descent equal to the declared rows; and the printable ASCII glyphs inside the box with no partly covered pixel.
/// A glyph that later shows partial coverage is thresholded at one half and counted (<see cref="OffGridGlyphs"/>).
/// </para>
/// Not thread-safe: one rendering thread, like SDL_ttf. Holds one font handle and its native copy of the bytes.
/// </summary>
internal sealed class SdlTtfPixelFace : ISdlPixelGlyphs, IDisposable
{
    private const byte Half = 128, Faint = 16, Solid = 240;
    private IntPtr _font, _bytes;
    private readonly Dictionary<int, TvfGlyph?> _glyphs = new();

    /// <summary>The most glyphs kept; past it they are dropped and rasterised again on demand.</summary>
    internal const int MostGlyphs = 4096;

    /// <summary>Glyphs kept now. Tests.</summary>
    internal int GlyphCount => _glyphs.Count;

    private SdlTtfPixelFace(int width, int height) => (Width, Height) = (width, height);

    public int Width { get; }
    public int Height { get; }
    public int Baseline { get; private set; }

    /// <summary>The face's units per em (head table).</summary>
    public int UnitsPerEm { get; private set; }

    /// <summary>The common advance in font units.</summary>
    public int AdvanceUnits { get; private set; }

    /// <summary>The size in points at 72 DPI at which one source pixel is one device pixel.</summary>
    public float NativeSize { get; private set; }

    /// <summary>Glyphs drawn so far whose outline did not lie on the grid (thresholded). Diagnostics.</summary>
    public int OffGridGlyphs { get; private set; }

    /// <summary>
    /// Opens <paramref name="bytes"/> as a pixel face of <paramref name="width"/> x <paramref name="height"/>, or
    /// returns null with the reason it is none.
    /// </summary>
    public static SdlTtfPixelFace? TryOpen(byte[] bytes, int width, int height, out string? problem)
    {
        problem = null;
        if (width < 1 || height < 1) { problem = "no pixel grid is declared"; return null; }
        if (TrueTypeUnitsPerEm(bytes) is not int upm) { problem = "the file has no TrueType head table"; return null; }
        var face = new SdlTtfPixelFace(width, height) { UnitsPerEm = upm };
        try
        {
            problem = face.Open(bytes);
            if (problem == null) return face;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            problem = ex.Message;
        }
        catch
        {
            face.Dispose();   // never leak the native copy or the font on an unexpected failure
            throw;
        }
        face.Dispose();
        return null;
    }

    private string? Open(byte[] bytes)
    {
        if (bytes.Length == 0) return "the file is empty";
        _bytes = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, _bytes, bytes.Length);
        IntPtr stream = SDL3.SDL.IOFromConstMem(_bytes, (UIntPtr)bytes.Length);
        // closeio: the stream closes with the font, also when opening fails.
        SdlNativeCalls.Record("TTF_OpenFontIO");
        if (stream != IntPtr.Zero) _font = SDL3.TTF.OpenFontIO(stream, true, 12f);
        if (_font == IntPtr.Zero) return SDL3.SDL.GetError();
        SDL3.TTF.SetFontHinting(_font, SDL3.TTF.HintingFlags.None);

        // At unitsPerEm points and 72 DPI a font unit is a pixel, so an advance is exact in units.
        if (!SDL3.TTF.SetFontSizeDPI(_font, UnitsPerEm, 72, 72)) return SDL3.SDL.GetError();
        int advance = 0;
        foreach (char ch in "0HMWim ")
        {
            if (!SDL3.TTF.FontHasGlyph(_font, ch)) continue;
            if (!SDL3.TTF.GetGlyphMetrics(_font, ch, out _, out _, out _, out _, out int a) || a <= 0) return $"no advance for '{ch}'";
            if (advance == 0) advance = a;
            else if (a != advance) return "the face is not fixed pitch";
        }
        if (advance == 0) return "the face has none of 0, H, M, W, i, m";
        AdvanceUnits = advance;

        NativeSize = (float)UnitsPerEm * Width / advance;
        if (!SDL3.TTF.SetFontSizeDPI(_font, NativeSize, 72, 72)) return SDL3.SDL.GetError();
        int ascent = SDL3.TTF.GetFontAscent(_font), descent = -SDL3.TTF.GetFontDescent(_font);
        if (ascent + descent != Height)
            return $"the face's line ({ascent} rows above and {descent} below the baseline at the {Width}x{Height} grid) is not {Height} rows";
        if (ascent < 1) return "the face has no rows above the baseline";
        Baseline = ascent;

        for (char ch = '!'; ch <= '~'; ch++)
        {
            if (!SDL3.TTF.FontHasGlyph(_font, ch)) continue;
            int off = OffGridGlyphs;
            Glyph(ch);
            if (OffGridGlyphs != off) return $"'{ch}' does not lie on the declared {Width}x{Height} grid";
        }
        return null;
    }

    public bool Maps(int scalar) =>
        _font != IntPtr.Zero && scalar is >= 0 and <= 0xFFFF && !char.IsSurrogate((char)scalar) && SDL3.TTF.FontHasGlyph(_font, (uint)scalar);

    public TvfGlyph? Glyph(int scalar)
    {
        if (_glyphs.TryGetValue(scalar, out TvfGlyph? known)) return known;
        TvfGlyph? glyph = Maps(scalar) ? Rasterize((char)scalar) : null;
        // TV20-R1f: bounded like the cell masks; a glyph dropped here is rasterised again, identically, when asked for.
        if (_glyphs.Count >= MostGlyphs) _glyphs.Clear();
        _glyphs[scalar] = glyph;
        return glyph;
    }

    private TvfGlyph? Rasterize(char ch)
    {
        if (SdlCellGlyphRasterizer.Render(_font, ch) is not { } drawn) return TvfGlyph.Blank(Width, Height);
        var ink = new bool[Width * Height];
        bool offGrid = false;
        for (int sy = 0; sy < drawn.Height; sy++)
            for (int sx = 0; sx < drawn.Width; sx++)
            {
                byte a = drawn.Alpha[sy * drawn.Width + sx];
                if (a < Faint) continue;
                if (a < Solid) offGrid = true;
                int x = sx + drawn.OriginX, y = sy - drawn.BaselineRow + Baseline;
                if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) { offGrid = true; continue; }
                if (a >= Half) ink[y * Width + x] = true;
            }
        if (offGrid) OffGridGlyphs++;
        return TvfGlyph.Create(Width, Height, (x, y) => ink[y * Width + x]);
    }

    /// <summary>unitsPerEm of the first face of a TrueType or OpenType file (or collection), or null.</summary>
    internal static int? TrueTypeUnitsPerEm(ReadOnlySpan<byte> file)
    {
        if (file.Length < 12) return null;
        int start = 0;
        if (BinaryPrimitives.ReadUInt32BigEndian(file) == 0x74746366)          // 'ttcf': the first face
        {
            if (file.Length < 16) return null;
            long first = BinaryPrimitives.ReadUInt32BigEndian(file[12..]);
            if (first > file.Length - 12) return null;
            start = (int)first;
        }
        int tables = BinaryPrimitives.ReadUInt16BigEndian(file[(start + 4)..]);
        for (int i = 0; i < tables; i++)
        {
            int record = start + 12 + i * 16;
            if (record + 16 > file.Length) return null;
            if (BinaryPrimitives.ReadUInt32BigEndian(file[record..]) != 0x68656164) continue;  // 'head'
            long offset = BinaryPrimitives.ReadUInt32BigEndian(file[(record + 8)..]);
            if (offset + 20 > file.Length) return null;
            int upm = BinaryPrimitives.ReadUInt16BigEndian(file[((int)offset + 18)..]);
            return upm is >= 16 and <= 16384 ? upm : null;
        }
        return null;
    }

    public void Dispose()
    {
        SdlNativeCalls.Record("TTF_CloseFont");
        if (_font != IntPtr.Zero) SDL3.TTF.CloseFont(_font);
        _font = IntPtr.Zero;
        if (_bytes != IntPtr.Zero) Marshal.FreeHGlobal(_bytes); // after the font that reads it
        _bytes = IntPtr.Zero;
        _glyphs.Clear();
    }
}
