using System.Collections.Immutable;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Editing;

internal enum MergeOperation
{
    CopyMissing,
    ReplaceSelected,
    MergeMappings,
    CopyGlyph,
}

internal enum MergeAct
{
    /// <summary>Leave the target as it is.</summary>
    Skip,
    /// <summary>The bitmap becomes a new glyph, and the entry, if there is one, shows it.</summary>
    NewGlyph,
    /// <summary>The bitmap becomes a glyph with the source's ID, which is free.</summary>
    NewAtId,
    /// <summary>The entry shows a glyph that the target already has.</summary>
    Link,
    /// <summary>The bitmap replaces that of a target glyph.</summary>
    Replace,
}

/// <summary>Why an item waits for the user. Items with the same reasons can be resolved alike.</summary>
[Flags]
internal enum MergeConflict
{
    None = 0,
    CellSize = 1,
    Crop = 2,
    MapDefinition = 4,
    DerivedCode = 8,
    AmbiguousAlias = 16,
    SharedGlyph = 32,
    OccupiedId = 64,
    Collision = 128,
    NoCounterpart = 256,
    DifferentBitmap = 512,
}

/// <param name="Map">The legacy map, or null for Unicode.</param>
/// <param name="Value">The scalar or code.</param>
internal sealed record MergeEntry(string? Map, int Value)
{
    public override string ToString() => Map == null ? FontComparison.DescribeScalar(Value) : $"{Map} {Value:X2}";
}

/// <param name="Act">What to do.</param>
/// <param name="Text">What that means here.</param>
/// <param name="TargetId">The glyph it names, where it names one.</param>
internal sealed record MergeChoice(MergeAct Act, string Text, int? TargetId = null);

/// <summary>One intended change and the ways to resolve it.</summary>
internal sealed class MergeItem(string label, ShownGlyph source, MergeEntry? entry, ShownGlyph? current,
    MergeConflict conflict, string problem, IReadOnlyList<MergeChoice> choices)
{
    public string Label { get; } = label;

    public ShownGlyph Source { get; } = source;

    public MergeEntry? Entry { get; } = entry;

    /// <summary>What the target shows there now, or null.</summary>
    public ShownGlyph? Current { get; } = current;

    public MergeConflict Conflict { get; } = conflict;

    public string Problem { get; } = problem;

    /// <summary>Skip is always the first.</summary>
    public IReadOnlyList<MergeChoice> Choices { get; } = choices;

    /// <summary>The choice, or null while a conflict waits. Without a conflict it starts as the intended change.</summary>
    public int? Selected { get; private set; } = conflict == MergeConflict.None ? Math.Min(1, choices.Count - 1) : null;

    public MergeChoice? Choice => Selected is { } index ? Choices[index] : null;

    /// <summary>The choice overwrites a bitmap or repoints an existing entry.</summary>
    public bool Overwrites => Choice is { } choice
        && (choice.Act == MergeAct.Replace
            || (choice.Act is MergeAct.NewGlyph or MergeAct.Link && Entry != null && Current != null));

    public void Choose(int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)Choices.Count, nameof(index));
        Selected = index;
    }
}

/// <param name="Font">The merged font, or the target itself when nothing changed.</param>
/// <param name="Added">New glyphs.</param>
/// <param name="Replaced">Bitmaps replaced.</param>
/// <param name="Mapped">Entries written.</param>
/// <param name="Focus">A glyph to show afterward, or null.</param>
internal sealed record MergeResult(TvfFont Font, int Added, int Replaced, int Mapped, int? Focus)
{
    /// <summary>
    /// Where each source glyph that an entry or a copy uses ended up in the target: source ID to target ID. Inverse
    /// views of a glyph are left out. A report reads it; the merge itself does not.
    /// </summary>
    public IReadOnlyDictionary<int, int> Placed { get; init; } = ImmutableSortedDictionary<int, int>.Empty;
}

/// <summary>
/// A merge as a list to review. Building it changes nothing, and <see cref="Apply"/> gives one font, so the document
/// gets all of it in one undo step or none of it. A conflict never resolves itself.
/// </summary>
internal sealed class MergePlan
{
    private const int MostLinks = 8;

