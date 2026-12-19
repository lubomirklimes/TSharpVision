using System.Security.Cryptography;
using System.Text.Json;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Glyphs;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Cli;

/// <summary>
/// The glyph construction commands: --transform, --compose, --generate, --recipes, --complete and --similar. Each one
/// is a call of the shared glyph operations, with the output, overwrite, conflict and clipping policies explicit.
/// </summary>
internal static partial class Commands
{
    private static readonly string[] s_commonValued = ["--report", "--provenance"];
    private static readonly string[] s_commonFlags = ["--json", "--overwrite", "--dry-run"];

    /// <summary>A glyph operation argument parsed before anything runs: a mistake there is a usage error.</summary>
    private static T Usage<T>(Func<T> parse)
    {
        try { return parse(); }
        catch (GlyphOperationException ex) when (ex.Code is "invalid-operation" or "invalid-recipe") { throw new CliUsageException(ex.Message); }
    }

    internal static ExistingPolicy ParseExisting(string text) => text switch
    {
        "skip" => ExistingPolicy.Skip,
        "fail" => ExistingPolicy.Fail,
        "replace" => ExistingPolicy.Replace,
        _ => throw new CliUsageException($"--on-existing takes skip, fail or replace; not '{text}'."),
    };

    internal static string ReferenceName(string name) =>
        name.Length is >= 1 and <= 40 && char.IsAsciiLetterOrDigit(name[0]) && name != FontSet.DocumentName
        && name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '_' or '.')
            ? name : throw new CliUsageException($"'{name}' is not a reference name: 1-40 characters a-z, 0-9, '-', '_' and '.', not 'document'.");

    private static Dictionary<string, TvfFont> LoadReferences(CliContext context, JsonReport report, OutputFiles outputs, IReadOnlyList<string> specs)
    {
        var references = new Dictionary<string, TvfFont>(StringComparer.Ordinal);
        foreach (string spec in specs)
        {
            int eq = spec.IndexOf('=');
            if (eq <= 0) throw new CliUsageException($"--reference takes NAME=FONT.tvf; not '{spec}'.");
            string name = ReferenceName(spec[..eq]);
            if (references.ContainsKey(name)) throw new CliUsageException($"Two references are named '{name}'.");
            references[name] = LoadFont(context, report, outputs, spec[(eq + 1)..], "reference").Font;
        }
        return references;
    }

    /// <summary>Saves the result font and, when asked, its provenance sidecar: both or neither.</summary>
    private static void SaveConstructed(CliContext context, JsonReport report, OutputFiles outputs, CliArgs args, string path, LoadedFont input,
        OperationResult result, string operation)
    {
        if (!TvfFormat.IsTvfPath(path)) throw new CliUsageException("The output name must end in .tvf.");
        byte[] bytes = result.Font.ToArray();
        outputs.Add(CliPaths.Display(path), CliPaths.Resolve(path, context.Directory), bytes, "font");
        if (args.Value("--provenance") is { } sidecar)
        {
            if (!sidecar.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) throw new CliUsageException("--provenance must end in .json.");
            FontProvenance provenance = ConstructionProvenance.Follow(
                FontProvenance.Opened(input.Font, input.Display, "open"), result, input.Display, operation);
            outputs.Add(CliPaths.Display(sidecar), CliPaths.Resolve(sidecar, context.Directory),
                OperationReports.ProvenanceFile(result.Font, provenance, CliPaths.Display(path), Convert.ToHexStringLower(SHA256.HashData(bytes))), "provenance");
        }
        outputs.Commit(args.Flag("--overwrite"));
        report.Outputs.AddRange(outputs.Identities);
    }

    private static int Finish(CliContext context, JsonReport report, OutputFiles outputs, CliArgs args, string? output, LoadedFont input,
        OperationResult result, string operation, Action<string> say, Action<Utf8JsonWriter>? extra = null)
    {
        foreach (OperationFinding f in result.Findings.Where(f => f.IsWarning))
            report.Warnings.Add(new Finding(f.Code, ConstructionReports.Finding(f)));
        bool dryRun = args.Flag("--dry-run");
        report.Result = w =>
        {
            w.WriteBoolean("dryRun", dryRun);
            ConstructionReports.Result(w, result);
            extra?.Invoke(w);
        };
        foreach (string line in ConstructionReports.Text(result)) say(line);
        if (!dryRun && output != null)
        {
            SaveConstructed(context, report, outputs, args, output, input, result, operation);
            say(FontTasks.Describe(result.Font).First());
        }
        return ExitCode.Success;
    }

    // ── transform ────────────────────────────────────────────────────────────

    public static int Transform(CliContext context, string[] all)
    {
        CliArgs args = CliArgs.Parse(all, 1, [.. s_commonValued, "--op", "--glyphs", "--overflow", "--cell-pad"], s_commonFlags, ["--op"]);
        bool dryRun = args.Flag("--dry-run");
        args.Expect(dryRun ? 1 : 2, 2, "--transform takes a font and an output .tvf (or --dry-run), with --op STEP and --glyphs SELECTION.");
        IReadOnlyList<GlyphTransform> steps = Usage(() => GlyphTransform.ParseAll(args.Values("--op")));
        int[]? pad = args.Value("--cell-pad") is { } p ? ParsePad(p) : null;
        if (steps.Count == 0 && pad == null) throw new CliUsageException("--transform needs at least one --op STEP or --cell-pad.");
        if (steps.Count > 0 && args.Value("--glyphs") == null) throw new CliUsageException("--transform needs --glyphs: all, #ID, U+XXXX, ranges or chars:TEXT.");
        if (args.Value("--glyphs") is { } selection) Usage(() => GlyphSelection.Check(selection));
        OverflowPolicy overflow = Usage(() => GlyphTransforms.ParseOverflow(args.Choice("--overflow", "reject", "reject", "clip")));
        return Execute(context, args, "transform", (report, outputs, say) =>
        {
            LoadedFont input = LoadFont(context, report, outputs, args.Positional[0], "font");
            TvfFont font = input.Font;
            OperationResult? padded = null;
            if (pad != null)
            {
                padded = GlyphTransforms.PadCell(font, pad[0], pad[1], pad[2], pad[3], overflow);
                font = padded.Font;
            }
            OperationResult result = steps.Count == 0 ? padded!
                : GlyphTransforms.Apply(font, GlyphSelection.Glyphs(font, args.Value("--glyphs")!), steps, overflow);
            if (padded != null && steps.Count > 0)
                result = result with { Before = input.Font, Findings = [.. padded.Findings, .. result.Findings] };
            return Finish(context, report, outputs, args, dryRun ? null : args.Positional[1], input, result, "transform", say);
        });

        static int[] ParsePad(string text)
        {
            string[] parts = text.Split(',');
            if (parts.Length != 4) throw new CliUsageException("--cell-pad takes LEFT,TOP,RIGHT,BOTTOM pixels, negative to remove.");
            return [.. parts.Select(t => CliArgs.ParseNumber(t, "--cell-pad"))];
        }
    }

    // ── compose ──────────────────────────────────────────────────────────────

    public static int Compose(CliContext context, string[] all)
    {
        CliArgs args = CliArgs.Parse(all, 1, [.. s_commonValued, "--target", "--component", "--reference", "--overflow", "--on-existing"],
            [.. s_commonFlags, "--alternative"], ["--component", "--reference"]);
        bool dryRun = args.Flag("--dry-run");
        args.Expect(dryRun ? 1 : 2, 2, "--compose takes a font and an output .tvf (or --dry-run), with --target CHAR and --component SPEC.");
        int target = Usage(() => GlyphRef.Parse(args.Value("--target") ?? throw new CliUsageException("--compose needs --target CHAR.")).Scalar
            ?? throw new CliUsageException("--target is a character, not a glyph ID."));
        IReadOnlyList<GlyphComponent> components = Usage(() => args.Values("--component").Select(GlyphCompose.ParseComponent).ToList());
        if (components.Count == 0) throw new CliUsageException("--compose needs at least one --component.");
        OverflowPolicy overflow = Usage(() => GlyphTransforms.ParseOverflow(args.Choice("--overflow", "reject", "reject", "clip")));
        ExistingPolicy existing = ParseExisting(args.Value("--on-existing") ?? "fail");
        return Execute(context, args, "compose", (report, outputs, say) =>
        {
            LoadedFont input = LoadFont(context, report, outputs, args.Positional[0], "font");
            var fonts = new FontSet(input.Font, LoadReferences(context, report, outputs, args.Values("--reference")));
            TvfFont font = input.Font;
            Composed composed = GlyphCompose.Compose(fonts, font.Width, font.Height, font.Baseline, components, overflow);
            var parameters = components.Select((c, i) => KeyValuePair.Create($"component{i + 1:D2}", RecipeBook.ComponentText(c)))
                .Append(KeyValuePair.Create("overflow", GlyphTransforms.Name(overflow)));
            var work = new FontWork(font);
            Construction construction = Construction.Of("composed", "compose", parameters, composed.Sources);
            foreach (string note in composed.Notes) work.Note("note", FontWork.Scalar(target), note);
            if (composed.Clipped > 0) work.Note("clipped", FontWork.Scalar(target), $"{composed.Clipped} pixel(s) were clipped (overflow clip).");
            if (args.Flag("--alternative")) work.Add(composed.Glyph, construction, []);
            else work.Put(target, composed.Glyph, construction, existing);
            return Finish(context, report, outputs, args, dryRun ? null : args.Positional[1], input, work.Result(), "compose", say);
        });
    }

    // ── generate ─────────────────────────────────────────────────────────────

    public static int Generate(CliContext context, string[] all)
    {
        CliArgs args = CliArgs.Parse(all, 1,
            [.. s_commonValued, "--kind", "--chars", "--on-existing", "--geometry-from", "--line", "--thickness", "--gap", "--heavy", "--tile",
                "--phase", "--margin", "--stroke", "--head", "--room", "--reference", "--mark-font", "--gap-above"],
            [.. s_commonFlags, "--allow-seam", "--accept-unsafe", "--skip-refused", "--allow-touch"], ["--reference"]);
        bool dryRun = args.Flag("--dry-run");
        args.Expect(dryRun ? 1 : 2, 2, "--generate takes a font and an output .tvf (or --dry-run), with --kind box|blocks|shades|symbols|accents.");
        string kindText = args.Value("--kind") ?? throw new CliUsageException("--generate needs --kind box, blocks, shades, symbols or accents.");
        bool accents = kindText == "accents";
        GraphicKind kind = accents ? GraphicKind.Box : Usage(() => GraphicGenerator.ParseKind(kindText));
        ExistingPolicy existing = ParseExisting(args.Value("--on-existing") ?? "skip");
        IReadOnlyList<int>? chars = args.Value("--chars") is { } c ? Usage(() => GlyphSelection.Scalars(c, accents ? null : GraphicGenerator.Supported(kind))) : null;
        if (accents && chars == null) throw new CliUsageException("--generate --kind accents needs --chars, such as czech-slovak or chars:čďť.");
        if (!accents && chars?.Where(s => !GraphicGenerator.Supported(kind).Contains(s)).ToList() is { Count: > 0 } other)
            throw new CliUsageException($"The {kindText} generator does not draw {GlyphSelection.Describe(other)}.");
        // The same bounds as a batch step: values beyond a cell are refused before anything is read.
        int Bounded(int value, string name, int min) => value >= min && value <= TvfFormat.MaxSide ? value
            : throw new CliUsageException($"{name} takes {min} to {TvfFormat.MaxSide}, not {value}.");
        (int, int)? Pair(string name, int min) => args.Value(name) is { } v && v.Split(',') is { Length: 2 } parts
            ? (Bounded(CliArgs.ParseNumber(parts[0], name), name, min), Bounded(CliArgs.ParseNumber(parts[1], name), name, min))
            : args.Value(name) == null ? null : throw new CliUsageException($"{name} takes two numbers, such as 4,3.");
        int? Single(string name, int min) => args.Number(name) is { } n ? Bounded(n, name, min) : null;
        (int, int)? line = Pair("--line", 0), thickness = Pair("--thickness", 1), phase = Pair("--phase", 0);
        int? gap = Single("--gap", 0), heavy = Single("--heavy", 1), margin = Single("--margin", 0), stroke = Single("--stroke", 0),
            head = Single("--head", 0), gapAbove = Single("--gap-above", 0);
        if (heavy > 8) throw new CliUsageException("--heavy takes 1 to 8.");
        if (args.Value("--tile") is { } tileArt) Usage(() => Bitmaps.Piece(tileArt.Split('/')));
        RoomPolicy room = args.Choice("--room", "shift", "reject", "shift", "elide") switch
        {
            "reject" => RoomPolicy.Reject,
            "elide" => RoomPolicy.Elide,
            _ => RoomPolicy.Shift,
        };
        return Execute(context, args, "generate", (report, outputs, say) =>
        {
            LoadedFont input = LoadFont(context, report, outputs, args.Positional[0], "font");
            var references = LoadReferences(context, report, outputs, args.Values("--reference"));
            var fonts = new FontSet(input.Font, references);
            OperationResult result;
            if (accents)
            {
                string? markFont = args.Value("--mark-font");
                if (markFont != null && !references.ContainsKey(markFont)) throw new CliUsageException($"--mark-font names a --reference; '{markFont}' is none.");
                var options = new AccentOptions(room, gapAbove ?? 1, args.Flag("--allow-touch"), MarkFont: markFont);
                IReadOnlyList<AccentProposal> proposals = AccentComposer.Propose(fonts, chars!, options, includeMapped: existing != ExistingPolicy.Skip);
                var refused = proposals.Where(p => p.Glyph == null || (!p.IsSafe && !args.Flag("--accept-unsafe"))).ToList();
                foreach (int skipped in chars!.Where(s => existing == ExistingPolicy.Skip && input.Font.Unicode.ContainsKey(s)))
                    report.Warnings.Add(new Finding("kept-existing", $"{GlyphRef.Describe(skipped)} is already mapped; it was kept."));
                if (refused.Count > 0 && !args.Flag("--skip-refused"))
                {
                    report.Result = w => ConstructionReports.Accents(w, proposals);
                    foreach (AccentProposal p in refused) say($"{(p.Glyph == null ? "refused" : "needs --accept-unsafe")}: {ConstructionReports.Named(p)}");
                    throw new CliFailure(refused.Any(p => p.Glyph == null) ? "no-room" : "check",
                        $"{refused.Count} accented letter(s) were not made: {GlyphSelection.Describe(refused.Select(p => p.Scalar))}. Nothing was written; "
                        + "see the alternatives above, or --skip-refused to write the others.", ExitCode.CheckFailed);
                }
                foreach (AccentProposal p in refused) report.Warnings.Add(new Finding("refused", ConstructionReports.Named(p)));
                result = AccentComposer.Apply(input.Font, proposals.Except(refused), existing);
                return Finish(context, report, outputs, args, dryRun ? null : args.Positional[1], input, result, "generate accents", say,
                    w => ConstructionReports.Accents(w, proposals));
            }
            TvfFont? geometryFrom = args.Value("--geometry-from") is { } g ? LoadFont(context, report, outputs, g, "geometry").Font : null;
            var settings = new BoxGeometry.Settings(line?.Item1, line?.Item2, thickness?.Item1, thickness?.Item2, gap, heavy ?? 2);
            var graphic = new GraphicOptions(existing, settings, geometryFrom,
                args.Value("--tile") is { } tile && chars is { Count: 1 } ? new Dictionary<int, string> { [chars[0]] = tile }
                    : args.Value("--tile") != null ? throw new CliUsageException("--tile applies to one shade: give --chars with one shade character.") : null,
                phase ?? (0, 0), args.Flag("--allow-seam"),
                new SymbolOptions(margin ?? 0, stroke ?? 0, head ?? 0));
            result = GraphicGenerator.Apply(input.Font, kind, chars, graphic);
            return Finish(context, report, outputs, args, dryRun ? null : args.Positional[1], input, result, $"generate {GraphicGenerator.Name(kind)}", say);
        });
    }

    // ── recipes ──────────────────────────────────────────────────────────────

    public static int Recipes(CliContext context, string[] all)
    {
        CliArgs args = CliArgs.Parse(all, 1, [.. s_commonValued, "--reference", "--only"], [.. s_commonFlags, "--keep-going"], ["--reference", "--only"]);
        bool dryRun = args.Flag("--dry-run");
        args.Expect(dryRun ? 2 : 3, 3, "--recipes takes a font, a recipe file and an output .tvf (or --dry-run).");
        return Execute(context, args, "recipes", (report, outputs, say) =>
        {
            LoadedFont input = LoadFont(context, report, outputs, args.Positional[0], "font");
            RecipeBook book = ReadRecipes(context, report, outputs, args.Positional[1]);
            var fonts = new FontSet(input.Font, LoadReferences(context, report, outputs, args.Values("--reference")));
            IReadOnlyList<string>? only = args.Values("--only") is { Count: > 0 } ids ? ids : null;
            RecipeRun run = RecipeRunner.Run(fonts, book, only, args.Flag("--keep-going"));
            foreach (RecipeOutcome o in run.Outcomes) say($"{o.Recipe.Id} {GlyphRef.Describe(o.Recipe.Target)}: {o.Status}{(o.Message.Length > 0 ? " - " + o.Message : "")}");
            int code = Finish(context, report, outputs, args, dryRun ? null : args.Positional[2], input, run.Result, "recipes", say,
                w => ConstructionReports.Recipes(w, run));
            return run.Failed ? ExitCode.CheckFailed : code;
        });
    }

    private static RecipeBook ReadRecipes(CliContext context, JsonReport report, OutputFiles outputs, string path)
    {
        AddInput(context, report, outputs, path, "recipes");
        return RecipeBook.ReadFile(CliPaths.Resolve(path, context.Directory), CliPaths.Display(path));
    }

    // ── complete ─────────────────────────────────────────────────────────────

    public static int Complete(CliContext context, string[] all)
    {
        CliArgs args = CliArgs.Parse(all, 1, [.. s_commonValued, "--reference", "--recipes", "--alias", "--select", "--room"],
            [.. s_commonFlags, "--plan", "--no-references", "--no-accents", "--no-generators", "--require-complete", "--accept-unsafe"],
            ["--reference", "--alias"]);
        bool plan = args.Flag("--plan");
        if (plan) args.Expect(2, 2, "--complete --plan takes a font and a repertoire file.");
        else args.Expect(args.Flag("--dry-run") ? 2 : 3, 3, "--complete takes a font, a repertoire file and an output .tvf (or --plan, or --dry-run).");
        var aliases = new Dictionary<int, int>();
        foreach (string spec in args.Values("--alias"))
        {
            string[] parts = spec.Split('=');
            if (parts.Length != 2) throw new CliUsageException($"--alias takes CHAR=CHAR, such as U+00A0=U+0020; not '{spec}'.");
            int from = Usage(() => FontEditsScalar(parts[0])), to = Usage(() => FontEditsScalar(parts[1]));
            aliases[from] = to;
        }
        RoomPolicy room = args.Choice("--room", "shift", "reject", "shift", "elide") switch
        {
            "reject" => RoomPolicy.Reject,
            "elide" => RoomPolicy.Elide,
            _ => RoomPolicy.Shift,
        };
        return Execute(context, args, plan ? "complete-plan" : "complete", (report, outputs, say) =>
        {
            LoadedFont input = LoadFont(context, report, outputs, args.Positional[0], "font");
            AddInput(context, report, outputs, args.Positional[1], "repertoire");
            Repertoire repertoire = Repertoire.ReadFile(CliPaths.Resolve(args.Positional[1], context.Directory));
            var references = LoadReferences(context, report, outputs, args.Values("--reference"));
            RecipeBook? book = args.Value("--recipes") is { } r ? ReadRecipes(context, report, outputs, r) : null;
            var options = new CompletionOptions([.. references.Keys], book, aliases, new AccentOptions(room), null,
                !args.Flag("--no-references"), !args.Flag("--no-accents"), !args.Flag("--no-generators"));
            var fonts = new FontSet(input.Font, references);
            CompletionPlan analysis = RepertoireCompletion.Plan(fonts, repertoire, options);
            foreach (string line in ConstructionReports.PlanText(analysis)) say(line);
            if (plan)
            {
                report.Result = w => ConstructionReports.Plan(w, analysis);
                return ExitCode.Success;
            }
            IReadOnlyCollection<int>? selected = null;
            if (args.Value("--select") is { } s)
                selected = Usage(() => GlyphSelection.Scalars(s, [.. analysis.Items.Where(i => i.IsActionable).Select(i => i.Scalar)]));
            else if (args.Flag("--accept-unsafe"))
                selected = [.. analysis.Items.Where(i => i.IsActionable).Select(i => i.Scalar)];
            (_, OperationResult result) = RepertoireCompletion.Apply(fonts, repertoire, options, selected);
            CoverageResult after = CoverageResult.Analyze(result.Font, repertoire);
            // A completion that --require-complete rejects writes nothing, as a failed check in a batch does.
            bool incomplete = args.Flag("--require-complete") && !after.Complete;
            int code = Finish(context, report, outputs, args, args.Flag("--dry-run") || incomplete ? null : args.Positional[2], input, result, "complete", say, w =>
            {
                ConstructionReports.Plan(w, analysis);
                OperationReports.Coverage(w, after);
            });
            say($"after completion: {after.Count(CoverageState.Covered)} of {after.Required} required characters covered");
            if (incomplete)
            {
                report.Errors.Add(new Finding("missing-required", $"{after.Problems.Count()} required characters are still not covered; nothing was written."));
                return ExitCode.CheckFailed;
            }
            return code;
        });

        static int FontEditsScalar(string text)
        {
            try { return FontEdits.ParseScalar(text); }
            catch (FontEditException ex) { throw new GlyphOperationException("invalid-operation", ex.Message); }
        }
    }

    // ── similar ──────────────────────────────────────────────────────────────

    public static int Similar(CliContext context, string[] all)
    {
        CliArgs args = CliArgs.Parse(all, 1, ["--report", "--in", "--shift", "--top"], ["--json", "--overwrite"]);
        args.Expect(2, 2, "--similar takes a font and a glyph (a character, U+XXXX or #ID).");
        GlyphRef glyphRef = Usage(() => GlyphRef.Parse(args.Positional[1]));
        int radius = args.Number("--shift") ?? 1, top = args.Number("--top") ?? 5;
        if (radius is < 0 or > GlyphSimilarity.MaxRadius) throw new CliUsageException($"--shift takes 0-{GlyphSimilarity.MaxRadius}.");
        if (top is < 1 or > 100) throw new CliUsageException("--top takes 1-100.");
        return Execute(context, args, "similar", (report, outputs, say) =>
        {
            LoadedFont input = LoadFont(context, report, outputs, args.Positional[0], "font");
            LoadedFont other = args.Value("--in") is { } path ? LoadFont(context, report, outputs, path, "candidates") : input;
            (_, int id, TvfGlyph glyph) = glyphRef.Resolve(new FontSet(input.Font));
            (IReadOnlyList<GlyphMatch> matches, int used) = GlyphSimilarity.Rank(glyph, input.Font.Baseline, other.Font, radius, top,
                ReferenceEquals(other, input) ? id : -1);
            if (used < radius) report.Warnings.Add(new Finding("bounded", $"The shift search was reduced to {used} pixel(s) to stay within the comparison budget."));
            say($"glyphs most like {glyphRef} (glyph {id}) in {other.Display}; a suggestion only, nothing is mapped:");
            foreach (GlyphMatch m in matches)
                say($"  #{m.Id}{(m.Scalar is { } s ? " " + GlyphRef.Describe(s) : "")}: {m.Hamming} px differ, IoU {m.IoU.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)}"
                    + (m.Shift != (0, 0) ? $", {m.ShiftedHamming} px after shifting {m.Shift.X},{m.Shift.Y}" : "") + (m.Equal ? " (identical)" : ""));
            report.Result = w => ConstructionReports.Similar(w, id, used, matches);
            return ExitCode.Success;
        });
    }
}

