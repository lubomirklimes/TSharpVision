using System.Collections.Immutable;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Import;

/// <summary>A file that the chosen profile cannot import, with the reason.</summary>
internal sealed class FontImportException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>How the bytes of an import are laid out.</summary>
internal enum ImportLayout
{
    /// <summary>One glyph after the other, each row padded to a byte.</summary>
    Rows,
    /// <summary>A GEM form: each scanline holds that row of every glyph, with no padding between glyphs.</summary>
    GemForm,
    /// <summary>An outline font, converted to bitmaps.</summary>
    Outline,
}

/// <summary>The measures of a bitmap import.</summary>
internal sealed record ImportShape(int Width, int Height, int Count, int Baseline);

/// <summary>Which bit of a byte is its leftmost pixel.</summary>
internal enum BitOrder
{
    /// <summary>Bit 7, as TVF stores it.</summary>
    MostSignificantFirst,
    /// <summary>Bit 0.</summary>
    LeastSignificantFirst,
}

/// <summary>Imports raw bitmap files byte for byte. No importer creates a Unicode mapping.</summary>
internal static class BitmapImport
{
    /// <summary>The map of positions whose meaning is not known.</summary>
    public const string RawMap = "raw";

    /// <exception cref="FontImportException">The bytes do not fit the profile.</exception>
    public static TvfFont Import(ImportProfile profile, ReadOnlySpan<byte> bytes, ImportShape shape, string sourceName,
        CancellationToken cancel = default)
    {
        if (profile.Layout == ImportLayout.Outline) throw new ArgumentException("An outline font is rasterized.", nameof(profile));
        CheckShape(shape);
        (int width, int height, int count, _) = shape;
        List<TvfGlyph> glyphs = profile.Layout == ImportLayout.GemForm
            ? FromForm(bytes, width, height, count, cancel)
            : FromRows(bytes, width, height, count, cancel);
        return Build(glyphs, shape, profile.MapName, profile.Policy, sourceName,
            $"Imported from {Printable(sourceName)} with profile {profile.Id}");
    }

    /// <summary>The glyphs that fit <paramref name="length"/> bytes after <paramref name="offset"/>.</summary>
    public static int CountThatFits(ImportLayout layout, int width, int height, int length, int offset)
    {
        if (width < 1 || height < 1 || offset < 0 || offset >= length) return 0;
        long room = length - offset;
        long count = layout == ImportLayout.GemForm
            ? room / height * 8 / width
            : room / ((long)TvfGlyph.StrideOf(width) * height);
        return (int)Math.Min(count, TvfFormat.MaxGlyphs);
    }

    /// <summary>
    /// A bitmap of any layout, as the wizard describes it. Glyph by glyph may be followed by bytes that are not read;
    /// a scanline layout has to end with the file, or its stride would be a guess.
    /// </summary>
    /// <returns>The font, whose positions are the map <c>raw</c>, and the bytes after its last glyph.</returns>
    /// <exception cref="FontImportException">The bytes do not fit the settings.</exception>
    public static (TvfFont Font, long Tail) ImportRaw(ReadOnlySpan<byte> bytes, ImportShape shape, ImportLayout layout,
        int offset, BitOrder order, string sourceName, CancellationToken cancel = default)
    {
        if (layout == ImportLayout.Outline) throw new ArgumentException("An outline font is rasterized.", nameof(layout));
        if (offset < 0 || offset >= bytes.Length)
            throw new FontImportException($"The offset must be 0-{Math.Max(0, bytes.Length - 1)}.");
        CheckShape(shape with { Count = shape.Count == 0 ? 1 : shape.Count });
        if (shape.Count == 0) shape = shape with { Count = CountThatFits(layout, shape.Width, shape.Height, bytes.Length, offset) };
        if (shape.Count == 0) throw new FontImportException($"Not one glyph of {shape.Width}x{shape.Height} fits after offset {offset}.");

        ReadOnlySpan<byte> data = bytes[offset..];
        long tail = 0;
        if (layout == ImportLayout.Rows)
        {
            long wanted = (long)TvfGlyph.StrideOf(shape.Width) * shape.Height * shape.Count;
            if (wanted > data.Length)
                throw new FontImportException(
                    $"{shape.Count} glyphs of {shape.Width}x{shape.Height} need {wanted} bytes; after offset {offset} there are {data.Length}. "
                    + "Enter 0 glyphs to take all that fit.");
            tail = data.Length - wanted;
            data = data[..(int)wanted];
        }
        if (order == BitOrder.LeastSignificantFirst)
        {
            byte[] turned = data.ToArray();
            for (int i = 0; i < turned.Length; i++) turned[i] = Reversed(turned[i]);
            data = turned;
        }
        List<TvfGlyph> glyphs = layout == ImportLayout.GemForm
            ? FromForm(data, shape.Width, shape.Height, shape.Count, cancel)
            : FromRows(data, shape.Width, shape.Height, shape.Count, cancel);
        string how = $"{shape.Width}x{shape.Height}, {shape.Count} glyphs, "
            + $"{(layout == ImportLayout.GemForm ? "scanline" : "glyph")} layout, offset {offset}, "
            + $"bit {(order == BitOrder.LeastSignificantFirst ? 0 : 7)} left";
        TvfFont font = Build(glyphs, shape, RawMap, TvfInversePolicy.None, sourceName, $"Imported from {Printable(sourceName)} as {how}");
        return (font, tail);

        static byte Reversed(int value)
        {
            value = ((value & 0xF0) >> 4) | ((value & 0x0F) << 4);
            value = ((value & 0xCC) >> 2) | ((value & 0x33) << 2);
            return (byte)(((value & 0xAA) >> 1) | ((value & 0x55) << 1));
        }
    }

