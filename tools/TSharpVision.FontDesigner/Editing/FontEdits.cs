using System.Globalization;
using System.Text;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Editing;

/// <summary>An edit that was refused, with the reason. The font is unchanged.</summary>
internal sealed class FontEditException(string message) : Exception(message);

/// <summary>Every change of a font: a pure function from a font to a font. One that changes nothing returns its input.</summary>
internal static class FontEdits
{
    public static TvfFont New(int width, int height, int baseline, int count, string family)
    {
        if (width is < 1 or > TvfFormat.MaxSide || height is < 1 or > TvfFormat.MaxSide)
            throw new FontEditException($"Width and height must be 1-{TvfFormat.MaxSide}.");
        if (baseline < 1 || baseline > height) throw new FontEditException($"The baseline must be 1-{height}.");
        if (count is < 1 or > TvfFormat.MaxGlyphs) throw new FontEditException($"The glyph count must be 1-{TvfFormat.MaxGlyphs}.");
        TvfGlyph blank = TvfGlyph.Blank(width, height);
        var font = new TvfFont { Width = width, Height = height, Baseline = baseline, Metadata = new TvfMetadata(family) };
        return Checked(font with { Glyphs = font.Glyphs.SetItems(Enumerable.Range(0, count).Select(id => KeyValuePair.Create(id, blank))) });
    }

    /// <summary>The setup a new font may ask for: U+0020-007E on glyphs 0-94, in that order.</summary>
    public static TvfFont MapPrintableAscii(TvfFont font)
    {
        const int first = 0x20, count = 95;
        for (int id = 0; id < count; id++)
            if (!font.Glyphs.ContainsKey(id)) throw new FontEditException($"Mapping printable ASCII needs {count} glyphs or more.");
        return font with
        {
            Unicode = font.Unicode.SetItems(Enumerable.Range(0, count).Select(id => KeyValuePair.Create(first + id, id))),
        };
    }

    // ── Glyphs ───────────────────────────────────────────────────────────────

    public static TvfFont SetGlyph(TvfFont font, int id, TvfGlyph glyph)
    {
        TvfGlyph old = Glyph(font, id);
        if (glyph.Width != font.Width || glyph.Height != font.Height)
            throw new FontEditException($"The glyph is not {font.Width}x{font.Height}.");
        return old.Equals(glyph) ? font : font with { Glyphs = font.Glyphs.SetItem(id, glyph) };
    }

    public static TvfFont SetPixel(TvfFont font, int id, int x, int y, bool ink) => SetGlyph(font, id, Glyph(font, id).With(x, y, ink));

    public static TvfFont Clear(TvfFont font, int id) => SetGlyph(font, id, TvfGlyph.Blank(font.Width, font.Height));

    public static TvfFont Invert(TvfFont font, int id) => SetGlyph(font, id, Glyph(font, id).Inverted());

    /// <summary>A glyph under a new ID, after the last.</summary>
    public static (TvfFont Font, int Id) Add(TvfFont font, TvfGlyph glyph)
    {
        int id = font.Glyphs.IsEmpty ? 0 : font.Glyphs.Keys.Last() + 1;
        if (id > TvfFormat.MaxGlyphId || font.Glyphs.Count >= TvfFormat.MaxGlyphs)
            throw new FontEditException("The font is full.");
        return (font with { Glyphs = font.Glyphs.Add(id, glyph) }, id);
    }

    public static (TvfFont Font, int Id) Duplicate(TvfFont font, int id) => Add(font, Glyph(font, id));

    /// <summary>Removes a glyph with the entries that name it. The other IDs stay.</summary>
    public static TvfFont Delete(TvfFont font, int id)
    {
        Glyph(font, id);
        if (font.Glyphs.Count == 1) throw new FontEditException("A font has at least one glyph.");
        TvfFont next = font with
        {
            Glyphs = font.Glyphs.Remove(id),
            Unicode = font.Unicode.RemoveRange(font.Unicode.Where(e => e.Value == id).Select(e => e.Key).ToArray()),
        };
        foreach ((string name, TvfLegacyMap map) in font.Maps)
        {
            int[] codes = map.Entries.Where(e => e.Value == id).Select(e => e.Key).ToArray();
            if (codes.Length > 0) next = next with { Maps = next.Maps.SetItem(name, map with { Entries = map.Entries.RemoveRange(codes) }) };
        }
        return next;
    }

