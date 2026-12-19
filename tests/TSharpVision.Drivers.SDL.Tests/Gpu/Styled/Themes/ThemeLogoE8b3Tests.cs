using System.Text.Json;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Themes;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8b-3 Checkpoint D: <c>assets.logo</c> in the loader and the theme document. Expectations come from the schema,
/// the files and the resolved records.
/// </summary>
public sealed class ThemeLogoE8b3Tests
{
    private const string PathKey = "assets.logo.path";
    private const string Placement = "assets.logo.placement";
    private const string Width = "assets.logo.maxWidthCells";
    private const string Height = "assets.logo.maxHeightCells";
    private const string Opacity = "assets.logo.opacity";

    private static string Themes(ThemeTestFiles files) => Path.Combine(files.Root, "themes");

    private static string FileOf(string folder) => Path.Combine(folder, StyledThemeLoader.FileName);

    private static string[] Names(string folder) =>
        Directory.GetFileSystemEntries(folder).Select(e => Path.GetFileName(e)!).Order(StringComparer.Ordinal).ToArray();

    private static string Source(ThemeTestFiles files, string name, uint pixel = 0x3366CCFF, int size = 4)
    {
        files.WriteFile("downloads", name, ThemeTestFiles.Png(size, size, pixel));
        return Path.Combine(files.Root, "downloads", name);
    }

    private static string Folder(ThemeTestFiles files, string id, string extra = "", string parent = "modern-light") =>
        files.Theme(Path.Combine("themes", id), ThemeTestFiles.Json(id, parent, extra));

    private static StyledThemeDocument Opened(ThemeTestFiles files, string extra = "", string parent = "modern-light") =>
        StyledThemeDocument.Open(FileOf(Folder(files, "brand", extra, parent)));

    private static void Set(StyledThemeDocument document, string key, StyledThemeValue value) =>
        Assert.True(document.SetProperty(key, value, out string? error), error);

    private static void Import(StyledThemeDocument document, string source) =>
        Set(document, PathKey, StyledThemeValue.FromAsset(document.ImportLogo(source)));

    private static StyledTheme Resolved(ThemeTestFiles files, string id)
    {
        StyledThemeEntry? entry = StyledThemeCatalog.Discover(Themes(files)).Find(id);
        Assert.True(entry is { IsValid: true }, string.Join("; ", entry?.Errors ?? ["not found"]));
        return entry!.Theme!;
    }

    private static string Parent(ThemeTestFiles files)
    {
        files.WriteFile(Path.Combine("themes", "parent"), "parent.png", ThemeTestFiles.Png(3, 3, 0x00FF00FF));
        return Folder(files, "parent",
            """ "assets": { "logo": { "path": "parent.png", "placement": "top-left", "maxWidthCells": 30, "opacity": 0.4 } } """);
    }

    // ── The table ────────────────────────────────────────────────────────────

    [Fact]
    public void The_logo_keys_are_the_schema_with_its_bounds_and_values()
    {
        JsonElement schema = JsonDocument.Parse(File.ReadAllBytes(PackagedThemes.SchemaPath))
            .RootElement.GetProperty("properties").GetProperty("assets").GetProperty("properties").GetProperty("logo")
            .GetProperty("properties");
        Assert.Equal(schema.EnumerateObject().Select(p => "assets.logo." + p.Name),
            StyledThemeDocument.PropertyKeys.Where(k => k.StartsWith("assets.", StringComparison.Ordinal)));

        var document = StyledThemeDocument.Create("x", "X", "", "modern-light", null);
        foreach (JsonProperty member in schema.EnumerateObject())
        {
            StyledThemeProperty property = document.GetProperty("assets.logo." + member.Name);
            Assert.Equal("assets.logo", property.Section);
            Assert.Null(property.Value);
            if (member.Value.TryGetProperty("enum", out JsonElement values))
                Assert.Equal(values.EnumerateArray().Select(v => v.GetString()), property.Choices);
            else if (member.Value.TryGetProperty("minimum", out JsonElement minimum))
            {
                Assert.Equal(minimum.GetDouble(), property.Minimum);
                Assert.Equal(member.Value.GetProperty("maximum").GetDouble(), property.Maximum);
                Assert.Equal(member.Value.GetProperty("type").GetString() == "integer", property.IsInteger);
            }
            else Assert.Equal(StyledThemePropertyKind.Asset, property.Kind);
        }
    }

