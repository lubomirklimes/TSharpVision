using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Formats;
using TSharpVision.FontDesigner.Import;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Cli;

/// <summary><c>--export</c> and the interchange imports (<c>--import pixel-ttf|raw|atlas|psf|bdf</c>).</summary>
internal static partial class Commands
{
    // ── export ───────────────────────────────────────────────────────────────

    public static int Export(CliContext context, string[] all)
    {
        CliArgs args = CliArgs.Parse(all, 1, InterchangeOptions.ExportValued, InterchangeOptions.ExportFlags);
        args.Expect(3, 3, "--export takes a font, a format and an output file.");
        FontFormat format = FormatNames.ExportFormat(args.Positional[1])
            ?? throw new CliUsageException($"'{args.Positional[1]}' is not an export format; the formats are "
                + $"{string.Join(", ", FormatNames.Export.Select(f => f.Name))}.");
        ExportPlan plan = InterchangeOptions.ParseExport(format, args);
        string target = args.Positional[2];
        return Execute(context, args, "export", (report, outputs, say) =>
        {
            TvfFont font = LoadFont(context, report, outputs, args.Positional[0], "font").Font;
            Repertoire? repertoire = null;
            if (plan.Repertoire is { } path)
            {
                AddInput(context, report, outputs, path, "repertoire");
                repertoire = Repertoire.ReadFile(CliPaths.Resolve(path, context.Directory));
            }
            ExportResult result = RunExport(font, plan, repertoire);
            StageExport(outputs, plan, result, target, context.Directory);
            report.Result = w => ExportDetail(w, plan, result, target);
            AddLossWarnings(report, result.Report, "");
            outputs.Commit(args.Flag("--overwrite"));
            report.Outputs.AddRange(outputs.Identities);
            say($"{target}: {FormatNames.Name(format)}, {result.Data.Length} bytes"
                + (plan.Metadata != null ? $"; metadata {plan.Metadata}" : ""));
            foreach (string line in result.Report.Text()) say("  " + line);
            return ExitCode.Success;
        });
    }

    /// <exception cref="ConversionRefusedException">The font cannot be written so, or strict mode refuses.</exception>
    internal static ExportResult RunExport(TvfFont font, ExportPlan plan, Repertoire? repertoire) =>
        FontInterchange.Export(font, repertoire != null ? InterchangeOptions.WithRepertoire(plan.Request, repertoire) : plan.Request);

    /// <summary>Stages the file and its sidecar. An export never writes a TVF: that is what <c>--import</c> and saving are for.</summary>
    /// <exception cref="CliUsageException">A .tvf target, or the same path twice.</exception>
    internal static void StageExport(OutputFiles outputs, ExportPlan plan, ExportResult result, string target, string directory)
    {
        if (TvfFormat.IsTvfPath(target)) throw new CliUsageException("An export does not write .tvf; name the file for its format, such as "
            + $"font{FormatNames.Extension(plan.Format)}.");
        outputs.Add(CliPaths.Display(target), CliPaths.Resolve(target, directory), result.Data, FormatNames.Name(plan.Format));
        if (plan.Metadata is { } sidecar && result.Metadata is { } bytes)
            outputs.Add(CliPaths.Display(sidecar), CliPaths.Resolve(sidecar, directory), bytes, "metadata");
    }

    internal static void ExportDetail(System.Text.Json.Utf8JsonWriter w, ExportPlan plan, ExportResult result, string target)
    {
        w.WriteString("format", FormatNames.Name(plan.Format));
        w.WriteString("output", CliPaths.Display(target));
        if (plan.Metadata != null) w.WriteString("metadata", CliPaths.Display(plan.Metadata));
        if (plan.Format is FontFormat.Raw or FontFormat.Atlas or FontFormat.Specimen) w.WriteString("order", plan.Request.Order.Describe());
        result.Report.Write(w);
    }

    /// <summary>Losses also as warnings, so that they reach standard error without a report.</summary>
    internal static void AddLossWarnings(JsonReport report, ConversionReport conversion, string prefix)
    {
        foreach (ConversionItem item in conversion.Losses)
            report.Warnings.Add(new Finding($"conversion-{ConversionReport.CategoryName(item.Category)}", prefix + item.Message));
    }

    // ── interchange import ───────────────────────────────────────────────────

    public static int InterchangeImport(CliContext context, string[] all)
    {
        FontFormat format = FormatNames.ImportFormat(all[1])!.Value;
        CliArgs args = CliArgs.Parse(all, 2, InterchangeOptions.ImportValued, InterchangeOptions.ImportFlags);
        args.Expect(2, 2, $"--import {all[1]} takes an input file and an output .tvf.");
        if (!TvfFormat.IsTvfPath(args.Positional[1])) throw new CliUsageException("The output name must end in .tvf.");
        ImportPlan plan = InterchangeOptions.ParseImport(format, args);
        return Execute(context, args, "import", (report, outputs, say) =>
        {
            InterchangeResult result = RunImport(plan, args.Positional[0], (path, role) => ReadInput(context, report, outputs, path, role,
                    role == "metadata" ? InterchangeMetadata.MaxBytes : MaxInput(plan.Format)),
                CliPaths.Display);
            report.Result = w =>
            {
                w.WriteString("format", all[1]);
                JsonReport.Font(w, "font", result.Font);
                JsonReport.Statistics(w, "statistics", MappingStatistics.Of(result.Font));
                result.Report.Write(w);
            };
            AddLossWarnings(report, result.Report, "");
            Save(context, report, outputs, args.Positional[1], result.Font, args.Flag("--overwrite"));
            say($"{args.Positional[1]}: {result.Font.Glyphs.Count} glyphs {result.Font.Width}x{result.Font.Height}, "
                + $"{result.Font.Unicode.Count} Unicode mappings");
            foreach (string line in result.Report.Text()) say("  " + line);
            return ExitCode.Success;
        });
    }

    /// <summary>Reads the source and the sidecar through <paramref name="read"/>, which registers them as inputs.</summary>
    internal static InterchangeResult RunImport(ImportPlan plan, string input, Func<string, string, byte[]> read, Func<string, string> display)
    {
        byte[] data = read(input, "import-source");
        InterchangeRequest request = plan.Request;
        if (plan.Metadata is { } sidecar)
            request = request with { Metadata = read(sidecar, "metadata"), MetadataName = display(sidecar) };
        return FontInterchange.Import(data, Path.GetFileName(input), request);
    }

    /// <summary>The largest source each format reads: every importer refuses more before it looks at the bytes.</summary>
    internal static int MaxInput(FontFormat format) => format switch
    {
        FontFormat.TrueType => TrueTypeReader.MaxBytes,
        FontFormat.Atlas => PngCodec.MaxFileBytes,
        _ => TvfFormat.MaxFileBytes,
    };

    private static byte[] ReadInput(CliContext context, JsonReport report, OutputFiles outputs, string path, string role, int limit)
    {
        string full = CliPaths.Resolve(path, context.Directory);
        outputs.Read(full);
        byte[] bytes;
        try { bytes = FontSource.ReadBytes(full, limit); }
        catch (FontImportException ex)
        {
            throw new CliFailure(File.Exists(full) ? "unreadable" : "missing",
                File.Exists(full) ? $"{path}: {ex.Message}" : $"{path}: the file does not exist.");
        }
        report.Inputs.Add(new FileIdentity(role, CliPaths.Display(path), bytes));
        return bytes;
    }
}