    private readonly FontComparison _compare;
    private readonly Dictionary<string, TvfInversePolicy> _newMaps = new(StringComparer.Ordinal);
    private readonly List<MergeItem> _items = [];
    private ILookup<int, MergeEntry>? _targetUsers;

    private MergePlan(FontComparison compare, MergeOperation operation, string scope)
    {
        _compare = compare;
        Operation = operation;
        Scope = scope;
    }

    public MergeOperation Operation { get; }

    /// <summary>What the plan covers, in words.</summary>
    public string Scope { get; private set; }

    public IReadOnlyList<MergeItem> Items => _items;

    public FontComparison Comparison => _compare;

    /// <summary>Mappings that are already the same, so not listed.</summary>
    public int AlreadyPresent { get; private set; }

    public int Unresolved => _items.Count(item => item.Choice == null);

    public int Overwrites => _items.Count(item => item.Overwrites);

    private TvfFont Source => _compare.Source;

    private TvfFont Target => _compare.Target;

    // ── The operations ───────────────────────────────────────────────────────

    /// <summary>The missing glyphs of the mode, or of the marked rows.</summary>
    public static MergePlan CopyMissing(FontComparison compare, IReadOnlyCollection<CompareRow>? marked = null)
    {
        bool some = marked is { Count: > 0 };
        IEnumerable<CompareRow> rows = some ? compare.Rows.Where(new HashSet<CompareRow>(marked!).Contains) : compare.Rows;
        var plan = new MergePlan(compare, MergeOperation.CopyMissing,
            $"Copy missing glyphs by {ModeText(compare.Scope)}{(some ? ", marked rows" : ", all missing")}");
        foreach (CompareRow row in rows)
            if (row.State is CompareState.SourceOnly or CompareState.Ambiguous)
                plan.AddMissing(row);
        return plan;
    }

    /// <summary>The selected glyphs that differ.</summary>
    public static MergePlan ReplaceSelected(FontComparison compare, IEnumerable<CompareRow> selected)
    {
        var plan = new MergePlan(compare, MergeOperation.ReplaceSelected,
            $"Replace selected glyphs by {ModeText(compare.Scope)}");
        foreach (CompareRow row in selected)
            if (row.State == CompareState.Different)
                plan.AddReplacement(row);
        return plan;
    }

    /// <summary>The selected source bitmap as a new glyph without mappings.</summary>
    public static MergePlan CopyGlyph(FontComparison compare, CompareRow row)
    {
        var plan = new MergePlan(compare, MergeOperation.CopyGlyph, "Copy one glyph, without mappings");
        if (row.Source is not { } shown) return plan;
        List<MergeChoice> choices = [Skip()];
        MergeConflict conflict = plan.SizeConflict(shown, out string problem);
        if (conflict != MergeConflict.Crop) choices.Add(new(MergeAct.NewGlyph, $"Add as a new glyph, no mappings{plan.Padding()}"));
        plan._items.Add(new MergeItem($"{compare.KeyText(row)}: bitmap only", shown, null, null, conflict, problem, choices));
        return plan;
    }

    /// <summary>
    /// Entries of one map whose glyph has a counterpart in the chosen mode. Only an entry that is free, with exactly
    /// one identical counterpart, transfers by itself.
    /// </summary>
    /// <param name="compare">The comparison, whose mode gives the counterparts.</param>
    /// <param name="map">A legacy map of the source, or null for Unicode.</param>
    /// <param name="marked">Only entries of these rows' source glyphs, when there are any.</param>
    public static MergePlan MergeMappings(FontComparison compare, string? map, IReadOnlyCollection<CompareRow>? marked = null)
    {
        HashSet<int>? only = marked is { Count: > 0 } ? [.. marked.Where(r => r.Source != null).Select(r => r.Source!.Id)] : null;
        var plan = new MergePlan(compare, MergeOperation.MergeMappings,
            $"Merge {(map == null ? "Unicode" : $"map {map}")}; counterparts by {ModeText(compare.Scope)}");
        plan.AddMappings(map, only);
        return plan;
    }

    private static string ModeText(CompareScope scope) => scope.Mode switch
    {
        CompareMode.Unicode => "Unicode",
        CompareMode.LegacyCode => "legacy code",
        _ => "glyph ID",
    };

