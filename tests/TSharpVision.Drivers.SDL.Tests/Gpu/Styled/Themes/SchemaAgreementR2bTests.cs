using System.Text;
using System.Text.Json;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Themes;

#pragma warning disable TSVTHEME001 // The experimental editing document is one side of the agreement.

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R2b: the schema (<c>themes/theme.schema.json</c>, through <see cref="ThemePackagingE7Tests.SchemaSubset"/>), the
/// runtime loader and catalog, and the editing document agree on a deterministic corpus: the same verdict, and the same
/// expected warning set from the loader and the static typography rules. Where the schema language cannot express a rule
/// (lexical forms, duplicate keys, file existence, trimming) the case names its entry of <see cref="Exceptions"/>, the
/// list that <c>reports/TV20-R2/R2b/SchemaAgreementExceptions.csv</c> documents.
/// </summary>
public sealed class SchemaAgreementR2bTests
{
    /// <summary>The documented schema/runtime differences (ids of SchemaAgreementExceptions.csv).</summary>
    internal static readonly IReadOnlyDictionary<string, string> Exceptions = new Dictionary<string, string>
    {
        ["X01-duplicate-keys"] = "JSON Schema sees a parsed object: a repeated key is invisible to it. Loader and document refuse it.",
        ["X02-schemaVersion-lexical"] = "const 1 equals 1.0 and 1e0 numerically; the loader requires the integer token 1.",
        ["X03-jsonc"] = "Comments and trailing commas are accepted by the loader and the document; a strict JSON parser refuses the file.",
        ["X04-trimming"] = "The loader trims name and baseTheme before checking them; the schema checks the value as written.",
        ["X05-runtime-files"] = "File existence, containment, links, size limits, font signatures and TVF parsing are runtime checks.",
        ["X06-runtime-catalog"] = "A base theme that is not in the themes directory, cycles, depth and duplicate ids are catalog checks.",
        ["X07-schema-metadata"] = "$schema that is not a string: the schema refuses it, the loader keeps the theme valid and warns.",
        ["X08-name-control-trim"] = "Control white space around a name is trimmed by the loader and refused by the schema pattern.",
        ["X09-platform-file-names"] = "The loader refuses the file-name characters of the running OS; the schema always refuses the Windows set.",
        ["X10-unicode-lengths"] = "maxLength counts code points, the loader counts UTF-16 units; ECMAScript \\s and .NET white space differ.",
    };

    public static TheoryData<string> CaseNames => new(Corpus.Select(c => c.Name));

    private sealed record Case(string Name, string Json, bool Schema, bool Loader, bool Document, string[]? Warnings = null,
        string? Exception = null, (string Id, string Json)[]? Parents = null);

    private const string Ok = """ "schemaVersion": 1, "id": "c", "name": "Case", "baseTheme": "modern-light" """;

    private static string T(string typography) => $$"""{ {{Ok}}, "typography": { {{typography}} } }""";

    // A child of the corpus parent "p".
    private static string Child(string typography) =>
        $$"""{ "schemaVersion": 1, "id": "c", "name": "Case", "baseTheme": "p", "typography": { {{typography}} } }""";

    private static string Root(string members) => "{ " + members + " }";

