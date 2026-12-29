using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Editing;

/// <summary>What a merge without a person does where two fonts disagree.</summary>
internal enum MergeConflictPolicy
{
    /// <summary>Stop, and change nothing. The default.</summary>
    Fail,
    /// <summary>The font that is merged into wins: its entry stays, the other is left out and reported.</summary>
    Keep,
}

/// <param name="Name">How reports name the font: a file name or a batch name.</param>
/// <param name="Font">The font.</param>
internal sealed record MergeInput(string Name, TvfFont Font);

/// <param name="Conflicts">What a disagreement does.</param>
/// <param name="AllowPadding">
/// Fonts of another cell are padded on the baseline into the target's, as Compare / Merge does when it is chosen.
/// Ink is never cropped or scaled: a glyph that would lose ink stops the merge.
/// </param>
internal sealed record MergeOptions(MergeConflictPolicy Conflicts = MergeConflictPolicy.Fail, bool AllowPadding = false);

/// <param name="Input">The font it comes from.</param>
/// <param name="Kind">unicode-collision, ambiguous-alias, legacy-map-policy or legacy-collision.</param>
/// <param name="Key">The scalar or <c>map code</c>.</param>
/// <param name="Detail">What both sides say.</param>
internal sealed record MergeConflictInfo(string Input, string Kind, string Key, string Detail);

/// <summary>Where a source glyph went.</summary>
/// <param name="SourceId">Its ID in the source.</param>
/// <param name="TargetId">Its ID in the result.</param>
/// <param name="Kind">copied (a new glyph), reused (the same key already showed an identical bitmap) or alias (another
/// key of the same glyph already led to an identical bitmap).</param>
internal sealed record MergePlacement(int SourceId, int TargetId, string Kind);

/// <summary>What one source contributed.</summary>
internal sealed record MergeSourceSummary(
    string Input, int Glyphs, int UnicodeEntries, int LegacyMaps, int AddedGlyphs, int ReusedGlyphs, int AliasLinks,
    int UnicodeAdded, int UnicodeKept, int MapsAdded, int MapEntriesAdded, IReadOnlyList<MergePlacement> Placements);

/// <param name="Font">The merged font.</param>
/// <param name="Target">The font merged into, as it was.</param>
/// <param name="Sources">One summary per source, in order.</param>
/// <param name="Conflicts">Disagreements left in the target's favor under <see cref="MergeConflictPolicy.Keep"/>.</param>
internal sealed record MultiMergeResult(TvfFont Font, MergeInput Target, IReadOnlyList<MergeSourceSummary> Sources,
    IReadOnlyList<MergeConflictInfo> Conflicts);

/// <summary>A merge that cannot go on, with every disagreement it found. Nothing was changed.</summary>
internal sealed class MergeRefusedException(string message, IReadOnlyList<MergeConflictInfo> conflicts) : Exception(message)
{
    public IReadOnlyList<MergeConflictInfo> Conflicts { get; } = conflicts;
}

/// <summary>
/// Merges fonts one after the other into the first, without a person: each source goes through the same
/// <see cref="MergePlan"/> that Compare / Merge reviews (Copy Missing by Unicode), with its choices made by the stated
/// policy, and then its legacy maps are carried code by code. The target's glyphs and entries are never changed;
/// new glyphs get the IDs after the last, in the order of the sources and their keys.
/// </summary>
internal static class FontAutoMerge
{
    /// <exception cref="MergeRefusedException">Disagreements under Fail, other cells without padding, or lost ink.</exception>
    /// <exception cref="FontEditException">The result is no valid TVF.</exception>
    public static MultiMergeResult Merge(MergeInput target, IReadOnlyList<MergeInput> sources, MergeOptions options)
    {
        try { return MergeAll(target, sources, options); }
        catch (TvfException ex) { throw new FontEditException($"The merge cannot be saved as TVF: {ex.Message}."); }
    }

    private static MultiMergeResult MergeAll(MergeInput target, IReadOnlyList<MergeInput> sources, MergeOptions options)
    {
        TvfFont font = target.Font;
        var summaries = new List<MergeSourceSummary>();
        var kept = new List<MergeConflictInfo>();
        foreach (MergeInput source in sources)
        {
            (font, MergeSourceSummary summary, List<MergeConflictInfo> conflicts) = MergeOne(font, source, options);
            if (conflicts.Count > 0 && options.Conflicts == MergeConflictPolicy.Fail)
                throw new MergeRefusedException(
                    $"{conflicts.Count} conflicts between {source.Name} and the fonts before it. Nothing was changed. "
                    + "Choose --conflicts keep to keep the earlier font's entries, or correct the fonts.", conflicts);
            kept.AddRange(conflicts);
            summaries.Add(summary);
        }
        return new MultiMergeResult(font, target, summaries, kept);
    }

