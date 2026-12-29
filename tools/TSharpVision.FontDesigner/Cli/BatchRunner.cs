using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Formats;
using TSharpVision.FontDesigner.Mapping;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Cli;

/// <summary>
/// Runs a manifest: each step on named documents in memory, in order, fail-fast. A check may be told to report
/// instead of stopping. Outputs are staged and written only after the last step; the report never holds a time.
/// </summary>
internal sealed class BatchRunner(BatchManifest manifest, CliContext context, JsonReport report, OutputFiles outputs,
    Action<string> say, bool overwrite, bool timings)
{
    private sealed record Document(TvfFont Font, FontProvenance Provenance);

    private readonly Dictionary<string, Document> _documents = new(StringComparer.Ordinal);
    private readonly List<(BatchStep Step, string Status, Action<Utf8JsonWriter>? Detail)> _done = [];

    public int Run()
    {
        report.Inputs.Add(new FileIdentity("manifest", CliPaths.Display(manifest.Display), manifest.Bytes));
        if (manifest.FullPath.Length > 0) outputs.Read(manifest.FullPath); // a report or sidecar may never replace it
        report.Result = Result;
        int code = ExitCode.Success;
        foreach (BatchStep step in manifest.Steps)
        {
            long started = Stopwatch.GetTimestamp();
            try
            {
                (string status, Action<Utf8JsonWriter>? detail, int stepCode) = Execute(step);
                _done.Add((step, status, detail));
                say($"{step.Index} {step.Op}: {status}");
                if (stepCode != ExitCode.Success)
                {
                    code = stepCode;
                    break;
                }
            }
            catch (Exception ex) when (Failure(ex) is { } failure)
            {
                _done.Add((step, "failed", null));
                report.Errors.Add(new Finding(failure.Kind, $"steps[{step.Index}] ({step.Op}): {ex.Message}"));
                context.Err.WriteLine($"steps[{step.Index}] ({step.Op}): {ex.Message}");
                if (ex is MergeRefusedException merge)
                    foreach (MergeConflictInfo c in merge.Conflicts) context.Err.WriteLine($"  {c.Kind} {c.Input}{(c.Key.Length > 0 ? " " + c.Key : "")}: {c.Detail}");
                if (ex is MappingRefusedException mapping)
                    foreach (MappingItem item in mapping.Blocking.Take(20))
                        context.Err.WriteLine($"  {MappingApplication.StateName(item.State)} {(item.Scalar is { } s ? JsonReport.Scalar(s) : "")}: {item.Detail}");
                code = failure.Code;
                break;
            }
            finally
            {
                if (timings)
                    context.Err.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"timing: step {step.Index} {step.Op} {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms"));
            }
        }

        if (code == ExitCode.Success)
        {
            long started = Stopwatch.GetTimestamp();
            outputs.Commit(overwrite || manifest.Overwrite);
            report.Outputs.AddRange(outputs.Identities);
            if (timings)
                context.Err.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"timing: commit {outputs.Count} files {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms"));
            say($"{outputs.Count} files written");
        }
        else say("nothing was written");
        return code;
    }

    /// <summary>The kind and exit code of an exception that a step may end with; null for a bug.</summary>
    private static (string Kind, int Code)? Failure(Exception ex) => ex switch
    {
        CliFailure f => (f.Kind, f.ExitCode),
        CliUsageException => ("usage", ExitCode.Usage),
        MappingRefusedException m => (m.Blocking.Count > 0 ? "mapping-conflict" : "profile-mismatch", ExitCode.CheckFailed),
        MergeRefusedException m => (m.Conflicts.FirstOrDefault()?.Kind is "incompatible-cell" or "crop" ? "incompatible-cell" : "merge-conflict",
            ExitCode.CheckFailed),
        Import.FontImportException => ("import-failed", ExitCode.Failed),
        ConversionRefusedException c => c.Strict ? ("strict-loss", ExitCode.CheckFailed) : ("conversion-refused", ExitCode.Failed),
        Glyphs.GlyphOperationException g => (g.Code, g.IsCheck ? ExitCode.CheckFailed : ExitCode.Failed),
        FontEditException => ("operation-failed", ExitCode.Failed),
        MappingProfileException => ("invalid-profile", ExitCode.Failed),
        RepertoireException => ("invalid-repertoire", ExitCode.Failed),
        TvfException => ("invalid", ExitCode.Failed),
        _ => null,
    };

    private string Resolve(string path) => CliPaths.Resolve(path, manifest.Directory);

    private byte[] Input(string path, string role)
    {
        string full = Resolve(path);
        outputs.Read(full);
        if (FileIdentity.TooLargeToList(full)) return []; // the reader that follows refuses it; the result is not used
        byte[] bytes;
        try { bytes = File.ReadAllBytes(full); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CliFailure(File.Exists(full) ? "unreadable" : "missing",
                File.Exists(full) ? $"{path}: the file cannot be read ({ex.Message})." : $"{path}: the file does not exist.");
        }
        FileIdentity identity = new(role, CliPaths.Display(path), bytes);
        // A file read by several steps is listed once.
        if (!report.Inputs.Any(i => i.Role == identity.Role && i.Path == identity.Path && i.Sha256 == identity.Sha256)) report.Inputs.Add(identity);
        return bytes;
    }

    private (string, Action<Utf8JsonWriter>?, int) Execute(BatchStep step)
    {
        switch (step)
        {
            case OpenStep open:
            {
                string full = Resolve(open.Input);
                outputs.Read(full);
                LoadedFont loaded = FontTasks.Load(CliPaths.Display(open.Input), full);
                report.Inputs.Add(loaded.Identity("font"));
                _documents.Add(open.Name, new Document(loaded.Font, FontProvenance.Opened(loaded.Font, open.Name, $"open {loaded.Display}")));
                return Done(w => Summary(w, open.Name, loaded.Font));
            }
            case ImportStep { Interchange: { } plan } import:
            {
                InterchangeResult result = Commands.RunImport(plan, import.Input,
                    (path, role) => BoundedInput(path, role, role == "metadata" ? InterchangeMetadata.MaxBytes : Commands.MaxInput(plan.Format)),
                    CliPaths.Display);
                Commands.AddLossWarnings(report, result.Report, $"steps[{import.Index}]: ");
                _documents.Add(import.Name, new Document(result.Font,
                    FontProvenance.Opened(result.Font, CliPaths.Display(import.Input), $"import {import.Profile}", GlyphOrigin.Imported)));
                return Done(w =>
                {
                    Summary(w, import.Name, result.Font);
                    result.Report.Write(w);
                });
            }
            case ExportStep export:
            {
                Document doc = _documents[export.Font];
                Repertoire? repertoire = export.Plan.Repertoire is { } rep ? Repertoire.ReadFile(InputPath(rep, "repertoire")) : null;
                ExportResult result = Commands.RunExport(doc.Font, export.Plan, repertoire);
                Commands.StageExport(outputs, export.Plan, result, export.Output, manifest.Directory);
                Commands.AddLossWarnings(report, result.Report, $"steps[{export.Index}]: ");
                return Done(w =>
                {
                    w.WriteString("font", export.Font);
                    Commands.ExportDetail(w, export.Plan, result, export.Output);
                    w.WriteString("sha256", Convert.ToHexStringLower(SHA256.HashData(result.Data)));
                    w.WriteNumber("bytes", result.Data.Length);
                });
            }
            case ImportStep import:
            {
                Input(import.Input, "import-source");
                TvfFont font = FontTasks.Import(import.Profile, Resolve(import.Input), import.Shape, import.Baseline);
                _documents.Add(import.Name, new Document(font,
                    FontProvenance.Opened(font, CliPaths.Display(import.Input), $"import {import.Profile}", GlyphOrigin.Imported)));
                return Done(w => Summary(w, import.Name, font));
            }
            case MapStep map:
            {
                Document doc = _documents[map.Font];
                (MappingProfile profile, string? full, var files) = FontTasks.LoadProfileFiles(map.Profile, manifest.Directory, context.Catalog);
                Commands.RegisterProfileFiles(report, outputs, context.Catalog, manifest.Directory, map.Profile, full, files);
                MappingOutcome outcome = MappingApplication.Apply(doc.Font, profile, map.Options);
                ILookup<int, int> before = doc.Font.Unicode.ToLookup(e => e.Value, e => e.Key);
                Dictionary<int, MappingItem> applied = outcome.Applied.GroupBy(i => i.Scalar!.Value).ToDictionary(g => g.Key, g => g.First());
                FontProvenance provenance = doc.Provenance.Follow(doc.Font, outcome.Font,
                    id => new GlyphSource(GlyphOrigin.Unknown, map.Font, id, "map"),
                    (scalar, id) => applied.TryGetValue(scalar, out MappingItem? item)
                        ? new MappingRecord(
                            item.State == MappingState.Optional && item.Slot?.Role != SlotRole.Control || before.Contains(id)
                                ? MappingOrigin.Alias : MappingOrigin.Profile,
                            profile.Id, "map", item.Slot?.Rule.ToString() ?? "", map.Confidence)
                        : new MappingRecord(MappingOrigin.Unknown, map.Font, "map"));
                _documents[map.Font] = new Document(outcome.Font, provenance);
                foreach (string mismatch in outcome.Mismatches) report.Warnings.Add(new Finding("profile-mismatch", $"steps[{map.Index}]: {mismatch}"));
                return Done(w =>
                {
                    w.WriteString("font", map.Font);
                    if (map.Confidence.Length > 0) w.WriteString("confidence", map.Confidence);
                    OperationReports.Mapping(w, profile, outcome.Proposal, outcome.Mismatches, outcome.Kept, [], details: false);
                });
            }
            case EditStep edit:
            {
                Document doc = _documents[edit.Font];
                TvfFont next = FontTasks.Edit(doc.Font, edit.Request);
                _documents[edit.Font] = new Document(next, doc.Provenance.Follow(doc.Font, next,
                    id => new GlyphSource(GlyphOrigin.Modified, edit.Font, id, "edit"),
                    (_, _) => new MappingRecord(MappingOrigin.Unknown, edit.Font, "edit")));
                return Done(w => Summary(w, edit.Font, next));
            }
            case MergeStep merge:
            {
                Document target = _documents[merge.Into];
                MultiMergeResult result = FontAutoMerge.Merge(new MergeInput(merge.Into, target.Font),
                    [.. merge.From.Select(name => new MergeInput(name, _documents[name].Font))], merge.Options);
                var copied = new Dictionary<int, (string Input, int SourceId)>();
                foreach (MergeSourceSummary source in result.Sources)
                    foreach (MergePlacement p in source.Placements.Where(p => p.Kind == "copied"))
                        copied.TryAdd(p.TargetId, (source.Input, p.SourceId));
                FontProvenance provenance = target.Provenance.Follow(target.Font, result.Font,
                    id => copied.TryGetValue(id, out var from)
                        ? _documents[from.Input].Provenance.Glyphs.GetValueOrDefault(from.SourceId) is { } known
                            ? known with
                            {
                                Origin = known.Origin == GlyphOrigin.Original ? GlyphOrigin.Imported : known.Origin,
                                Operation = $"{known.Operation}; merge into {merge.Into}",
                            }
                            : new GlyphSource(GlyphOrigin.Imported, from.Input, from.SourceId, "merge")
                        : new GlyphSource(GlyphOrigin.Unknown, merge.Into, id, "merge"),
                    (scalar, id) =>
                    {
                        string? input = merge.From.FirstOrDefault(name => _documents[name].Font.Unicode.ContainsKey(scalar));
                        MappingRecord? known = input != null ? _documents[input].Provenance.Unicode.GetValueOrDefault(scalar) : null;
                        MappingOrigin origin = target.Font.Glyphs.ContainsKey(id) || !copied.ContainsKey(id) ? MappingOrigin.Alias : MappingOrigin.Merged;
                        return new MappingRecord(origin, input ?? merge.Into, $"merge into {merge.Into}", known?.Rule ?? "", known?.Confidence ?? "");
                    });
                foreach (MergeConflictInfo conflict in result.Conflicts)
                    report.Warnings.Add(new Finding(conflict.Kind, $"steps[{merge.Index}]: {conflict.Input} {conflict.Key}: {conflict.Detail}."));
                _documents[merge.Name] = new Document(result.Font, provenance);
                return Done(w =>
                {
                    w.WriteString("into", merge.Into);
                    w.WriteString("name", merge.Name);
                    OperationReports.Merge(w, result, merge.Options);
                });
            }
            case ValidateStep validate:
            {
                TvfFont font = _documents[validate.Font].Font;
                // The document as it would be saved: written and read back by the same strict reader.
                byte[] bytes = font.ToArray();
                TvfFont.Load(bytes);
                List<Finding> warnings = OperationReports.Warnings(font, bytes);
                CoverageResult? coverage = validate.Require is { } require
                    ? CoverageResult.Analyze(font, Repertoire.ReadFile(InputPath(require, "repertoire")))
                    : null;
                bool failed = coverage is { Complete: false } || (validate.Strict && warnings.Count > 0);
                foreach (Finding warning in warnings) report.Warnings.Add(warning with { Message = $"steps[{validate.Index}] {validate.Font}: {warning.Message}" });
                return Check(validate.Index, failed, validate.FailOnProblem, "the validation found problems", w =>
                {
                    w.WriteString("font", validate.Font);
                    w.WriteBoolean("valid", true);
                    JsonReport.Statistics(w, "statistics", MappingStatistics.Of(font));
                    w.WriteStartArray("warnings");
                    foreach (Finding warning in warnings) w.WriteStringValue(warning.Code);
                    w.WriteEndArray();
                    if (coverage != null) OperationReports.Coverage(w, coverage);
                });
            }
            case CoverageStep coverage:
            {
                TvfFont font = _documents[coverage.Font].Font;
                CoverageResult result = CoverageResult.Analyze(font, Repertoire.ReadFile(InputPath(coverage.Repertoire, "repertoire")));
                return Check(coverage.Index, !result.Complete, coverage.FailOnProblem, "the coverage is incomplete", w =>
                {
                    w.WriteString("font", coverage.Font);
                    OperationReports.Coverage(w, result);
                });
            }
            case CompareStep compare:
            {
                FontDiff diff = FontDiff.Compare(_documents[compare.First].Font, _documents[compare.Second].Font);
                return Check(compare.Index, !diff.Identical, compare.FailOnDifference, "the fonts differ", w =>
                {
                    w.WriteString("first", compare.First);
                    w.WriteString("second", compare.Second);
                    OperationReports.Diff(w, diff, details: false);
                });
            }
            case TransformStep or ComposeStep or GenerateStep or RecipesStep or CompleteStep or SimilarStep:
                return Construct(step);
            default:
            {
                var save = (SaveStep)step;
                Document doc = _documents[save.Font];
                byte[] bytes = doc.Font.ToArray();
                outputs.Add(CliPaths.Display(save.Output), Resolve(save.Output), bytes, "font");
                string sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
                if (save.Provenance is { } sidecar)
                    outputs.Add(CliPaths.Display(sidecar), Resolve(sidecar),
                        OperationReports.ProvenanceFile(doc.Font, doc.Provenance, CliPaths.Display(save.Output), sha), "provenance");
                return Done(w =>
                {
                    w.WriteString("font", save.Font);
                    w.WriteString("output", CliPaths.Display(save.Output));
                    w.WriteString("sha256", sha);
                    w.WriteNumber("bytes", bytes.Length);
                    if (save.Provenance != null) w.WriteString("provenance", CliPaths.Display(save.Provenance));
                });
            }
        }
    }

    private Glyphs.FontSet Fonts(string font, IReadOnlyList<string> references) =>
        new(_documents[font].Font, references.ToDictionary(name => name, name => _documents[name].Font, StringComparer.Ordinal));

    /// <summary>The document after a construction, with how each new or changed glyph was made in its provenance.</summary>
    private (string, Action<Utf8JsonWriter>?, int) Changed(BatchStep step, string font, Glyphs.OperationResult result, Action<Utf8JsonWriter>? extra = null)
    {
        Document doc = _documents[font];
        _documents[font] = new Document(result.Font, Glyphs.ConstructionProvenance.Follow(doc.Provenance, result, font, $"steps[{step.Index}] {step.Op}"));
        foreach (Glyphs.OperationFinding f in result.Findings.Where(f => f.IsWarning))
            report.Warnings.Add(new Finding(f.Code, $"steps[{step.Index}] {font}: {ConstructionReports.Finding(f)}"));
        return Done(w =>
        {
            w.WriteString("font", font);
            ConstructionReports.Result(w, result);
            extra?.Invoke(w);
        });
    }

    private (string, Action<Utf8JsonWriter>?, int) Construct(BatchStep step)
    {
        switch (step)
        {
            case TransformStep t:
            {
                TvfFont font = _documents[t.Font].Font;
                Glyphs.OperationResult? padded = t.Pad is { } p ? Glyphs.GlyphTransforms.PadCell(font, p[0], p[1], p[2], p[3], t.Overflow) : null;
                Glyphs.OperationResult result = t.Steps.Count == 0 ? padded!
                    : Glyphs.GlyphTransforms.Apply(padded?.Font ?? font, Glyphs.GlyphSelection.Glyphs(padded?.Font ?? font, t.Glyphs), t.Steps, t.Overflow);
                if (padded != null && t.Steps.Count > 0) result = result with { Before = font, Findings = [.. padded.Findings, .. result.Findings] };
                return Changed(t, t.Font, result);
            }
            case ComposeStep c:
            {
                Glyphs.FontSet fonts = Fonts(c.Font, c.References);
                TvfFont font = fonts.Document;
                Glyphs.Composed composed = Glyphs.GlyphCompose.Compose(fonts, font.Width, font.Height, font.Baseline, c.Components, c.Overflow);
                var work = new Glyphs.FontWork(font);
                var construction = Glyphs.Construction.Of("composed", "compose",
                    c.Components.Select((x, i) => KeyValuePair.Create($"component{i + 1:D2}", Glyphs.RecipeBook.ComponentText(x)))
                        .Append(KeyValuePair.Create("overflow", Glyphs.GlyphTransforms.Name(c.Overflow))), composed.Sources);
                foreach (string note in composed.Notes) work.Note("note", Glyphs.FontWork.Scalar(c.Target), note);
                if (composed.Clipped > 0) work.Note("clipped", Glyphs.FontWork.Scalar(c.Target), $"{composed.Clipped} pixel(s) were clipped (overflow clip).");
                if (c.Alternative) work.Add(composed.Glyph, construction, []);
                else work.Put(c.Target, composed.Glyph, construction, c.Existing);
                return Changed(c, c.Font, work.Result());
            }
            case GenerateStep g when g.Kind == "accents":
            {
                Glyphs.FontSet fonts = Fonts(g.Font, g.References);
                IReadOnlyList<Glyphs.AccentProposal> proposals = Glyphs.AccentComposer.Propose(fonts, g.Chars!, g.Accent,
                    includeMapped: g.Graphic.Existing != Glyphs.ExistingPolicy.Skip);
                var refused = proposals.Where(p => p.Glyph == null || (!p.IsSafe && !g.AcceptUnsafe)).ToList();
                if (refused.Count > 0 && g.FailOnRefused)
                {
                    foreach (Glyphs.AccentProposal p in refused) context.Err.WriteLine($"  {ConstructionReports.Named(p)}");
                    throw new CliFailure("no-room", $"{refused.Count} accented letter(s) were not made: "
                        + $"{Glyphs.GlyphSelection.Describe(refused.Select(p => p.Scalar))}; not made (with onFailure report the batch goes on without them).", ExitCode.CheckFailed);
                }
                foreach (Glyphs.AccentProposal p in refused)
                    report.Warnings.Add(new Finding("refused", $"steps[{g.Index}] {g.Font}: {ConstructionReports.Named(p)}"));
                return Changed(g, g.Font, Glyphs.AccentComposer.Apply(fonts.Document, proposals.Except(refused), g.Graphic.Existing),
                    w => ConstructionReports.Accents(w, proposals));
            }
            case GenerateStep g:
            {
                Glyphs.GraphicOptions options = g.Graphic with { GeometryFrom = g.GeometryFrom is { } from ? _documents[from].Font : null };
                return Changed(g, g.Font, Glyphs.GraphicGenerator.Apply(_documents[g.Font].Font, Glyphs.GraphicGenerator.ParseKind(g.Kind), g.Chars, options));
            }
            case RecipesStep r:
            {
                Input(r.Recipes, "recipes");
                Glyphs.RecipeBook book = Glyphs.RecipeBook.ReadFile(Resolve(r.Recipes), CliPaths.Display(r.Recipes));
                Glyphs.RecipeRun run = Glyphs.RecipeRunner.Run(Fonts(r.Font, r.References), book, r.Only.Count > 0 ? r.Only : null, r.KeepGoing);
                (string status, Action<Utf8JsonWriter>? detail, int code) = Changed(r, r.Font, run.Result, w => ConstructionReports.Recipes(w, run));
                return run.Failed ? Check(r.Index, true, false, "some recipes were refused or blocked", detail!) : (status, detail, code);
            }
            case CompleteStep c:
            {
                Glyphs.FontSet fonts = Fonts(c.Font, c.References);
                Repertoire repertoire = Repertoire.ReadFile(InputPath(c.Repertoire, "repertoire"));
                Glyphs.RecipeBook? book = null;
                if (c.Recipes is { } recipes)
                {
                    Input(recipes, "recipes");
                    book = Glyphs.RecipeBook.ReadFile(Resolve(recipes), CliPaths.Display(recipes));
                }
                var options = new Glyphs.CompletionOptions(c.References, book, c.Aliases, new Glyphs.AccentOptions(c.Room), null,
                    c.UseReferences, c.UseAccents, c.UseGenerators);
                Glyphs.CompletionPlan plan = Glyphs.RepertoireCompletion.Plan(fonts, repertoire, options);
                if (c.Plan) return Done(w =>
                {
                    w.WriteString("font", c.Font);
                    ConstructionReports.Plan(w, plan);
                });
                IReadOnlyCollection<int>? selected = c.Select is { } s
                    ? Glyphs.GlyphSelection.Scalars(s, [.. plan.Items.Where(i => i.IsActionable).Select(i => i.Scalar)])
                    : c.AcceptUnsafe ? [.. plan.Items.Where(i => i.IsActionable).Select(i => i.Scalar)] : null;
                (_, Glyphs.OperationResult result) = Glyphs.RepertoireCompletion.Apply(fonts, repertoire, options, selected);
                CoverageResult after = CoverageResult.Analyze(result.Font, repertoire);
                (_, Action<Utf8JsonWriter>? detail, _) = Changed(c, c.Font, result, w =>
                {
                    ConstructionReports.Plan(w, plan);
                    OperationReports.Coverage(w, after);
                });
                return Check(c.Index, !after.Complete, c.FailOnIncomplete, "the repertoire is still incomplete", detail!);
            }
            default:
            {
                var s = (SimilarStep)step;
                TvfFont font = _documents[s.Font].Font, other = _documents[s.In ?? s.Font].Font;
                (_, int id, TvfGlyph glyph) = Glyphs.GlyphRef.Parse(s.Glyph).Resolve(new Glyphs.FontSet(font));
                (IReadOnlyList<Glyphs.GlyphMatch> matches, int radius) = Glyphs.GlyphSimilarity.Rank(glyph, font.Baseline, other, s.Shift, s.Top,
                    s.In == null ? id : -1);
                return Done(w =>
                {
                    w.WriteString("font", s.Font);
                    if (s.In != null) w.WriteString("in", s.In);
                    ConstructionReports.Similar(w, id, radius, matches);
                });
            }
        }
    }

    /// <summary>An input read no further than <paramref name="limit"/>: an interchange source or sidecar.</summary>
    private byte[] BoundedInput(string path, string role, int limit)
    {
        string full = Resolve(path);
        outputs.Read(full);
        byte[] bytes;
        try { bytes = Import.FontSource.ReadBytes(full, limit); }
        catch (Import.FontImportException ex)
        {
            throw new CliFailure(File.Exists(full) ? "unreadable" : "missing",
                File.Exists(full) ? $"{path}: {ex.Message}" : $"{path}: the file does not exist.");
        }
        FileIdentity identity = new(role, CliPaths.Display(path), bytes);
        if (!report.Inputs.Any(i => i.Role == identity.Role && i.Path == identity.Path && i.Sha256 == identity.Sha256)) report.Inputs.Add(identity);
        return bytes;
    }

    private string InputPath(string path, string role)
    {
        Input(path, role);
        return Resolve(path);
    }

    private static (string, Action<Utf8JsonWriter>?, int) Done(Action<Utf8JsonWriter> detail) => ("ok", detail, ExitCode.Success);

    private (string, Action<Utf8JsonWriter>?, int) Check(int index, bool failed, bool stop, string problem, Action<Utf8JsonWriter> detail)
    {
        if (!failed) return ("ok", detail, ExitCode.Success);
        if (stop)
        {
            report.Errors.Add(new Finding("check-failed", $"steps[{index}]: {problem}."));
            return ("check-failed", detail, ExitCode.CheckFailed);
        }
        report.Warnings.Add(new Finding("check-failed", $"steps[{index}]: {problem}; the manifest asks only to report it."));
        return ("reported", detail, ExitCode.Success);
    }

    private static void Summary(Utf8JsonWriter w, string name, TvfFont font)
    {
        w.WriteString("document", name);
        JsonReport.Font(w, "font", font);
        JsonReport.Statistics(w, "statistics", MappingStatistics.Of(font));
    }

    private void Result(Utf8JsonWriter w)
    {
        w.WriteString("manifest", manifest.Display);
        w.WriteNumber("manifestVersion", BatchManifest.Version);
        w.WriteNumber("stepsTotal", manifest.Steps.Count);
        w.WriteNumber("stepsRun", _done.Count);
        w.WriteStartArray("steps");
        foreach ((BatchStep step, string status, Action<Utf8JsonWriter>? detail) in _done)
        {
            w.WriteStartObject();
            w.WriteNumber("index", step.Index);
            w.WriteString("op", step.Op);
            w.WriteString("status", status);
            detail?.Invoke(w);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("documents");
        foreach ((string name, Document doc) in _documents.OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            w.WriteStartObject();
            w.WriteString("name", name);
            w.WriteString("family", doc.Font.Metadata.Family);
            w.WriteNumber("glyphs", doc.Font.Glyphs.Count);
            w.WriteNumber("unicodeEntries", doc.Font.Unicode.Count);
            w.WriteString("sha256", Convert.ToHexStringLower(SHA256.HashData(doc.Font.ToArray())));
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }
}