    private static readonly Case[] Corpus =
    [
        // ── Valid ──
        new("minimal", $"{{ {Ok} }}", true, true, true),
        new("bundled-font", T("\"uiFont\": \"ui.ttf\""), true, true, true),
        new("uppercase-extension", T("\"uiFont\": \"Upper.TTF\""), true, true, true),
        new("mixed-case-tvf", T("\"cellFont\": \"Cell.Tvf\""), true, true, true),
        new("sub-folder-slash", T("\"uiFont\": \"sub/x.ttf\""), true, true, true),
        new("sub-folder-backslash", T("\"uiFont\": \"sub\\\\x.ttf\""), true, true, true),
        new("system-not-installed", T("\"uiFont\": \"system:no-such-font-r2b.ttf\""), true, true, true, ["W:typography.uiFont"]),
        new("font-list", T("\"uiFont\": [\"system:no-such-font-r2b.ttf\", \"ui.ttf\"]"), true, true, true),
        new("own-semibold", T("\"uiFont\": \"ui.ttf\", \"uiFontSemibold\": \"bold.ttf\""), true, true, true),
        new("cell-font-owns-grid", T("\"cellFont\": \"cell.tvf\", \"cellGrid\": \"font\""), true, true, true),
        new("appearance", Root(Ok + ", \"appearance\": \"dark\""), true, true, true),
        new("close-button-reserved", Root(Ok + ", \"colors\": { \"closeButton\": \"#112233\" }"), true, true, true),
        new("alias-any-case", Root(""" "schemaVersion": 1, "id": "c", "name": "Case", "baseTheme": "Dark" """), true, true, true),
        new("schema-hint", Root(Ok + ", \"$schema\": \"../theme.schema.json\""), true, true, true),

        // ── Invalid everywhere: font references ──
        new("dot-dot", T("\"uiFont\": \"../x.ttf\""), false, false, false),
        new("rooted", T("\"uiFont\": \"/x.ttf\""), false, false, false),
        new("rooted-backslash", T("\"uiFont\": \"\\\\x.ttf\""), false, false, false),
        new("drive", T("\"uiFont\": \"C:/x.ttf\""), false, false, false),
        new("empty-segment", T("\"uiFont\": \"sub//x.ttf\""), false, false, false),
        new("dot-segment", T("\"uiFont\": \"./x.ttf\""), false, false, false),
        new("too-long", T($"\"uiFont\": \"{new string('a', 197)}.ttf\""), false, false, false),
        new("wrong-extension", T("\"uiFont\": \"x.woff\""), false, false, false),
        new("system-backslash", T("\"uiFont\": \"system:a\\\\b.ttf\""), false, false, false),
        new("system-leading-dot", T("\"uiFont\": \"system:.hidden.ttf\""), false, false, false),
        new("system-tvf", T("\"uiFont\": \"system:font.tvf\""), false, false, false),
        new("system-too-long", T($"\"uiFont\": \"system:{new string('a', 61)}.ttf\""), false, false, false),
        new("system-too-short", T("\"uiFont\": \"system:.ttf\""), false, false, false),
        new("system-reserved-char", T("\"uiFont\": \"system:a*b.ttf\""), false, OperatingSystem.IsWindows() ? false : true,
            OperatingSystem.IsWindows() ? false : true, OperatingSystem.IsWindows() ? null : ["W:typography.uiFont"], // a valid name there, not installed
            Exception: OperatingSystem.IsWindows() ? null : "X09-platform-file-names"),
        new("system-case-prefix", T("\"uiFont\": \"System:arial.ttf\""), false, false, false),
        new("cell-in-list", T("\"uiFont\": [\"cell\"]"), false, false, false),
        new("cell-semibold", T("\"uiFontSemibold\": \"cell\""), false, false, false),
        new("empty-list", T("\"uiFont\": []"), false, false, false),
        new("long-list", T("\"uiFont\": [" + string.Join(", ", Enumerable.Repeat("\"ui.ttf\"", 9)) + "]"), false, false, false),

        // ── Semibold dependencies (same document) ──
        new("semibold-without-uifont", T("\"uiFontSemibold\": \"bold.ttf\""), false, false, false),
        new("semibold-with-cell", T("\"uiFont\": \"cell\", \"uiFontSemibold\": \"bold.ttf\""), false, false, false),
        new("semibold-inherited-uifont", Child("\"uiFontSemibold\": \"bold.ttf\""), false, false, false,
            Parents: [("p", """{ "schemaVersion": 1, "id": "p", "name": "P", "baseTheme": "modern-light", "typography": { "uiFont": "ui.ttf" } }""")]),

        // ── Metadata ──
        new("reserved-id", Root(""" "schemaVersion": 1, "id": "modern", "name": "Case", "baseTheme": "modern-light" """), false, false, false),
        new("reserved-id-classic", Root(""" "schemaVersion": 1, "id": "classic", "name": "Case", "baseTheme": "modern-light" """), false, false, false),
        new("upper-id", Root(""" "schemaVersion": 1, "id": "Case", "name": "Case", "baseTheme": "modern-light" """), false, false, false),
        new("base-classic", Root(""" "schemaVersion": 1, "id": "c", "name": "Case", "baseTheme": "Classic" """), false, false, false),
        new("base-invalid", Root(""" "schemaVersion": 1, "id": "c", "name": "Case", "baseTheme": "Not An Id" """), false, false, false),
        new("name-control", Root(""" "schemaVersion": 1, "id": "c", "name": "A\u0001B", "baseTheme": "modern-light" """), false, false, false),
        new("name-blank", Root(""" "schemaVersion": 1, "id": "c", "name": "   ", "baseTheme": "modern-light" """), false, false, false),
        new("name-too-long", Root($$""" "schemaVersion": 1, "id": "c", "name": "{{new string('n', 65)}}", "baseTheme": "modern-light" """), false, false, false),
        new("description-line-break", Root(Ok + ", \"description\": \"one\\ntwo\""), false, false, false),
        new("description-too-long", Root(Ok + $", \"description\": \"{new string('d', 513)}\""), false, false, false),
        new("schema-version-2", Root(""" "schemaVersion": 2, "id": "c", "name": "Case", "baseTheme": "modern-light" """), false, false, false),
        new("schema-version-string", Root(""" "schemaVersion": "1", "id": "c", "name": "Case", "baseTheme": "modern-light" """), false, false, false),
        new("appearance-other", Root(Ok + ", \"appearance\": \"grey\""), false, false, false),
        new("unknown-root", Root(Ok + ", \"order\": 1"), false, false, false),

        // ── Documented exceptions ──
        new("duplicate-root", Root(Ok + ", \"name\": \"Again\""), true, false, false, Exception: "X01-duplicate-keys"),
        new("duplicate-nested", Root(Ok + ", \"colors\": { \"accent\": \"#000000\", \"accent\": \"#FFFFFF\" }"), true, false, false, Exception: "X01-duplicate-keys"),
        new("duplicate-typography", T("\"sizeScale\": 0.9, \"sizeScale\": 0.8"), true, false, false, Exception: "X01-duplicate-keys"),
        new("schema-version-decimal", Root(""" "schemaVersion": 1.0, "id": "c", "name": "Case", "baseTheme": "modern-light" """), true, false, false, Exception: "X02-schemaVersion-lexical"),
        new("comments-and-commas", "{ // a comment\n" + Ok + ", }", false, true, true, Exception: "X03-jsonc"),
        new("base-untrimmed", Root(""" "schemaVersion": 1, "id": "c", "name": "Case", "baseTheme": " modern-dark " """), false, true, true, Exception: "X04-trimming"),
        new("name-untrimmed-length", Root($$""" "schemaVersion": 1, "id": "c", "name": "  {{new string('n', 64)}}  ", "baseTheme": "modern-light" """), false, true, true, Exception: "X04-trimming"),
        new("name-control-trimmed", Root(""" "schemaVersion": 1, "id": "c", "name": "\tTabbed", "baseTheme": "modern-light" """), false, true, true, Exception: "X08-name-control-trim"),
        new("missing-font-file", T("\"uiFont\": \"missing.ttf\""), true, false, false, Exception: "X05-runtime-files"),
        new("not-a-font", T("\"uiFont\": \"text.ttf\""), true, false, false, Exception: "X05-runtime-files"),
        new("missing-base", Root(""" "schemaVersion": 1, "id": "c", "name": "Case", "baseTheme": "nowhere" """), true, false, false, Exception: "X06-runtime-catalog"),
        new("schema-not-string", Root(Ok + ", \"$schema\": 5"), false, true, true, ["W:$schema"], Exception: "X07-schema-metadata"),

        // ── Typography combinations (valid, with the expected warning set) ──
        new("partial-grid", T("\"uiFont\": \"pixel.ttf\", \"pixelScaling\": \"uniform\", \"pixelGridWidth\": 8"), true, true, true, ["W:typography.pixelGridWidth"]),
        new("partial-grid-height", T("\"cellFont\": \"pixel.ttf\", \"pixelGridHeight\": 16"), true, true, true, ["W:typography.pixelGridHeight"]),
        new("grid-completed-by-child", Child("\"uiFont\": \"pixel.ttf\", \"pixelScaling\": \"uniform\", \"pixelGridHeight\": 16"), true, true, true,
            Parents: [("p", """{ "schemaVersion": 1, "id": "p", "name": "P", "baseTheme": "modern-light", "typography": { "pixelGridWidth": 8 } }""")]),
        new("grid-without-truetype", T("\"cellFont\": \"cell.tvf\", \"pixelScaling\": \"uniform\", \"pixelGridWidth\": 8, \"pixelGridHeight\": 16"), true, true, true, ["W:typography.pixelGridWidth"]),
        new("grid-inherited-without-truetype", Child("\"uiFont\": \"cell.tvf\""), true, true, true, ["N:typography.pixelGridWidth"],
            Parents: [("p", """{ "schemaVersion": 1, "id": "p", "name": "P", "baseTheme": "modern-light", "typography": { "uiFont": "pixel.ttf", "pixelScaling": "uniform", "pixelGridWidth": 8, "pixelGridHeight": 16 } }""")]),
        new("grid-with-fit", T("\"uiFont\": \"pixel.ttf\", \"pixelGridWidth\": 8, \"pixelGridHeight\": 16"), true, true, true, ["W:typography.pixelGridWidth"]),
        new("pixel-scaling-without-grid", T("\"uiFont\": \"ui.ttf\", \"pixelScaling\": \"uniform\""), true, true, true, ["W:typography.pixelScaling"]),
        new("pixel-scaling-tvf-and-ttf", T("\"uiFont\": \"ui.ttf\", \"cellFont\": \"cell.tvf\", \"pixelScaling\": \"independent\""), true, true, true, ["N:typography.pixelScaling"]),
        new("pixel-scaling-tvf-only", T("\"cellFont\": \"cell.tvf\", \"pixelScaling\": \"uniform\""), true, true, true),
        new("valid-pixel-truetype", T("\"uiFont\": \"pixel.ttf\", \"cellFont\": \"pixel.ttf\", \"pixelScaling\": \"uniform\", \"pixelGridWidth\": 8, \"pixelGridHeight\": 16, \"cellGrid\": \"font\""), true, true, true),
        new("cell-grid-without-cell-font", T("\"cellGrid\": \"font\""), true, true, true, ["W:typography.cellGrid"]),
        new("cell-grid-truetype-fit", T("\"cellFont\": \"pixel.ttf\", \"cellGrid\": \"font\""), true, true, true, ["W:typography.cellGrid"]),
        new("cell-grid-truetype-partial", T("\"cellFont\": \"pixel.ttf\", \"cellGrid\": \"font\", \"pixelScaling\": \"uniform\", \"pixelGridWidth\": 8"), true, true, true, ["W:typography.pixelGridWidth"]),
        new("graphics-without-cell-font", T("\"graphicGlyphs\": \"fontOnly\""), true, true, true, ["W:typography.graphicGlyphs"]),
        new("graphics-inherited-without-cell-font", Child("\"cellFont\": \"cell\""), true, true, true, ["N:typography.graphicGlyphs"],
            Parents: [("p", """{ "schemaVersion": 1, "id": "p", "name": "P", "baseTheme": "modern-light", "typography": { "cellFont": "cell.tvf", "graphicGlyphs": "fontPreferred" } }""")]),
        new("graphics-with-cell-font", T("\"cellFont\": \"cell.tvf\", \"graphicGlyphs\": \"fontOnly\""), true, true, true),
        new("no-synthesis-outline", T("\"uiFont\": \"ui.ttf\", \"boldSynthesis\": \"none\""), true, true, true, ["N:typography.boldSynthesis"]),
        new("no-synthesis-own-semibold", T("\"uiFont\": \"ui.ttf\", \"uiFontSemibold\": \"bold.ttf\", \"boldSynthesis\": \"none\""), true, true, true),
        new("no-synthesis-bitmap", T("\"uiFont\": \"cell.tvf\", \"boldSynthesis\": \"none\""), true, true, true, ["N:typography.boldSynthesis"]),
        new("no-synthesis-system-ui", T("\"boldSynthesis\": \"none\""), true, true, true),
        new("defaults-are-silent", T("\"graphicGlyphs\": \"builtIn\", \"pixelScaling\": \"fit\", \"boldSynthesis\": \"auto\", \"cellGrid\": \"base\""), true, true, true),
    ];

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void Schema_loader_and_document_agree(string name)
    {
        Case c = Corpus.Single(x => x.Name == name);
        using var files = new ThemeTestFiles();
        foreach ((string id, string json) in c.Parents ?? []) Seed(files, id, json);
        string folder = Seed(files, "c", c.Json);

        bool schema = SchemaVerdict(c.Json);
        StyledThemeCatalog catalog = StyledThemeCatalog.Discover(files.Root);
        StyledThemeEntry entry = catalog.Entries.Single(e => e.FolderName == "c");
        bool loader = entry.IsValid;
        (bool document, IReadOnlyList<string> documentWarnings) = DocumentVerdict(folder);

        Assert.True(schema == c.Schema, $"{name}: schema says {schema}");
        Assert.True(loader == c.Loader, $"{name}: loader says {loader}: {string.Join("; ", entry.Errors)}");
        Assert.True(document == c.Document, $"{name}: document says {document}");
        // Loader and document never disagree: they are one validation.
        Assert.Equal(loader, document);
        // A schema/runtime difference is always a documented one.
        if (schema != loader) Assert.True(c.Exception != null && Exceptions.ContainsKey(c.Exception), $"{name}: undocumented difference");
        else Assert.Null(c.Exception);

        if (!loader) return;
        string[] expected = (c.Warnings ?? []).Order(StringComparer.Ordinal).ToArray();
        string[] runtime = entry.Warnings.Where(Relevant).Select(w => "W:" + KeyOf(w))
            .Concat(entry.Notes.Select(n => "N:" + KeyOf(n))).Order(StringComparer.Ordinal).ToArray();
        string[] designer = documentWarnings.Where(Relevant).Select(w => w.StartsWith(StyledTypographyDiagnostics.NotePrefix, StringComparison.Ordinal)
                ? "N:" + KeyOf(w[StyledTypographyDiagnostics.NotePrefix.Length..]) : "W:" + KeyOf(w))
            .Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(expected, runtime);
        Assert.Equal(expected, designer);
    }

