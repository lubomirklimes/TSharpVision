using System.Globalization;
using System.Text;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Editing;

/// <summary>What makes a glyph of one font the counterpart of a glyph of another. The user chooses it.</summary>
internal enum CompareMode
{
    /// <summary>Both fonts map the same scalar.</summary>
    Unicode,
    /// <summary>The same code in two named maps. A code is not Unicode.</summary>
    LegacyCode,
    /// <summary>The same ID. That says nothing about the characters.</summary>
    GlyphId,
}

internal enum CompareState
{
    Same,
    Different,
    SourceOnly,
    TargetOnly,
    /// <summary>A glyph that has no key in this mode.</summary>
    Unmapped,
    /// <summary>The aliases of the source glyph do not lead to one identical glyph in the target.</summary>
    Ambiguous,
}

/// <summary>The mode and, for legacy codes, the two maps.</summary>
internal sealed record CompareScope(CompareMode Mode, string? SourceMap = null, string? TargetMap = null)
{
    public static CompareScope ByUnicode { get; } = new(CompareMode.Unicode);

    public static CompareScope ById { get; } = new(CompareMode.GlyphId);
}

/// <summary>A glyph as one key shows it.</summary>
/// <param name="Id">The glyph.</param>
/// <param name="Glyph">Its bitmap as shown, so inverted where the map says so.</param>
/// <param name="Inverse">Shown through an inverse slot.</param>
internal sealed record ShownGlyph(int Id, TvfGlyph Glyph, bool Inverse = false);

/// <summary>One line of a comparison.</summary>
/// <param name="Key">The scalar, code or ID; for an unmapped glyph, its ID.</param>
/// <param name="State">The result.</param>
/// <param name="Source">The source's glyph, or null.</param>
/// <param name="Target">The target's glyph, or null.</param>
/// <param name="Note">What to know before acting on it, or empty.</param>
/// <param name="Alias">The identical target glyph that another name of the source glyph already shows.</param>
internal sealed record CompareRow(int Key, CompareState State, ShownGlyph? Source, ShownGlyph? Target, string Note, int? Alias = null);

/// <summary>
/// Compares two fonts by what they declare: mappings and numbers, never by what a picture looks like. It changes
/// neither.
/// </summary>
internal sealed class FontComparison
{
    private readonly ILookup<int, int> _sourceKeys;
    private readonly ILookup<int, int> _sourceScalars, _targetScalars;
    private readonly Dictionary<(int Id, bool Inverse), int[]> _counterparts = [];
    private readonly HashSet<int> _aliasedSources = [];

    public FontComparison(TvfFont source, TvfFont target, CompareScope scope)
    {
        Source = source;
        Target = target;
        Scope = scope;
        SourceMap = scope.SourceMap is { } from ? source.LegacyMaps.GetValueOrDefault(from) : null;
        TargetMap = scope.TargetMap is { } to ? target.LegacyMaps.GetValueOrDefault(to) : null;
        _sourceScalars = source.Unicode.ToLookup(entry => entry.Value, entry => entry.Key);
        _targetScalars = target.Unicode.ToLookup(entry => entry.Value, entry => entry.Key);
        _sourceKeys = scope.Mode switch
        {
            CompareMode.Unicode => _sourceScalars,
            CompareMode.LegacyCode => (SourceMap?.Entries ?? new TvfLegacyMap("raw").Entries).ToLookup(e => e.Value, e => e.Key),
            _ => source.Glyphs.Keys.ToLookup(id => id),
        };
        foreach (IGrouping<int, int> keys in _sourceKeys)
            if (keys.Skip(1).Any())
                _aliasedSources.Add(keys.Key);
        Rows = Build();
    }

    public TvfFont Source { get; }

    public TvfFont Target { get; }

    public CompareScope Scope { get; }

    public TvfLegacyMap? SourceMap { get; }

    public TvfLegacyMap? TargetMap { get; }

    public IReadOnlyList<CompareRow> Rows { get; }

    public bool SameCell => Source.Width == Target.Width && Source.Height == Target.Height && Source.Baseline == Target.Baseline;

    public string SourceCell => Cell(Source);

    public string TargetCell => Cell(Target);

