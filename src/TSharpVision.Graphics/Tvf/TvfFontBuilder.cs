using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Text;

namespace TSharpVision.Tvf;

/// <summary>
/// Makes a <see cref="TvfFont"/>, new or from an existing one (<see cref="TvfFont.ToBuilder"/>). Each call checks the rules
/// of the format at once and changes nothing when it throws. Add a glyph before the characters that show it.
/// </summary>
public sealed class TvfFontBuilder
{
    private readonly ImmutableSortedDictionary<int, TvfGlyph>.Builder _glyphs;
    private readonly ImmutableSortedDictionary<int, int>.Builder _unicode;
    private readonly ImmutableSortedDictionary<string, TvfLegacyMap>.Builder _maps;
    private int _baseline, _sourceWidth, _sourceHeight;
    private int? _lastId; // -1 without glyphs, null when it has to be looked up
    private TvfMetadata _metadata;

    /// <summary>Starts a font without glyphs.</summary>
    /// <param name="width">The width of every glyph, 1-64 pixels.</param>
    /// <param name="height">The height of every glyph, 1-64 pixels.</param>
    /// <param name="baseline">The number of rows above the baseline, from 1 to <paramref name="height"/>.</param>
    /// <param name="metadata">The texts of the font, at least its family name.</param>
    /// <exception cref="TvfException">A value that the format does not allow.</exception>
    public TvfFontBuilder(int width, int height, int baseline, TvfMetadata metadata)
    {
        if (TvfFormat.CellError(width, height, baseline) is { } error) throw new TvfException(error);
        Width = width;
        Height = height;
        _baseline = baseline;
        _metadata = Checked(metadata);
        _glyphs = ImmutableSortedDictionary.CreateBuilder<int, TvfGlyph>();
        _unicode = ImmutableSortedDictionary.CreateBuilder<int, int>();
        _maps = ImmutableSortedDictionary.CreateBuilder<string, TvfLegacyMap>(StringComparer.Ordinal);
        _lastId = -1;
    }

    internal TvfFontBuilder(TvfFont font)
    {
        Width = font.Width;
        Height = font.Height;
        _baseline = font.Baseline;
        _metadata = font.Metadata;
        _sourceWidth = font.SourceWidth;
        _sourceHeight = font.SourceHeight;
        _glyphs = font.GlyphTable.ToBuilder();
        _unicode = font.UnicodeTable.ToBuilder();
        _maps = font.LegacyMapTable.ToBuilder();
    }

    /// <summary>The width of every glyph in pixels.</summary>
    public int Width { get; }

    /// <summary>The height of every glyph in pixels.</summary>
    public int Height { get; }

    /// <summary>The number of rows above the baseline, from 1 to <see cref="Height"/>.</summary>
    /// <exception cref="TvfException">A value outside that range.</exception>
    public int Baseline
    {
        get => _baseline;
        set => _baseline = TvfFormat.CellError(Width, Height, value) is { } error ? throw new TvfException(error) : value;
    }

    /// <summary>The texts of the font.</summary>
    /// <exception cref="TvfException">Texts that the format does not allow, see <see cref="TvfMetadata.Validate"/>.</exception>
    public TvfMetadata Metadata
    {
        get => _metadata;
        set => _metadata = Checked(value);
    }

    /// <summary>The glyphs so far, by their ID.</summary>
    public IReadOnlyDictionary<int, TvfGlyph> Glyphs => field ??= new ReadOnlyDictionary<int, TvfGlyph>(_glyphs);

    /// <summary>The Unicode map so far, from scalar value to glyph ID.</summary>
    public IReadOnlyDictionary<int, int> Unicode => field ??= new ReadOnlyDictionary<int, int>(_unicode);

    /// <summary>The legacy maps so far, by name.</summary>
    public IReadOnlyDictionary<string, TvfLegacyMap> LegacyMaps => field ??= new ReadOnlyDictionary<string, TvfLegacyMap>(_maps);

    /// <summary>The glyph width of the font that this one is imported from, see <see cref="SetSourceSize"/>. 0: unknown.</summary>
    public int SourceWidth => _sourceWidth;

    /// <summary>The glyph height of the font that this one is imported from, see <see cref="SetSourceSize"/>. 0: unknown.</summary>
    public int SourceHeight => _sourceHeight;

    /// <summary>Records the glyph size of the font that this one is imported from. 0: unknown.</summary>
    /// <exception cref="TvfException">A value outside 0-65535.</exception>
    public void SetSourceSize(int width, int height)
    {
        if (width is < 0 or > ushort.MaxValue || height is < 0 or > ushort.MaxValue) throw new TvfException("the source size is out of range");
        (_sourceWidth, _sourceHeight) = (width, height);
    }

    /// <summary>Adds a glyph under the ID after the largest one, the first under 0.</summary>
    /// <returns>The ID.</returns>
    /// <exception cref="TvfException">A glyph of another size, or no more room.</exception>
    public int AddGlyph(TvfGlyph glyph)
    {
        int id = LastId() + 1;
        if (id > TvfFormat.MaxGlyphId) throw new TvfException("no glyph ID after the largest one is free");
        SetGlyph(id, glyph);
        return id;
    }

