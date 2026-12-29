using System.Text.Json;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Mapping;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Cli;

/// <summary>The <c>result</c> objects of the reports, one writer per operation, shared by commands and batches.</summary>
internal static class OperationReports
{
    // ── Validation ───────────────────────────────────────────────────────────

    /// <summary>The warnings of a font that the reader accepted. None of them makes the file invalid.</summary>
    public static List<Finding> Warnings(TvfFont font, byte[]? bytes)
    {
        var warnings = new List<Finding>();
        MappingStatistics s = MappingStatistics.Of(font);
        if (font.Unicode.Count == 0)
            warnings.Add(new Finding("no-unicode", "The font has no Unicode entries, so text shows none of its glyphs."));
        if (s.UnreachableGlyphs > 0)
            warnings.Add(new Finding("unreachable-glyphs",
                $"{s.UnreachableGlyphs} glyphs are in neither the Unicode map nor a legacy map: {Ids(s.Unreachable)}."));
        if (s.BlankMappedScalars.Count > 0)
            warnings.Add(new Finding("blank-mapped",
                $"{s.BlankMappedScalars.Count} characters that are not white space show a blank glyph: {Scalars(s.BlankMappedScalars)}."));
        if (s.ControlScalars.Count > 0)
            warnings.Add(new Finding("control-scalars", $"Control characters are mapped: {Scalars(s.ControlScalars)}."));
        if (s.Noncharacters.Count > 0)
            warnings.Add(new Finding("noncharacters", $"Noncharacters are mapped: {Scalars(s.Noncharacters)}."));
        if (bytes != null && !font.ToArray().AsSpan().SequenceEqual(bytes))
            warnings.Add(new Finding("noncanonical-encoding", "The file is valid, but saving it would write other bytes."));
        return warnings;
    }

    public static string Ids(IReadOnlyList<int> ids) =>
        string.Join(", ", ids.Take(12)) + (ids.Count > 12 ? $", ... ({ids.Count})" : "");

    public static string Scalars(IReadOnlyList<int> scalars) =>
        string.Join(", ", scalars.Take(12).Select(JsonReport.Scalar)) + (scalars.Count > 12 ? $", ... ({scalars.Count})" : "");

    // ── Coverage ─────────────────────────────────────────────────────────────