    // ── Items ────────────────────────────────────────────────────────────────

    private void AddMissing(CompareRow row)
    {
        ShownGlyph from = row.Source!;
        List<MergeChoice> choices = [Skip()];
        CompareMode mode = _compare.Scope.Mode;
        if (mode == CompareMode.GlyphId)
        {
            MergeConflict size = SizeConflict(from, out string text);
            if (size != MergeConflict.Crop)
            {
                choices.Add(new(MergeAct.NewAtId, $"Add as glyph {Id(row.Key)}, no mappings{Padding()}", row.Key));
            }
            _items.Add(new MergeItem(_compare.KeyText(row), from, null, null, size, text, choices));
            return;
        }

        MergeConflict conflict = MergeConflict.None;
        var problems = new List<string>();
        MergeEntry entry;
        if (mode == CompareMode.Unicode) entry = new MergeEntry(null, row.Key);
        else
        {
            if (_compare.SourceMap is not { } sourceMap) return;
            TvfLegacyMap? targetMap = _compare.TargetMap;
            string name = targetMap?.Name ?? _compare.Scope.TargetMap ?? sourceMap.Name;
            entry = new MergeEntry(name, row.Key);
            TvfInversePolicy policy = targetMap?.InversePolicy ?? sourceMap.InversePolicy;
            if (policy == TvfInversePolicy.HighBitInverse && row.Key >= 128)
            {
                // With the same rule on both sides this code follows its base code, which is an item of its own.
                if (from.Inverse) return;
                _items.Add(new MergeItem(entry.ToString(), from, entry, null, MergeConflict.DerivedCode,
                    "The target derives codes 80-FF by inversion, so this code cannot be stored there.", choices));
                return;
            }
            if (targetMap == null) _newMaps[name] = sourceMap.InversePolicy;
            else conflict |= MapConflict(sourceMap, targetMap, problems);
        }

        if (row.State == CompareState.Ambiguous)
        {
            conflict |= MergeConflict.AmbiguousAlias;
            problems.Add("Ambiguous alias: other names of this glyph already show glyphs here that are not one identical glyph.");
        }
        if (row.Alias is { } alias)
        {
            choices.Add(new(MergeAct.Link, $"Map to the identical glyph {Id(alias)}", alias));
        }
        else
        {
            MergeConflict size = SizeConflict(from, out string text);
            conflict |= size;
            if (text.Length > 0) problems.Add(text);
            if (size != MergeConflict.Crop) choices.Add(new(MergeAct.NewGlyph, $"Add a new glyph and map it{Padding()}"));
            if (row.State == CompareState.Ambiguous) AddLinks(choices, _compare.Counterparts(from.Id));
        }
        _items.Add(new MergeItem(entry.ToString(), from, entry, null, conflict, string.Join(' ', problems), choices));
    }

    private void AddReplacement(CompareRow row)
    {
        ShownGlyph from = row.Source!, to = row.Target!;
        CompareMode mode = _compare.Scope.Mode;
        MergeEntry? entry = mode switch
        {
            CompareMode.Unicode => new MergeEntry(null, row.Key),
            CompareMode.LegacyCode => new MergeEntry(_compare.TargetMap!.Name, row.Key),
            _ => null,
        };
        List<MergeChoice> choices = [Skip()];
        var problems = new List<string>();
        if (to.Inverse)
        {
            _items.Add(new MergeItem(entry!.ToString(), from, entry, to, MergeConflict.DerivedCode,
                $"This code is derived by inversion. Select code {row.Key - 128:X2} to change its glyph.", choices));
            return;
        }

        MergeConflict conflict = SizeConflict(from, out string text);
        if (text.Length > 0) problems.Add(text);
        bool fits = conflict != MergeConflict.Crop;
        if (mode == CompareMode.LegacyCode && _compare.SourceMap is { } sourceMap)
            conflict |= MapConflict(sourceMap, _compare.TargetMap!, problems);
        if (mode == CompareMode.GlyphId)
        {
            conflict |= MergeConflict.OccupiedId;
            problems.Add($"ID {Id(row.Key)} is occupied. Equal IDs do not imply equal characters.");
            if (row.Note.Length > 0) problems.Add(row.Note);
        }
        _targetUsers ??= TargetUsers();
        MergeEntry[] others = [.. _targetUsers[to.Id].Where(user => user != entry)];
        if (others.Length > 0)
        {
            conflict |= MergeConflict.SharedGlyph;
            problems.Add($"Glyph {Id(to.Id)} is also {string.Join(", ", others.Take(3))}{(others.Length > 3 ? ", ..." : "")}.");
        }
        if (fits)
        {
            choices.Add(new(MergeAct.Replace,
                $"Replace glyph {Id(to.Id)}{(others.Length > 0 ? ", for all its mappings" : "")}{Padding()}", to.Id));
            choices.Add(new(MergeAct.NewGlyph,
                entry == null ? $"Keep it; add a new glyph, no mappings{Padding()}"
                : $"Keep it; show a new glyph at this key{Padding()}"));
        }
        _items.Add(new MergeItem(entry?.ToString() ?? _compare.KeyText(row), from, entry, to, conflict, string.Join(' ', problems), choices));
    }