    /// <summary>Adds a glyph under an ID, or replaces the one that is there. Characters that show the ID stay.</summary>
    /// <exception cref="TvfException">An ID outside 0-16777215, a glyph of another size, or no more room.</exception>
    public void SetGlyph(int id, TvfGlyph glyph)
    {
        ArgumentNullException.ThrowIfNull(glyph);
        if (id is < 0 or > TvfFormat.MaxGlyphId) throw new TvfException($"glyph ID {id} is out of range");
        if (glyph.Width != Width || glyph.Height != Height) throw new TvfException($"glyph {id} is not {Width}x{Height}");
        if (_glyphs.Count >= TvfFormat.MaxGlyphs && !_glyphs.ContainsKey(id))
            throw new TvfException($"a font has at most {TvfFormat.MaxGlyphs} glyphs");
        _glyphs[id] = glyph;
        if (_lastId < id) _lastId = id;
    }

    /// <summary>Removes a glyph and every entry of the maps that names it. The other IDs stay.</summary>
    /// <returns>False when there is no such glyph.</returns>
    public bool RemoveGlyph(int id)
    {
        if (!_glyphs.Remove(id)) return false;
        if (id == _lastId) _lastId = null;
        _unicode.RemoveRange(_unicode.Where(e => e.Value == id).Select(e => e.Key).ToArray());
        foreach (TvfLegacyMap map in _maps.Values.Where(m => m.Entries.Values.Contains(id)).ToArray())
            _maps[map.Name] = new TvfLegacyMap(map.Name, map.InversePolicy, map.Entries.Where(e => e.Value != id));
        return true;
    }

    /// <summary>
    /// Makes a character show a glyph, instead of the one it showed before. Several characters may show one glyph. A blank
    /// glyph makes the character blank; a character that is not mapped is missing.
    /// </summary>
    /// <param name="scalar">A Unicode scalar value, such as <c>'A'</c> or <c>rune.Value</c>.</param>
    /// <param name="glyphId">The ID of a glyph that the font has.</param>
    /// <exception cref="TvfException">No Unicode scalar value, no such glyph, or no more room.</exception>
    public void MapUnicode(int scalar, int glyphId)
    {
        if (!Rune.IsValid(scalar)) throw new TvfException($"0x{scalar:X} is not a Unicode scalar");
        if (!_glyphs.ContainsKey(glyphId)) throw new TvfException($"U+{scalar:X4} names glyph {glyphId}, which does not exist");
        if (_unicode.Count >= TvfFormat.MaxUnicodeEntries && !_unicode.ContainsKey(scalar))
            throw new TvfException("there are too many Unicode entries");
        _unicode[scalar] = glyphId;
    }

    /// <summary>Makes a character missing again. False when it was not mapped.</summary>
    public bool UnmapUnicode(int scalar) => _unicode.Remove(scalar);

    /// <summary>Adds a legacy map, or replaces the one of the same name.</summary>
    /// <exception cref="TvfException">An entry names a glyph that does not exist, or there are 16 maps already.</exception>
    public void SetLegacyMap(TvfLegacyMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        foreach ((int code, int id) in map.Entries)
            if (!_glyphs.ContainsKey(id))
                throw new TvfException($"map '{map.Name}' code 0x{code:X2} names glyph {id}, which does not exist");
        if (_maps.Count >= TvfFormat.MaxLegacyMaps && !_maps.ContainsKey(map.Name))
            throw new TvfException($"a font has at most {TvfFormat.MaxLegacyMaps} legacy maps");
        _maps[map.Name] = map;
    }

    /// <summary>Removes a legacy map. False when there is none of this name.</summary>
    public bool RemoveLegacyMap(string name) => _maps.Remove(name);

    /// <summary>The font as it is now. The builder can go on; the font does not change with it.</summary>
    /// <exception cref="TvfException">The font has no glyph, or its file would be larger than the format allows.</exception>
    public TvfFont Build()
    {
        if (_glyphs.Count == 0) throw new TvfException($"a glyph count of 0 is outside 1-{TvfFormat.MaxGlyphs}");
        var font = new TvfFont(Width, Height, _baseline, _metadata, _sourceWidth, _sourceHeight,
            _glyphs.ToImmutable(), _unicode.ToImmutable(), _maps.ToImmutable());
        long size = TvfWriter.SizeOf(font);
        if (size > TvfFormat.MaxFileBytes) throw new TvfException($"the font would be {size} bytes; the limit is {TvfFormat.MaxFileBytes}");
        return font;
    }

    private int LastId() => _lastId ??= _glyphs.Count == 0 ? -1 : _glyphs.Keys.Last();

    private static TvfMetadata Checked(TvfMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        return metadata.Validate() is { } error ? throw new TvfException(error) : metadata;
    }
}