    public static void Coverage(Utf8JsonWriter w, CoverageResult coverage)
    {
        w.WriteStartObject("coverage");
        w.WriteNumber("required", coverage.Required);
        w.WriteNumber("duplicatesInRepertoire", coverage.Repertoire.Duplicates);
        w.WriteNumber("expectedBlank", coverage.Repertoire.Scalars.Count(coverage.Repertoire.ExpectsBlank));
        foreach (CoverageState state in Enum.GetValues<CoverageState>())
            w.WriteNumber(Camel(CoverageResult.StateName(state)), coverage.Count(state));
        w.WriteBoolean("complete", coverage.Complete);
        w.WriteString("meaning", "structural: mapped to a glyph of the expected kind; visual acceptance is not judged");
        w.WriteStartArray("problems");
        foreach (CoverageEntry entry in coverage.Problems)
        {
            w.WriteStartObject();
            w.WriteString("scalar", JsonReport.Scalar(entry.Scalar));
            w.WriteString("state", CoverageResult.StateName(entry.State));
            if (entry.GlyphId is { } id) w.WriteNumber("glyph", id);
            else w.WriteNull("glyph");
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    public static IEnumerable<string> CoverageText(CoverageResult coverage)
    {
        yield return $"{coverage.Count(CoverageState.Covered)} of {coverage.Required} required characters covered"
            + (coverage.Repertoire.Duplicates > 0 ? $" ({coverage.Repertoire.Duplicates} duplicates in the repertoire)" : "");
        foreach (CoverageState state in Enum.GetValues<CoverageState>().Where(s => s != CoverageState.Covered))
        {
            int[] scalars = [.. coverage.Entries.Where(e => e.State == state).Select(e => e.Scalar)];
            if (scalars.Length > 0) yield return $"  {CoverageResult.StateName(state)} {scalars.Length}: {Scalars(scalars)}";
        }
    }

    // ── Mapping ──────────────────────────────────────────────────────────────

    public static void Mapping(Utf8JsonWriter w, MappingProfile profile, MappingProposal proposal, IReadOnlyList<string> mismatches,
        IReadOnlyList<MappingItem> kept, IReadOnlyList<MappingItem> blocking, bool details)
    {
        w.WriteStartObject("profile");
        w.WriteString("id", profile.Id);
        w.WriteString("name", profile.Name);
        w.WriteString("completeness", profile.Completeness.ToString().ToLowerInvariant());
        w.WriteEndObject();
        w.WriteString("address", proposal.Address.Map is { } map ? $"map:{map}" : "glyphs");
        w.WriteStartArray("mismatches");
        foreach (string mismatch in mismatches) w.WriteStringValue(mismatch);
        w.WriteEndArray();
        w.WriteStartObject("counts");
        foreach (MappingState state in Enum.GetValues<MappingState>())
            w.WriteNumber(Camel(MappingApplication.StateName(state)), proposal.Count(state));
        w.WriteNumber("applied", proposal.Items.Count(i => i.Selected && i.Scalar != null && i.GlyphId != null));
        w.WriteNumber("additions", proposal.Additions);
        w.WriteNumber("repoints", proposal.Repoints);
        w.WriteNumber("newAliases", proposal.NewAliases);
        w.WriteNumber("kept", kept.Count);
        w.WriteNumber("blocking", blocking.Count);
        w.WriteEndObject();
        Items(w, "blocking", blocking);
        Items(w, "kept", kept);
        Items(w, "applied", proposal.Items.Where(i => i.Selected && i.Scalar != null && i.GlyphId != null));
        Items(w, "attention", proposal.Items.Where(i => i.State is MappingState.Suspect or MappingState.Unresolved
            or MappingState.Missing or MappingState.Optional or MappingState.Control && !i.Selected));
        if (details) Items(w, "notDescribed", proposal.Items.Where(i => i.State == MappingState.NotDescribed));
        else w.WriteNumber("notDescribed", proposal.Count(MappingState.NotDescribed));
    }

    private static void Items(Utf8JsonWriter w, string name, IEnumerable<MappingItem> items)
    {
        w.WriteStartArray(name);
        foreach (MappingItem item in items)
        {
            w.WriteStartObject();
            w.WriteString("state", MappingApplication.StateName(item.State));
            if (item.Slot != null) w.WriteString("code", $"{item.Slot.Code:X2}");
            if (item.Position is { } position) w.WriteString("position", $"{position:X2}");
            if (item.Scalar is { } scalar) w.WriteString("scalar", JsonReport.Scalar(scalar));
            if (item.GlyphId is { } glyph) w.WriteNumber("glyph", glyph);
            if (item.CurrentId is { } current) w.WriteNumber("current", current);
            if (item.Count > 1) w.WriteNumber("count", item.Count);
            if (item.Slot != null) w.WriteString("rule", item.Slot.Rule.ToString());
            w.WriteString("detail", item.Detail);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    public static IEnumerable<string> MappingText(MappingProposal proposal, IReadOnlyList<MappingItem> kept)
    {
        int applied = proposal.Items.Count(i => i.Selected && i.Scalar != null && i.GlyphId != null);
        yield return $"profile {proposal.Profile.Id} by {proposal.Address}: {applied} entries applied "
            + $"({proposal.Additions} new, {proposal.Repoints} repointed, {proposal.NewAliases} new aliases), "
            + $"{proposal.Count(MappingState.Unchanged)} unchanged, {kept.Count} kept";
        foreach (MappingState state in new[] { MappingState.Suspect, MappingState.Unresolved, MappingState.Missing, MappingState.NotDescribed })
            if (proposal.Count(state) > 0)
                yield return $"  {MappingApplication.StateName(state)}: {proposal.Count(state)}";
    }

    public static void Profile(Utf8JsonWriter w, MappingProfile profile)
    {
        w.WriteStartObject("profile");
        w.WriteString("id", profile.Id);
        w.WriteString("name", profile.Name);
        w.WriteString("description", profile.Description);
        w.WriteString("source", profile.Source.ByGlyphId ? "glyphs" : "legacyCode");
        w.WriteStartArray("maps");
        foreach (string map in profile.Source.Maps) w.WriteStringValue(map);
        w.WriteEndArray();
        w.WriteString("completeness", profile.Completeness.ToString().ToLowerInvariant());
        w.WriteNumber("slots", profile.Slots.Count);
        w.WriteNumber("mapped", profile.Slots.Count(s => s.Role == SlotRole.Mapped && s.Scalar != null));
        w.WriteNumber("aliases", profile.Slots.Sum(s => s.Aliases.Count));
        w.WriteNumber("blank", profile.Slots.Count(s => s.Blank));
        foreach (SlotRole role in new[] { SlotRole.Unresolved, SlotRole.Control, SlotRole.Inverse, SlotRole.Reserved })
            w.WriteNumber(Camel(role.ToString()), profile.Slots.Count(s => s.Role == role));
        w.WriteStartArray("sharedScalars");
        foreach (IGrouping<int, MappingSlot> shared in profile.Slots.Where(s => s.Scalar != null).GroupBy(s => s.Scalar!.Value)
                     .Where(g => g.Skip(1).Any()).OrderBy(g => g.Key))
        {
            w.WriteStartObject();
            w.WriteString("scalar", JsonReport.Scalar(shared.Key));
            w.WriteStartArray("codes");
            foreach (MappingSlot slot in shared) w.WriteStringValue($"{slot.Code:X2}");
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    // ── Merge ────────────────────────────────────────────────────────────────

    public static void Merge(Utf8JsonWriter w, MultiMergeResult result, MergeOptions options)
    {
        Policy(w, options);
        w.WriteStartObject("target");
        w.WriteString("input", result.Target.Name);
        w.WriteNumber("glyphs", result.Target.Font.Glyphs.Count);
        w.WriteNumber("unicodeEntries", result.Target.Font.Unicode.Count);
        w.WriteNumber("legacyMaps", result.Target.Font.LegacyMaps.Count);
        w.WriteEndObject();
        w.WriteStartArray("sources");
        foreach (MergeSourceSummary s in result.Sources)
        {
            w.WriteStartObject();
            w.WriteString("input", s.Input);
            w.WriteNumber("glyphs", s.Glyphs);
            w.WriteNumber("unicodeEntries", s.UnicodeEntries);
            w.WriteNumber("legacyMaps", s.LegacyMaps);
            w.WriteNumber("addedGlyphs", s.AddedGlyphs);
            w.WriteNumber("reusedGlyphs", s.ReusedGlyphs);
            w.WriteNumber("aliasLinks", s.AliasLinks);
            w.WriteNumber("unicodeAdded", s.UnicodeAdded);
            w.WriteNumber("unicodeKept", s.UnicodeKept);
            w.WriteNumber("mapsAdded", s.MapsAdded);
            w.WriteNumber("mapEntriesAdded", s.MapEntriesAdded);
            w.WriteStartArray("placements");
            foreach (MergePlacement p in s.Placements)
            {
                w.WriteStartObject();
                w.WriteNumber("source", p.SourceId);
                w.WriteNumber("target", p.TargetId);
                w.WriteString("kind", p.Kind);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
        Conflicts(w, result.Conflicts);
        TvfFont font = result.Font;
        w.WriteStartObject("result");
        w.WriteNumber("glyphs", font.Glyphs.Count);
        w.WriteNumber("unicodeEntries", font.Unicode.Count);
        w.WriteNumber("aliases", MappingStatistics.Of(font).Aliases);
        w.WriteStartArray("legacyMaps");
        foreach (TvfLegacyMap map in font.LegacyMaps.Values) w.WriteStringValue(map.Name);
        w.WriteEndArray();
        w.WriteEndObject();
    }

    public static void Policy(Utf8JsonWriter w, MergeOptions options)
    {
        w.WriteString("conflictPolicy", options.Conflicts == MergeConflictPolicy.Keep ? "keep" : "fail");
        w.WriteBoolean("allowPadding", options.AllowPadding);
    }

    public static void Conflicts(Utf8JsonWriter w, IReadOnlyList<MergeConflictInfo> conflicts)
    {
        w.WriteStartArray("conflicts");
        foreach (MergeConflictInfo c in conflicts)
        {
            w.WriteStartObject();
            w.WriteString("input", c.Input);
            w.WriteString("kind", c.Kind);
            w.WriteString("key", c.Key);
            w.WriteString("detail", c.Detail);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    public static IEnumerable<string> MergeText(MultiMergeResult result)
    {
        foreach (MergeSourceSummary s in result.Sources)
            yield return $"{s.Input}: {s.AddedGlyphs} glyphs added, {s.ReusedGlyphs} reused, {s.AliasLinks} alias links, "
                + $"{s.UnicodeAdded} Unicode entries added, {s.UnicodeKept} kept from the target, "
                + $"{s.MapsAdded} maps and {s.MapEntriesAdded} map entries added";
        if (result.Conflicts.Count > 0) yield return $"{result.Conflicts.Count} conflicts resolved in the target's favor";
    }

    // ── Comparison ───────────────────────────────────────────────────────────

    public static void Diff(Utf8JsonWriter w, FontDiff diff, bool details)
    {
        w.WriteBoolean("identical", diff.Identical);
        w.WriteString("correspondence", "Unicode scalar; legacy code within the same-named map; glyph ID only in byId");
        w.WriteStartObject("metrics");
        Pair(w, "width", diff.First.Width, diff.Second.Width);
        Pair(w, "height", diff.First.Height, diff.Second.Height);
        Pair(w, "baseline", diff.First.Baseline, diff.Second.Baseline);
        Pair(w, "sourceWidth", diff.First.SourceWidth, diff.Second.SourceWidth);
        Pair(w, "sourceHeight", diff.First.SourceHeight, diff.Second.SourceHeight);
        w.WriteBoolean("same", diff.SameMetrics);
        w.WriteEndObject();
        w.WriteStartObject("metadata");
        w.WriteBoolean("same", diff.SameMetadata);
        string[] names = ["family", "description", "source", "attribution"];
        string[] a = [diff.First.Metadata.Family, diff.First.Metadata.Description, diff.First.Metadata.Source, diff.First.Metadata.Attribution];
        string[] b = [diff.Second.Metadata.Family, diff.Second.Metadata.Description, diff.Second.Metadata.Source, diff.Second.Metadata.Attribution];
        w.WriteStartArray("changed");
        for (int i = 0; i < names.Length; i++) if (a[i] != b[i]) w.WriteStringValue(names[i]);
        w.WriteEndArray();
        w.WriteEndObject();
        w.WriteStartObject("counts");
        Pair(w, "glyphs", diff.First.Glyphs.Count, diff.Second.Glyphs.Count);
        Pair(w, "unicodeEntries", diff.First.Unicode.Count, diff.Second.Unicode.Count);
        Pair(w, "legacyMaps", diff.First.LegacyMaps.Count, diff.Second.LegacyMaps.Count);
        Pair(w, "unmappedGlyphs", diff.FirstUnmapped.Count, diff.SecondUnmapped.Count);
        w.WriteEndObject();
        Entries(w, "unicode", diff.Unicode, JsonReport.Scalar, details);
        w.WriteStartArray("legacyMaps");
        foreach (MapDiff map in diff.Maps)
        {
            w.WriteStartObject();
            w.WriteString("name", map.Name);
            w.WriteBoolean("inFirst", map.InFirst);
            w.WriteBoolean("inSecond", map.InSecond);
            if (map.FirstPolicy is { } fp) w.WriteString("firstInverse", JsonReport.Policy(fp));
            if (map.SecondPolicy is { } sp) w.WriteString("secondInverse", JsonReport.Policy(sp));
            Entries(w, "codes", map.Entries, JsonReport.Code, details);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        Entries(w, "byId", diff.ById, id => id.ToString(System.Globalization.CultureInfo.InvariantCulture), details);
    }

    private static void Pair(Utf8JsonWriter w, string name, int first, int second)
    {
        w.WriteStartObject(name);
        w.WriteNumber("first", first);
        w.WriteNumber("second", second);
        w.WriteEndObject();
    }

    private static void Entries(Utf8JsonWriter w, string name, IReadOnlyList<DiffEntry> entries, Func<int, string> key, bool details)
    {
        w.WriteStartObject(name);
        foreach (DiffState state in Enum.GetValues<DiffState>())
            w.WriteNumber(Camel(FontDiff.StateName(state)), FontDiff.Count(entries, state));
        w.WriteStartArray("differences");
        foreach (DiffEntry entry in entries.Where(e => e.State != DiffState.Same || details))
        {
            w.WriteStartObject();
            w.WriteString("key", key(entry.Key));
            w.WriteString("state", FontDiff.StateName(entry.State));
            if (entry.FirstId is { } f) w.WriteNumber("first", f);
            else w.WriteNull("first");
            if (entry.SecondId is { } s) w.WriteNumber("second", s);
            else w.WriteNull("second");
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    public static IEnumerable<string> DiffText(FontDiff diff)
    {
        yield return diff.Identical ? "identical" : "different";
        if (!diff.SameMetrics)
            yield return $"  metrics: {diff.First.Width}x{diff.First.Height} baseline {diff.First.Baseline} -> "
                + $"{diff.Second.Width}x{diff.Second.Height} baseline {diff.Second.Baseline}";
        if (!diff.SameMetadata) yield return "  metadata differs";
        yield return $"  unicode: {Summary(diff.Unicode)}";
        foreach (MapDiff map in diff.Maps)
            yield return $"  map {map.Name}: " + (!map.InFirst ? "only in second" : !map.InSecond ? "only in first"
                : (map.FirstPolicy != map.SecondPolicy ? "inverse policy differs; " : "") + Summary(map.Entries));
        yield return $"  by glyph ID: {Summary(diff.ById)}";
    }

    private static string Summary(IReadOnlyList<DiffEntry> entries) =>
        string.Join(", ", Enum.GetValues<DiffState>().Select(s => $"{FontDiff.Count(entries, s)} {FontDiff.StateName(s)}"));

    // ── Provenance ───────────────────────────────────────────────────────────

    public const string ProvenanceFormat = "tsharpvision-font-provenance";

    public const int ProvenanceVersion = 1;

    /// <summary>The provenance sidecar: versioned on its own, never read when a TVF is loaded.</summary>
    public static byte[] ProvenanceFile(TvfFont font, FontProvenance provenance, string fontPath, string fontSha256)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, JsonReport.WriterOptions))
        {
            w.WriteStartObject();
            w.WriteString("format", ProvenanceFormat);
            w.WriteNumber("version", ProvenanceVersion);
            w.WriteStartObject("font");
            w.WriteString("path", fontPath);
            w.WriteString("sha256", fontSha256);
            w.WriteString("family", font.Metadata.Family);
            w.WriteNumber("glyphs", font.Glyphs.Count);
            w.WriteNumber("unicodeEntries", font.Unicode.Count);
            w.WriteEndObject();
            Provenance(w, provenance, font);
            w.WriteEndObject();
        }
        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }

    public static void Provenance(Utf8JsonWriter w, FontProvenance provenance, TvfFont font)
    {
        w.WriteStartArray("glyphs");
        foreach ((int id, GlyphSource source) in provenance.Glyphs)
        {
            w.WriteStartObject();
            w.WriteNumber("id", id);
            w.WriteString("origin", FontProvenance.Name(source.Origin));
            w.WriteString("input", source.Input);
            if (source.SourceId is { } sourceId) w.WriteNumber("sourceId", sourceId);
            w.WriteString("operation", source.Operation);
            if (source.Construction is { } construction) Construction(w, construction);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("unicode");
        foreach ((int scalar, MappingRecord source) in provenance.Unicode)
        {
            w.WriteStartObject();
            w.WriteString("scalar", JsonReport.Scalar(scalar));
            if (font.Unicode.TryGetValue(scalar, out int glyph)) w.WriteNumber("glyph", glyph);
            w.WriteString("origin", FontProvenance.Name(source.Origin));
            w.WriteString("input", source.Input);
            w.WriteString("operation", source.Operation);
            if (source.Rule.Length > 0) w.WriteString("rule", source.Rule);
            if (source.Confidence.Length > 0) w.WriteString("confidence", source.Confidence);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    /// <summary>
    /// How a construction operation made a glyph: an optional object of the provenance sidecar and of reports. It
    /// was added in R1e.6 without changing the sidecar's version: readers of version 1 ignore what they do not know.
    /// </summary>
    public static void Construction(Utf8JsonWriter w, Glyphs.Construction construction)
    {
        w.WriteStartObject("construction");
        w.WriteString("kind", construction.Kind);
        w.WriteString("algorithm", construction.Algorithm);
        if (construction.Recipe.Length > 0) w.WriteString("recipe", construction.Recipe);
        w.WriteStartObject("parameters");
        foreach ((string name, string value) in construction.Parameters) w.WriteString(name, value);
        w.WriteEndObject();
        w.WriteStartArray("sources");
        foreach (Glyphs.ConstructionSource source in construction.Sources)
        {
            w.WriteStartObject();
            w.WriteString("font", source.Font);
            w.WriteNumber("glyph", source.GlyphId);
            if (source.Scalar is { } scalar) w.WriteString("scalar", JsonReport.Scalar(scalar));
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    /// <summary><c>blank-glyph</c> to <c>blankGlyph</c>.</summary>
    public static string Camel(string name)
    {
        var text = new System.Text.StringBuilder(name.Length);
        bool upper = false;
        foreach (char c in name)
        {
            if (c == '-') { upper = true; continue; }
            text.Append(text.Length == 0 ? char.ToLowerInvariant(c) : upper ? char.ToUpperInvariant(c) : c);
            upper = false;
        }
        return text.ToString();
    }
}