    /// <summary>A bitmap moved into another cell: centered across, on the baseline, with every pixel kept.</summary>
    public static TvfGlyph Fit(TvfGlyph glyph, int baseline, int width, int height, int targetBaseline)
    {
        return TryFit(glyph, baseline, width, height, targetBaseline)
            ?? throw new FontEditException($"The ink does not fit {width}x{height} at baseline {targetBaseline}. Nothing is cropped or scaled.");
    }

    /// <summary><see cref="Fit"/>, or null where that would crop ink.</summary>
    public static TvfGlyph? TryFit(TvfGlyph glyph, int baseline, int width, int height, int targetBaseline)
    {
        if (glyph.Width == width && glyph.Height == height && baseline == targetBaseline) return glyph;
        (int dx, int dy) = Placement(glyph.Width, baseline, width, targetBaseline);
        for (int y = 0; y < glyph.Height; y++)
            for (int x = 0; x < glyph.Width; x++)
                if (glyph[x, y] && ((uint)(x + dx) >= (uint)width || (uint)(y + dy) >= (uint)height))
                    return null;
        return TvfGlyph.Create(width, height, (x, y) => glyph[x - dx, y - dy]);
    }

    /// <summary>Where the top left pixel of a cell lands in another: centered across, on the baseline.</summary>
    public static (int X, int Y) Placement(int width, int baseline, int targetWidth, int targetBaseline) =>
        ((int)Math.Floor((targetWidth - width) / 2.0), targetBaseline - baseline);

    public static TvfFont Resize(TvfFont font, int width, int height, int baseline)
    {
        if (width is < 1 or > TvfFormat.MaxSide || height is < 1 or > TvfFormat.MaxSide)
            throw new FontEditException($"Width and height must be 1-{TvfFormat.MaxSide}.");
        if (baseline < 1 || baseline > height) throw new FontEditException($"The baseline must be 1-{height}.");
        if (width == font.Width && height == font.Height)
        {
            // The same cell: only the line that text stands on moves, not the pixels.
            return baseline == font.Baseline ? font : font with { Baseline = baseline };
        }
        var glyphs = font.Glyphs.ToBuilder();
        foreach ((int id, TvfGlyph glyph) in font.Glyphs) glyphs[id] = Fit(glyph, font.Baseline, width, height, baseline);
        return Checked(font with { Width = width, Height = height, Baseline = baseline, Glyphs = glyphs.ToImmutable() });
    }

    public static TvfFont SetMetadata(TvfFont font, TvfMetadata metadata) =>
        metadata == font.Metadata ? font : Checked(font with { Metadata = metadata });

    // ── Maps ─────────────────────────────────────────────────────────────────

    public static TvfFont MapScalar(TvfFont font, int scalar, int id)
    {
        Glyph(font, id);
        if (!TvfFormat.IsScalar(scalar)) throw new FontEditException($"0x{scalar:X} is not a Unicode scalar.");
        if (font.Unicode.TryGetValue(scalar, out int old) && old == id) return font;
        if (!font.Unicode.ContainsKey(scalar) && font.Unicode.Count >= TvfFormat.MaxUnicodeEntries)
            throw new FontEditException("The Unicode map is full.");
        return font with { Unicode = font.Unicode.SetItem(scalar, id) };
    }

    public static TvfFont UnmapScalar(TvfFont font, int scalar) =>
        font.Unicode.ContainsKey(scalar) ? font with { Unicode = font.Unicode.Remove(scalar) } : font;

    public static TvfFont MapCode(TvfFont font, string name, int code, int id)
    {
        Glyph(font, id);
        TvfLegacyMap map = Map(font, name);
        int limit = map.Policy == TvfInversePolicy.HighBitInverse ? 128 : 256;
        if (code < 0 || code >= limit)
            throw new FontEditException(limit == 128
                ? $"Map '{name}' derives codes 80-FF by inversion. Map the code without bit 7."
                : "A code is 00-FF.");
        if (map.Entries.TryGetValue(code, out int old) && old == id) return font;
        return font with { Maps = font.Maps.SetItem(name, map with { Entries = map.Entries.SetItem(code, id) }) };
    }

    public static TvfFont UnmapCode(TvfFont font, string name, int code)
    {
        TvfLegacyMap map = Map(font, name);
        return map.Entries.ContainsKey(code)
            ? font with { Maps = font.Maps.SetItem(name, map with { Entries = map.Entries.Remove(code) }) }
            : font;
    }