    public static IEnumerable<object[]> Boundaries() =>
    [
        ["opacity", "0.05", true], ["opacity", "0.050", true], ["opacity", "0.0500001", true], ["opacity", "5e-2", true],
        ["opacity", "0.0499999", false], ["opacity", "0.04999999999999999", false], ["opacity", "0", false],
        ["opacity", "0.5", true], ["opacity", "0.9999999", true], ["opacity", "1", true], ["opacity", "1.0000001", false],
        ["opacity", "\"1\"", false],
        ["maxWidthCells", "1", true], ["maxWidthCells", "200", true], ["maxWidthCells", "24.0", true],
        ["maxWidthCells", "0", false], ["maxWidthCells", "201", false], ["maxWidthCells", "2.5", false],
        ["maxHeightCells", "1", true], ["maxHeightCells", "100", true],
        ["maxHeightCells", "0", false], ["maxHeightCells", "101", false], ["maxHeightCells", "7.5", false],
    ];

    [Theory]
    [MemberData(nameof(Boundaries))]
    public void Loader_and_document_agree_at_each_bound(string name, string literal, bool accepted)
    {
        using var files = new ThemeTestFiles();
        files.WriteFile("bound", "logo.png", ThemeTestFiles.Png(2, 2));
        string folder = files.Theme("bound", ThemeTestFiles.Json("bound",
            extra: $$""" "assets": { "logo": { "path": "logo.png", "{{name}}": {{literal}} } } """));
        StyledThemeLoadResult loaded = StyledThemeLoader.Load(folder);
        Assert.Equal(accepted, loaded.IsValid);
        if (accepted) Assert.Empty(StyledThemeDocument.Open(FileOf(folder)).Errors);
        else Assert.StartsWith($"{name}: expected", Assert.Single(loaded.Errors), StringComparison.Ordinal);

        if (!double.TryParse(literal, System.Globalization.CultureInfo.InvariantCulture, out double value)) return;
        files.WriteFile("typed", "logo.png", ThemeTestFiles.Png(2, 2));
        var document = StyledThemeDocument.Open(FileOf(files.Theme("typed",
            ThemeTestFiles.Json("typed", extra: """ "assets": { "logo": { "path": "logo.png" } } """))));
        Assert.Equal(accepted, document.SetProperty("assets.logo." + name, StyledThemeValue.FromNumber(value), out string? error));
        if (!accepted) Assert.StartsWith($"assets.logo.{name}:", error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_documented_minimum_opacity_saves_and_draws()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        Import(document, Source(files, "mark.png"));
        Set(document, Opacity, StyledThemeValue.FromNumber(0.05));
        document.Save();
        Assert.Contains("\"opacity\": 0.05", File.ReadAllText(document.FilePath!));
        Assert.Equal(0.05f, Resolved(files, "brand").Logo!.Opacity);
    }

    // ── Values, inheritance, JSON ────────────────────────────────────────────

    [Fact]
    public void Every_key_round_trips_and_keeps_the_rest_of_the_file()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files,
            """ "appearance": "dark", "colors": { "accent": "#123456" }, "metrics": { "borderWidth": 2.50 } """);
        Import(document, Source(files, "mark.png", size: 6));
        Set(document, Placement, StyledThemeValue.FromChoice("center"));
        Set(document, Width, StyledThemeValue.FromNumber(40));
        Set(document, Height, StyledThemeValue.FromNumber(3));
        Set(document, Opacity, StyledThemeValue.FromNumber(0.75));
        document.Save();

