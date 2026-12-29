using System.Text;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Formats;
using TSharpVision.FontDesigner.Import;
using TSharpVision.FontDesigner.Mapping;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Cli;

/// <summary>Where a command writes and resolves: the console streams and the directory relative paths start from.</summary>
internal sealed class CliContext(TextWriter output, TextWriter error, string directory, MappingCatalog catalog)
{
    public TextWriter Out { get; } = output;

    public TextWriter Err { get; } = error;

    public string Directory { get; } = directory;

    public MappingCatalog Catalog { get; } = catalog;
}

/// <summary>The commands added to the original import and inspect. Each is one call of shared operations.</summary>
internal static partial class Commands
{
    private static readonly string[] s_report = ["--report"];

    /// <summary>One command: its body fills the report, says what it did, and returns the exit code.</summary>
    private delegate int Body(JsonReport report, OutputFiles outputs, Action<string> say);

    private static int Execute(CliContext context, CliArgs args, string operation, Body body, (string Display, string Full, bool Overwrite)? extraReport = null)
    {
        var report = new JsonReport(operation);
        var outputs = new OutputFiles();
        bool json = args.Flag("--json");
        Action<string> say = json ? _ => { } : context.Out.WriteLine;
        // The reports are written last, but checked with the outputs: a report that cannot be written stops the fonts too.
        if (args.Value("--report") is { } reportPath)
            outputs.Reserve(CliPaths.Display(reportPath), CliPaths.Resolve(reportPath, context.Directory), args.Flag("--overwrite"));
        if (extraReport is { } planned) outputs.Reserve(planned.Display, planned.Full, planned.Overwrite);
        int code;
        try
        {
            code = body(report, outputs, say);
        }
        catch (CliFailure failure)
        {
            code = Fail(report, context, failure.Kind, failure.Message, failure.ExitCode);
        }
        catch (MappingRefusedException refused)
        {
            code = Fail(report, context, refused.Blocking.Count > 0 ? "mapping-conflict" : "profile-mismatch", refused.Message,
                ExitCode.CheckFailed);
        }
        catch (ConversionRefusedException refused)
        {
            // The report says what the conversion found; under --strict the inputs were fine, so it is a failed check.
            if (refused.Report is { } conversion)
            {
                Action<System.Text.Json.Utf8JsonWriter>? partial = report.Result;
                report.Result = w =>
                {
                    partial?.Invoke(w);
                    conversion.Write(w);
                };
            }
            code = Fail(report, context, refused.Strict ? "strict-loss" : "conversion-refused", refused.Message,
                refused.Strict ? ExitCode.CheckFailed : ExitCode.Failed);
        }
        catch (MergeRefusedException refused)
        {
            string kind = refused.Conflicts.FirstOrDefault()?.Kind is "incompatible-cell" or "crop" ? "incompatible-cell" : "merge-conflict";
            report.Result = w => OperationReports.Conflicts(w, refused.Conflicts);
            code = Fail(report, context, kind, refused.Message, ExitCode.CheckFailed);
        }
        catch (Glyphs.GlyphOperationException refused)
        {
            // A glyph operation names what it refused; a refused check (clipping, a conflict, no room) is exit 3.
            code = Fail(report, context, refused.Code, refused.Message, refused.IsCheck ? ExitCode.CheckFailed : ExitCode.Failed);
        }
        catch (Exception ex) when (ex is FontImportException or FontEditException or TvfException or MappingProfileException
                                       or RepertoireException)
        {
            code = Fail(report, context, ex switch
            {
                FontImportException => "import-failed",
                FontEditException => "operation-failed",
                MappingProfileException => "invalid-profile",
                RepertoireException => "invalid-repertoire",
                _ => "invalid",
            }, ex.Message, ExitCode.Failed);
        }

        foreach (Finding warning in report.Warnings) context.Err.WriteLine($"warning: {warning.Message}");
        byte[] bytes = report.ToBytes(code);
        if (json) context.Out.Write(Encoding.UTF8.GetString(bytes));
        if (args.Value("--report") is { } path)
            code = WriteReport(context, args.Flag("--overwrite"), outputs, CliPaths.Display(path), CliPaths.Resolve(path, context.Directory), bytes, code);
        if (extraReport is { } extra) code = WriteReport(context, extra.Overwrite, outputs, extra.Display, extra.Full, bytes, code);
        return code;
    }