    private static (TvfFont, MergeSourceSummary, List<MergeConflictInfo>) MergeOne(TvfFont target, MergeInput input, MergeOptions options)
    {
        TvfFont source = input.Font;
        var conflicts = new List<MergeConflictInfo>();
        bool sameCell = source.Width == target.Width && source.Height == target.Height && source.Baseline == target.Baseline;
        if (!sameCell && !options.AllowPadding)
            throw new MergeRefusedException(
                $"{input.Name} is {Cell(source)}; the target is {Cell(target)}. Fonts of another cell are merged only with "
                + "--allow-padding, which pads on the baseline and never crops or scales.",
                [new MergeConflictInfo(input.Name, "incompatible-cell", "", $"{Cell(source)} into {Cell(target)}")]);

        // ── Unicode: the review's Copy Missing, decided by the policy ────────
        var compare = new FontComparison(source, target, CompareScope.ByUnicode);
        var placements = new SortedDictionary<int, MergePlacement>();
        int unicodeKept = 0;
        foreach (CompareRow row in compare.Rows)
        {
            if (row.State == CompareState.Same && row.Source is { Inverse: false } from && row.Target is { } to)
                placements.TryAdd(from.Id, new MergePlacement(from.Id, to.Id, "reused"));
            else if (row.State == CompareState.Different)
            {
                unicodeKept++;
                conflicts.Add(new MergeConflictInfo(input.Name, "unicode-collision", FontComparison.DescribeScalar(row.Key),
                    $"source glyph {row.Source!.Id} and target glyph {row.Target!.Id} have other bitmaps; the target's is kept"));
            }
        }

        MergePlan plan = MergePlan.CopyMissing(compare);
        foreach (MergeItem item in plan.Items)
        {
            if ((item.Conflict & MergeConflict.Crop) != 0)
                throw new MergeRefusedException($"{input.Name}: {item.Label} would lose ink in {Cell(target)}. Nothing was changed.",
                    [new MergeConflictInfo(input.Name, "crop", item.Label, item.Problem)]);
            MergeConflict open = item.Conflict & ~MergeConflict.CellSize;
            if (open == MergeConflict.None)
            {
                if (item.Choice == null) Choose(item, MergeAct.NewGlyph); // padding was allowed above
                continue;
            }
            // Only an ambiguous alias reaches here: other names of the glyph show glyphs that are not one identical one.
            conflicts.Add(new MergeConflictInfo(input.Name, "ambiguous-alias", item.Label, item.Problem));
            Choose(item, options.Conflicts == MergeConflictPolicy.Keep ? MergeAct.NewGlyph : MergeAct.Skip);
        }
        MergeResult merged = plan.Apply();
        TvfFont font = merged.Font;
        int aliasLinks = plan.Items.Count(i => i.Choice?.Act == MergeAct.Link);
        foreach ((int sourceId, int targetId) in merged.Placed)
        {
            bool linked = plan.Items.Any(i => i.Source.Id == sourceId && i.Choice?.Act == MergeAct.Link);
            placements.TryAdd(sourceId, new MergePlacement(sourceId, targetId, linked ? "alias" : "copied"));
        }
        int added = merged.Added, unicodeAdded = merged.Mapped;

        // ── Legacy maps: each entry shows the source's bitmap, or it is a conflict ──
        int mapsAdded = 0, entriesAdded = 0;
        var copies = new Dictionary<int, int>();
        TvfFontBuilder builder = font.ToBuilder();
        long nextId = font.Glyphs.Keys.Last() + 1L;
        foreach ((string name, TvfLegacyMap from) in source.LegacyMaps)
        {
            TvfLegacyMap? existing = builder.LegacyMaps.GetValueOrDefault(name);
            if (existing != null && existing.InversePolicy != from.InversePolicy)
            {
                conflicts.Add(new MergeConflictInfo(input.Name, "legacy-map-policy", name,
                    $"map {name} derives codes 80-FF differently in the two fonts; the target's map is kept unchanged"));
                continue;
            }
            TvfLegacyMap map = existing ?? new TvfLegacyMap(name, from.InversePolicy);
            if (existing == null) mapsAdded++;
            foreach ((int code, int sourceId) in from.Entries)
            {
                TvfGlyph wanted = Aligned(source.Glyphs[sourceId]);
                if (map.Entries.TryGetValue(code, out int current))
                {
                    if (!builder.Glyphs[current].Equals(wanted))
                        conflicts.Add(new MergeConflictInfo(input.Name, "legacy-collision", $"{name} {code:X2}",
                            $"source glyph {sourceId} and target glyph {current} have other bitmaps; the target's is kept"));
                    continue;
                }
                int id;
                if (placements.TryGetValue(sourceId, out MergePlacement? placed) && builder.Glyphs[placed.TargetId].Equals(wanted))
                    id = placed.TargetId;
                else if (!copies.TryGetValue(sourceId, out id))
                {
                    if (nextId > TvfFormat.MaxGlyphId) throw new FontEditException("There is no free glyph ID.");
                    id = (int)nextId++;
                    builder.SetGlyph(id, wanted);
                    copies.Add(sourceId, id);
                    placements.TryAdd(sourceId, new MergePlacement(sourceId, id, "copied"));
                    added++;
                }
                map = map.With(code, id);
                entriesAdded++;
            }
            builder.SetLegacyMap(map);
        }
        font = builder.Build();
        if (copies.Count > 0) font = FontEdits.NoteSource(font, source);

        int reused = placements.Values.Count(p => p.Kind == "reused");
        var summary = new MergeSourceSummary(input.Name, source.Glyphs.Count, source.Unicode.Count, source.LegacyMaps.Count, added, reused,
            aliasLinks, unicodeAdded, unicodeKept, mapsAdded, entriesAdded, [.. placements.Values]);
        return (font, summary, conflicts);

        TvfGlyph Aligned(TvfGlyph glyph) => FontEdits.TryFit(glyph, source.Baseline, target.Width, target.Height, target.Baseline)
            ?? throw new MergeRefusedException($"{input.Name}: a glyph would lose ink in {Cell(target)}. Nothing was changed.",
                [new MergeConflictInfo(input.Name, "crop", "", Cell(target))]);
    }

    private static void Choose(MergeItem item, MergeAct act)
    {
        for (int i = 0; i < item.Choices.Count; i++)
            if (item.Choices[i].Act == act)
            {
                item.Choose(i);
                return;
            }
        item.Choose(0); // Skip is always there
    }

    private static string Cell(TvfFont font) => $"{font.Width}x{font.Height}, baseline {font.Baseline}";
}