        StyledLogo logo = Resolved(files, "brand").Logo!;
        Assert.Equal((StyledLogoPlacement.Center, 40, 3, 0.75f, 6),
            (logo.Placement, logo.MaxWidthCells, logo.MaxHeightCells, logo.Opacity, logo.Image.Width));
        string json = File.ReadAllText(document.FilePath!);
        foreach (string kept in new[] { "\"appearance\": \"dark\"", "#123456", "2.50", "\"maxWidthCells\": 40" })
            Assert.Contains(kept, json);

        var reopened = StyledThemeDocument.Open(document.FilePath!);
        Assert.Equal(new[] { "mark.png", "center", "40", "3", "0.75" },
            new[] { PathKey, Placement, Width, Height, Opacity }.Select(k => reopened.GetProperty(k).Value!.ToString()));
        Assert.False(reopened.IsDirty);
    }

    [Fact]
    public void An_inherited_logo_is_shown_and_not_editable_by_option()
    {
        using var files = new ThemeTestFiles();
        Parent(files);
        StyledThemeDocument document = Opened(files, parent: "parent");

        StyledThemeProperty path = document.GetProperty(PathKey);
        Assert.Equal(("parent.png", false), (path.Value!.AssetPath, path.IsOverridden));
        Assert.Equal("top-left", document.GetProperty(Placement).Value!.Choice);
        Assert.Equal(0.4, document.GetProperty(Opacity).Value!.Number);
        Assert.False(document.SetProperty(Opacity, StyledThemeValue.FromNumber(0.5), out string? error));
        Assert.Contains("no logo of its own", error);
        Assert.False(document.SetProperty(PathKey, StyledThemeValue.FromAsset("parent.png"), out error)); // the parent's file
        Assert.Contains("not found", error);
        Assert.False(document.IsDirty);
        Assert.False(document.CanUndo);
    }

    [Fact]
    public void An_own_logo_takes_defaults_not_the_parents_options_and_reset_gives_the_parents_back()
    {
        using var files = new ThemeTestFiles();
        Parent(files);
        StyledThemeDocument document = Opened(files, parent: "parent");
        Import(document, Source(files, "own.png"));

        StyledThemeProperty placement = document.GetProperty(Placement);
        Assert.Equal(("bottom-right", "top-left"), (placement.Value!.Choice, placement.InheritedValue!.Choice));
        Assert.Equal(24, document.GetProperty(Width).Value!.Number);
        Assert.Equal(1, document.GetProperty(Opacity).Value!.Number);
        Set(document, Placement, StyledThemeValue.FromChoice("bottom-right"));
        Assert.False(document.GetProperty(Placement).IsOverridden); // the default leaves no key
        Set(document, Placement, StyledThemeValue.FromChoice("center"));
        document.Save();
        Assert.Equal((StyledLogoPlacement.Center, 24), (Resolved(files, "brand").Logo!.Placement, Resolved(files, "brand").Logo!.MaxWidthCells));

        document.ResetProperty(PathKey);
        Assert.Empty(document.Errors);
        Assert.All(new[] { PathKey, Placement }, key => Assert.False(document.GetProperty(key).IsOverridden));
        document.Save();
        Assert.DoesNotContain("assets", File.ReadAllText(document.FilePath!));
        Assert.Equal(Resolved(files, "parent").Logo, Resolved(files, "brand").Logo);
    }

    [Fact]
    public void An_untouched_asset_block_is_written_back_as_it_was()
    {
        using var files = new ThemeTestFiles();
        files.WriteFile(Path.Combine("themes", "brand"), "logo.png", ThemeTestFiles.Png(2, 2));
        StyledThemeDocument document = Opened(files,
            """ "assets": { "logo": { "opacity": 0.50, "path": "logo.png", "maxWidthCells": 24.0 } } """);
        Assert.False(document.IsDirty);
        document.SetColor("colors.accent", "#102030");
        document.Save();
        string json = File.ReadAllText(document.FilePath!);
        Assert.Contains("0.50", json);
        Assert.Contains("24.0", json);
        Assert.True(json.IndexOf("\"opacity\"", StringComparison.Ordinal) < json.IndexOf("\"path\"", StringComparison.Ordinal));
    }

    // ── Import and files ─────────────────────────────────────────────────────

    [Fact]
    public void A_new_theme_imports_into_memory_until_Save_As()
    {
        using var files = new ThemeTestFiles();
        string source = Source(files, "Brand Mark.PNG");
        byte[] before = File.ReadAllBytes(source);
        var document = StyledThemeDocument.Create("mine", "Mine", "", "modern-dark", null);
        Import(document, source);
        Assert.Equal("Brand Mark.png", document.GetProperty(PathKey).Value!.AssetPath);
        Assert.Empty(document.Errors);
        Assert.Equal(["downloads"], Names(files.Root));

        document.SaveAs(Themes(files), "mine", "Mine");
        string folder = Path.Combine(Themes(files), "mine");
        Assert.Equal(["Brand Mark.png", "theme.json"], Names(folder));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(folder, "Brand Mark.png")));
        Assert.Equal(before, File.ReadAllBytes(source));
        Assert.DoesNotContain("downloads", File.ReadAllText(document.FilePath!));
        Assert.Contains("mine/Brand Mark.png", document.ReadSavedFiles().Keys);
    }

    [Fact]
    public void A_collision_gets_a_number_and_never_overwrites()
    {
        using var files = new ThemeTestFiles();
        byte[] mine = ThemeTestFiles.Png(4, 4, 0xFF0000FF);
        files.WriteFile(Path.Combine("themes", "brand"), "logo.png", mine);
        StyledThemeDocument document = Opened(files, """ "assets": { "logo": { "path": "logo.png" } } """);

        Assert.Equal("logo.png", document.ImportLogo(Source(files, "LOGO.png", 0xFF0000FF))); // the same content
        string other = document.ImportLogo(Source(files, "logo.png", 0x0000FFFF));
        Assert.Equal("logo-2.png", other);
        Set(document, PathKey, StyledThemeValue.FromAsset(other));
        document.Save();

        string folder = Path.Combine(Themes(files), "brand");
        Assert.Equal(["logo-2.png", "logo.png", "theme.json"], Names(folder));
        Assert.Equal(mine, File.ReadAllBytes(Path.Combine(folder, "logo.png")));
    }

    [Fact]
    public void What_the_decoder_would_refuse_is_not_imported()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        files.WriteFile("downloads", "text.png", "hello"u8.ToArray());
        files.WriteFile("downloads", "image.svg", "<svg/>"u8.ToArray());
        files.WriteFile("downloads", "big.png", new byte[StyledPngDecoder.MaxBytes + 1]);
        files.WriteFile("downloads", "wide.png", ThemeTestFiles.Png(StyledPngDecoder.MaxDimension + 1, 1));
        byte[] cut = ThemeTestFiles.Png(8, 8)[..^20];
        files.WriteFile("downloads", "cut.png", cut);

        Refused("text.png", "not a PNG");
        Refused("image.svg", "not a .png");
        Refused("big.png", "larger than 1024 KiB");
        Refused("wide.png", "at most 1024x1024");
        Refused("cut.png", "cut.png");
        Refused("missing.png", "does not exist");
        foreach (string unsafePath in new[] { "../../downloads/text.png", Path.Combine(files.Root, "x.png"), "logo.svg", "" })
            Assert.False(document.SetProperty(PathKey, StyledThemeValue.FromAsset(unsafePath), out _), unsafePath);
        Assert.False(document.IsDirty);
        Assert.Empty(document.StagedImports);

        void Refused(string name, string reason) => Assert.Contains(reason,
            Assert.Throws<StyledThemeDocumentException>(() => document.ImportLogo(Path.Combine(files.Root, "downloads", name))).Message);
    }

    [Fact]
    public void A_failed_save_takes_the_logo_back()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        string file = document.FilePath!, folder = Path.GetDirectoryName(file)!;
        Import(document, Source(files, "mark.png"));
        File.SetAttributes(file, FileAttributes.ReadOnly);
        try
        {
            Assert.Throws<StyledThemeDocumentException>(document.Save);
            Assert.Equal(["theme.json"], Names(folder));
            Assert.True(document.IsDirty);
            Assert.True(document.CanUndo);
        }
        finally { File.SetAttributes(file, FileAttributes.Normal); }
        document.Save();
        Assert.Equal(["mark.png", "theme.json"], Names(folder));
    }

    [Fact]
    public void Repeated_Save_As_carries_the_logo_and_leaves_each_source_alone()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        Import(document, Source(files, "mark.png"));
        document.Save();
        byte[] first = File.ReadAllBytes(document.FilePath!);
        document.SaveAs(Themes(files), "second", "Second");
        document.SaveAs(Themes(files), "third", "Third");
        foreach (string id in new[] { "brand", "second", "third" })
        {
            Assert.Equal(["mark.png", "theme.json"], Names(Path.Combine(Themes(files), id)));
            Assert.Equal(4, Resolved(files, id).Logo!.Image.Width);
        }
        Assert.Equal(first, File.ReadAllBytes(FileOf(Path.Combine(Themes(files), "brand"))));
    }

    [Fact]
    public void An_inherited_logo_is_copied_only_with_the_parent_it_belongs_to()
    {
        using var files = new ThemeTestFiles();
        Parent(files);
        StyledThemeDocument document = Opened(files, parent: "parent");
        string target = Path.Combine(files.Root, "elsewhere");
        Assert.Throws<StyledThemeDocumentException>(() => document.SaveAs(target, "copy", "Copy"));

        document.SaveAs(target, "copy", "Copy", copyMissingBaseThemes: true);
        Assert.Equal(["theme.json"], Names(Path.Combine(target, "copy")));
        Assert.Equal(["parent.png", "theme.json"], Names(Path.Combine(target, "parent")));
        Assert.Equal(StyledLogoPlacement.TopLeft, StyledThemeCatalog.Discover(target).Find("copy")!.Theme!.Logo!.Placement);
    }

    [Theory]
    [InlineData("fixture-brand")]
    [InlineData("fixture-computer")]
    [AtariInlineData("atari-8")]
    [InlineData("fixture-lined")]
    [AtariInlineData("atari-st-gem")]
    [InlineData("fixture-bevel")]
    public void A_repository_themes_logo_and_fonts_survive_a_logo_edit(string id)
    {
        using var files = new ThemeTestFiles();
        string folder = files.Install(Path.Combine(id));
        string[] assets = Directory.GetFiles(folder).Where(f => !f.EndsWith("theme.json", StringComparison.Ordinal)).ToArray();
        byte[][] bytes = assets.Select(File.ReadAllBytes).ToArray();
        var document = StyledThemeDocument.Open(FileOf(folder));
        StyledTheme before = StyledThemeCatalog.Discover(files.Root).Find(id)!.Theme!;
        if (document.GetProperty(PathKey).IsOverridden) Set(document, Height, StyledThemeValue.FromNumber(9));
        else Import(document, Source(files, "added.png"));
        document.Save();

        StyledTheme after = StyledThemeCatalog.Discover(files.Root).Find(id)!.Theme!;
        Assert.Equal(before, after with { Logo = before.Logo });
        Assert.NotEqual(before.Logo, after.Logo);
        Assert.Equal(bytes, assets.Select(File.ReadAllBytes));
    }
}