    private void AddMappings(string? mapName, HashSet<int>? only)
    {
        TvfLegacyMap? from = null, to = null;
        string? targetName = null;
        IEnumerable<KeyValuePair<int, int>> entries;
        if (mapName == null) entries = Source.Unicode;
        else
        {
            from = Source.LegacyMaps.GetValueOrDefault(mapName) ?? throw new FontEditException($"The source has no map '{mapName}'.");
            targetName = _compare.Scope is { Mode: CompareMode.LegacyCode, TargetMap: { } chosen } scope && scope.SourceMap == mapName
                ? chosen
                : mapName;
            to = Target.LegacyMaps.GetValueOrDefault(targetName);
            entries = from.Entries;
        }

        foreach ((int key, int sourceId) in entries)
        {
            if (only != null && !only.Contains(sourceId)) continue;
            var shown = new ShownGlyph(sourceId, Source.Glyphs[sourceId]);
            var entry = new MergeEntry(targetName, key);
            List<MergeChoice> choices = [Skip()];
            var problems = new List<string>();
            MergeConflict conflict = MergeConflict.None;

            if (to is { InversePolicy: TvfInversePolicy.HighBitInverse } && key >= 128)
            {
                _items.Add(new MergeItem(entry.ToString(), shown, entry, null, MergeConflict.DerivedCode,
                    "The target derives codes 80-FF by inversion, so this code cannot be stored there.", choices));
                continue;
            }

            ShownGlyph? current = null;
            bool inverse = false;
            int id = 0;
            bool taken = mapName == null ? Target.Unicode.TryGetValue(key, out id) : to != null && to.TryResolve(key, out id, out inverse);
            if (taken)
                current = new ShownGlyph(id, inverse ? Target.Glyphs[id].Inverted() : Target.Glyphs[id], inverse);

            TvfGlyph? aligned = _compare.Aligned(shown.Glyph);
            bool mapDiffers = from != null && to != null && MapConflict(from, to, problems) != MergeConflict.None;
            if (mapDiffers) conflict |= MergeConflict.MapDefinition;
            if (current != null && !mapDiffers && aligned != null && current.Glyph.Equals(aligned))
            {
                AlreadyPresent++;
                continue;
            }

            int[] candidates = [.. _compare.Counterparts(sourceId).Where(candidate => candidate != current?.Id)];
            if (current != null)
            {
                conflict |= MergeConflict.Collision;
                problems.Add($"Collision: this key already shows glyph {Id(current.Id)}.");
            }
            else if (candidates.Length == 0)
            {
                conflict |= MergeConflict.NoCounterpart;
                problems.Add($"No target glyph corresponds by {ModeText(_compare.Scope)}. None is guessed.");
            }
            else if (candidates.Length > 1)
            {
                conflict |= MergeConflict.AmbiguousAlias;
                problems.Add("Several target glyphs correspond.");
            }
            else if (aligned == null || !Target.Glyphs[candidates[0]].Equals(aligned))
            {
                conflict |= MergeConflict.DifferentBitmap;
                problems.Add("The corresponding glyph has another bitmap.");
            }

            AddLinks(choices, candidates);
            MergeConflict size = SizeConflict(shown, out string text);
            if (size != MergeConflict.Crop) choices.Add(new(MergeAct.NewGlyph, $"Copy the source as a new glyph here{Padding()}"));
            if (conflict != MergeConflict.None && text.Length > 0)
            {
                conflict |= size;
                problems.Add(text);
            }
            if (to == null && targetName != null) _newMaps[targetName] = from!.InversePolicy;
            _items.Add(new MergeItem(entry.ToString(), shown, entry, current, conflict, string.Join(' ', problems), choices));
        }
    }