    [Fact]
    public void Every_documented_exception_is_exercised_by_the_corpus_or_the_platform_note()
    {
        HashSet<string> used = Corpus.Where(c => c.Exception != null).Select(c => c.Exception!).ToHashSet();
        foreach (string id in Exceptions.Keys.Where(k => k is not ("X09-platform-file-names" or "X10-unicode-lengths")))
            Assert.Contains(id, used);
    }

    [Fact]
    public void The_schema_uses_only_supported_keywords_and_valid_ecmascript_patterns()
    {
        using JsonDocument schema = SchemaDocument();
        int patterns = 0;
        Walk(schema.RootElement);
        Assert.True(patterns >= 90, $"{patterns} patterns");
        // A schema validated against itself would throw on an unsupported keyword anywhere it is reached.
        using JsonDocument minimal = JsonDocument.Parse($"{{ {Ok} }}");
        ThemePackagingE7Tests.SchemaSubset.Validate(schema.RootElement, minimal.RootElement, "minimal", []);

        void Walk(JsonElement e)
        {
            if (e.ValueKind == JsonValueKind.Object)
                foreach (JsonProperty p in e.EnumerateObject())
                {
                    if (p.Name == "pattern")
                    {
                        // ECMAScript syntax (the .NET ECMAScript mode refuses .NET-only constructs) without inline options.
                        _ = new System.Text.RegularExpressions.Regex(p.Value.GetString()!, System.Text.RegularExpressions.RegexOptions.ECMAScript);
                        Assert.DoesNotContain("(?i", p.Value.GetString()!, StringComparison.Ordinal);
                        patterns++;
                    }
                    Walk(p.Value);
                }
            else if (e.ValueKind == JsonValueKind.Array)
                foreach (JsonElement item in e.EnumerateArray()) Walk(item);
        }
    }