    private static void CheckShape(ImportShape shape)
    {
        (int width, int height, int count, int baseline) = shape;
        if (width is < 1 or > TvfFormat.MaxSide || height is < 1 or > TvfFormat.MaxSide)
            throw new FontImportException($"Width and height must be 1-{TvfFormat.MaxSide}.");
        if (baseline < 1 || baseline > height) throw new FontImportException($"The baseline must be 1-{height}.");
        if (count is < 1 or > TvfFormat.MaxGlyphs) throw new FontImportException($"The glyph count must be 1-{TvfFormat.MaxGlyphs}.");
    }

    private static TvfFont Build(List<TvfGlyph> glyphs, ImportShape shape, string mapName, TvfInversePolicy policy,
        string sourceName, string source)
    {
        (int width, int height, _, int baseline) = shape;
        var byId = ImmutableSortedDictionary.CreateBuilder<int, TvfGlyph>();
        var entries = ImmutableSortedDictionary.CreateBuilder<int, int>();
        int mapped = policy == TvfInversePolicy.HighBitInverse ? 128 : 256;
        for (int i = 0; i < glyphs.Count; i++)
        {
            byId.Add(i, glyphs[i]);
            if (i < mapped) entries.Add(i, i);
        }
        var font = new TvfFont
        {
            Width = width, Height = height, Baseline = baseline, SourceWidth = width, SourceHeight = height,
            Metadata = new TvfMetadata(FamilyFrom(sourceName), Source: source),
            Glyphs = byId.ToImmutable(),
        };
        return font with
        {
            Maps = font.Maps.Add(mapName, new TvfLegacyMap(mapName, policy, entries.ToImmutable())),
        };
    }

    /// <summary>A family name from a file name.</summary>
    public static string FamilyFrom(string sourceName)
    {
        string name = Printable(Path.GetFileNameWithoutExtension(sourceName)).Trim();
        if (name.Length > 60) name = name[..(char.IsHighSurrogate(name[59]) ? 59 : 60)];
        return name.Length == 0 ? "Imported font" : name;
    }

    internal static string Printable(string text) => new([.. text.Where(c => !char.IsControl(c))]);

    private static List<TvfGlyph> FromRows(ReadOnlySpan<byte> bytes, int width, int height, int count,
        CancellationToken cancel)
    {
        int each = TvfGlyph.StrideOf(width) * height;
        long wanted = (long)each * count;
        if (bytes.Length != wanted)
            throw new FontImportException($"{count} glyphs of {width}x{height} are exactly {wanted} bytes; this file has {bytes.Length}.");
        var glyphs = new List<TvfGlyph>(count);
        for (int i = 0; i < count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            try { glyphs.Add(TvfGlyph.FromRows(width, height, bytes.Slice(i * each, each))); }
            catch (ArgumentException ex)
            {
                throw new FontImportException(
                    $"Glyph {i} has ink beyond {width} pixels. The width or the profile is wrong; nothing was cut off.", ex);
            }
        }
        return glyphs;
    }

    private static List<TvfGlyph> FromForm(ReadOnlySpan<byte> bytes, int width, int height, int count,
        CancellationToken cancel)
    {
        long bits = (long)width * count;
        long line = (bits + 7) / 8, wordLine = (bits + 15) / 16 * 2; // GEM pads a scanline to a word
        if (bytes.Length != line * height && bytes.Length != wordLine * height)
            throw new FontImportException(
                $"A form of {count} glyphs of {width}x{height} is {wordLine * height} bytes; this file has {bytes.Length}. "
                + "A proportional font needs another importer.");
        byte[] form = bytes.ToArray();
        int stride = form.Length / height;
        for (int y = 0; y < height; y++)
            for (long x = bits; x < stride * 8L; x++)
                if ((form[y * stride + (int)(x / 8)] & (0x80 >> (int)(x % 8))) != 0)
                    throw new FontImportException($"Scanline {y} has ink after the last glyph. The measures are wrong; nothing was cut off.");

        var glyphs = new List<TvfGlyph>(count);
        for (int i = 0; i < count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            int left = i * width;
            glyphs.Add(TvfGlyph.Create(width, height,
                (x, y) => (form[y * stride + (left + x) / 8] & (0x80 >> ((left + x) % 8))) != 0));
        }
        return glyphs;
    }
}
