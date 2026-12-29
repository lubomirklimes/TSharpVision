using System.Text;
using System.Text.Json;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Formats;
using TSharpVision.FontDesigner.Mapping;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Cli;

/// <summary>One step of a batch, as the manifest states it. Paths are as written; the runner resolves them.</summary>
internal abstract record BatchStep(int Index, string Op);

internal sealed record OpenStep(int Index, string Name, string Input) : BatchStep(Index, "open");

/// <param name="Interchange">For an interchange format (<c>"format"</c> instead of <c>"profile"</c>): its options.</param>
internal sealed record ImportStep(int Index, string Name, string Input, string Profile, string? Shape, int? Baseline, ImportPlan? Interchange = null)
    : BatchStep(Index, "import");

internal sealed record ExportStep(int Index, string Font, string Output, ExportPlan Plan) : BatchStep(Index, "export");

internal sealed record MapStep(int Index, string Font, string Profile, MappingOptions Options, string Confidence) : BatchStep(Index, "map");

internal sealed record EditStep(int Index, string Font, EditRequest Request) : BatchStep(Index, "edit");

internal sealed record MergeStep(int Index, string Into, IReadOnlyList<string> From, string Name, MergeOptions Options)
    : BatchStep(Index, "merge");

internal sealed record ValidateStep(int Index, string Font, bool Strict, string? Require, bool FailOnProblem) : BatchStep(Index, "validate");

internal sealed record CoverageStep(int Index, string Font, string Repertoire, bool FailOnProblem) : BatchStep(Index, "coverage");

internal sealed record CompareStep(int Index, string First, string Second, bool FailOnDifference) : BatchStep(Index, "compare");

internal sealed record SaveStep(int Index, string Font, string Output, string? Provenance) : BatchStep(Index, "save");

// ── Glyph construction steps (R1e.6), additive to version 1 ──────────────────

internal sealed record TransformStep(int Index, string Font, string Glyphs, IReadOnlyList<Glyphs.GlyphTransform> Steps,
    Glyphs.OverflowPolicy Overflow, int[]? Pad) : BatchStep(Index, "transform");

internal sealed record ComposeStep(int Index, string Font, int Target, IReadOnlyList<Glyphs.GlyphComponent> Components,
    IReadOnlyList<string> References, Glyphs.OverflowPolicy Overflow, Glyphs.ExistingPolicy Existing, bool Alternative)
    : BatchStep(Index, "compose");

internal sealed record GenerateStep(int Index, string Font, string Kind, IReadOnlyList<int>? Chars, Glyphs.GraphicOptions Graphic,
    string? GeometryFrom, Glyphs.AccentOptions Accent, IReadOnlyList<string> References, bool AcceptUnsafe, bool FailOnRefused)
    : BatchStep(Index, "generate");

internal sealed record RecipesStep(int Index, string Font, string Recipes, IReadOnlyList<string> References, IReadOnlyList<string> Only,
    bool KeepGoing) : BatchStep(Index, "recipes");

internal sealed record CompleteStep(int Index, string Font, string Repertoire, IReadOnlyList<string> References, string? Recipes,
    IReadOnlyDictionary<int, int> Aliases, string? Select, bool AcceptUnsafe, Glyphs.RoomPolicy Room, bool UseReferences, bool UseAccents,
    bool UseGenerators, bool Plan, bool FailOnIncomplete) : BatchStep(Index, "complete");

internal sealed record SimilarStep(int Index, string Font, string Glyph, string? In, int Shift, int Top) : BatchStep(Index, "similar");

/// <summary>
/// A batch manifest, read strictly: an unknown property, a wrong type, a name used before it is defined or an output
/// named twice is an error before anything runs. See docs/font-designer-cli.md.
/// </summary>
internal sealed record BatchManifest(string Display, string Directory, bool Overwrite, string? Report, IReadOnlyList<BatchStep> Steps)
{
    public const string Format = "tsharpvision-font-batch";
    public const int Version = 1;
    public const int MaxBytes = 1024 * 1024;
    public const int MaxSteps = 1000;