    [Fact]
    public void Schema_numbers_follow_json_schema_semantics()
    {
        using JsonDocument schema = SchemaDocument();
        // 1.0 is the integer 1 to JSON Schema (const, type integer); only the loader's lexical rule refuses it.
        using JsonDocument decimalVersion = JsonDocument.Parse("""{ "schemaVersion": 1.0, "id": "c", "name": "n", "baseTheme": "modern-light", "typography": { "pixelGridWidth": 8.0 } }""");
        var errors = new List<string>();
        ThemePackagingE7Tests.SchemaSubset.Validate(schema.RootElement, decimalVersion.RootElement, "t", errors);
        Assert.Empty(errors);
        using JsonDocument fraction = JsonDocument.Parse("""{ "schemaVersion": 1, "id": "c", "name": "n", "baseTheme": "modern-light", "typography": { "pixelGridWidth": 8.5 } }""");
        ThemePackagingE7Tests.SchemaSubset.Validate(schema.RootElement, fraction.RootElement, "t", errors);
        Assert.Contains(errors, e => e.Contains("pixelGridWidth", StringComparison.Ordinal));
    }

    [Fact]
    public void Duplicate_keys_are_refused_with_the_key_and_line_by_loader_and_document()
    {
        using var files = new ThemeTestFiles();
        string json = "{\n  \"schemaVersion\": 1, \"id\": \"d\", \"name\": \"D\", \"baseTheme\": \"modern-light\",\n  \"typography\": {\n    \"cellGrid\": \"base\",\n    \"cellGrid\": \"font\"\n  }\n}";
        string folder = files.Theme("d", json);
        StyledThemeLoadResult loaded = StyledThemeLoader.Load(folder);
        string error = Assert.Single(loaded.Errors);
        Assert.Contains("repeats the key 'typography.cellGrid' (line 5)", error, StringComparison.Ordinal);
        var refused = Assert.Throws<StyledThemeDocumentException>(() => StyledThemeDocument.Open(Path.Combine(folder, StyledThemeLoader.FileName)));
        Assert.Contains("typography.cellGrid", refused.Message, StringComparison.Ordinal);
        // Not normalised: the file is untouched.
        Assert.Equal(json, File.ReadAllText(Path.Combine(folder, StyledThemeLoader.FileName)));
        // Escaped spellings of one name are the same key; the same name in two objects is not a duplicate.
        Assert.NotNull(StyledThemeJson.FindDuplicateKey("""{ "a\u0063cent": 1, "accent": 2 }"""u8));
        Assert.Null(StyledThemeJson.FindDuplicateKey("""{ "colors": { "accent": "#000000" }, "cellPalette": { "accent": 1 }, "accent": 3 }"""u8));
        Assert.Equal("assets.logo.path", StyledThemeJson.FindDuplicateKey("""{ "assets": { "logo": { "path": "a.png", "path": "b.png" } } }"""u8)!.Value.Path);
    }

