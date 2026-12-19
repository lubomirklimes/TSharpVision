using System.Text;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Glyphs;

/// <summary>How a required character is, or could be, supplied.</summary>
internal enum CompletionSource
{
    /// <summary>Mapped to a glyph of the expected kind already.</summary>
    Present,
    /// <summary>A recipe makes it.</summary>
    Recipe,
    /// <summary>A named reference font has it, and it fits the cell.</summary>
    Reference,
    /// <summary>An explicit alias maps it to the glyph of another character.</summary>
    Alias,
    /// <summary>A blank glyph, for a character that is expected blank (a space).</summary>
    Blank,
    /// <summary>The accent composer makes it from its base letter and marks.</summary>
    Accent,
    /// <summary>A box-drawing, block, shade or symbol generator draws it.</summary>
    Generator,
    /// <summary>Nothing makes it: it must be drawn by hand, or given a recipe.</summary>
    Manual,
    /// <summary>It cannot be supplied in this font: a control or noncharacter, or a generator refuses the cell.</summary>
    Unsupported,
    /// <summary>It is mapped, but to a glyph that is not what the repertoire expects. It is reported and left alone.</summary>
    Conflicting,
}

/// <summary>One required character, how it would be supplied, and the glyph it would get.</summary>
/// <param name="Detail">What would be done or why not, for people.</param>
/// <param name="Glyph">The proposed glyph (preview), or null.</param>
/// <param name="Safe">Whether it is selected by default: actionable and nothing in it needs a look.</param>
internal sealed record CompletionItem(int Scalar, CompletionSource Source, string Detail, TvfGlyph? Glyph, bool Safe)
{
    public bool IsActionable => Source is CompletionSource.Recipe or CompletionSource.Reference or CompletionSource.Alias
        or CompletionSource.Blank or CompletionSource.Accent or CompletionSource.Generator;
}

/// <summary>The settings of a completion analysis.</summary>
/// <param name="References">Reference font names, in order of preference.</param>
/// <param name="Recipes">Recipes to use before anything else, or null.</param>
/// <param name="Aliases">Explicit aliases: a required character and the character whose glyph it shares.</param>
internal sealed record CompletionOptions(
    IReadOnlyList<string>? References = null,
    RecipeBook? Recipes = null,
    IReadOnlyDictionary<int, int>? Aliases = null,
    AccentOptions? Accent = null,
    GraphicOptions? Graphic = null,
    bool UseReferences = true,
    bool UseAccents = true,
    bool UseGenerators = true);

/// <summary>A completion plan: every required character, classified. Making a plan changes nothing.</summary>
internal sealed record CompletionPlan(TvfFont Font, Repertoire Repertoire, IReadOnlyList<CompletionItem> Items)
{
    public int Count(CompletionSource source) => Items.Count(i => i.Source == source);

    public IEnumerable<int> DefaultSelection => Items.Where(i => i.IsActionable && i.Safe).Select(i => i.Scalar);

    public static string Name(CompletionSource source) => source.ToString().ToLowerInvariant();
}

/// <summary>
/// Repertoire completion: analysis that classifies each required character, then a separate apply of the chosen
/// proposals. Existing glyphs and mappings are never changed, and nothing is mapped to a blank or unrelated glyph to
/// make the coverage look complete: a character nothing can make stays missing and is reported as manual work. The
/// result is structural completion only; whether the glyphs look right is a visual review, reported as pending.
/// </summary>
internal static class RepertoireCompletion
{
    /// <summary>Classifies every required character and previews the glyph of each actionable one.</summary>
    public static CompletionPlan Plan(FontSet fonts, Repertoire repertoire, CompletionOptions options)
    {
        (IReadOnlyList<CompletionItem> items, _) = Run(fonts, repertoire, options, null);
        return new CompletionPlan(fonts.Document, repertoire, items);
    }