    private static readonly string[] s_ops = ["open", "import", "map", "edit", "merge", "validate", "coverage", "compare", "save", "export",
        "transform", "compose", "generate", "recipes", "complete", "similar"];

    /// <exception cref="CliUsageException">Unreadable, malformed, of another version, or inconsistent.</exception>
    public static BatchManifest ReadFile(string fullPath, string display)
    {
        byte[] bytes;
        try
        {
            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaxBytes) throw new CliUsageException($"{display}: the manifest is larger than 1 MiB.");
            bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new CliUsageException($"{display}: the manifest cannot be read ({ex.Message}).");
        }
        return Parse(bytes, display, Path.GetDirectoryName(fullPath)!) with { Bytes = bytes, FullPath = fullPath };
    }

    /// <summary>The manifest as read, for the report: it is not read a second time.</summary>
    public byte[] Bytes { get; init; } = [];

    /// <summary>Where the manifest is, so that no output can replace it.</summary>
    public string FullPath { get; init; } = "";

    /// <exception cref="CliUsageException">Malformed, of another version, or inconsistent.</exception>
    public static BatchManifest Parse(byte[] bytes, string display, string directory)
    {
        ReadOnlyMemory<byte> text = bytes;
        if (text.Span.StartsWith("\uFEFF"u8)) text = text[3..];
        try { FontBuilding.StrictUtf8.GetCharCount(text.Span); }
        catch (DecoderFallbackException) { throw new CliUsageException($"{display}: the manifest is not valid UTF-8."); }
        JsonDocument document;
        try { document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 16, AllowDuplicateProperties = false }); }
        catch (JsonException ex) { throw new CliUsageException($"{display}: not valid JSON ({ex.Message})."); }
        using (document)
        {
            try { return Read(document, display, directory); }
            // System.Text.Json reads escaped text lazily: a lone surrogate (\ud800) fails only when the string is read.
            catch (InvalidOperationException ex) when (ex is not ObjectDisposedException)
            {
                throw new CliUsageException($"{display}: a string is not valid Unicode text (a lone surrogate escape).");
            }
        }
    }

    private static BatchManifest Read(JsonDocument document, string display, string directory)
    {
        {
            var at = new Reader(display);
            JsonElement root = document.RootElement;
            at.Object(root, "the manifest", ["$schema", "format", "version", "overwrite", "report", "steps"]);
            if (at.String(root, "format", required: true) != Format)
                throw at.Error("format", $"must be \"{Format}\"");
            int version = at.Integer(root, "version", required: true)!.Value;
            if (version != Version)
                throw new CliUsageException($"{display}: manifest version {version} is not supported; this build reads version {Version}.");
            at.String(root, "$schema", required: false);
            bool overwrite = at.Boolean(root, "overwrite");
            string? report = at.String(root, "report", required: false);
            if (!root.TryGetProperty("steps", out JsonElement steps) || steps.ValueKind != JsonValueKind.Array || steps.GetArrayLength() == 0)
                throw at.Error("steps", "must be a list of at least one step");
            if (steps.GetArrayLength() > MaxSteps) throw at.Error("steps", $"has more than {MaxSteps} steps");

            var list = new List<BatchStep>();
            int index = 0;
            foreach (JsonElement step in steps.EnumerateArray())
                list.Add(at.Step(step, ++index));
            Check(at, list, report, directory);
            return new BatchManifest(display, directory, overwrite, report, list);
        }
    }

    /// <summary>Names defined before use and never twice; each output once.</summary>
    private static void Check(Reader at, List<BatchStep> steps, string? report, string directory)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var outputs = new HashSet<string>(CliPaths.Comparer);
        // Compared as resolved paths, so that "a.tvf" and "./a.tvf" are one file.
        string Key(string path) => CliPaths.Resolve(path, directory);
        if (report != null) outputs.Add(Key(report));
        foreach (BatchStep step in steps)
        {
            string where = $"steps[{step.Index}] ({step.Op})";
            IEnumerable<string> uses = step switch
            {
                MapStep s => [s.Font],
                EditStep s => [s.Font],
                MergeStep s => [s.Into, .. s.From],
                ValidateStep s => [s.Font],
                CoverageStep s => [s.Font],
                CompareStep s => [s.First, s.Second],
                SaveStep s => [s.Font],
                ExportStep s => [s.Font],
                TransformStep s => [s.Font],
                ComposeStep s => [s.Font, .. s.References],
                GenerateStep s => [s.Font, .. s.References, .. s.GeometryFrom is { } g ? [g] : Array.Empty<string>()],
                RecipesStep s => [s.Font, .. s.References],
                CompleteStep s => [s.Font, .. s.References],
                SimilarStep s => [s.Font, .. s.In is { } other ? [other] : Array.Empty<string>()],
                _ => [],
            };
            foreach (string use in uses)
                if (!names.Contains(use))
                    throw new CliUsageException($"{at.File}: {where}: no document named '{use}' is open at this step.");
            string? defines = step switch
            {
                OpenStep s => s.Name,
                ImportStep s => s.Name,
                MergeStep s when s.Name != s.Into => s.Name,
                _ => null,
            };
            if (defines != null && !names.Add(defines))
                throw new CliUsageException($"{at.File}: {where}: a document named '{defines}' already exists.");
            IReadOnlyList<string> references = step switch
            {
                ComposeStep s => s.References,
                GenerateStep s => s.References,
                RecipesStep s => s.References,
                CompleteStep s => s.References,
                _ => [],
            };
            string? changed = step switch
            {
                ComposeStep s => s.Font,
                GenerateStep s => s.Font,
                RecipesStep s => s.Font,
                CompleteStep s => s.Font,
                _ => null,
            };
            if (changed != null && references.Contains(changed))
                throw new CliUsageException($"{at.File}: {where}: a document cannot be its own reference.");
            if (references.Distinct(StringComparer.Ordinal).Count() != references.Count)
                throw new CliUsageException($"{at.File}: {where}: a reference is named twice.");
            if (references.Contains(Glyphs.FontSet.DocumentName))
                throw new CliUsageException($"{at.File}: {where}: '{Glyphs.FontSet.DocumentName}' names the font itself and cannot be a reference.");
            if (step is MergeStep merge && merge.From.Contains(merge.Into))
                throw new CliUsageException($"{at.File}: {where}: '{merge.Into}' cannot be merged into itself.");
            string?[] written = step switch
            {
                SaveStep save => [save.Output, save.Provenance],
                ExportStep export => [export.Output, export.Plan.Metadata],
                _ => [],
            };
            foreach (string? path in written)
                if (path != null && !outputs.Add(Key(path)))
                    throw new CliUsageException($"{at.File}: {where}: '{path}' is written twice.");
        }
    }

    /// <summary>Strict reading of one JSON object at a time, with the location in every message.</summary>
    private sealed class Reader(string file)
    {
        private string _where = "the manifest";

        public string File => file;

        public CliUsageException Error(string key, string problem) => new($"{file}: {_where}: '{key}' {problem}.");

        public void Object(JsonElement element, string where, string[] allowed)
        {
            _where = where;
            if (element.ValueKind != JsonValueKind.Object) throw new CliUsageException($"{file}: {where} must be a JSON object.");
            foreach (JsonProperty property in element.EnumerateObject())
                if (!allowed.Contains(property.Name))
                    throw new CliUsageException($"{file}: {where}: unknown property '{property.Name}'. Expected: {string.Join(", ", allowed)}.");
        }

        public string? String(JsonElement element, string key, bool required)
        {
            if (!element.TryGetProperty(key, out JsonElement value))
                return required ? throw Error(key, "is required") : null;
            if (value.ValueKind != JsonValueKind.String) throw Error(key, "must be a string");
            return value.GetString();
        }

        public string Name(JsonElement element, string key)
        {
            string name = String(element, key, required: true)!;
            bool valid = name.Length is >= 1 and <= 40 && char.IsAsciiLetterOrDigit(name[0])
                && name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '_' or '.');
            return valid ? name : throw Error(key, $"\"{name}\" is not a document name: 1-40 characters a-z, 0-9, '-', '_' and '.', starting with a letter or digit");
        }

        public int? Integer(JsonElement element, string key, bool required = false)
        {
            if (!element.TryGetProperty(key, out JsonElement value))
                return required ? throw Error(key, "is required") : null;
            return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : throw Error(key, "must be a whole number");
        }

        public bool Boolean(JsonElement element, string key)
        {
            if (!element.TryGetProperty(key, out JsonElement value)) return false;
            return value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => throw Error(key, "must be true or false"),
            };
        }

        public string Choice(JsonElement element, string key, string fallback, params string[] choices)
        {
            string value = String(element, key, required: false) ?? fallback;
            return choices.Contains(value) ? value : throw Error(key, $"takes {string.Join(", ", choices)}");
        }

        public List<string> Strings(JsonElement element, string key, Func<string, bool>? valid = null)
        {
            if (!element.TryGetProperty(key, out JsonElement value)) return [];
            if (value.ValueKind != JsonValueKind.Array) throw Error(key, "must be a list of strings");
            var list = new List<string>();
            foreach (JsonElement item in value.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String || (valid != null && !valid(item.GetString()!)))
                    throw Error(key, "must be a list of valid names");
                list.Add(item.GetString()!);
            }
            return list;
        }

        /// <summary>Options read as the command line reads them; a message names the manifest property.</summary>
        private T Options<T>(string where, Func<T> parse)
        {
            try { return parse(); }
            catch (CliUsageException ex)
            {
                string message = System.Text.RegularExpressions.Regex.Replace(ex.Message, "--[a-z-]+",
                    m => $"'{InterchangeOptions.JsonName(m.Value)}'");
                throw new CliUsageException($"{file}: {where}: {message}");
            }
        }

        private T Glyph<T>(string key, Func<T> parse)
        {
            try { return parse(); }
            catch (Glyphs.GlyphOperationException ex) { throw Error(key, ex.Message.TrimEnd('.')); }
        }

        private Glyphs.OverflowPolicy Overflow(JsonElement step) =>
            Choice(step, "overflow", "reject", "reject", "clip") == "clip" ? Glyphs.OverflowPolicy.Clip : Glyphs.OverflowPolicy.Reject;

        private Glyphs.ExistingPolicy Existing(JsonElement step, string fallback) =>
            Choice(step, "onExisting", fallback, "skip", "fail", "replace") switch
            {
                "fail" => Glyphs.ExistingPolicy.Fail,
                "replace" => Glyphs.ExistingPolicy.Replace,
                _ => Glyphs.ExistingPolicy.Skip,
            };

        private Glyphs.RoomPolicy Room(JsonElement step) =>
            Choice(step, "room", "shift", "reject", "shift", "elide") switch
            {
                "reject" => Glyphs.RoomPolicy.Reject,
                "elide" => Glyphs.RoomPolicy.Elide,
                _ => Glyphs.RoomPolicy.Shift,
            };

        private List<string> References(JsonElement step) => Strings(step, "references", n => n.Length is >= 1 and <= 40);

        private (int, int)? Pair(JsonElement step, string key)
        {
            if (String(step, key, false) is not { } text) return null;
            string[] parts = text.Split(',');
            return parts.Length == 2 && int.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int a)
                && int.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int b)
                && a <= TvfFormat.MaxSide && b <= TvfFormat.MaxSide
                ? (a, b) : throw Error(key, "is two numbers, such as \"4,3\"");
        }

        private int Bounded(JsonElement step, string key, int fallback, int min, int max)
        {
            int value = Integer(step, key) ?? fallback;
            return value >= min && value <= max ? value : throw Error(key, $"is {min}-{max}");
        }

        /// <summary>The glyph construction steps: the same operations and options as their commands.</summary>
        private BatchStep Construction(JsonElement step, int index, string op, string where)
        {
            switch (op)
            {
                case "transform":
                {
                    Object(step, where, ["op", "font", "glyphs", "steps", "overflow", "cellPad"]);
                    List<string> texts = Strings(step, "steps");
                    IReadOnlyList<Glyphs.GlyphTransform> steps = Glyph("steps", () => Glyphs.GlyphTransform.ParseAll(texts));
                    int[]? pad = null;
                    if (String(step, "cellPad", false) is { } p)
                    {
                        string[] parts = p.Split(',');
                        pad = parts.Length == 4 && parts.All(t => int.TryParse(t, System.Globalization.NumberStyles.AllowLeadingSign,
                            System.Globalization.CultureInfo.InvariantCulture, out int n) && Math.Abs(n) <= TvfFormat.MaxSide)
                            ? [.. parts.Select(t => int.Parse(t, System.Globalization.CultureInfo.InvariantCulture))]
                            : throw Error("cellPad", "is \"LEFT,TOP,RIGHT,BOTTOM\" pixels");
                    }
                    string? glyphs = String(step, "glyphs", false);
                    if (steps.Count == 0 && pad == null) throw Error("steps", "must name at least one step, or give cellPad");
                    if (steps.Count > 0 && glyphs == null) throw Error("glyphs", "is required with steps");
                    if (glyphs != null) Glyph("glyphs", () => Glyphs.GlyphSelection.Check(glyphs));
                    return new TransformStep(index, Name(step, "font"), glyphs ?? "", steps, Overflow(step), pad);
                }
                case "compose":
                {
                    Object(step, where, ["op", "font", "target", "components", "references", "overflow", "onExisting", "alternative"]);
                    string target = String(step, "target", true)!;
                    int scalar = Glyph("target", () => Glyphs.GlyphRef.Parse(target).Scalar ?? throw new Glyphs.GlyphOperationException("invalid-operation", "a character, not a glyph ID"));
                    List<string> texts = Strings(step, "components");
                    if (texts.Count is 0 or > Glyphs.GlyphComponent.MaxComponents) throw Error("components", $"is a list of 1-{Glyphs.GlyphComponent.MaxComponents} components");
                    IReadOnlyList<Glyphs.GlyphComponent> components = Glyph("components", () => texts.Select(Glyphs.GlyphCompose.ParseComponent).ToList());
                    return new ComposeStep(index, Name(step, "font"), scalar, components, References(step), Overflow(step), Existing(step, "fail"),
                        Boolean(step, "alternative"));
                }
                case "generate":
                {
                    Object(step, where, ["op", "font", "kind", "chars", "onExisting", "geometryFrom", "line", "thickness", "gap", "heavy", "tile",
                        "phase", "allowSeam", "margin", "stroke", "head", "room", "gapAbove", "allowTouch", "references", "markFont",
                        "acceptUnsafe", "onFailure"]);
                    string kind = Choice(step, "kind", "", "box", "blocks", "shades", "symbols", "accents");
                    string? charsText = String(step, "chars", false);
                    IReadOnlyList<int>? chars = charsText == null ? null : Glyph("chars", () => Glyphs.GlyphSelection.Scalars(charsText,
                        kind == "accents" ? null : Glyphs.GraphicGenerator.Supported(Glyphs.GraphicGenerator.ParseKind(kind))));
                    if (kind == "accents" && chars == null) throw Error("chars", "is required for accents, such as \"czech-slovak\"");
                    if (kind != "accents" && chars?.Where(s => !Glyphs.GraphicGenerator.Supported(Glyphs.GraphicGenerator.ParseKind(kind)).Contains(s)).ToList() is { Count: > 0 } other)
                        throw Error("chars", $"names {Glyphs.GlyphSelection.Describe(other)}, which the {kind} generator does not draw");
                    (int, int)? line = Pair(step, "line"), thickness = Pair(step, "thickness"), phase = Pair(step, "phase");
                    if (thickness is { } t && (t.Item1 < 1 || t.Item2 < 1)) throw Error("thickness", "is two numbers of at least 1, such as \"1,1\"");
                    string? tile = String(step, "tile", false);
                    if (tile != null && chars is not { Count: 1 }) throw Error("tile", "applies to one shade: give chars with one shade character");
                    if (tile != null) Glyph("tile", () => Glyphs.Shades.Parse("tile", tile));
                    var graphic = new Glyphs.GraphicOptions(Existing(step, "skip"),
                        new Glyphs.BoxGeometry.Settings(line?.Item1, line?.Item2, thickness?.Item1, thickness?.Item2,
                            Integer(step, "gap") is { } gap ? Bounded(step, "gap", 1, 1, 16) : null, Bounded(step, "heavy", 2, 2, 4)),
                        null, tile != null ? new Dictionary<int, string> { [chars![0]] = tile } : null, phase ?? (0, 0), Boolean(step, "allowSeam"),
                        new Glyphs.SymbolOptions(Bounded(step, "margin", 0, 0, 16), Bounded(step, "stroke", 0, 0, 16), Bounded(step, "head", 0, 0, 32)));
                    string? markFont = String(step, "markFont", false);
                    List<string> references = References(step);
                    if (markFont != null && !references.Contains(markFont)) throw Error("markFont", "must be one of the references");
                    var accent = new Glyphs.AccentOptions(Room(step), Bounded(step, "gapAbove", 1, 0, 4), Boolean(step, "allowTouch"), MarkFont: markFont);
                    return new GenerateStep(index, Name(step, "font"), kind, chars, graphic, String(step, "geometryFrom", false), accent, references,
                        Boolean(step, "acceptUnsafe"), Choice(step, "onFailure", "fail", "fail", "report") == "fail");
                }
                case "recipes":
                    Object(step, where, ["op", "font", "recipes", "references", "only", "keepGoing"]);
                    return new RecipesStep(index, Name(step, "font"), String(step, "recipes", true)!, References(step), Strings(step, "only"),
                        Boolean(step, "keepGoing"));
                case "complete":
                {
                    Object(step, where, ["op", "font", "repertoire", "references", "recipes", "aliases", "select", "acceptUnsafe", "room",
                        "useReferences", "useAccents", "useGenerators", "plan", "onFailure"]);
                    var aliases = new Dictionary<int, int>();
                    if (step.TryGetProperty("aliases", out JsonElement map))
                    {
                        if (map.ValueKind != JsonValueKind.Object) throw Error("aliases", "is an object of characters, such as {\"U+00A0\": \"U+0020\"}");
                        foreach (JsonProperty entry in map.EnumerateObject())
                        {
                            if (entry.Value.ValueKind != JsonValueKind.String) throw Error("aliases", "maps a character to a character");
                            string to = entry.Value.GetString()!;
                            aliases[Glyph("aliases", () => Glyphs.GlyphRef.Parse(entry.Name).Scalar ?? throw new Glyphs.GlyphOperationException("invalid-operation", "a character"))] =
                                Glyph("aliases", () => Glyphs.GlyphRef.Parse(to).Scalar ?? throw new Glyphs.GlyphOperationException("invalid-operation", "a character"));
                        }
                    }
                    string? select = String(step, "select", false);
                    if (select != null) Glyph("select", () => Glyphs.GlyphSelection.Scalars(select, []));
                    bool Default(string key) => !step.TryGetProperty(key, out _) || Boolean(step, key);
                    return new CompleteStep(index, Name(step, "font"), String(step, "repertoire", true)!, References(step), String(step, "recipes", false),
                        aliases, select, Boolean(step, "acceptUnsafe"), Room(step), Default("useReferences"), Default("useAccents"), Default("useGenerators"),
                        Boolean(step, "plan"), Choice(step, "onFailure", "fail", "fail", "report") == "fail");
                }
                default:
                {
                    Object(step, where, ["op", "font", "glyph", "in", "shift", "top"]);
                    string glyph = String(step, "glyph", true)!;
                    Glyph("glyph", () => Glyphs.GlyphRef.Parse(glyph));
                    return new SimilarStep(index, Name(step, "font"), glyph, step.TryGetProperty("in", out _) ? Name(step, "in") : null,
                        Bounded(step, "shift", 1, 0, Glyphs.GlyphSimilarity.MaxRadius), Bounded(step, "top", 5, 1, 100));
                }
            }
        }

        public BatchStep Step(JsonElement step, int index)
        {
            string where = $"steps[{index}]";
            if (step.ValueKind != JsonValueKind.Object) throw new CliUsageException($"{file}: {where} must be a JSON object.");
            _where = where;
            string op = String(step, "op", required: true)!;
            if (!s_ops.Contains(op)) throw Error("op", $"'{op}' is not an operation; the operations are {string.Join(", ", s_ops)}");
            where = $"steps[{index}] ({op})";
            switch (op)
            {
                case "open":
                    Object(step, where, ["op", "name", "input"]);
                    return new OpenStep(index, Name(step, "name"), String(step, "input", true)!);
                case "import":
                {
                    if (!step.TryGetProperty("format", out _))
                    {
                        Object(step, where, ["op", "name", "input", "profile", "shape", "baseline"]);
                        return new ImportStep(index, Name(step, "name"), String(step, "input", true)!, String(step, "profile", true)!,
                            String(step, "shape", false), Integer(step, "baseline"));
                    }
                    // An interchange format: "format" instead of "profile", with the options of --import FORMAT.
                    Object(step, where, ["op", "name", "input", "format", .. InterchangeOptions.ImportProperties]);
                    string formatName = String(step, "format", true)!;
                    FontFormat format = FormatNames.ImportFormat(formatName)
                        ?? throw Error("format", $"takes {string.Join(", ", FormatNames.Import.Select(f => f.Name))}");
                    ImportPlan plan = Options(where, () => InterchangeOptions.ParseImport(format,
                        CliArgs.Parse(InterchangeOptions.ArgumentsOf(step, export: false, Error), 0,
                            InterchangeOptions.ImportValued, InterchangeOptions.ImportFlags)));
                    return new ImportStep(index, Name(step, "name"), String(step, "input", true)!, formatName, null, null, plan);
                }
                case "export":
                {
                    Object(step, where, ["op", "font", "format", "output", .. InterchangeOptions.ExportProperties]);
                    string formatName = String(step, "format", true)!;
                    FontFormat format = FormatNames.ExportFormat(formatName)
                        ?? throw Error("format", $"takes {string.Join(", ", FormatNames.Export.Select(f => f.Name))}");
                    string output = String(step, "output", true)!;
                    if (TvfFormat.IsTvfPath(output)) throw Error("output", "is an exported file, not .tvf; use save for TVF");
                    ExportPlan plan = Options(where, () => InterchangeOptions.ParseExport(format,
                        CliArgs.Parse(InterchangeOptions.ArgumentsOf(step, export: true, Error), 0,
                            InterchangeOptions.ExportValued, InterchangeOptions.ExportFlags)));
                    return new ExportStep(index, Name(step, "font"), output, plan);
                }
                case "map":
                {
                    Object(step, where, ["op", "font", "profile", "source", "conflicts", "aliases", "controlPictures", "suspects",
                        "allowMismatch", "confidence"]);
                    MappingAddress? address;
                    try { address = FontTasks.ParseAddress(String(step, "source", false)); }
                    catch (CliUsageException) { throw Error("source", "takes glyphs or map:NAME"); }
                    var options = new MappingOptions(address,
                        Choice(step, "conflicts", "fail", "fail", "keep", "replace") switch
                        {
                            "keep" => MappingConflictPolicy.Keep,
                            "replace" => MappingConflictPolicy.Replace,
                            _ => MappingConflictPolicy.Fail,
                        },
                        Boolean(step, "aliases"), Boolean(step, "controlPictures"), Boolean(step, "suspects"), Boolean(step, "allowMismatch"));
                    string confidence = String(step, "confidence", false) ?? "";
                    if (confidence.Length > 32 || confidence.Any(c => !(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-')))
                        throw Error("confidence", "is a label of up to 32 characters a-z, 0-9 and '-'");
                    return new MapStep(index, Name(step, "font"), String(step, "profile", true)!, options, confidence);
                }
                case "edit":
                {
                    Object(step, where, ["op", "font", "family", "description", "source", "attribution", "baseline", "cell",
                        "removeMaps", "addMaps", "inverse"]);
                    (int, int)? cell = null;
                    if (String(step, "cell", false) is { } text)
                    {
                        try { cell = FontTasks.ParseCell(text); }
                        catch (CliUsageException) { throw Error("cell", "is WxH, such as 8x16"); }
                    }
                    var inverse = new List<(string, bool)>();
                    if (step.TryGetProperty("inverse", out JsonElement maps))
                    {
                        if (maps.ValueKind != JsonValueKind.Object) throw Error("inverse", "must be an object of map names and true or false");
                        foreach (JsonProperty map in maps.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                            inverse.Add((map.Name, map.Value.ValueKind switch
                            {
                                JsonValueKind.True => true,
                                JsonValueKind.False => false,
                                _ => throw Error("inverse", "must be an object of map names and true or false"),
                            }));
                    }
                    var request = new EditRequest(String(step, "family", false), String(step, "description", false),
                        String(step, "source", false), String(step, "attribution", false), Integer(step, "baseline"), cell,
                        Strings(step, "removeMaps"), [.. Strings(step, "addMaps").Select(name => (name, false))], inverse);
                    if (request.IsEmpty) throw new CliUsageException($"{file}: {where}: an edit needs at least one change.");
                    return new EditStep(index, Name(step, "font"), request);
                }
                case "merge":
                {
                    Object(step, where, ["op", "into", "from", "name", "conflicts", "allowPadding"]);
                    string into = Name(step, "into");
                    List<string> from = Strings(step, "from");
                    if (from.Count == 0) throw Error("from", "must name at least one document");
                    var options = new MergeOptions(Choice(step, "conflicts", "fail", "fail", "keep") == "keep"
                        ? MergeConflictPolicy.Keep : MergeConflictPolicy.Fail, Boolean(step, "allowPadding"));
                    string name = step.TryGetProperty("name", out _) ? Name(step, "name") : into;
                    return new MergeStep(index, into, from, name, options);
                }
                case "validate":
                    Object(step, where, ["op", "font", "strict", "require", "onFailure"]);
                    return new ValidateStep(index, Name(step, "font"), Boolean(step, "strict"), String(step, "require", false),
                        Choice(step, "onFailure", "fail", "fail", "report") == "fail");
                case "coverage":
                    Object(step, where, ["op", "font", "repertoire", "onFailure"]);
                    return new CoverageStep(index, Name(step, "font"), String(step, "repertoire", true)!,
                        Choice(step, "onFailure", "fail", "fail", "report") == "fail");
                case "transform" or "compose" or "generate" or "recipes" or "complete" or "similar":
                    return Construction(step, index, op, where);
                case "compare":
                    Object(step, where, ["op", "first", "second", "onDifference"]);
                    return new CompareStep(index, Name(step, "first"), Name(step, "second"),
                        Choice(step, "onDifference", "report", "report", "fail") == "fail");
                default:
                {
                    Object(step, where, ["op", "font", "output", "provenance"]);
                    string output = String(step, "output", true)!;
                    if (!TvfFormat.IsTvfPath(output)) throw Error("output", "must end in .tvf");
                    string? provenance = String(step, "provenance", false);
                    if (provenance != null && !provenance.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                        throw Error("provenance", "must end in .json");
                    return new SaveStep(index, Name(step, "font"), output, provenance);
                }
            }
        }
    }
}