    private static string Id(int id) => FontComparison.DescribeId(id);

    private static MergeChoice Skip() => new(MergeAct.Skip, "Skip: leave the target as it is");

    private static void AddLinks(List<MergeChoice> choices, IEnumerable<int> ids)
    {
        foreach (int id in ids.Take(MostLinks)) choices.Add(new(MergeAct.Link, $"Map to target glyph {Id(id)}", id));
    }

    private static MergeConflict MapConflict(TvfLegacyMap from, TvfLegacyMap to, List<string> problems)
    {
        if (from.Name != to.Name) problems.Add($"Maps '{from.Name}' and '{to.Name}' are different definitions.");
        else if (from.InversePolicy != to.InversePolicy) problems.Add($"Map '{to.Name}' defines codes 80-FF differently in the two fonts.");
        else return MergeConflict.None;
        return MergeConflict.MapDefinition;
    }

    private MergeConflict SizeConflict(ShownGlyph shown, out string text)
    {
        text = "";
        if (_compare.SameCell) return MergeConflict.None;
        if (_compare.Aligned(shown.Glyph) == null)
        {
            text = $"Ink would be cropped in {_compare.TargetCell}; it cannot be copied. File > Cell size can add room first.";
            return MergeConflict.Crop;
        }
        text = $"Cells differ ({_compare.SourceCell} to {_compare.TargetCell}). Padding is lossless; decide whether to copy.";
        return MergeConflict.CellSize;
    }

    private string Padding() => _compare.SameCell ? "" : $", padded to {Target.Width}x{Target.Height}";

    private ILookup<int, MergeEntry> TargetUsers() =>
        Target.Unicode.Select(e => (Id: e.Value, Entry: new MergeEntry(null, e.Key)))
            .Concat(Target.LegacyMaps.Values.SelectMany(map => map.Entries.Select(e => (Id: e.Value, Entry: new MergeEntry(map.Name, e.Key)))))
            .ToLookup(user => user.Id, user => user.Entry);

    // ── Review and commit ────────────────────────────────────────────────────

    /// <summary>The bitmap the item's entry will show with the given choice.</summary>
    public TvfGlyph? ResultOf(MergeItem item, MergeChoice? choice) => choice?.Act switch
    {
        MergeAct.Skip => item.Current?.Glyph,
        MergeAct.Link => Target.Glyphs[choice.TargetId!.Value],
        MergeAct.NewGlyph or MergeAct.NewAtId or MergeAct.Replace => _compare.Aligned(item.Source.Glyph),
        _ => null,
    };

    /// <summary>The same decision for every item with the same conflict.</summary>
    /// <returns>How many took it.</returns>
    public int ResolveAlike(MergeItem like)
    {
        if (like.Choice is not { } choice) return 0;
        int resolved = 0;
        foreach (MergeItem item in _items)
        {
            if (ReferenceEquals(item, like) || item.Conflict != like.Conflict) continue;
            int[] matching = [.. Enumerable.Range(0, item.Choices.Count).Where(i => item.Choices[i].Act == choice.Act)];
            if (matching.Length != 1) continue; // several glyphs to link to: only the user knows which
            item.Choose(matching[0]);
            resolved++;
        }
        return resolved;
    }