    private static int Fail(JsonReport report, CliContext context, string kind, string message, int code)
    {
        report.Errors.Add(new Finding(kind, message));
        context.Err.WriteLine(message);
        return code;
    }

    private static int WriteReport(CliContext context, bool overwrite, OutputFiles outputs, string display, string full, byte[] bytes, int code)
    {
        OutputFiles file = outputs.ForReport();
        file.Add(display, full, bytes, "report");
        try { file.Commit(overwrite); }
        catch (CliFailure failure)
        {
            context.Err.WriteLine(failure.Message);
            return code == ExitCode.Success ? ExitCode.Failed : code;
        }
        return code;
    }

    private static LoadedFont LoadFont(CliContext context, JsonReport report, OutputFiles outputs, string path, string role)
    {
        string full = CliPaths.Resolve(path, context.Directory);
        outputs.Read(full);
        LoadedFont font = FontTasks.Load(CliPaths.Display(path), full);
        report.Inputs.Add(font.Identity(role));
        return font;
    }

    private static void AddInput(CliContext context, JsonReport report, OutputFiles outputs, string path, string role)
    {
        string full = CliPaths.Resolve(path, context.Directory);
        outputs.Read(full);
        if (FileIdentity.TooLargeToList(full)) return; // the reader that follows refuses it
        try { report.Inputs.Add(new FileIdentity(role, CliPaths.Display(path), File.ReadAllBytes(full))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// A profile and every file it was read from. A profile named by its file is an input as before; files it extends
    /// are inputs too (role <c>profile-base</c>); built-in files are only protected, not listed.
    /// </summary>
    private static MappingProfile LoadProfile(CliContext context, JsonReport report, OutputFiles outputs, string spec)
    {
        (MappingProfile profile, string? full, var files) = FontTasks.LoadProfileFiles(spec, context.Directory, context.Catalog);
        RegisterProfileFiles(report, outputs, context.Catalog, context.Directory, spec, full, files);
        return profile;
    }

    /// <summary>Shared with batches: each file read for a profile becomes an input.</summary>
    internal static void RegisterProfileFiles(JsonReport report, OutputFiles outputs, MappingCatalog catalog, string directory,
        string spec, string? full, IReadOnlyList<(string FullPath, byte[] Bytes)> files)
    {
        string library = Path.GetFullPath(catalog.Folder);
        foreach ((string path, byte[] bytes) in files)
        {
            outputs.Read(path);
            bool named = full != null && CliPaths.Comparer.Equals(path, full);
            bool builtIn = CliPaths.Comparer.Equals(Path.GetDirectoryName(path), library.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (!named && builtIn) continue;
            var identity = new FileIdentity(named ? "profile" : "profile-base",
                CliPaths.Display(named ? spec : Path.GetRelativePath(directory, path)), bytes);
            if (!report.Inputs.Any(i => i.Role == identity.Role && i.Path == identity.Path && i.Sha256 == identity.Sha256))
                report.Inputs.Add(identity);
        }
    }

    /// <summary>Writes a font through the staged outputs and names it in the report.</summary>
    private static void Save(CliContext context, JsonReport report, OutputFiles outputs, string path, TvfFont font, bool overwrite)
    {
        if (!TvfFormat.IsTvfPath(path)) throw new CliUsageException("The output name must end in .tvf.");
        outputs.Add(CliPaths.Display(path), CliPaths.Resolve(path, context.Directory), font.ToArray(), "font");
        outputs.Commit(overwrite);
        report.Outputs.AddRange(outputs.Identities);
    }

    // ── inspect ──────────────────────────────────────────────────────────────

    public static int Inspect(CliContext context, string[] all)
    {
        CliArgs args = CliArgs.Parse(all, 1, s_report, ["--json", "--mappings", "--overwrite"]);
        args.Expect(1, 1, "--inspect takes one font.");
        return Execute(context, args, "inspect", (report, outputs, say) =>
        {
            TvfFont font = LoadFont(context, report, outputs, args.Positional[0], "font").Font;
            foreach (string line in FontTasks.Describe(font)) say(line);
            bool mappings = args.Flag("--mappings");
            report.Result = w =>
            {
                JsonReport.Font(w, "font", font);
                JsonReport.Statistics(w, "statistics", MappingStatistics.Of(font));
                if (mappings) JsonReport.Mappings(w, "mappings", font);
            };
            return ExitCode.Success;
        });
    }

    // ── validate ─────────────────────────────────────────────────────────────

    public static int Validate(CliContext context, string[] all)
    {
        CliArgs args = CliArgs.Parse(all, 1, ["--require", "--report"], ["--json", "--strict", "--overwrite"]);
        args.Expect(1, 1, "--validate takes one font.");
        return Execute(context, args, "validate", (report, outputs, say) =>
        {
            LoadedFont loaded = LoadFont(context, report, outputs, args.Positional[0], "font");
            TvfFont font = loaded.Font;
            report.Warnings.AddRange(OperationReports.Warnings(font, loaded.Bytes));
            CoverageResult? coverage = null;
            if (args.Value("--require") is { } repertoire)
            {
                AddInput(context, report, outputs, repertoire, "repertoire");
                coverage = CoverageResult.Analyze(font, Repertoire.ReadFile(CliPaths.Resolve(repertoire, context.Directory)));
            }
            report.Result = w =>
            {
                w.WriteBoolean("valid", true);
                w.WriteNumber("formatVersion", TvfFormat.Version);
                JsonReport.Font(w, "font", font);
                JsonReport.Statistics(w, "statistics", MappingStatistics.Of(font));
                if (coverage != null) OperationReports.Coverage(w, coverage);
            };
            say($"valid TVF {TvfFormat.Version}: {FontTasks.Describe(font).First()}");
            if (coverage != null)
                foreach (string line in OperationReports.CoverageText(coverage))
                    say(line);
            if (coverage is { Complete: false })
            {
                report.Errors.Add(new Finding("missing-required", $"{coverage.Problems.Count()} required characters are not covered."));
                return ExitCode.CheckFailed;
            }
            if (args.Flag("--strict") && report.Warnings.Count > 0)
            {
                report.Errors.Add(new Finding("strict-warnings", $"{report.Warnings.Count} warnings under --strict."));
                return ExitCode.CheckFailed;
            }
            return ExitCode.Success;
        });
    }

    // ── coverage ─────────────────────────────────────────────────────────────

    public static int Coverage(CliContext context, string[] all)
    {
        CliArgs args = CliArgs.Parse(all, 1, s_report, ["--json", "--overwrite"]);
        args.Expect(2, 2, "--coverage takes a font and a repertoire file.");
        return Execute(context, args, "coverage", (report, outputs, say) =>
        {
            TvfFont font = LoadFont(context, report, outputs, args.Positional[0], "font").Font;
            AddInput(context, report, outputs, args.Positional[1], "repertoire");
            CoverageResult coverage = CoverageResult.Analyze(font,
                Repertoire.ReadFile(CliPaths.Resolve(args.Positional[1], context.Directory)));
            foreach (string line in OperationReports.CoverageText(coverage)) say(line);
            report.Result = w =>
            {
                JsonReport.Statistics(w, "statistics", MappingStatistics.Of(font));
                OperationReports.Coverage(w, coverage);
            };
            return coverage.Complete ? ExitCode.Success : ExitCode.CheckFailed;
        });
    }

    // ── profile ──────────────────────────────────────────────────────────────

    public static int Profile(CliContext context, string[] all)
    {
        CliArgs args = CliArgs.Parse(all, 1, s_report, ["--json", "--overwrite"]);
        args.Expect(1, 1, "--profile takes one mapping profile.");
        return Execute(context, args, "profile", (report, outputs, say) =>
        {
            MappingProfile profile = LoadProfile(context, report, outputs, args.Positional[0]);
            say($"{profile.Id}: {profile.Name}, {profile.Slots.Count} positions, "
                + $"{profile.Slots.Count(s => s.Scalar != null && s.Role == SlotRole.Mapped)} mapped, "
                + $"{profile.Slots.Sum(s => s.Aliases.Count)} aliases, {profile.Slots.Count(s => s.Role == SlotRole.Unresolved)} unresolved");
            report.Result = w => OperationReports.Profile(w, profile);
            return ExitCode.Success;
        });
    }

    // ── map ──────────────────────────────────────────────────────────────────

    public static int Map(CliContext context, string[] all)
    {
        CliArgs args = CliArgs.Parse(all, 1, ["--source", "--conflicts", "--report"],
            ["--json", "--aliases", "--control-pictures", "--suspects", "--allow-mismatch", "--dry-run", "--details", "--overwrite"]);
        bool dryRun = args.Flag("--dry-run");
        if (dryRun) args.Expect(2, 2, "--map --dry-run takes a font and a profile.");
        else args.Expect(3, 3, "--map takes a font, a profile and an output .tvf (or --dry-run).");
        var options = new MappingOptions(FontTasks.ParseAddress(args.Value("--source")),
            args.Choice("--conflicts", "fail", "fail", "keep", "replace") switch
            {
                "keep" => MappingConflictPolicy.Keep,
                "replace" => MappingConflictPolicy.Replace,
                _ => MappingConflictPolicy.Fail,
            },
            args.Flag("--aliases"), args.Flag("--control-pictures"), args.Flag("--suspects"), args.Flag("--allow-mismatch"));
        return Execute(context, args, "map", (report, outputs, say) =>
        {
            TvfFont font = LoadFont(context, report, outputs, args.Positional[0], "font").Font;
            MappingProfile profile = LoadProfile(context, report, outputs, args.Positional[1]);
            MappingOutcome outcome;
            try { outcome = MappingApplication.Apply(font, profile, options); }
            catch (MappingRefusedException refused)
            {
                MappingAddress address = options.Address ?? MappingAddress.For(font, profile);
                var proposal = new MappingProposal(font, profile, address);
                report.Result = w => OperationReports.Mapping(w, profile, proposal, refused.Mismatches, [], refused.Blocking, args.Flag("--details"));
                throw;
            }
            foreach (string mismatch in outcome.Mismatches) report.Warnings.Add(new Finding("profile-mismatch", mismatch));
            report.Result = w =>
            {
                w.WriteBoolean("dryRun", dryRun);
                OperationReports.Mapping(w, profile, outcome.Proposal, outcome.Mismatches, outcome.Kept, [], args.Flag("--details"));
            };
            foreach (string line in OperationReports.MappingText(outcome.Proposal, outcome.Kept)) say(line);
            if (!dryRun)
            {
                Save(context, report, outputs, args.Positional[2], outcome.Font, args.Flag("--overwrite"));
                say($"{args.Positional[2]}: {outcome.Font.Unicode.Count} Unicode mappings");
            }
            return ExitCode.Success;
        });
    }

    // ── edit ─────────────────────────────────────────────────────────────────

    public static int Edit(CliContext context, string[] all)
    {
        CliArgs args = CliArgs.Parse(all, 1,
            ["--family", "--description", "--source", "--attribution", "--baseline", "--cell", "--remove-map", "--add-map", "--inverse", "--report"],
            ["--json", "--overwrite"], ["--remove-map", "--add-map", "--inverse"]);
        args.Expect(2, 2, "--edit takes a font and an output .tvf.");
        var request = new EditRequest(args.Value("--family"), args.Value("--description"), args.Value("--source"),
            args.Value("--attribution"), args.Number("--baseline"),
            args.Value("--cell") is { } cell ? FontTasks.ParseCell(cell) : null,
            args.Values("--remove-map"),
            [.. args.Values("--add-map").Select(spec => spec.EndsWith(":inverse", StringComparison.Ordinal)
                ? (spec[..^":inverse".Length], true) : (spec, false))],
            [.. args.Values("--inverse").Select(ParseInverse)]);
        if (request.IsEmpty) throw new CliUsageException("--edit needs at least one change, such as --family.");
        return Execute(context, args, "edit", (report, outputs, say) =>
        {
            TvfFont font = LoadFont(context, report, outputs, args.Positional[0], "font").Font;
            TvfFont next = FontTasks.Edit(font, request);
            report.Result = w =>
            {
                JsonReport.Font(w, "before", font);
                JsonReport.Font(w, "after", next);
                w.WriteBoolean("pixelsChanged", !font.Glyphs.Values.SequenceEqual(next.Glyphs.Values));
            };
            Save(context, report, outputs, args.Positional[1], next, args.Flag("--overwrite"));
            say(FontTasks.Describe(next).First());
            return ExitCode.Success;
        });

        static (string, bool) ParseInverse(string spec)
        {
            int colon = spec.LastIndexOf(':');
            return colon > 0 && spec[(colon + 1)..] is "on" or "off"
                ? (spec[..colon], spec[(colon + 1)..] == "on")
                : throw new CliUsageException($"--inverse takes NAME:on or NAME:off; not '{spec}'.");
        }
    }

    // ── merge ────────────────────────────────────────────────────────────────

    public static int Merge(CliContext context, string[] all)
    {
        CliArgs args = CliArgs.Parse(all, 1, ["--conflicts", "--report"], ["--json", "--allow-padding", "--overwrite"]);
        if (args.Positional.Count < 3) throw new CliUsageException("--merge takes an output .tvf and at least two fonts.");
        var options = new MergeOptions(args.Choice("--conflicts", "fail", "fail", "keep") == "keep"
            ? MergeConflictPolicy.Keep : MergeConflictPolicy.Fail, args.Flag("--allow-padding"));
        return Execute(context, args, "merge", (report, outputs, say) =>
        {
            MergeInput[] inputs = [.. args.Positional.Skip(1).Select(path =>
                new MergeInput(CliPaths.Display(path), LoadFont(context, report, outputs, path, "font").Font))];
            MultiMergeResult result = FontAutoMerge.Merge(inputs[0], inputs[1..], options);
            foreach (MergeConflictInfo conflict in result.Conflicts)
                report.Warnings.Add(new Finding(conflict.Kind, $"{conflict.Input} {conflict.Key}: {conflict.Detail}."));
            report.Result = w => OperationReports.Merge(w, result, options);
            foreach (string line in OperationReports.MergeText(result)) say(line);
            Save(context, report, outputs, args.Positional[0], result.Font, args.Flag("--overwrite"));
            say(FontTasks.Describe(result.Font).First());
            return ExitCode.Success;
        });
    }

    // ── compare ──────────────────────────────────────────────────────────────

    public static int Compare(CliContext context, string[] all)
    {
        CliArgs args = CliArgs.Parse(all, 1, s_report, ["--json", "--details", "--fail-on-difference", "--overwrite"]);
        args.Expect(2, 2, "--compare takes two fonts.");
        return Execute(context, args, "compare", (report, outputs, say) =>
        {
            LoadedFont first = LoadFont(context, report, outputs, args.Positional[0], "first");
            LoadedFont second = LoadFont(context, report, outputs, args.Positional[1], "second");
            FontDiff diff = FontDiff.Compare(first.Font, second.Font);
            bool sameBytes = first.Bytes.AsSpan().SequenceEqual(second.Bytes);
            report.Result = w =>
            {
                w.WriteBoolean("identicalFiles", sameBytes);
                OperationReports.Diff(w, diff, args.Flag("--details"));
            };
            foreach (string line in OperationReports.DiffText(diff)) say(line);
            return !diff.Identical && args.Flag("--fail-on-difference") ? ExitCode.CheckFailed : ExitCode.Success;
        });
    }

    // ── batch ────────────────────────────────────────────────────────────────

    public static int Batch(CliContext context, string[] all)
    {
        CliArgs args = CliArgs.Parse(all, 1, s_report, ["--json", "--overwrite", "--timings"]);
        args.Expect(1, 1, "--batch takes one manifest.");
        string full = CliPaths.Resolve(args.Positional[0], context.Directory);
        BatchManifest manifest;
        try { manifest = BatchManifest.ReadFile(full, CliPaths.Display(args.Positional[0])); }
        catch (CliUsageException malformed) when (args.Flag("--json") || args.Value("--report") != null)
        {
            // A report was asked for: it says why no step ran. Without one, the usage text follows the message.
            return Execute(context, args, "batch", (report, outputs, _) =>
            {
                AddInput(context, report, outputs, args.Positional[0], "manifest");
                return Fail(report, context, "invalid-manifest", malformed.Message, ExitCode.Usage);
            });
        }
        (string, string, bool)? manifestReport = manifest.Report is { } path
            ? (CliPaths.Display(path), CliPaths.Resolve(path, manifest.Directory), args.Flag("--overwrite") || manifest.Overwrite)
            : null;
        return Execute(context, args, "batch", (report, outputs, say) =>
            new BatchRunner(manifest, context, report, outputs, say, args.Flag("--overwrite"), args.Flag("--timings")).Run(),
            manifestReport);
    }
}