    /// <summary>
    /// Applies the selected proposals (the safe ones when <paramref name="selected"/> is null) in one operation. Stages
    /// run in a fixed order: reference copies, blanks, generators, recipes, accents, aliases; so an accent can use a
    /// base letter a reference copy or recipe supplied. A selected character that cannot be made is reported.
    /// </summary>
    public static (CompletionPlan Plan, OperationResult Result) Apply(FontSet fonts, Repertoire repertoire, CompletionOptions options,
        IReadOnlyCollection<int>? selected)
    {
        CompletionPlan plan = Plan(fonts, repertoire, options);
        HashSet<int> chosen = [.. selected ?? plan.DefaultSelection];
        foreach (int scalar in chosen)
            if (plan.Items.FirstOrDefault(i => i.Scalar == scalar) is not { IsActionable: true } item)
                throw new GlyphOperationException("invalid-operation",
                    $"{GlyphRef.Describe(scalar)} cannot be selected: it is {(plan.Items.Any(i => i.Scalar == scalar) ? Describe(plan.Items.First(i => i.Scalar == scalar)) : "not in the repertoire")}.");
        (_, OperationResult result) = Run(fonts, repertoire, options, chosen);
        return (plan, result);
    }

    private static string Describe(CompletionItem item) => $"{CompletionPlan.Name(item.Source)} ({item.Detail})";