    public static TvfFont AddMap(TvfFont font, string name)
    {
        if (TvfFormat.MapNameError(name) is { } error) throw new FontEditException(Sentence(error));
        if (font.Maps.ContainsKey(name)) throw new FontEditException($"Map '{name}' already exists.");
        if (font.Maps.Count >= TvfFormat.MaxMaps) throw new FontEditException($"A font has at most {TvfFormat.MaxMaps} maps.");
        return font with { Maps = font.Maps.Add(name, TvfLegacyMap.Empty(name)) };
    }

    public static TvfFont RemoveMap(TvfFont font, string name)
    {
        Map(font, name);
        return font with { Maps = font.Maps.Remove(name) };
    }

    public static TvfFont ToggleInverse(TvfFont font, string name)
    {
        TvfLegacyMap map = Map(font, name);
        bool on = map.Policy == TvfInversePolicy.None;
        if (on && map.Entries.Keys.Any(code => code >= 128))
            throw new FontEditException($"Map '{name}' has entries at 80-FF. Remove them before those codes are derived by inversion.");
        TvfLegacyMap next = map with { Policy = on ? TvfInversePolicy.HighBitInverse : TvfInversePolicy.None };
        return font with { Maps = font.Maps.SetItem(name, next) };
    }

    // ── From another font ────────────────────────────────────────────────────

    /// <summary>
    /// A glyph of another font under a new ID, optionally with those of its Unicode mappings that are free here. An
    /// existing glyph and an existing mapping are never replaced. The source's family is added to the metadata.
    /// </summary>
    public static (TvfFont Font, int Id, int Mapped, int Skipped) CopyFrom(TvfFont font, TvfFont from, int fromId, bool withUnicode)
    {
        TvfGlyph glyph = Fit(Glyph(from, fromId), from.Baseline, font.Width, font.Height, font.Baseline);
        (TvfFont next, int id) = Add(font, glyph);
        int mapped = 0, skipped = 0;
        if (withUnicode)
        {
            foreach ((int scalar, int target) in from.Unicode)
            {
                if (target != fromId) continue;
                if (next.Unicode.ContainsKey(scalar))
                {
                    skipped++;
                    continue;
                }
                next = MapScalar(next, scalar, id);
                mapped++;
            }
        }
        return (NoteSource(next, from), id, mapped, skipped);
    }

    /// <summary>The font with a line in its source that names the family glyphs came from.</summary>
    public static TvfFont NoteSource(TvfFont font, TvfFont from)
    {
        string note = $"Includes glyphs from {from.Metadata.Family}.";
        string source = font.Metadata.Source;
        if (source.Split('\n').Contains(note)) return font;
        string joined = source.Length == 0 ? note : $"{source}\n{note}";
        return TvfFormat.StringError(2, joined) == null ? font with { Metadata = font.Metadata with { Source = joined } } : font;
    }

    // ── Values as typed ──────────────────────────────────────────────────────

    /// <summary>A character, or its code point as <c>U+010D</c> or <c>0x10D</c>.</summary>
    public static int ParseScalar(string text)
    {
        if (text.StartsWith("U+", StringComparison.OrdinalIgnoreCase) || text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (text.Length > 2
                && int.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int value)
                && TvfFormat.IsScalar(value))
                return value;
        }
        else if (text.Length > 0 && Rune.TryGetRuneAt(text, 0, out Rune rune) && rune.Utf16SequenceLength == text.Length)
        {
            return rune.Value;
        }
        throw new FontEditException("Enter one character, or a code point such as U+010D.");
    }

    /// <summary>One hexadecimal byte: <c>41</c>, <c>$41</c> or <c>0x41</c>.</summary>
    public static int ParseCode(string text)
    {
        string hex = text.Trim();
        if (hex.StartsWith('$')) hex = hex[1..];
        else if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) hex = hex[2..];
        if (hex.Length is 1 or 2 && int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int code))
            return code;
        throw new FontEditException($"'{text.Trim()}' is not a hexadecimal byte 00-FF.");
    }

    public static int[] ParseCodes(string text) =>
        [.. text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(ParseCode)];

    private static TvfGlyph Glyph(TvfFont font, int id) =>
        font.Glyphs.GetValueOrDefault(id) ?? throw new FontEditException($"Glyph {id} does not exist.");

    private static TvfLegacyMap Map(TvfFont font, string name) =>
        font.Maps.GetValueOrDefault(name) ?? throw new FontEditException("Choose or create a legacy map first.");

    private static TvfFont Checked(TvfFont font) =>
        TvfWriter.Validate(font) is { } error ? throw new FontEditException(Sentence(error)) : font;

    private static string Sentence(string text) => $"{char.ToUpperInvariant(text[0])}{text[1..]}.";
}