    [Fact]
    public void No_shipped_theme_depends_on_duplicate_keys_and_each_agrees_with_the_schema()
    {
        using JsonDocument schema = SchemaDocument();
        int checkedFiles = 0;
        foreach (string dir in Directory.GetDirectories(PackagedThemes.Directory).Order(StringComparer.Ordinal))
        {
            string file = Path.Combine(dir, StyledThemeLoader.FileName);
            if (!File.Exists(file)) continue;
            byte[] bytes = File.ReadAllBytes(file);
            Assert.Null(StyledThemeJson.FindDuplicateKey(bytes));
            Assert.True(StyledThemeLoader.Load(dir).IsValid, dir);
            Assert.True(SchemaVerdict(Encoding.UTF8.GetString(bytes)), dir);
            checkedFiles++;
        }
        Assert.Equal(7, checkedFiles);
    }

    // ── Helpers ──

    private static string Seed(ThemeTestFiles files, string id, string json)
    {
        string folder = files.Theme(id, json);
        files.WriteFile(id, "ui.ttf", ThemeTestFiles.FakeFont());
        files.WriteFile(id, "bold.ttf", ThemeTestFiles.FakeFont());
        files.WriteFile(id, "Upper.TTF", ThemeTestFiles.FakeFont());
        files.WriteFile(id, Path.Combine("sub", "x.ttf"), ThemeTestFiles.FakeFont());
        files.WriteFile(id, "pixel.ttf", PixelFontFixture.TtfBytes());
        files.WriteFile(id, "cell.tvf", PixelFontFixture.TvfBytes());
        files.WriteFile(id, "Cell.Tvf", PixelFontFixture.TvfBytes());
        files.WriteFile(id, "text.ttf", "not a font"u8.ToArray());
        return folder;
    }

