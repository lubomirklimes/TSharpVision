using System.Collections.Immutable;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Formats;

/// <summary>Which glyphs a container without glyph IDs (RAW, atlas) holds, in which order.</summary>
internal enum GlyphOrderKind
{
    /// <summary>Every glyph, by ascending glyph ID.</summary>
    GlyphIds,
    /// <summary>The codes of one legacy map, 0 to its last stored code.</summary>
    LegacyMap,
    /// <summary>Unicode scalars: a stated repertoire, or every mapped scalar ascending.</summary>
    Unicode,
}

/// <param name="Kind">The kind of order.</param>
/// <param name="MapName">The legacy map, for <see cref="GlyphOrderKind.LegacyMap"/>.</param>
/// <param name="Scalars">The repertoire, for <see cref="GlyphOrderKind.Unicode"/>; null: every mapped scalar.</param>
/// <param name="BlankMissing">A slot without a glyph is written as a blank glyph; otherwise it is an error.</param>
internal sealed record GlyphOrderSpec(GlyphOrderKind Kind, string? MapName = null, IReadOnlyList<int>? Scalars = null,
    bool BlankMissing = false)
{
    public static GlyphOrderSpec Ids { get; } = new(GlyphOrderKind.GlyphIds);

    /// <summary><c>glyphs</c>, <c>map:NAME</c> or <c>unicode</c>.</summary>
    public string Describe() => Kind switch
    {
        GlyphOrderKind.GlyphIds => "glyphs",
        GlyphOrderKind.LegacyMap => $"map:{MapName}",
        _ => "unicode",
    };

    /// <summary>The slots of a font: per slot its glyph ID, or null for a blank filler.</summary>
    /// <exception cref="ConversionRefusedException">An unknown map, or a missing glyph without <see cref="BlankMissing"/>.</exception>
    public GlyphSlots Resolve(TvfFont font)
    {
        var slots = new List<int?>();
        var missing = new List<string>();
        switch (Kind)
        {
            case GlyphOrderKind.GlyphIds:
                slots.AddRange(font.Glyphs.Keys.Select(id => (int?)id));
                break;
            case GlyphOrderKind.LegacyMap:
            {
                if (MapName == null || !font.LegacyMaps.TryGetValue(MapName, out TvfLegacyMap? map))
                    throw new ConversionRefusedException($"The font has no legacy map '{MapName}'. "
                        + (font.LegacyMaps.Count == 0 ? "It has none." : $"It has {string.Join(", ", font.LegacyMaps.Keys)}."));
                int last = map.Entries.Count == 0 ? -1 : map.Entries.Keys.Max();
                for (int code = 0; code <= last; code++)
                {
                    if (map.Entries.TryGetValue(code, out int id)) slots.Add(id);
                    else
                    {
                        slots.Add(null);
                        missing.Add($"code {code:X2}");
                    }
                }
                break;
            }
            default:
            {
                IEnumerable<int> scalars = Scalars ?? font.Unicode.Keys;
                foreach (int scalar in scalars)
                {
                    if (font.Unicode.TryGetValue(scalar, out int id)) slots.Add(id);
                    else
                    {
                        slots.Add(null);
                        missing.Add($"U+{scalar:X4}");
                    }
                }
                break;
            }
        }
        if (slots.Count == 0) throw new ConversionRefusedException($"The order {Describe()} selects no glyph.");
        if (missing.Count > 0 && !BlankMissing)
            throw new ConversionRefusedException(
                $"The order {Describe()} has {missing.Count} slots without a glyph ({string.Join(", ", missing.Take(8))}"
                + $"{(missing.Count > 8 ? ", ..." : "")}). Use --missing blank to write blank glyphs there.");
        return new GlyphSlots([.. slots], missing.Count);
    }
}

/// <param name="Ids">Per slot, its glyph ID or null for a blank filler.</param>
/// <param name="Filled">How many slots are blank fillers.</param>
internal sealed record GlyphSlots(ImmutableArray<int?> Ids, int Filled)
{
    public int Count => Ids.Length;

    /// <summary>The glyph of a slot: the font's, or blank for a filler.</summary>
    public TvfGlyph Glyph(TvfFont font, int slot) =>
        Ids[slot] is int id ? font.Glyphs[id] : TvfGlyph.Blank(font.Width, font.Height);

    /// <summary>Glyphs of the font in no slot.</summary>
    public IReadOnlyList<int> Omitted(TvfFont font)
    {
        var used = new HashSet<int>(Ids.Where(i => i != null).Select(i => i!.Value));
        return [.. font.Glyphs.Keys.Where(id => !used.Contains(id))];
    }

    /// <summary>Whether slot n holds glyph n for every slot, with no filler: the glyph IDs survive positionally.</summary>
    public bool IsIdentity => Filled == 0 && Ids.Select((id, slot) => id == slot).All(same => same);

    /// <summary>The usual report items of a container without glyph IDs, when no metadata sidecar goes with it.</summary>
    public void Report(TvfFont font, ConversionReport report, GlyphOrderSpec order, bool sidecar)
    {
        report.Exact("bitmaps", $"{Count} glyph bitmaps of {font.Width}x{font.Height}, in {order.Describe()} order.");
        if (Filled > 0) report.Transformed("blank-fillers", $"{Filled} slots without a glyph are written as blank glyphs.");
        IReadOnlyList<int> omitted = Omitted(font);
        if (omitted.Count > 0)
            report.Lost("omitted-glyphs", $"{omitted.Count} glyphs are in no slot of the order {order.Describe()} and are not written "
                + $"(IDs {string.Join(", ", omitted.Take(10))}{(omitted.Count > 10 ? ", ..." : "")}).");
        int duplicates = Ids.Where(i => i != null).GroupBy(i => i).Count(g => g.Count() > 1);
        if (duplicates > 0) report.Transformed("duplicated-glyphs", $"{duplicates} glyphs fill more than one slot and are written once per slot.");
        if (sidecar)
        {
            report.Exact("metadata-sidecar", "Glyph IDs, baseline, Unicode, legacy maps and font metadata are in the metadata sidecar.");
            return;
        }
        if (!IsIdentity) report.Lost("glyph-ids", "Glyph IDs are not stored; slots are numbered from 0.");
        report.Unsupported("baseline", $"The baseline ({font.Baseline}) is not stored; give it again when importing.");
        if (font.Unicode.Count > 0) report.Unsupported("unicode", $"{font.Unicode.Count} Unicode entries are not stored (use --metadata).");
        if (font.LegacyMaps.Count > 0) report.Unsupported("legacy-maps", $"{font.LegacyMaps.Count} legacy maps are not stored (use --metadata).");
        report.Unsupported("font-metadata", "Family, description, source and attribution are not stored (use --metadata).");
    }
}