    // The whole pipeline; with chosen null every actionable character is made, to preview it.
    private static (IReadOnlyList<CompletionItem>, OperationResult) Run(FontSet fonts, Repertoire repertoire, CompletionOptions options,
        HashSet<int>? chosen)
    {
        TvfFont start = fonts.Document;
        CoverageResult coverage = CoverageResult.Analyze(start, repertoire);
        var items = new SortedDictionary<int, CompletionItem>();
        var missing = new List<int>();
        foreach (CoverageEntry entry in coverage.Entries)
        {
            switch (entry.State)
            {
                case CoverageState.Covered:
                    items[entry.Scalar] = new(entry.Scalar, CompletionSource.Present, $"glyph {entry.GlyphId}", null, false);
                    break;
                case CoverageState.Missing:
                    missing.Add(entry.Scalar);
                    break;
                default:
                    items[entry.Scalar] = new(entry.Scalar, CompletionSource.Conflicting,
                        $"mapped to glyph {entry.GlyphId}, which is {CoverageResult.StateName(entry.State)}; left as it is", null, false);
                    break;
            }
        }
        bool Wanted(int scalar) => chosen == null || chosen.Contains(scalar);
        var work = new FontWork(start);
        var recipeTargets = options.Recipes?.Recipes.Where(r => !r.Alternative).ToDictionary(r => r.Target, r => r) ?? [];
        IReadOnlyList<string> references = options.UseReferences ? options.References ?? [.. fonts.References.Keys.Order(StringComparer.Ordinal)] : [];
        var pending = new List<int>();

        // 1. Classify in order of preference; references are copied now, so later stages can read them.
        foreach (int scalar in missing)
        {
            if (Rune.IsControl(new Rune(scalar)) || MappingStatistics.IsNoncharacter(scalar))
            {
                items[scalar] = new(scalar, CompletionSource.Unsupported, "a control character or noncharacter is not drawn", null, false);
                continue;
            }
            if (options.Aliases?.TryGetValue(scalar, out int other) == true)
            {
                items[scalar] = new(scalar, CompletionSource.Alias, $"shares the glyph of {GlyphRef.Describe(other)}", null, true);
                pending.Add(scalar);
                continue;
            }
            if (recipeTargets.TryGetValue(scalar, out GlyphRecipe? recipe))
            {
                items[scalar] = new(scalar, CompletionSource.Recipe, $"recipe '{recipe.Id}' ({recipe.Op.ToString().ToLowerInvariant()})", null, true);
                pending.Add(scalar);
                continue;
            }
            if (Reference(fonts, references, scalar) is { } found)
            {
                items[scalar] = new(scalar, CompletionSource.Reference, found.Detail, found.Glyph, true);
                if (Wanted(scalar)) work.Put(scalar, found.Glyph, found.Construction, ExistingPolicy.Fail);
                continue;
            }
            if (repertoire.ExpectsBlank(scalar))
            {
                TvfGlyph blank = TvfGlyph.Blank(start.Width, start.Height);
                items[scalar] = new(scalar, CompletionSource.Blank, "a blank glyph: the repertoire expects this character blank", blank, true);
                if (Wanted(scalar)) work.Put(scalar, blank, Construction.Of("drawn", "blank"), ExistingPolicy.Fail);
                continue;
            }
            pending.Add(scalar);
        }

        // 2. Generators draw what they can.
        foreach (int scalar in pending.ToList())
        {
            if (items.ContainsKey(scalar) || !options.UseGenerators || GraphicGenerator.KindOf(scalar) is not { } kind) continue;
            pending.Remove(scalar);
            try
            {
                GeneratedGlyph made = GraphicGenerator.Generate(start, scalar, options.Graphic ?? new GraphicOptions());
                items[scalar] = new(scalar, CompletionSource.Generator,
                    $"{GraphicGenerator.Name(kind)} generator{(made.Notes.Count > 0 ? "; " + string.Join("; ", made.Notes) : "")}", made.Glyph, true);
                if (Wanted(scalar)) work.Put(scalar, made.Glyph, made.Construction, ExistingPolicy.Fail);
            }
            catch (GlyphOperationException ex)
            {
                items[scalar] = new(scalar, CompletionSource.Unsupported, ex.Message, null, false);
            }
        }

        // 3. Recipes, in their dependency order, against the font as it now is.
        if (options.Recipes is { } book)
        {
            string[] ids = [.. book.Recipes.Where(r => !r.Alternative && items.GetValueOrDefault(r.Target)?.Source == CompletionSource.Recipe && Wanted(r.Target)).Select(r => r.Id)];
            if (ids.Length > 0)
            {
                var set = new FontSet(work.Font, fonts.References);
                RecipeRun run = RecipeRunner.Run(set, book, ids, keepGoing: true);
                foreach (RecipeOutcome outcome in run.Outcomes)
                {
                    int scalar = outcome.Recipe.Target;
                    if (outcome.Status == "made" && outcome.Glyph != null)
                    {
                        items[scalar] = items[scalar] with { Glyph = outcome.Glyph, Detail = items[scalar].Detail + (outcome.Message.Length > 0 ? "; " + outcome.Message : "") };
                        if (outcome.Recipe.Op == RecipeOp.Alias) work.Alias(scalar, outcome.Id!.Value, ExistingPolicy.Fail);
                        else
                        {
                            Construction construction = run.Result.Constructions.GetValueOrDefault(outcome.Id!.Value)
                                ?? Construction.Of("composed", "recipe", sources: []).WithRecipe(outcome.Recipe.Id);
                            work.Put(scalar, outcome.Glyph, construction, ExistingPolicy.Fail);
                        }
                    }
                    else
                    {
                        items[scalar] = items[scalar] with { Source = CompletionSource.Manual, Safe = false, Detail = $"recipe '{outcome.Recipe.Id}' {outcome.Status}: {outcome.Message}" };
                        if (chosen != null) work.Note("not-made", FontWork.Scalar(scalar), items[scalar].Detail);
                    }
                }
            }
        }

        // 4. Accented letters, now that base letters from references and recipes are in place.
        foreach (int scalar in pending.ToList())
        {
            if (items.ContainsKey(scalar)) continue;
            if (!options.UseAccents || AccentComposer.Decompose(scalar) == null) continue;
            pending.Remove(scalar);
            AccentProposal proposal = AccentComposer.Make(new FontSet(work.Font, fonts.References), scalar, null, null, options.Accent ?? new AccentOptions());
            if (proposal.Glyph is { } glyph && proposal.Construction is { } construction)
            {
                items[scalar] = new(scalar, CompletionSource.Accent, proposal.Note, glyph, proposal.IsSafe);
                if (Wanted(scalar)) work.Put(scalar, glyph, construction, ExistingPolicy.Fail);
                if (!proposal.IsSafe && chosen != null && chosen.Contains(scalar)) work.Note("check", FontWork.Scalar(scalar), proposal.Note);
            }
            else
            {
                items[scalar] = new(scalar, CompletionSource.Manual, proposal.Note, null, false);
                if (chosen != null && chosen.Contains(scalar)) work.Note("not-made", FontWork.Scalar(scalar), proposal.Note);
            }
        }

        // 5. Aliases last: they may point at a glyph an earlier stage made.
        foreach (int scalar in pending.ToList())
        {
            if (items.GetValueOrDefault(scalar)?.Source != CompletionSource.Alias) continue;
            pending.Remove(scalar);
            int other = options.Aliases![scalar];
            if (!work.Font.Unicode.TryGetValue(other, out int id))
            {
                items[scalar] = items[scalar] with { Source = CompletionSource.Manual, Safe = false, Detail = $"the alias source {GlyphRef.Describe(other)} is not mapped" };
                if (chosen != null && chosen.Contains(scalar)) work.Note("not-made", FontWork.Scalar(scalar), items[scalar].Detail);
                continue;
            }
            items[scalar] = items[scalar] with { Glyph = work.Font.Glyphs[id] };
            if (Wanted(scalar)) work.Alias(scalar, id, ExistingPolicy.Fail);
        }

        foreach (int scalar in pending)
            if (!items.ContainsKey(scalar))
                items[scalar] = new(scalar, CompletionSource.Manual, "nothing makes it: draw it, give it a recipe or a reference font", null, false);
        if (chosen != null)
        {
            foreach (CompletionItem item in items.Values.Where(i => i.Source == CompletionSource.Conflicting))
                work.Note("conflicting", FontWork.Scalar(item.Scalar), item.Detail);
            int manual = items.Values.Count(i => i.Source is CompletionSource.Manual or CompletionSource.Unsupported);
            if (manual > 0) work.Note("incomplete", "", $"{manual} required character(s) still need manual work.");
            work.Note("visual-review", "", "The repertoire is structurally complete for what was applied; the glyphs still need a visual review.");
        }
        return ([.. items.Values], work.Result());
    }

