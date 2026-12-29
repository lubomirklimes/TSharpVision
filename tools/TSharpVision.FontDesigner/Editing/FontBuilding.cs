using System.Text;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Editing;

/// <summary>What the tool adds to the public TVF types: a font from its parts, one edit as a function, and bounded reading.</summary>
internal static class FontBuilding
{
    public static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <exception cref="TvfException">The parts do not make a font that the format allows.</exception>
    public static TvfFont Create(int width, int height, int baseline, TvfMetadata metadata, IEnumerable<KeyValuePair<int, TvfGlyph>> glyphs,
        IEnumerable<KeyValuePair<int, int>>? unicode = null, IEnumerable<TvfLegacyMap>? maps = null, int sourceWidth = 0, int sourceHeight = 0)
    {
        var builder = new TvfFontBuilder(width, height, baseline, metadata);
        builder.SetSourceSize(sourceWidth, sourceHeight);
        foreach ((int id, TvfGlyph glyph) in glyphs) builder.SetGlyph(id, glyph);
        foreach ((int scalar, int id) in unicode ?? []) builder.MapUnicode(scalar, id);
        foreach (TvfLegacyMap map in maps ?? []) builder.SetLegacyMap(map);
        return builder.Build();
    }

    /// <summary>The font with a change. The font itself stays, so undo is a list of fonts.</summary>
    /// <exception cref="TvfException">The format does not allow the change.</exception>
    public static TvfFont Edit(this TvfFont font, Action<TvfFontBuilder> change)
    {
        TvfFontBuilder builder = font.ToBuilder();
        change(builder);
        return builder.Build();
    }

    /// <summary>The map with an entry added or replaced.</summary>
    public static TvfLegacyMap With(this TvfLegacyMap map, int code, int glyphId) =>
        new(map.Name, map.InversePolicy, map.Entries.Where(e => e.Key != code).Append(KeyValuePair.Create(code, glyphId)));

    /// <summary>The first and last row with ink, or null for a blank glyph.</summary>
    public static (int Top, int Bottom)? InkRows(this TvfGlyph glyph)
    {
        ReadOnlySpan<byte> rows = glyph.Rows;
        int first = rows.IndexOfAnyExcept((byte)0);
        return first < 0 ? null : (first / glyph.RowBytes, rows.LastIndexOfAnyExcept((byte)0) / glyph.RowBytes);
    }

    /// <summary>Why a legacy map cannot have this name, or null.</summary>
    public static string? MapNameError(string name)
    {
        try
        {
            _ = new TvfLegacyMap(name);
            return null;
        }
        catch (TvfException ex) { return ex.Message; }
    }

    /// <summary>The bytes of a TVF file before they are parsed, never more than the format's largest.</summary>
    /// <exception cref="TvfException">Unreadable or too large.</exception>
    public static byte[] ReadBytes(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > TvfFormat.MaxFileBytes) throw new TvfException($"the file is larger than {TvfFormat.MaxFileBytes >> 20} MiB");
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new TvfException($"the file could not be read ({ex.Message})", ex);
        }
    }
}
