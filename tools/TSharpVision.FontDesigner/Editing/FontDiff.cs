using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Editing;

/// <summary>How one key differs between two fonts.</summary>
internal enum DiffState
{
    /// <summary>Same bitmap, and the same glyph ID.</summary>
    Same,
    /// <summary>Same bitmap under another glyph ID: only the numbering differs.</summary>
    SameBitmapOtherId,
    /// <summary>Both fonts have the key, with other bitmaps.</summary>
    Changed,
    /// <summary>Only the second font has the key.</summary>
    Added,
    /// <summary>Only the first font has the key.</summary>
    Removed,
}

/// <param name="Key">The scalar, the code or the glyph ID.</param>
/// <param name="State">The difference.</param>
/// <param name="FirstId">The first font's glyph, or null.</param>
/// <param name="SecondId">The second font's glyph, or null.</param>
internal sealed record DiffEntry(int Key, DiffState State, int? FirstId, int? SecondId);

/// <param name="Name">The map.</param>
/// <param name="InFirst">The first font has it.</param>
/// <param name="InSecond">The second font has it.</param>
/// <param name="FirstPolicy">Its inverse policy in the first font, or null.</param>
/// <param name="SecondPolicy">Its inverse policy in the second font, or null.</param>
/// <param name="Entries">Every stored or derived code that either font shows, by the bitmap it shows.</param>
internal sealed record MapDiff(string Name, bool InFirst, bool InSecond, TvfInversePolicy? FirstPolicy, TvfInversePolicy? SecondPolicy,
    IReadOnlyList<DiffEntry> Entries);

/// <summary>
/// Two fonts compared by what their mappings say. The primary correspondence is the Unicode scalar; a legacy code is
/// compared only with the same code of the same-named map; a glyph ID is compared only in its own, informational,
/// section. A bitmap is never matched by appearance across keys.
/// </summary>
internal sealed record FontDiff(
    TvfFont First, TvfFont Second, IReadOnlyList<DiffEntry> Unicode, IReadOnlyList<MapDiff> Maps, IReadOnlyList<DiffEntry> ById,
    IReadOnlyList<int> FirstUnmapped, IReadOnlyList<int> SecondUnmapped)
{
    public bool SameMetrics => First.Width == Second.Width && First.Height == Second.Height && First.Baseline == Second.Baseline
        && First.SourceWidth == Second.SourceWidth && First.SourceHeight == Second.SourceHeight;

    public bool SameMetadata => First.Metadata == Second.Metadata;

    /// <summary>Equal in every compared respect: metrics, metadata, Unicode, legacy maps and glyph IDs.</summary>
    public bool Identical => SameMetrics && SameMetadata
        && Unicode.All(e => e.State == DiffState.Same)
        && Maps.All(m => m.InFirst && m.InSecond && m.FirstPolicy == m.SecondPolicy && m.Entries.All(e => e.State == DiffState.Same))
        && ById.All(e => e.State == DiffState.Same);

    public static int Count(IEnumerable<DiffEntry> entries, DiffState state) => entries.Count(e => e.State == state);

    /// <remarks>
    /// Where the cells differ, a bitmap of the first font is aligned into the second's cell as a merge aligns it
    /// (centered across, on the baseline, never cropped or scaled) before it is compared; one that would lose ink differs.
    /// </remarks>
    public static FontDiff Compare(TvfFont first, TvfFont second)
    {
        Func<TvfGlyph, TvfGlyph?> align = glyph => FontEdits.TryFit(glyph, first.Baseline, second.Width, second.Height, second.Baseline);
        var unicode = new List<DiffEntry>();
        foreach (int scalar in new SortedSet<int>(first.Unicode.Keys.Concat(second.Unicode.Keys)))
        {
            int? a = first.Unicode.TryGetValue(scalar, out int ida) ? ida : null;
            int? b = second.Unicode.TryGetValue(scalar, out int idb) ? idb : null;
            unicode.Add(Entry(align, scalar, a, b, a is { } x ? first.Glyphs[x] : null, b is { } y ? second.Glyphs[y] : null));
        }

        var maps = new List<MapDiff>();
        foreach (string name in new SortedSet<string>(first.LegacyMaps.Keys.Concat(second.LegacyMaps.Keys), StringComparer.Ordinal))
        {
            TvfLegacyMap? a = first.LegacyMaps.GetValueOrDefault(name), b = second.LegacyMaps.GetValueOrDefault(name);
            var entries = new List<DiffEntry>();
            for (int code = 0; code < 256; code++)
            {
                (int? ida, TvfGlyph? ga) = Shown(first, a, code);
                (int? idb, TvfGlyph? gb) = Shown(second, b, code);
                if (ga == null && gb == null) continue;
                entries.Add(Entry(align, code, ida, idb, ga, gb));
            }
            maps.Add(new MapDiff(name, a != null, b != null, a?.InversePolicy, b?.InversePolicy, entries));
        }

        var byId = new List<DiffEntry>();
        foreach (int id in new SortedSet<int>(first.Glyphs.Keys.Concat(second.Glyphs.Keys)))
        {
            TvfGlyph? a = first.Glyphs.GetValueOrDefault(id), b = second.Glyphs.GetValueOrDefault(id);
            byId.Add(Entry(align, id, a != null ? id : null, b != null ? id : null, a, b));
        }

        return new FontDiff(first, second, unicode, maps, byId, Unmapped(first), Unmapped(second));

        static int[] Unmapped(TvfFont font)
        {
            HashSet<int> named = [.. font.Unicode.Values];
            return [.. font.Glyphs.Keys.Where(id => !named.Contains(id))];
        }
    }

    private static (int?, TvfGlyph?) Shown(TvfFont font, TvfLegacyMap? map, int code)
    {
        if (map == null || !map.TryResolve(code, out int id, out _)) return (null, null);
        return (id, font.GetLegacyGlyph(map.Name, code));
    }

    private static DiffEntry Entry(Func<TvfGlyph, TvfGlyph?> align, int key, int? a, int? b, TvfGlyph? ga, TvfGlyph? gb)
    {
        DiffState state = ga == null ? DiffState.Added
            : gb == null ? DiffState.Removed
            : !gb.Equals(align(ga)) ? DiffState.Changed
            : a == b ? DiffState.Same
            : DiffState.SameBitmapOtherId;
        return new DiffEntry(key, state, ga == null ? null : a, gb == null ? null : b);
    }

    public static string StateName(DiffState state) => state switch
    {
        DiffState.Same => "same",
        DiffState.SameBitmapOtherId => "same-bitmap-other-id",
        DiffState.Changed => "changed",
        DiffState.Added => "added",
        _ => "removed",
    };
}
