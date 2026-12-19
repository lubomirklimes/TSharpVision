using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8d-4b without a GPU: <c>.tvf</c> in the three font keys of the theme format, the document and its snapshot.
/// </summary>
public sealed class TvfThemeE8d4Tests
{
    private const string CellKey = "typography.cellFont", UiKey = "typography.uiFont", SemiboldKey = "typography.uiFontSemibold";

    private static byte[] Sample => File.ReadAllBytes(FontDesignerE8d4NativeTests.SampleFont);

    private static string Typo(string body) => $$""" "typography": { {{body}} } """;

    private static byte[] WithFamily(string family)
    {
        TvfFont font = TvfFont.Load(Sample);
        return FontEdits.SetMetadata(font, font.Metadata with { Family = family }).ToArray();
    }

    private static StyledThemeLoadResult Load(ThemeTestFiles files, string typography, params (string Name, byte[] Bytes)[] fonts)
    {
        string folder = files.Theme("brand", ThemeTestFiles.Json("brand", extra: Typo(typography)));
        foreach ((string name, byte[] bytes) in fonts) files.WriteFile("brand", name, bytes);
        return StyledThemeLoader.Load(folder);
    }

    private static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    // ── Loader ───────────────────────────────────────────────────────────────

    [Fact]
    public void All_three_keys_take_a_tvf_and_know_it_by_content()
    {
        using var files = new ThemeTestFiles();
        byte[] regular = Sample, bold = WithFamily("Bold");
        StyledThemeLoadResult loaded = Load(files,
            """ "uiFont": "fonts/r.tvf", "uiFontSemibold": "fonts/b.TVF", "cellFont": "fonts/r.tvf" """,
            ("fonts/r.tvf", regular), ("fonts/b.TVF", bold));

        Assert.Empty(loaded.Errors);
        Assert.Empty(loaded.Definition!.Warnings);
        StyledTheme theme = StyledThemeCatalog.Apply(StyledTheme.Light, loaded.Definition);
        Assert.EndsWith("r.tvf", theme.Typography.RegularPath);
        Assert.Equal(Sha(regular), theme.Typography.RegularContent);
        Assert.Equal(Sha(bold), theme.Typography.SemiboldContent);
        Assert.Equal(Sha(regular), theme.CellFace!.Content);
    }

    [Fact]
    public void Inheritance_resolves_in_the_declaring_folder_and_cell_switches_off()
    {
        using var files = new ThemeTestFiles();
        byte[] parents = Sample, own = WithFamily("Own");
        files.Theme("parent", ThemeTestFiles.Json("parent", extra: Typo(""" "uiFont": "f.tvf", "cellFont": "f.tvf" """)));
        files.WriteFile("parent", "f.tvf", parents);
        files.Theme("heir", ThemeTestFiles.Json("heir", "parent"));
        files.Theme("own", ThemeTestFiles.Json("own", "parent", Typo(""" "cellFont": "f.tvf" """)));
        files.WriteFile("own", "f.tvf", own);
        files.Theme("off", ThemeTestFiles.Json("off", "parent", Typo(""" "uiFont": "cell", "cellFont": "cell" """)));

        StyledThemeCatalog catalog = StyledThemeCatalog.Discover(files.Root);
        StyledTheme Theme(string id) => catalog.Find(id)!.Theme!;

        string parentFile = Path.Combine(files.Root, "parent", "f.tvf");
        Assert.Equal(parentFile, Theme("heir").CellFace!.Path);
        Assert.Equal(Sha(parents), Theme("heir").Typography.RegularContent);
        Assert.Equal(Path.Combine(files.Root, "own", "f.tvf"), Theme("own").CellFace!.Path);
        Assert.Equal(Sha(own), Theme("own").CellFace!.Content);
        Assert.Equal(parentFile, Theme("own").Typography.RegularPath);
        Assert.Null(Theme("off").CellFace);
        Assert.True(Theme("off").Typography.CellFont);
        Assert.Equal("", Theme("off").Typography.RegularContent);
    }

    [Fact]
    public void Replaced_content_under_the_same_name_and_time_is_another_theme()
    {
        using var files = new ThemeTestFiles();
        files.Theme("brand", ThemeTestFiles.Json("brand", extra: Typo(""" "uiFont": "f.tvf", "cellFont": "f.tvf" """)));
        files.WriteFile("brand", "f.tvf", WithFamily("Alpha"));
        string file = Path.Combine(files.Root, "brand", "f.tvf");
        DateTime stamp = File.GetLastWriteTimeUtc(file);
        StyledTheme before = StyledThemeCatalog.Discover(files.Root).Find("brand")!.Theme!;

        File.WriteAllBytes(file, WithFamily("Bravo"));
        File.SetLastWriteTimeUtc(file, stamp);
        StyledTheme after = StyledThemeCatalog.Discover(files.Root).Find("brand")!.Theme!;

        Assert.NotEqual(before.Typography, after.Typography);
        Assert.NotEqual(before.CellFace, after.CellFace);

        File.WriteAllBytes(file, WithFamily("Alpha"));
        Assert.Equal(before.CellFace, StyledThemeCatalog.Discover(files.Root).Find("brand")!.Theme!.CellFace);
    }