    public string Summary()
    {
        int added = 0, replaced = 0, mapped = 0, skipped = 0;
        var copies = new HashSet<(int, bool)>();
        foreach (MergeItem item in _items)
        {
            switch (item.Choice?.Act)
            {
                case null: continue;
                case MergeAct.Skip: skipped++; continue;
                case MergeAct.NewAtId: added++; continue;
                case MergeAct.Replace: replaced++; continue;
                case MergeAct.NewGlyph when copies.Add((item.Source.Id, item.Source.Inverse)): added++; break;
            }
            if (item.Entry != null) mapped++;
        }
        return $"{added} new glyphs, {replaced} replaced, {mapped} mappings, {skipped} skipped, {Unresolved} unresolved";
    }

    /// <summary>The merged font. The target and the source stay as they are.</summary>
    /// <exception cref="FontEditException">A conflict is open, or the result is no valid TVF. Nothing is changed.</exception>
    public MergeResult Apply()
    {
        if (Unresolved is > 0 and var open) throw new FontEditException($"{open} conflicts still need a decision.");

        try { return ApplyChoices(); }
        catch (TvfException ex) { throw new FontEditException($"The merge cannot be saved as TVF: {ex.Message}."); }
    }

    private MergeResult ApplyChoices()
    {
        TvfFont target = Target;
        TvfFontBuilder builder = target.ToBuilder();
        long nextId = target.Glyphs.Keys.Last() + 1L;
        foreach (MergeItem item in _items)
            if (item.Choice is { Act: MergeAct.NewAtId, TargetId: { } at })
                nextId = Math.Max(nextId, at + 1L);

        var copies = new Dictionary<(int, bool), int>();
        var placed = ImmutableSortedDictionary.CreateBuilder<int, int>();
        var written = new Dictionary<int, TvfGlyph>();
        int added = 0, replaced = 0, mapped = 0;
        int? focus = null;
        foreach (MergeItem item in _items)
        {
            MergeChoice choice = item.Choice!;
            int id;
            switch (choice.Act)
            {
                case MergeAct.Skip:
                    continue;
                case MergeAct.Link:
                    id = choice.TargetId!.Value;
                    break;
                case MergeAct.NewGlyph:
                {
                    (int, bool) identity = (item.Source.Id, item.Source.Inverse);
                    if (copies.TryGetValue(identity, out id)) break; // aliases share their copy
                    if (nextId > TvfFormat.MaxGlyphId) throw new FontEditException("There is no free glyph ID.");
                    id = (int)nextId++;
                    builder.SetGlyph(id, Copied(item));
                    copies.Add(identity, id);
                    added++;
                    break;
                }
                case MergeAct.NewAtId:
                    id = choice.TargetId!.Value;
                    if (builder.Glyphs.ContainsKey(id)) throw new FontEditException($"Glyph ID {id} is occupied.");
                    builder.SetGlyph(id, Copied(item));
                    added++;
                    break;
                default: // Replace
                {
                    id = choice.TargetId!.Value;
                    TvfGlyph bitmap = Copied(item);
                    if (written.TryGetValue(id, out TvfGlyph? other) && !other.Equals(bitmap))
                        throw new FontEditException($"Two choices write different pixels to glyph {id}. Skip one, or give it a new glyph.");
                    if (written.TryAdd(id, bitmap))
                    {
                        builder.SetGlyph(id, bitmap);
                        replaced++;
                    }
                    break;
                }
            }
            focus ??= id;
            if (!item.Source.Inverse) placed.TryAdd(item.Source.Id, id);
            if (choice.Act == MergeAct.Replace || item.Entry is not { } entry) continue;
            if (entry.Map is not { } name) builder.MapUnicode(entry.Value, id);
            else
            {
                if (!builder.LegacyMaps.TryGetValue(name, out TvfLegacyMap? map))
                    map = new TvfLegacyMap(name, _newMaps.GetValueOrDefault(name));
                builder.SetLegacyMap(map.With(entry.Value, id));
            }
            mapped++;
        }
        if (added + replaced + mapped == 0) return new MergeResult(target, 0, 0, 0, null);

        TvfFont next = builder.Build();
        if (added + replaced > 0) next = FontEdits.NoteSource(next, Source);
        return new MergeResult(next, added, replaced, mapped, focus) { Placed = placed.ToImmutable() };

        TvfGlyph Copied(MergeItem item) =>
            _compare.Aligned(item.Source.Glyph) ?? throw new FontEditException("Ink would be cropped. Nothing was changed.");
    }
}