    private static JsonDocument SchemaDocument() =>
        JsonDocument.Parse(File.ReadAllText(PackagedThemes.SchemaPath));

    // A strict JSON parser (no comments, no trailing commas), then the schema.
    private static bool SchemaVerdict(string json)
    {
        JsonDocument value;
        try { value = JsonDocument.Parse(json); }
        catch (JsonException) { return false; }
        using (value)
        using (JsonDocument schema = SchemaDocument())
        {
            var errors = new List<string>();
            ThemePackagingE7Tests.SchemaSubset.Validate(schema.RootElement, value.RootElement, "theme", errors);
            return errors.Count == 0;
        }
    }

    private static (bool Valid, IReadOnlyList<string> Warnings) DocumentVerdict(string folder)
    {
        try
        {
            var document = StyledThemeDocument.Open(Path.Combine(folder, StyledThemeLoader.FileName));
            return (document.Errors.Count == 0, document.Warnings);
        }
        catch (StyledThemeDocumentException)
        {
            return (false, []);
        }
    }

    // The loader and typography findings of the corpus (contrast is ThemeContrast's subject, comments the document's).
    private static bool Relevant(string warning) =>
        !warning.StartsWith("low contrast", StringComparison.Ordinal) && !warning.Contains("JSON comments", StringComparison.Ordinal);

    private static string KeyOf(string message) =>
        message.StartsWith("$schema", StringComparison.Ordinal) ? "$schema" : message.Split(':', 2)[0];
}