    public static TheoryData<string, string> BadFonts => new()
    {
        { "missing", "not found" },
        { "empty", "signature" },
        { "truncated", "truncated" },
        { "flipped", "CRC" },
        { "newer", "newer" },
        { "truetype", "signature" },
        { "oversized", "larger than 16 MiB" },
    };

    [Theory]
    [MemberData(nameof(BadFonts))]
    public void A_bad_tvf_is_a_theme_error_in_every_key(string kind, string reason)
    {
        foreach (string body in new[]
                 {
                     """ "cellFont": "bad.tvf" """,
                     """ "uiFont": "bad.tvf" """,
                     """ "uiFont": "good.tvf", "uiFontSemibold": "bad.tvf" """,
                 })
        {
            using var files = new ThemeTestFiles();
            byte[] sample = Sample;
            byte[]? bad = kind switch
            {
                "empty" => [],
                "truncated" => sample[..100],
                "flipped" => [.. sample[..200], (byte)(sample[200] ^ 4), .. sample[201..]],
                "newer" => [.. sample[..4], 2, .. sample[5..]],
                "truetype" => ThemeTestFiles.FakeFont(),
                "oversized" => new byte[TvfFormat.MaxFileBytes + 1],
                _ => null,
            };
            StyledThemeLoadResult loaded = bad == null
                ? Load(files, body, ("good.tvf", sample))
                : Load(files, body, ("good.tvf", sample), ("bad.tvf", bad));

            string key = body.Contains("Semibold", StringComparison.Ordinal) ? SemiboldKey
                : body.Contains("cellFont", StringComparison.Ordinal) ? CellKey : UiKey;
            Assert.Null(loaded.Definition);
            Assert.Contains(loaded.Errors, e => e.StartsWith(key, StringComparison.Ordinal) && e.Contains(reason, StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("\"system:font.tvf\"")]
    [InlineData("\"../font.tvf\"")]
    [InlineData("\"C:/font.tvf\"")]
    [InlineData("[\"font.tvf\", \"cell\"]")]
    public void Unsafe_and_system_references_are_refused(string value)
    {
        using var files = new ThemeTestFiles();
        Assert.Null(Load(files, $"\"cellFont\": {value}", ("font.tvf", Sample)).Definition);
    }

    [Fact]
    public void A_tvf_under_an_outline_extension_is_refused()
    {
        using var files = new ThemeTestFiles();
        Assert.Contains("TrueType", Assert.Single(Load(files, """ "cellFont": "f.ttf" """, ("f.ttf", Sample)).Errors));
    }

    [Fact]
    public void A_list_takes_a_tvf_after_a_system_font_that_is_not_installed()
    {
        using var files = new ThemeTestFiles();
        StyledThemeLoadResult loaded = Load(files,
            """ "cellFont": ["system:absent-tsv-test.ttf", "f.tvf"] """, ("f.tvf", Sample));
        Assert.Empty(loaded.Errors);
        Assert.EndsWith("f.tvf", loaded.Definition!.Typography!.CellFace!.Path);
    }

    [Fact]
    public void A_font_without_Unicode_mappings_is_valid_and_says_so()
    {
        using var files = new ThemeTestFiles();
        TvfFont font = TvfFont.Load(Sample);
        byte[] raw = CellGridR1e3Tests.Unmapped(font);
        StyledThemeLoadResult loaded = Load(files, """ "cellFont": "raw.tvf" """, ("raw.tvf", raw));
        Assert.Empty(loaded.Errors);
        Assert.Contains("maps no Unicode", Assert.Single(loaded.Definition!.Warnings));
    }

    [Fact]
    public void The_schema_takes_a_tvf_as_a_file_and_not_as_a_system_font()
    {
        using JsonDocument schema = JsonDocument.Parse(File.ReadAllBytes(PackagedThemes.SchemaPath));
        // TV20-R2b: the three font keys share $defs.fontReference (systemFont | bundledFont) and $defs.fontList.
        JsonElement defs = schema.RootElement.GetProperty("$defs");
        string system = defs.GetProperty("systemFont").GetProperty("pattern").GetString()!;
        string bundled = defs.GetProperty("bundledFont").GetProperty("pattern").GetString()!;
        Assert.Matches(bundled, "fonts/Retro.tvf");
        Assert.Matches(system, "system:arial.ttf");
        Assert.Matches(bundled, "Brand.otf");
        foreach (string pattern in new[] { system, bundled })
        {
            Assert.False(Regex.IsMatch("system:Retro.tvf", pattern, RegexOptions.ECMAScript), pattern);
            Assert.False(Regex.IsMatch("Retro.fnt", pattern, RegexOptions.ECMAScript), pattern);
        }
        JsonElement keys = schema.RootElement.GetProperty("properties").GetProperty("typography").GetProperty("properties");
        foreach (string key in new[] { "uiFont", "uiFontSemibold", "cellFont" })
        {
            string forms = keys.GetProperty(key).GetProperty("oneOf").GetRawText();
            Assert.Contains("#/$defs/fontReference", forms);
            Assert.Contains("#/$defs/fontList", forms);
        }
    }

    // ── Document ─────────────────────────────────────────────────────────────

    [Fact]
    public void Import_undo_redo_save_and_SaveAs_carry_the_file()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("brand", ThemeTestFiles.Json("brand"));
        string source = Path.Combine(files.Folder(".downloads"), "Retro.TVF");
        File.WriteAllBytes(source, Sample);
        StyledThemeDocument document = StyledThemeDocument.Open(Path.Combine(folder, "theme.json"));

        string reference = document.ImportFont(source);
        Assert.Equal("Retro.tvf", reference);
        Assert.True(document.SetProperty(CellKey, StyledThemeValue.FromFonts([reference]), out string? error), error);
        Assert.True(document.SetProperty(UiKey, StyledThemeValue.FromFonts([reference]), out error), error);
        Assert.Empty(document.Errors);
        Assert.False(File.Exists(Path.Combine(folder, reference)));

        document.Undo();
        Assert.False(document.GetProperty(UiKey).IsOverridden);
        document.Undo();
        Assert.False(document.GetProperty(CellKey).IsOverridden);
        document.Redo();
        document.Redo();
        document.Save();
        Assert.Equal(Sample, File.ReadAllBytes(Path.Combine(folder, reference)));
        Assert.Contains("brand/Retro.tvf", document.ReadSavedFiles().Keys);

        string target = files.Folder(".target");
        document.SaveAs(target, "copy", "Copy");
        Assert.Equal(Sample, File.ReadAllBytes(Path.Combine(target, "copy", reference)));
        StyledTheme saved = StyledThemeCatalog.Discover(target).Find("copy")!.Theme!;
        Assert.Equal(Sha(Sample), saved.CellFace!.Content);
        Assert.Equal(Sha(Sample), saved.Typography.RegularContent);
    }

    [Fact]
    public void A_damaged_import_is_refused_and_stages_nothing()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("brand", ThemeTestFiles.Json("brand"));
        files.WriteFile(".downloads", "bad.tvf", Sample[..80]);
        StyledThemeDocument document = StyledThemeDocument.Open(Path.Combine(folder, "theme.json"));

        var refused = Assert.Throws<StyledThemeDocumentException>(
            () => document.ImportFont(Path.Combine(files.Root, ".downloads", "bad.tvf")));
        Assert.Contains("truncated", refused.Errors[0]);
        Assert.Empty(document.StagedImports);
        Assert.False(document.IsDirty);
    }

    [Fact]
    public void A_snapshot_holds_the_unsaved_bytes_and_writes_nothing()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("brand", ThemeTestFiles.Json("brand"));
        files.WriteFile(".downloads", "f.tvf", Sample);
        StyledThemeDocument document = StyledThemeDocument.Open(Path.Combine(folder, "theme.json"));
        string reference = document.ImportFont(Path.Combine(files.Root, ".downloads", "f.tvf"));
        Assert.True(document.SetProperty(CellKey, StyledThemeValue.FromFonts([reference]), out _));
        Assert.True(document.SetProperty(UiKey, StyledThemeValue.FromFonts([reference]), out _));

        StyledThemeSnapshot first = document.CreateSnapshot();

        string identity = first.Theme.CellFace!.Path;
        Assert.EndsWith(".tvf", identity);
        Assert.Equal(identity, first.Theme.Typography.RegularPath);
        Assert.Equal("", first.Theme.Typography.RegularContent);
        Assert.Equal(Sample, first.Fonts[identity]);
        Assert.Equal([Path.Combine(folder, "theme.json")], Directory.GetFiles(folder));

        Assert.True(document.SetColor("colors.accent", "#FF8800"));
        StyledThemeSnapshot colored = document.CreateSnapshot();
        Assert.Equal(first.Theme.CellFace, colored.Theme.CellFace);
        Assert.Equal(first.Theme.Typography, colored.Theme.Typography);
        Assert.Same(first.Fonts[identity], colored.Fonts[identity]); // not hashed again for a color
    }

    [Fact]
    public void A_snapshot_follows_replaced_content_of_the_same_length_and_time()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("brand", ThemeTestFiles.Json("brand", extra: Typo(""" "cellFont": "f.tvf" """)));
        string file = Path.Combine(folder, "f.tvf");
        File.WriteAllBytes(file, WithFamily("Alpha"));
        DateTime stamp = File.GetLastWriteTimeUtc(file);
        StyledThemeDocument document = StyledThemeDocument.Open(Path.Combine(folder, "theme.json"));
        StyledThemeSnapshot before = document.CreateSnapshot();

        byte[] other = WithFamily("Bravo");
        File.WriteAllBytes(file, other);
        File.SetLastWriteTimeUtc(file, stamp);
        StyledThemeSnapshot after = document.CreateSnapshot();

        Assert.NotEqual(before.Theme.CellFace, after.Theme.CellFace);
        Assert.Equal(other, after.Fonts[after.Theme.CellFace!.Path]);
    }
}
