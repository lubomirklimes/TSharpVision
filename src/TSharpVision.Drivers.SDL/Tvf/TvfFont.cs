using System.Collections.Immutable;

namespace TSharpVision.Tvf;

/// <summary>What a legacy map does with codes 128-255.</summary>
internal enum TvfInversePolicy : byte
{
    None = 0,
    /// <summary>Code 128 + n is the glyph of code n with ink and paper exchanged.</summary>
    HighBitInverse = 1,
}

/// <summary>A named map from the bytes of a historical character set to glyph IDs, apart from Unicode.</summary>
internal sealed record TvfLegacyMap(string Name, TvfInversePolicy Policy, ImmutableSortedDictionary<int, int> Entries)
{
    public static TvfLegacyMap Empty(string name, TvfInversePolicy policy = TvfInversePolicy.None) =>
        new(name, policy, ImmutableSortedDictionary<int, int>.Empty);

    /// <summary>The glyph of a code and whether it is shown inverse. False: an empty slot.</summary>
    public bool TryResolve(int code, out int glyphId, out bool inverse)
    {
        inverse = Policy == TvfInversePolicy.HighBitInverse && code is >= 128 and <= 255;
        return Entries.TryGetValue(inverse ? code - 128 : code, out glyphId);
    }
}

internal sealed record TvfMetadata(string Family, string Description = "", string Source = "", string Attribution = "");

/// <summary>
/// An immutable TVF font. An edit is a new font that shares what it did not change, so undo is a list of fonts.
/// <see cref="TvfWriter"/> says whether a font can be saved; <see cref="TvfReader"/> only returns ones that can.
/// </summary>
internal sealed record TvfFont
{
    public required int Width { get; init; }

    public required int Height { get; init; }

    /// <summary>Rows above the baseline.</summary>
    public required int Baseline { get; init; }

    public required TvfMetadata Metadata { get; init; }

    /// <summary>The glyph width this was imported from; 0: unknown.</summary>
    public int SourceWidth { get; init; }

    public int SourceHeight { get; init; }

    public ImmutableSortedDictionary<int, TvfGlyph> Glyphs { get; init; } = ImmutableSortedDictionary<int, TvfGlyph>.Empty;

    /// <summary>Unicode scalar to glyph ID. Nothing else shows a glyph for text.</summary>
    public ImmutableSortedDictionary<int, int> Unicode { get; init; } = ImmutableSortedDictionary<int, int>.Empty;

    public ImmutableSortedDictionary<string, TvfLegacyMap> Maps { get; init; } =
        ImmutableSortedDictionary.Create<string, TvfLegacyMap>(StringComparer.Ordinal);

    /// <summary>The glyph of a character, or null when it is unmapped. A blank glyph is not null.</summary>
    public TvfGlyph? GlyphForScalar(int scalar) =>
        Unicode.TryGetValue(scalar, out int id) ? Glyphs.GetValueOrDefault(id) : null;

    /// <summary>The bitmap a legacy code shows, inverse where its map says so, or null for an empty slot.</summary>
    public TvfGlyph? GlyphForCode(TvfLegacyMap map, int code)
    {
        if (!map.TryResolve(code, out int id, out bool inverse) || !Glyphs.TryGetValue(id, out TvfGlyph? glyph)) return null;
        return inverse ? glyph.Inverted() : glyph;
    }
}