    private static (TvfGlyph Glyph, Construction Construction, string Detail)? Reference(FontSet fonts, IReadOnlyList<string> references, int scalar)
    {
        TvfFont target = fonts.Document;
        foreach (string name in references)
        {
            TvfFont font = fonts.Font(name);
            if (!font.Unicode.TryGetValue(scalar, out int id)) continue;
            TvfGlyph glyph = font.Glyphs[id];
            if (glyph.IsBlank && !Rune.IsWhiteSpace(new Rune(scalar))) continue;
            TvfGlyph? fitted = font.Width == target.Width && font.Height == target.Height && font.Baseline == target.Baseline
                ? glyph : FontEdits.TryFit(glyph, font.Baseline, target.Width, target.Height, target.Baseline);
            if (fitted == null) continue;
            var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
            {
                ["fit"] = ReferenceEquals(fitted, glyph) ? "same cell" : $"{font.Width}x{font.Height} baseline {font.Baseline} placed in {target.Width}x{target.Height} baseline {target.Baseline}",
            };
            return (fitted, Construction.Of("copied", "reference", parameters, [new ConstructionSource(name, id, scalar)]),
                $"copied from {name} glyph {id}{(ReferenceEquals(fitted, glyph) ? "" : " (placed on the baseline)")}");
        }
        return null;
    }
}

/// <summary>Similarity of two glyphs, by several measures. It informs a person; it never assigns a mapping.</summary>
/// <param name="Hamming">Pixels that differ.</param>
/// <param name="IoU">Shared ink over combined ink; 1 when both are blank, 0 when one is.</param>
/// <param name="Shift">The translation of the second glyph, within the search radius, with the fewest differing pixels.</param>
/// <param name="ShiftedHamming">Differing pixels after that translation.</param>
internal sealed record GlyphMatch(int Font, int Id, int? Scalar, bool Equal, int Hamming, double IoU, InkBox? Box, (int X, int Y) Shift, int ShiftedHamming);

internal static class GlyphSimilarity
{
    public const int MaxRadius = 4;
    public const long MaxComparisons = 4_000_000;

    public static double IoU(TvfGlyph a, TvfGlyph b)
    {
        int both = Bitmaps.Overlap(a, b), union = Bitmaps.Count(a) + Bitmaps.Count(b) - both;
        return union == 0 ? 1.0 : (double)both / union;
    }

