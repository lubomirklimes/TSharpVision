using System.Globalization;
using System.Text.Json;
using TSharpVision.FontDesigner.Formats;

namespace TSharpVision.FontDesigner.Cli;

/// <summary>An export as the command line or a manifest states it. Files it reads are named, not yet read.</summary>
/// <param name="Format">The target format.</param>
/// <param name="Request">Every option, except the repertoire, which is read when the export runs.</param>
/// <param name="Repertoire">A repertoire file that sets the Unicode order, or null.</param>
/// <param name="Metadata">Where the metadata sidecar goes (RAW and atlas), or null.</param>
internal sealed record ExportPlan(FontFormat Format, ExportRequest Request, string? Repertoire, string? Metadata);

/// <summary>An interchange import as the command line or a manifest states it.</summary>
/// <param name="Format">The source format.</param>
/// <param name="Request">Every option, except the sidecar's bytes, which are read when the import runs.</param>
/// <param name="Metadata">The metadata sidecar to read (RAW and atlas), or null.</param>
internal sealed record ImportPlan(FontFormat Format, InterchangeRequest Request, string? Metadata);

/// <summary>
/// The options of <c>--export</c> and of the interchange imports, shared by the command line and manifests. Each
/// option applies to some formats; one given for another format is an error, never silently ignored.
/// </summary>
internal static class InterchangeOptions
{
    /// <summary>An option: its command-line name, its manifest property, whether it is a flag, and the formats it applies to.</summary>
    private sealed record Option(string Cli, string Json, bool Flag, FontFormat[] Formats);

    private static readonly FontFormat[] s_all =
        [FontFormat.TrueType, FontFormat.Raw, FontFormat.Atlas, FontFormat.Specimen, FontFormat.Psf1, FontFormat.Psf2, FontFormat.Bdf];
    private static readonly FontFormat[] s_ordered = [FontFormat.Raw, FontFormat.Atlas, FontFormat.Specimen];
    private static readonly FontFormat[] s_sidecar = [FontFormat.Raw, FontFormat.Atlas];
    private static readonly FontFormat[] s_images = [FontFormat.Atlas, FontFormat.Specimen];
    private static readonly FontFormat[] s_ttf = [FontFormat.TrueType];
    private static readonly FontFormat[] s_psf = [FontFormat.Psf1, FontFormat.Psf2];

    private static readonly Option[] s_export =
    [
        new("--metadata", "metadata", false, s_sidecar),
        new("--order", "order", false, s_ordered),
        new("--repertoire", "repertoire", false, s_ordered),
        new("--missing", "missing", false, s_ordered),
        new("--layout", "layout", false, [FontFormat.Raw]),
        new("--bit-order", "bitOrder", false, [FontFormat.Raw]),
        new("--pad", "pad", false, [FontFormat.Raw]),
        new("--columns", "columns", false, s_images),
        new("--scale", "scale", false, s_images),
        new("--spacing", "spacing", false, [FontFormat.Atlas]),
        new("--margin", "margin", false, [FontFormat.Atlas]),
        new("--ink", "ink", false, [FontFormat.Atlas]),
        new("--paper", "paper", false, [FontFormat.Atlas]),
        new("--family", "family", false, s_ttf),
        new("--style", "style", false, s_ttf),
        new("--version", "version", false, s_ttf),
        new("--postscript-name", "postScriptName", false, s_ttf),
        new("--unique-id", "uniqueId", false, s_ttf),
        new("--units-per-pixel", "unitsPerPixel", false, s_ttf),
        new("--notdef", "notdef", false, s_ttf),
        new("--drop-unmapped", "dropUnmapped", true, s_ttf),
        new("--fill-count", "fillCount", true, [FontFormat.Psf1]),
        new("--no-unicode-table", "noUnicodeTable", true, s_psf),
        new("--bbox", "bbox", false, [FontFormat.Bdf]),
        new("--strict", "strict", true, s_all),
    ];

    private static readonly Option[] s_import =
    [
        new("--metadata", "metadata", false, s_sidecar),
        new("--cell", "cell", false, s_sidecar),
        new("--count", "count", false, s_sidecar),
        new("--baseline", "baseline", false, [FontFormat.Raw, FontFormat.Atlas, FontFormat.Psf2]),
        new("--layout", "layout", false, [FontFormat.Raw]),
        new("--bit-order", "bitOrder", false, [FontFormat.Raw]),
        new("--pad", "pad", false, [FontFormat.Raw]),
        new("--offset", "offset", false, [FontFormat.Raw]),
        new("--columns", "columns", false, [FontFormat.Atlas]),
        new("--origin", "origin", false, [FontFormat.Atlas]),
        new("--spacing", "spacing", false, [FontFormat.Atlas]),
        new("--scale", "scale", false, [FontFormat.Atlas]),
        new("--ink", "ink", false, [FontFormat.Atlas]),
        new("--threshold", "threshold", false, [FontFormat.Atlas]),
        new("--strict", "strict", true, s_all),
    ];

