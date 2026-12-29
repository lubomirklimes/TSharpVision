namespace TSharpVision.Tvf;

/// <summary>
/// An immutable bitmap of one bit per pixel. A set pixel is ink. The builder takes only glyphs of the font's size; elsewhere,
/// for example as a drawing area, a glyph may be larger than the 64 pixels of the format.
/// </summary>
public sealed class TvfGlyph : IEquatable<TvfGlyph>
{
    private readonly byte[] _rows;

    private TvfGlyph(int width, int height, byte[] rows)
    {
        Width = width;
        Height = height;
        _rows = rows;
    }

    /// <summary>The width in pixels.</summary>
    public int Width { get; }

    /// <summary>The height in pixels.</summary>
    public int Height { get; }

    /// <summary>The number of bytes of one row in <see cref="Rows"/>.</summary>
    public int RowBytes => GetRowBytes(Width);

    /// <summary>The pixels as a TVF file has them: the top row first, bit 7 of a byte leftmost, unused bits at the right end zero.</summary>
    public ReadOnlySpan<byte> Rows => _rows;

    /// <summary>Whether the glyph has no ink.</summary>
    public bool IsBlank => !_rows.AsSpan().ContainsAnyExcept((byte)0);

    /// <summary>Whether a pixel is ink. Outside the bitmap: false.</summary>
    public bool this[int x, int y] =>
        (uint)x < (uint)Width && (uint)y < (uint)Height && (_rows[y * RowBytes + x / 8] & (0x80 >> (x % 8))) != 0;

    /// <summary>The number of bytes that a row of this many pixels takes.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A negative width.</exception>
    public static int GetRowBytes(int width)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        return width / 8 + (width % 8 == 0 ? 0 : 1);
    }

    /// <summary>A glyph without ink.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A side below 1, or more pixels than an array can hold.</exception>
    public static TvfGlyph Blank(int width, int height) => new(width, height, new byte[SizeOf(width, height)]);

    /// <summary>A glyph from rows in the form of <see cref="Rows"/>, which are copied.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A side below 1.</exception>
    /// <exception cref="ArgumentException">A wrong number of bytes, or ink beyond the width.</exception>
    public static TvfGlyph FromRows(int width, int height, ReadOnlySpan<byte> rows)
    {
        int size = SizeOf(width, height), stride = GetRowBytes(width);
        if (rows.Length != size)
            throw new ArgumentException($"{width}x{height} pixels are {size} bytes, not {rows.Length}.", nameof(rows));
        if (width % 8 != 0)
        {
            int unused = 0xFF >> (width % 8);
            for (int at = stride - 1; at < rows.Length; at += stride)
                if ((rows[at] & unused) != 0)
                    throw new ArgumentException($"Row {at / stride} has ink beyond {width} pixels.", nameof(rows));
        }
        return new TvfGlyph(width, height, rows.ToArray());
    }

    /// <summary>A glyph from a function that says for x and y whether the pixel is ink.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A side below 1, or more pixels than an array can hold.</exception>
    public static TvfGlyph Create(int width, int height, Func<int, int, bool> ink)
    {
        ArgumentNullException.ThrowIfNull(ink);
        int stride = GetRowBytes(width);
        var rows = new byte[SizeOf(width, height)];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                if (ink(x, y)) rows[y * stride + x / 8] |= (byte)(0x80 >> (x % 8));
        return new TvfGlyph(width, height, rows);
    }

    /// <summary>The glyph with one pixel set or cleared; itself when that changes nothing or the pixel is outside.</summary>
    public TvfGlyph WithPixel(int x, int y, bool ink)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height || this[x, y] == ink) return this;
        var rows = (byte[])_rows.Clone();
        rows[y * RowBytes + x / 8] ^= (byte)(0x80 >> (x % 8));
        return new TvfGlyph(Width, Height, rows);
    }

    /// <summary>The glyph with ink and paper exchanged over the whole bitmap.</summary>
    public TvfGlyph Inverted() => Create(Width, Height, (x, y) => !this[x, y]);

    /// <summary>Whether both glyphs have the same size and the same pixels.</summary>
    public bool Equals(TvfGlyph? other) =>
        other != null && other.Width == Width && other.Height == Height && other.Rows.SequenceEqual(Rows);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as TvfGlyph);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Width);
        hash.Add(Height);
        hash.AddBytes(_rows);
        return hash.ToHashCode();
    }

    private static int SizeOf(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        long size = (long)GetRowBytes(width) * height;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(size, Array.MaxLength, nameof(height));
        return (int)size;
    }
}