    /// <summary>The fewest differing pixels over translations of <paramref name="b"/> within the radius; ink moved out counts as differing.</summary>
    public static ((int X, int Y) Shift, int Hamming) BestShift(TvfGlyph a, TvfGlyph b, int radius)
    {
        (int, int) best = (0, 0);
        int bestScore = Bitmaps.Distance(a, b);
        for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                int score = 0;
                for (int y = 0; y < a.Height; y++)
                    for (int x = 0; x < a.Width; x++)
                        if (a[x, y] != b[x - dx, y - dy]) score++;
                // Ink of b that leaves the cell.
                for (int y = 0; y < b.Height; y++)
                    for (int x = 0; x < b.Width; x++)
                        if (b[x, y] && ((uint)(x + dx) >= (uint)a.Width || (uint)(y + dy) >= (uint)a.Height)) score++;
                if (score < bestScore || (score == bestScore && (Math.Abs(dx) + Math.Abs(dy)) < Math.Abs(best.Item1) + Math.Abs(best.Item2)))
                    (bestScore, best) = (score, (dx, dy));
            }
        return (best, bestScore);
    }

    /// <summary>
    /// The glyphs of <paramref name="candidates"/> most like <paramref name="target"/>, best first (fewest differing
    /// pixels after the best shift, then IoU, then lowest glyph ID): deterministic and bounded. Glyphs of another cell
    /// are placed on the baseline first; those that do not fit are left out. The radius shrinks when the comparisons
    /// would exceed the budget, and the second value says the radius used.
    /// </summary>
    public static (IReadOnlyList<GlyphMatch> Matches, int Radius) Rank(TvfGlyph target, int targetBaseline, TvfFont candidates, int radius, int top,
        int exclude = -1, int fontIndex = 0)
    {
        radius = Math.Clamp(radius, 0, MaxRadius);
        long cells = (long)target.Width * target.Height * Math.Max(1, candidates.Glyphs.Count);
        while (radius > 0 && cells * (2 * radius + 1) * (2 * radius + 1) > MaxComparisons) radius--;
        var matches = new List<GlyphMatch>();
        ILookup<int, int> scalars = candidates.Unicode.ToLookup(e => e.Value, e => e.Key);
        foreach ((int id, TvfGlyph glyph) in candidates.Glyphs)
        {
            if (id == exclude) continue;
            TvfGlyph? b = Bitmaps.SameSize(glyph, target) && candidates.Baseline == targetBaseline
                ? glyph : FontEdits.TryFit(glyph, candidates.Baseline, target.Width, target.Height, targetBaseline);
            if (b == null) continue;
            int hamming = Bitmaps.Distance(target, b);
            ((int, int) shift, int shifted) = radius == 0 || hamming == 0 ? ((0, 0), hamming) : BestShift(target, b, radius);
            matches.Add(new GlyphMatch(fontIndex, id, scalars[id].Order().Select(s => (int?)s).FirstOrDefault(), hamming == 0, hamming, IoU(target, b), Bitmaps.Ink(b), shift, shifted));
        }
        return ([.. matches.OrderBy(m => m.ShiftedHamming).ThenByDescending(m => m.IoU).ThenBy(m => m.Hamming).ThenBy(m => m.Id).Take(Math.Clamp(top, 1, 100))], radius);
    }
}

/// <summary>Provenance for the results of construction operations.</summary>
internal static class ConstructionProvenance
{
    /// <summary>The provenance after an operation, with each new or changed glyph's construction recorded.</summary>
    public static FontProvenance Follow(FontProvenance provenance, OperationResult result, string document, string operation) =>
        provenance.Follow(result.Before, result.Font,
            id => result.Constructions.TryGetValue(id, out Construction? c)
                ? new GlyphSource(OriginOf(c, document, id), Input(c, document), c.Sources.Count == 1 ? c.Sources[0].GlyphId : null, operation, c)
                : new GlyphSource(GlyphOrigin.Modified, document, id, operation),
            (scalar, id) => new MappingRecord(result.Added.Any(a => a.Id == id) || result.Constructions.ContainsKey(id)
                ? MappingOrigin.Constructed : MappingOrigin.Alias, document, operation));

    public static GlyphOrigin OriginOf(Construction c, string document, int id) => c.Kind switch
    {
        "generated" => GlyphOrigin.Generated,
        "copied" when c.Sources.Count == 1 && c.Sources[0].Font != FontSet.DocumentName => GlyphOrigin.Imported,
        "transformed" when c.Sources.Count == 1 && c.Sources[0].Font == FontSet.DocumentName && c.Sources[0].GlyphId == id => GlyphOrigin.Modified,
        _ => GlyphOrigin.Constructed,
    };

    private static string Input(Construction c, string document) =>
        c.Sources.Count == 1 && c.Sources[0].Font != FontSet.DocumentName ? c.Sources[0].Font : document;
}