    /// <summary>What the mode does not prove, or empty.</summary>
    public string Warning => Scope.Mode switch
    {
        CompareMode.LegacyCode when Scope.SourceMap == null => "The source has no legacy map. Compare by Unicode or by glyph ID.",
        CompareMode.LegacyCode when TargetMap != null && TargetMap.Name != SourceMap?.Name =>
            "Differently named maps: one code may mean different characters in each.",
        CompareMode.LegacyCode when TargetMap != null && TargetMap.InversePolicy != SourceMap?.InversePolicy =>
            "The two maps define codes 80-FF differently.",
        CompareMode.LegacyCode => "A code is a position in a named map. It is not a Unicode character.",
        CompareMode.GlyphId => "Warning: equal glyph IDs do not imply equal characters.",
        _ when Source.Unicode.Count == 0 || Target.Unicode.Count == 0 => "A font without Unicode mappings has nothing to compare in this mode.",
        _ => "Only characters that a font maps explicitly are compared.",
    };

    public int Count(CompareState state) => Rows.Count(row => row.State == state);

    /// <summary>The source's bitmap moved into the target's cell, or null where ink would be cropped.</summary>
    public TvfGlyph? Aligned(TvfGlyph glyph) =>
        FontEdits.TryFit(glyph, Source.Baseline, Target.Width, Target.Height, Target.Baseline);

    /// <summary>
    /// The target glyphs that the keys of this mode give for a source glyph: never more than those keys say.
    /// </summary>
    public int[] Counterparts(int sourceId, bool inverse = false)
    {
        if (inverse) return [];
        if (_counterparts.TryGetValue((sourceId, inverse), out int[]? known)) return known;
        var found = new SortedSet<int>();
        foreach (int key in _sourceKeys[sourceId])
            if (ShownIn(Target, TargetMap, key) is { Inverse: false } shown)
                found.Add(shown.Id);
        return _counterparts[(sourceId, inverse)] = [.. found];
    }

    /// <summary>A key as text, in this mode.</summary>
    public string KeyText(CompareRow row)
    {
        if (row.State == CompareState.Unmapped) return $"{(row.Source != null ? "src" : "tgt")} 0x{row.Key:X2}";
        return Scope.Mode switch
        {
            CompareMode.Unicode => DescribeScalar(row.Key),
            CompareMode.LegacyCode => $"code {row.Key:X2}",
            _ => $"ID 0x{row.Key:X2}",
        };
    }

    public static string StateText(CompareState state) => state switch
    {
        CompareState.Same => "Same",
        CompareState.Different => "Different",
        CompareState.SourceOnly => "Only in source",
        CompareState.TargetOnly => "Only in target",
        CompareState.Unmapped => "Unmapped",
        _ => "Ambiguous",
    };

    /// <summary>A glyph ID as the editor writes it: decimal, and hexadecimal as the grid labels it.</summary>
    public static string DescribeId(int id) => $"{id} (0x{id:X2})";