    /// <summary>The valued options of <c>--export</c>, with the command's own.</summary>
    public static string[] ExportValued => [.. s_export.Where(o => !o.Flag).Select(o => o.Cli), "--report"];

    public static string[] ExportFlags => [.. s_export.Where(o => o.Flag).Select(o => o.Cli), "--json", "--overwrite"];

    public static string[] ImportValued => [.. s_import.Where(o => !o.Flag).Select(o => o.Cli), "--report"];

    public static string[] ImportFlags => [.. s_import.Where(o => o.Flag).Select(o => o.Cli), "--json", "--overwrite"];

    /// <summary>The manifest properties of an export step's options.</summary>
    public static IEnumerable<string> ExportProperties => s_export.Select(o => o.Json);

    /// <summary>The manifest properties of an interchange import step's options.</summary>
    public static IEnumerable<string> ImportProperties => s_import.Select(o => o.Json);

    // ── export ───────────────────────────────────────────────────────────────

    /// <exception cref="CliUsageException">An option of another format, or a malformed value.</exception>
    public static ExportPlan ParseExport(FontFormat format, CliArgs args)
    {
        Check(s_export, format, args, "export");
        var request = new ExportRequest(format, args.Flag("--strict"), args.Value("--metadata") != null);

        string? repertoire = args.Value("--repertoire");
        string orderText = args.Value("--order") ?? (repertoire != null ? "unicode" : "glyphs");
        bool blank = args.Choice("--missing", "fail", "fail", "blank") == "blank";
        GlyphOrderSpec order = orderText switch
        {
            "glyphs" => GlyphOrderSpec.Ids,
            "unicode" => new GlyphOrderSpec(GlyphOrderKind.Unicode),
            _ when orderText.StartsWith("map:", StringComparison.Ordinal) && orderText.Length > 4 =>
                new GlyphOrderSpec(GlyphOrderKind.LegacyMap, orderText[4..]),
            _ => throw new CliUsageException($"--order takes glyphs, map:NAME or unicode; not '{orderText}'."),
        };
        if (repertoire != null && order.Kind != GlyphOrderKind.Unicode)
            throw new CliUsageException("--repertoire sets a Unicode order; it cannot be combined with --order " + orderText + ".");
        request = request with { Order = order with { BlankMissing = blank } };

        request = request with
        {
            Raw = new RawLayout(
                args.Choice("--layout", "rows", "rows", "scanline") == "scanline",
                args.Choice("--bit-order", "msb", "msb", "lsb") == "lsb",
                args.Choice("--pad", "byte", "byte", "word") == "word"),
            Columns = Positive(args, "--columns") ?? 16,
            Scale = Positive(args, "--scale"),
            Spacing = NotNegative(args, "--spacing") ?? 0,
            Margin = NotNegative(args, "--margin") ?? 0,
            Ink = args.Value("--ink") is { } ink ? Color(ink, "--ink") : 0x000000,
            Paper = args.Value("--paper") is { } paper ? paper == "transparent" ? null : Color(paper, "--paper") : 0xFFFFFF,
            TrueType = new TrueTypeOptions(args.Value("--family"), args.Value("--style") ?? "Regular",
                args.Value("--version") ?? "Version 1.000", args.Value("--postscript-name"), args.Value("--unique-id"),
                Positive(args, "--units-per-pixel"), args.Choice("--notdef", "box", "box", "blank") == "blank",
                args.Flag("--drop-unmapped")),
            FillCount = args.Flag("--fill-count"),
            UnicodeTable = !args.Flag("--no-unicode-table"),
            TightBoxes = args.Choice("--bbox", "tight", "tight", "cell") == "tight",
        };
        if (args.Value("--metadata") is { } sidecar && !sidecar.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            throw new CliUsageException("--metadata names a .json file.");
        return new ExportPlan(format, request, repertoire, args.Value("--metadata"));
    }

    /// <summary>The order with the repertoire's scalars, once the file is read.</summary>
    public static ExportRequest WithRepertoire(ExportRequest request, Editing.Repertoire repertoire) =>
        request with { Order = request.Order with { Scalars = [.. repertoire.Scalars] } };

    // ── import ───────────────────────────────────────────────────────────────

    /// <exception cref="CliUsageException">An option of another format, or a malformed value.</exception>
    public static ImportPlan ParseImport(FontFormat format, CliArgs args)
    {
        Check(s_import, format, args, "import");
        var request = new InterchangeRequest(format, args.Flag("--strict"));
        if (args.Value("--cell") is { } cell)
        {
            (int width, int height) = FontTasks.ParseCell(cell);
            request = request with { Width = width, Height = height };
        }
        (int x, int y) = args.Value("--origin") is { } origin ? Pair(origin) : (0, 0);
        request = request with
        {
            Baseline = args.Number("--baseline"),
            Count = NotNegative(args, "--count") ?? 0,
            Raw = new RawLayout(
                args.Choice("--layout", "rows", "rows", "scanline") == "scanline",
                args.Choice("--bit-order", "msb", "msb", "lsb") == "lsb",
                args.Choice("--pad", "byte", "byte", "word") == "word",
                NotNegative(args, "--offset") ?? 0),
            Columns = NotNegative(args, "--columns") ?? 0,
            OffsetX = x,
            OffsetY = y,
            Spacing = NotNegative(args, "--spacing") ?? 0,
            Scale = Positive(args, "--scale") ?? 1,
            Ink = args.Choice("--ink", "auto", "auto", "dark", "light", "alpha") switch
            {
                "dark" => AtlasInk.Dark,
                "light" => AtlasInk.Light,
                "alpha" => AtlasInk.Alpha,
                _ => AtlasInk.Auto,
            },
            Threshold = args.Number("--threshold") is { } level
                ? level is >= 1 and <= 255 ? level : throw new CliUsageException("--threshold takes 1-255.")
                : null,
        };
        return new ImportPlan(format, request, args.Value("--metadata"));

        static (int, int) Pair(string text)
        {
            string[] parts = text.Split(',');
            if (parts.Length != 2) throw new CliUsageException($"--origin takes X,Y; not '{text}'.");
            int px = CliArgs.ParseNumber(parts[0], "--origin"), py = CliArgs.ParseNumber(parts[1], "--origin");
            return px >= 0 && py >= 0 ? (px, py) : throw new CliUsageException("--origin cannot be negative.");
        }
    }

    // ── manifests ────────────────────────────────────────────────────────────

    /// <summary>
    /// A manifest step's option properties as command-line arguments, so that both are read by the same code. A
    /// property not in the table is left to the caller, which has already refused unknown ones.
    /// </summary>
    /// <exception cref="CliUsageException">A property of the wrong type.</exception>
    public static string[] ArgumentsOf(JsonElement step, bool export, Func<string, string, CliUsageException> error)
    {
        var list = new List<string>();
        foreach (Option option in export ? s_export : s_import)
        {
            if (!step.TryGetProperty(option.Json, out JsonElement value)) continue;
            if (option.Flag)
            {
                if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw error(option.Json, "must be true or false");
                if (value.ValueKind == JsonValueKind.True) list.Add(option.Cli);
                continue;
            }
            string text = value.ValueKind switch
            {
                JsonValueKind.String => value.GetString()!,
                JsonValueKind.Number when value.TryGetInt32(out int number) => number.ToString(CultureInfo.InvariantCulture),
                _ => throw error(option.Json, "must be a string or a whole number"),
            };
            list.Add(option.Cli);
            list.Add(text);
        }
        return [.. list];
    }

    /// <summary>The manifest property of a command-line option, for messages about manifests.</summary>
    public static string JsonName(string cli) =>
        s_export.Concat(s_import).FirstOrDefault(o => o.Cli == cli)?.Json ?? cli;

    // ── helpers ──────────────────────────────────────────────────────────────

    private static void Check(Option[] options, FontFormat format, CliArgs args, string direction)
    {
        foreach (Option option in options)
        {
            bool given = option.Flag ? args.Flag(option.Cli) : args.Value(option.Cli) != null;
            if (given && !option.Formats.Contains(format))
                throw new CliUsageException($"{option.Cli} does not apply to a {FormatNames.Name(format)} {direction}.");
        }
    }

    private static int? Positive(CliArgs args, string name) =>
        args.Number(name) is { } value ? value > 0 ? value : throw new CliUsageException($"{name} takes a number above 0.") : null;

    private static int? NotNegative(CliArgs args, string name) =>
        args.Number(name) is { } value ? value >= 0 ? value : throw new CliUsageException($"{name} cannot be negative.") : null;

    private static int Color(string text, string name) =>
        InterchangeMetadata.ParseColor(text.TrimStart('#'))
        ?? throw new CliUsageException($"{name} takes a color RRGGBB, such as 000000; not '{text}'.");
}
