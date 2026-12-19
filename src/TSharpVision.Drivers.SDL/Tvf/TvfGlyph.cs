namespace TSharpVision.Tvf;

/// <summary>
/// One immutable TVF bitmap: <see cref="Width"/> x <see cref="Height"/> pixels of one bit, stored as the file stores
/// them (top row first, bit 7 leftmost, unused bits zero).
/// </summary>
internal sealed class TvfGlyph : IEquatable<TvfGlyph>
{
    private readonly byte[] _rows;

    private TvfGlyph(int width, int height, byte[] rows)
    {
        Width = width;
        Height = height;
        _rows = rows;
    }

    public int Width { get; }

    public int Height { get; }

    public int RowBytes => StrideOf(Width);

    public ReadOnlySpan<byte> Rows => _rows;

    public bool IsBlank => !_rows.AsSpan().ContainsAnyExcept((byte)0);

    public static int StrideOf(int width) => (width + 7) / 8;

    public static TvfGlyph Blank(int width, int height) => new(width, height, new byte[StrideOf(width) * height]);

    /// <summary>The bitmap of stored rows, which are copied.</summary>
    /// <exception cref="ArgumentException">A wrong length, or ink beyond the width.</exception>
    public static TvfGlyph FromRows(int width, int height, ReadOnlySpan<byte> rows)
    {
        int stride = StrideOf(width);
        if (rows.Length != stride * height)
            throw new ArgumentException($"{width}x{height} pixels are {stride * height} bytes, not {rows.Length}.", nameof(rows));
        if (width % 8 != 0)
        {
            int unused = 0xFF >> (width % 8);
            for (int at = stride - 1; at < rows.Length; at += stride)
                if ((rows[at] & unused) != 0)
                    throw new ArgumentException($"Row {at / stride} has ink beyond {width} pixels.", nameof(rows));
        }
        return new TvfGlyph(width, height, rows.ToArray());
    }

    public static TvfGlyph Create(int width, int height, Func<int, int, bool> ink)
    {
        int stride = StrideOf(width);
        var rows = new byte[stride * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                if (ink(x, y)) rows[y * stride + x / 8] |= (byte)(0x80 >> (x % 8));
        return new TvfGlyph(width, height, rows);
    }

    /// <summary>Whether the pixel is ink. Outside the bitmap: false.</summary>
    public bool this[int x, int y] =>
        (uint)x < (uint)Width && (uint)y < (uint)Height && (_rows[y * RowBytes + x / 8] & (0x80 >> (x % 8))) != 0;

    public TvfGlyph With(int x, int y, bool ink)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height || this[x, y] == ink) return this;
        var rows = (byte[])_rows.Clone();
        rows[y * RowBytes + x / 8] ^= (byte)(0x80 >> (x % 8));
        return new TvfGlyph(Width, Height, rows);
    }

    /// <summary>Ink and paper exchanged over the whole cell.</summary>
    public TvfGlyph Inverted() => Create(Width, Height, (x, y) => !this[x, y]);

    /// <summary>The first and last row with ink, or null for a blank glyph.</summary>
    public (int Top, int Bottom)? InkRows()
    {
        int stride = RowBytes, top = -1, bottom = -1;
        for (int y = 0; y < Height; y++)
        {
            if (!_rows.AsSpan(y * stride, stride).ContainsAnyExcept((byte)0)) continue;
            if (top < 0) top = y;
            bottom = y;
        }
        return top < 0 ? null : (top, bottom);
    }

    public bool Equals(TvfGlyph? other) =>
        other != null && other.Width == Width && other.Height == Height && other.Rows.SequenceEqual(Rows);

    public override bool Equals(object? obj) => Equals(obj as TvfGlyph);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Width);
        hash.Add(Height);
        hash.AddBytes(_rows);
        return hash.ToHashCode();
    }
}