    /// <summary>A code point, with its character where that can be shown by itself.</summary>
    public static string DescribeScalar(int scalar)
    {
        var rune = new Rune(scalar);
        UnicodeCategory category = Rune.GetUnicodeCategory(rune);
        bool shown = category is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.NonSpacingMark
            or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned);
        return shown ? $"U+{scalar:X4} {rune}" : $"U+{scalar:X4}";
    }

    /// <summary>The characters a source glyph is mapped to.</summary>
    public IEnumerable<int> SourceScalars(int id) => _sourceScalars[id];

    public IEnumerable<int> TargetScalars(int id) => _targetScalars[id];

    private static string Cell(TvfFont font) => $"{font.Width}x{font.Height}, baseline {font.Baseline}";

    private ShownGlyph? ShownIn(TvfFont font, TvfLegacyMap? map, int key)
    {
        int id;
        bool inverse = false;
        switch (Scope.Mode)
        {
            case CompareMode.Unicode:
                if (!font.Unicode.TryGetValue(key, out id)) return null;
                break;
            case CompareMode.LegacyCode:
                if (map == null || !map.TryResolve(key, out id, out inverse)) return null;
                break;
            default:
                id = key;
                break;
        }
        if (!font.Glyphs.TryGetValue(id, out TvfGlyph? glyph)) return null;
        return new ShownGlyph(id, inverse ? glyph.Inverted() : glyph, inverse);
    }

    private List<CompareRow> Build()
    {
        IEnumerable<int> keys = Scope.Mode switch
        {
            CompareMode.Unicode => new SortedSet<int>(Source.Unicode.Keys.Concat(Target.Unicode.Keys)),
            CompareMode.LegacyCode => Enumerable.Range(0, 256),
            _ => new SortedSet<int>(Source.Glyphs.Keys.Concat(Target.Glyphs.Keys)),
        };
        var rows = new List<CompareRow>();
        foreach (int key in keys)
        {
            ShownGlyph? from = ShownIn(Source, SourceMap, key), to = ShownIn(Target, TargetMap, key);
            if (from == null && to == null) continue;
            rows.Add(Row(key, from, to));
        }
        if (Scope.Mode == CompareMode.GlyphId) return rows;

        AddUnmapped(Source, SourceMap, isSource: true);
        AddUnmapped(Target, TargetMap, isSource: false);
        return rows;

        void AddUnmapped(TvfFont font, TvfLegacyMap? map, bool isSource)
        {
            HashSet<int> named = Scope.Mode == CompareMode.Unicode ? [.. font.Unicode.Values] : [.. map?.Entries.Values ?? []];
            foreach ((int id, TvfGlyph glyph) in font.Glyphs)
            {
                if (named.Contains(id)) continue;
                var shown = new ShownGlyph(id, glyph);
                rows.Add(new CompareRow(id, CompareState.Unmapped, isSource ? shown : null, isSource ? null : shown,
                    "No key in this mode. Its identity is not guessed; Copy Glyph adds only the bitmap."));
            }
        }
    }

    private CompareRow Row(int key, ShownGlyph? from, ShownGlyph? to)
    {
        if (from == null) return new CompareRow(key, CompareState.TargetOnly, null, to, "");
        TvfGlyph? aligned = Aligned(from.Glyph);
        string size = SameCell ? ""
            : aligned == null ? "Cells differ: ink would be cropped."
            : "Cells differ: aligned on the baseline, lossless.";

        if (to == null)
        {
            CompareState state = CompareState.SourceOnly;
            int? alias = null;
            string note = size;
            // Other names of the same source glyph. By ID a glyph has one.
            if (Scope.Mode != CompareMode.GlyphId && !from.Inverse && _aliasedSources.Contains(from.Id))
            {
                int[] known = Counterparts(from.Id);
                if (known.Length == 1 && aligned != null && Target.Glyphs[known[0]].Equals(aligned))
                {
                    alias = known[0];
                    note = Join($"An alias: target glyph {DescribeId(known[0])} is identical.", size);
                }
                else if (known.Length > 0)
                {
                    state = CompareState.Ambiguous;
                    note = Join($"Its aliases show target glyph {string.Join(", ", known.Take(3).Select(DescribeId))}. Choose.", size);
                }
            }
            return new CompareRow(key, state, from, null, note, alias);
        }

        bool same = aligned != null && aligned.Equals(to.Glyph);
        string about = size;
        if (Scope.Mode == CompareMode.GlyphId)
        {
            int[] sourceNames = [.. _sourceScalars[key]], targetNames = [.. _targetScalars[key]];
            if (sourceNames.Length > 0 && targetNames.Length > 0 && !sourceNames.SequenceEqual(targetNames))
            {
                // A name that only one side has: the first of each side can be one that they share.
                int[] onlySource = [.. sourceNames.Except(targetNames)], onlyTarget = [.. targetNames.Except(sourceNames)];
                string named = onlySource.Length == 0 ? $"only target {DescribeScalar(onlyTarget[0])}"
                    : onlyTarget.Length == 0 ? $"only source {DescribeScalar(onlySource[0])}"
                    : $"source {DescribeScalar(onlySource[0])}, target {DescribeScalar(onlyTarget[0])}";
                about = Join($"But different characters: {named}.", size);
            }
        }
        return new CompareRow(key, same ? CompareState.Same : CompareState.Different, from, to, about);
    }

    private static string Join(string first, string second) => second.Length == 0 ? first : $"{first} {second}";
}