/// <summary>The JSON and text of construction results, shared by the commands and batches.</summary>
internal static class ConstructionReports
{
    public static void Result(Utf8JsonWriter w, OperationResult result)
    {
        JsonReport.Font(w, "before", result.Before);
        JsonReport.Font(w, "after", result.Font);
        w.WriteStartArray("changed");
        foreach (GlyphChange c in result.Changed)
        {
            w.WriteStartObject();
            w.WriteNumber("id", c.Id);
            w.WriteNumber("pixelsChanged", Bitmaps.SameSize(c.Before, c.After) ? Bitmaps.Distance(c.Before, c.After) : c.After.Width * c.After.Height);
            if (c.Clipped > 0) w.WriteNumber("clipped", c.Clipped);
            if (c.Removed > 0) w.WriteNumber("removed", c.Removed);
            if (result.Constructions.TryGetValue(c.Id, out Construction? construction)) OperationReports.Construction(w, construction);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("added");
        foreach (GlyphAddition a in result.Added)
        {
            w.WriteStartObject();
            w.WriteNumber("id", a.Id);
            JsonReport.Scalars(w, "scalars", a.Scalars);
            w.WriteNumber("ink", Bitmaps.Count(a.Glyph));
            if (result.Constructions.TryGetValue(a.Id, out Construction? construction)) OperationReports.Construction(w, construction);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("mappings");
        foreach (MappingChange m in result.Mappings)
        {
            w.WriteStartObject();
            w.WriteString("scalar", JsonReport.Scalar(m.Scalar));
            if (m.Before is { } before) w.WriteNumber("before", before);
            w.WriteNumber("glyph", m.After);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("findings");
        foreach (OperationFinding f in result.Findings)
        {
            w.WriteStartObject();
            w.WriteString("code", f.Code);
            if (f.Subject.Length > 0) w.WriteString("subject", f.Subject);
            w.WriteString("message", f.Message);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    public static IEnumerable<string> Text(OperationResult result)
    {
        yield return $"{result.Changed.Count} glyph(s) changed, {result.Added.Count} added, {result.Mappings.Count} mapping(s) made";
        foreach (OperationFinding f in result.Findings.Where(f => f.Code is not ("note" or "geometry")))
            yield return $"  {f.Code}{(f.Subject.Length > 0 ? " " + f.Subject : "")}: {f.Message}";
    }

    /// <summary>A finding as one line that names its subject once.</summary>
    public static string Finding(OperationFinding f) =>
        f.Subject.Length == 0 || f.Message.StartsWith(f.Subject, StringComparison.Ordinal) ? f.Message : $"{f.Subject}: {f.Message}";

    /// <summary>A proposal's note, which names the letter once.</summary>
    public static string Named(AccentProposal p) =>
        p.Note.StartsWith(GlyphRef.Describe(p.Scalar), StringComparison.Ordinal) ? p.Note : $"{GlyphRef.Describe(p.Scalar)}: {p.Note}";

    public static void Accents(Utf8JsonWriter w, IReadOnlyList<AccentProposal> proposals)
    {
        w.WriteStartArray("proposals");
        foreach (AccentProposal p in proposals)
        {
            w.WriteStartObject();
            w.WriteString("scalar", JsonReport.Scalar(p.Scalar));
            w.WriteString("status", p.Glyph == null ? "refused" : p.IsSafe ? "safe" : "check");
            if (p.BaseId is { } b) w.WriteNumber("base", b);
            w.WriteString("note", p.Note);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    public static void Recipes(Utf8JsonWriter w, RecipeRun run)
    {
        w.WriteStartArray("recipes");
        foreach (RecipeOutcome o in run.Outcomes)
        {
            w.WriteStartObject();
            w.WriteString("id", o.Recipe.Id);
            w.WriteString("target", JsonReport.Scalar(o.Recipe.Target));
            w.WriteString("op", o.Recipe.Op.ToString().ToLowerInvariant());
            w.WriteString("status", o.Status);
            if (o.Id is { } id) w.WriteNumber("glyph", id);
            if (o.Message.Length > 0) w.WriteString("message", o.Message);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    public static IEnumerable<string> PlanText(CompletionPlan plan)
    {
        yield return string.Join(", ", Enum.GetValues<CompletionSource>().Select(s => (s, n: plan.Count(s))).Where(x => x.n > 0)
            .Select(x => $"{x.n} {CompletionPlan.Name(x.s)}"));
        foreach (CompletionItem item in plan.Items.Where(i => i.Source != CompletionSource.Present))
            yield return $"  {GlyphRef.Describe(item.Scalar)}: {CompletionPlan.Name(item.Source)}{(item.IsActionable && !item.Safe ? " (check)" : "")} - {item.Detail}";
    }

    public static void Plan(Utf8JsonWriter w, CompletionPlan plan)
    {
        w.WriteStartObject("plan");
        w.WriteNumber("required", plan.Items.Count);
        foreach (CompletionSource source in Enum.GetValues<CompletionSource>())
            w.WriteNumber(CompletionPlan.Name(source), plan.Count(source));
        w.WriteStartArray("items");
        foreach (CompletionItem item in plan.Items)
        {
            w.WriteStartObject();
            w.WriteString("scalar", JsonReport.Scalar(item.Scalar));
            w.WriteString("source", CompletionPlan.Name(item.Source));
            w.WriteBoolean("selectedByDefault", item.IsActionable && item.Safe);
            w.WriteString("detail", item.Detail);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteString("review", "structural only: the proposed glyphs still need a visual review");
        w.WriteEndObject();
    }

    public static void Similar(Utf8JsonWriter w, int id, int radius, IReadOnlyList<GlyphMatch> matches)
    {
        w.WriteNumber("glyph", id);
        w.WriteNumber("shiftRadius", radius);
        w.WriteString("note", "a suggestion only: no mapping is assigned from similarity");
        w.WriteStartArray("matches");
        foreach (GlyphMatch m in matches)
        {
            w.WriteStartObject();
            w.WriteNumber("id", m.Id);
            if (m.Scalar is { } s) w.WriteString("scalar", JsonReport.Scalar(s));
            w.WriteBoolean("identical", m.Equal);
            w.WriteNumber("hamming", m.Hamming);
            w.WriteNumber("iou", Math.Round(m.IoU, 4));
            w.WriteNumber("shiftX", m.Shift.X);
            w.WriteNumber("shiftY", m.Shift.Y);
            w.WriteNumber("shiftedHamming", m.ShiftedHamming);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }
}
