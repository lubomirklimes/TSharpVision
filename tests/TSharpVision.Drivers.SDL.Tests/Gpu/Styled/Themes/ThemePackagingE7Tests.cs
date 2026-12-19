using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-7: theme packaging and externalization. The SDL driver keeps Classic, Modern Light and Modern Dark built in;
/// every other theme is a data-only <c>themes/&lt;id&gt;/theme.json</c> folder that an application deploys or not. These
/// tests prove with synthetic themes that the files are schema-valid, that discovery, inheritance, install/remove and
/// every failure are deterministic and safe, and that the driver assembly carries no theme data.
/// </summary>
public sealed class ThemePackagingE7Tests
{
    private static readonly string[] OptionalIds = PackagedThemes.ShippedIds;

    private static string BaseOf(string id) => id == "fixture-lights-dark" ? "modern-dark" : "modern-light";

    // ── Minimal driver ───────────────────────────────────────────────────────

    [Fact]
    public void The_driver_alone_has_classic_and_the_two_modern_themes_only()
    {
        Assert.Equal(["modern-light", "modern-dark"], StyledTheme.BuiltInIds);
        Assert.Equal(new[] { StyledTheme.Light, StyledTheme.Dark }, StyledTheme.BuiltIns);
        StyledThemeCatalog builtIn = StyledThemeCatalog.BuiltInOnly();
        Assert.Equal(["classic", "modern-light", "modern-dark"], builtIn.Entries.Select(e => e.Id));
        Assert.All(builtIn.Entries, e => Assert.Equal(StyledThemeSource.BuiltIn, e.Source));
        foreach (string id in OptionalIds)
        {
            Assert.Null(StyledTheme.FromId(id));
            Assert.False(StyledTheme.IsReservedId(id));
            Assert.Null(builtIn.Find(id));
        }

        // An app-local themes folder that is empty, or absent: the same three entries, no stray optional id, no crash.
        using var files = new ThemeTestFiles();
        StyledThemeCatalog empty = StyledThemeCatalog.Discover(files.Root);
        Assert.Equal(["classic", "modern-light", "modern-dark"], empty.Entries.Select(e => e.Id));
        Assert.Empty(empty.Notes);
        StyledThemeCatalog missing = StyledThemeCatalog.Discover(Path.Combine(files.Root, "no-such-folder"));
        Assert.Equal(["classic", "modern-light", "modern-dark"], missing.Entries.Select(e => e.Id));
        Assert.Contains("does not exist", missing.Notes.Single());

        var manager = new StyledThemeManager(new ThemeTestFiles.Target(), Path.Combine(files.Root, "no-such-folder"));
        Assert.True(manager.Apply("classic").Success);
        Assert.True(manager.Apply("modern-dark").Success);
        StyledThemeResult r = manager.Apply("fixture-bevel");
        Assert.False(r.Success);
        Assert.Equal("Theme 'fixture-bevel' is not available.", r.Message);
        Assert.Equal("modern-dark", manager.ActiveId);
        Assert.Same(StyledTheme.Dark, manager.ActiveTheme);
    }

    [Fact]
    public void The_driver_assembly_contains_no_theme_data_and_no_named_theme_branch()
    {
        Assert.DoesNotContain(typeof(StyledTheme).Assembly.GetManifestResourceNames(),
            n => n.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || n.Contains("theme", StringComparison.OrdinalIgnoreCase));
        string sdl = Path.Combine(StyledThemeEngineTests.RepositoryRoot(), "src", "TSharpVision.Drivers.SDL");
        foreach (string file in Directory.GetFiles(sdl, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")) continue;
            string text = File.ReadAllText(file);
            foreach (string id in OptionalIds.Union(["atari-8", "atari-st-gem"])) // whether deployed or not
                Assert.False(text.Contains($"\"{id}\"", StringComparison.Ordinal), $"{Path.GetFileName(file)} names the data theme {id}");
        }
        string csproj = File.ReadAllText(Path.Combine(sdl, "TSharpVision.Drivers.SDL.csproj"));
        // The description of the package may name themes; no file or target may.
        Assert.DoesNotContain("theme", Regex.Replace(csproj, "<Description>.*?</Description>", ""), StringComparison.OrdinalIgnoreCase);
    }

    // ── Data files ───────────────────────────────────────────────────────────

    [Fact]
    public void The_repository_offers_no_theme_beside_the_three_of_the_driver()
    {
        // TV20-R7a: themes/ has the schema and its description; everything optional is distributed elsewhere.
        string themes = Path.Combine(StyledThemeEngineTests.RepositoryRoot(), "themes");
        Assert.Equal(["README.md", "theme.schema.json"],
            Directory.GetFileSystemEntries(themes).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Each_theme_file_writes_back_to_an_equal_theme()
    {
        string[] bevelFonts = ["system:micross.ttf", "system:arial.ttf", "system:LiberationSans-Regular.ttf", "system:DejaVuSans.ttf"];
        using var files = new ThemeTestFiles();
        foreach (string id in OptionalIds)
            files.Theme(id, ThemeJsonWriter.Write(PackagedThemes.Get(id), BaseOf(id), id == "fixture-bevel" ? bevelFonts : null));
        StyledThemeCatalog again = StyledThemeCatalog.Discover(files.Root);
        foreach (string id in OptionalIds) Assert.Equal(PackagedThemes.Get(id), again.Find(id)!.Theme);
    }

    [Fact]
    public void Every_shipped_theme_file_is_valid_against_the_editor_schema()
    {
        using JsonDocument schema = JsonDocument.Parse(File.ReadAllText(PackagedThemes.SchemaPath));
        int checkedFiles = 0;
        foreach (string dir in Directory.GetDirectories(PackagedThemes.Directory).Order(StringComparer.Ordinal))
        {
            string file = Path.Combine(dir, StyledThemeLoader.FileName);
            if (!File.Exists(file)) continue;
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
            var errors = new List<string>();
            SchemaSubset.Validate(schema.RootElement, doc.RootElement, Path.GetFileName(dir), errors);
            Assert.True(errors.Count == 0, string.Join("\n", errors));
            checkedFiles++;
        }
        Assert.Equal(7, checkedFiles);
        // The validator does reject what the schema forbids.
        using JsonDocument bad = JsonDocument.Parse("""{ "schemaVersion": 1, "id": "X", "name": "n", "baseTheme": "b", "colors": { "accent": "blue" }, "typography": { "uiFont": [] }, "extra": 1 }""");
        var found = new List<string>();
        SchemaSubset.Validate(schema.RootElement, bad.RootElement, "bad", found);
        Assert.Contains(found, e => e.Contains("bad.id"));
        Assert.Contains(found, e => e.Contains("bad.colors.accent"));
        Assert.Contains(found, e => e.Contains("bad.typography.uiFont"));
        Assert.Contains(found, e => e.Contains("bad.extra"));
    }

    // ── Full deployment ──────────────────────────────────────────────────────

    [Fact]
    public void The_full_deployment_lists_the_styled_themes_and_the_examples_in_a_deterministic_order()
    {
        StyledThemeCatalog c = PackagedThemes.Catalog;
        Assert.Equal(["classic", "modern-light", "modern-dark",
                "fixture-bevel", "fixture-bevel-child", "fixture-brand", "fixture-lights", "fixture-lights-dark",
                "scrollbar-thickness-fixture", "square-bevel-fixture"],
            c.Entries.Select(e => e.Id));
        Assert.All(c.Entries, e => Assert.True(e.IsValid, $"{e.Id}: {string.Join("; ", e.Errors)}"));
        Assert.All(c.Entries.Skip(3), e => Assert.Equal(StyledThemeSource.External, e.Source));
        Assert.Equal(["Bevel fixture", "Lights fixture", "Lights dark fixture"], OptionalIds.Select(id => c.Find(id)!.Name));
        Assert.DoesNotContain(c.Entries, e => e.Id.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase));
        // The public face reports them as External, with their folder, base and description.
        foreach (string id in OptionalIds)
        {
            Drivers.PresentationThemeInfo info = SDLGpuDriver.Describe(c.Find(id)!);
            Assert.Equal((Drivers.PresentationThemeSource.External, id, BaseOf(id), true), (info.Source, info.FolderName, info.BaseThemeId, info.IsValid));
            Assert.Equal(PackagedThemes.Get(id).Description, info.Description);
        }
        // Discovery is deterministic: a second scan gives equal entries in the same order.
        StyledThemeCatalog again = StyledThemeCatalog.Discover(PackagedThemes.Directory);
        Assert.Equal(c.Entries.Select(e => (e.Id, e.Theme)), again.Entries.Select(e => (e.Id, e.Theme)));
    }

    [Fact]
    public void A_configured_style_selects_a_data_theme_by_its_former_id_in_any_case()
    {
        // Parsing stays silent: the id is resolved against the themes directory by the driver.
        Assert.Null(SDLGpuOptions.ParseStyle("fixture-bevel", TextWriter.Null));
        Assert.True(new SDLGpuOptions { StyleId = " Fixture-Bevel " }.StyleNamesExternalTheme);
        Assert.Same(PackagedThemes.Bevel, PackagedThemes.Catalog.Find(" Fixture-Bevel ")!.Theme);
        Assert.Same(PackagedThemes.LightsDark, PackagedThemes.Catalog.Find("FIXTURE-LIGHTS-DARK")!.Theme);
        // Built-in aliases are unchanged.
        Assert.Same(StyledTheme.Light, PackagedThemes.Catalog.Find("light")!.Theme);
        Assert.Same(StyledTheme.Dark, PackagedThemes.Catalog.Find("Dark")!.Theme);
    }

    // ── Apply / Reload / Rescan ──────────────────────────────────────────────

    [Fact]
    public void Each_data_theme_applies_reloads_unchanged_and_survives_a_rescan()
    {
        using var files = new ThemeTestFiles();
        foreach (string id in OptionalIds) files.Install(id);
        var target = new ThemeTestFiles.Target();
        var manager = new StyledThemeManager(target, files.Root);
        Assert.Equal(1, manager.DiskScans);
        foreach (string id in OptionalIds)
        {
            StyledThemeResult applied = manager.Apply(id);
            Assert.True(applied.Success, applied.Message);
            Assert.Equal($"Theme: {PackagedThemes.Get(id).Name}.", applied.Message);
            StyledTheme live = manager.ActiveTheme!;
            Assert.Equal(PackagedThemes.InDirectory(id, files.Root), live);
            Assert.True(manager.CanReload);

            StyledThemeResult reloaded = manager.ReloadActive();
            Assert.Equal((true, $"Reloaded: {live.Name} (unchanged)."), (reloaded.Success, reloaded.Message));
            Assert.Same(live, manager.ActiveTheme);            // the live instance is kept (no reprojection)
            Assert.Same(live, target.Applied[^1]);

            StyledThemeResult rescanned = manager.Rescan();
            Assert.Equal((true, $"Found {OptionalIds.Length} external theme(s)."), (rescanned.Success, rescanned.Message));
            Assert.Same(live, manager.ActiveTheme);
        }
        Assert.Equal(1 + 2 * OptionalIds.Length, manager.DiskScans);   // only the explicit commands read the disk
    }

    [Fact]
    public void Editing_an_installed_data_theme_and_reloading_takes_effect_without_new_binaries()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Install("fixture-bevel");
        var manager = new StyledThemeManager(new ThemeTestFiles.Target(), files.Root);
        Assert.True(manager.Apply("fixture-bevel").Success);
        string path = Path.Combine(folder, StyledThemeLoader.FileName);
        string original = File.ReadAllText(path);
        File.WriteAllText(path, original.Replace("\"desktop\": \"#A89C90\"", "\"desktop\": \"#008080\""));
        Assert.True(manager.ReloadActive().Success);
        Assert.Equal(0x008080FFu, manager.ActiveTheme!.Desktop);

        // A broken edit keeps the last good version active.
        StyledTheme good = manager.ActiveTheme;
        File.WriteAllText(path, "{ not json");
        StyledThemeResult r = manager.ReloadActive();
        Assert.False(r.Success);
        Assert.Contains("not valid JSON", r.Message);
        Assert.Contains("keeping the last good version", r.Message);
        Assert.Same(good, manager.ActiveTheme);
    }

    // ── Install / remove ─────────────────────────────────────────────────────

    [Fact]
    public void Removing_the_active_data_theme_keeps_it_active_and_fails_safely_afterwards()
    {
        using var files = new ThemeTestFiles();
        files.Install("fixture-lights-dark");
        files.Install("fixture-lights");
        var target = new ThemeTestFiles.Target();
        var manager = new StyledThemeManager(target, files.Root);
        Assert.True(manager.Apply("fixture-lights-dark").Success);
        StyledTheme live = manager.ActiveTheme!;
        int swaps = target.Applied.Count;

        files.Uninstall("fixture-lights-dark");
        StyledThemeResult rescan = manager.Rescan();
        Assert.Equal((true, "Found 1 external theme(s)."), (rescan.Success, rescan.Message));
        // Last-known-good policy: a rescan never changes the active theme; the list has no stale entry.
        Assert.Equal("fixture-lights-dark", manager.ActiveId);
        Assert.Same(live, manager.ActiveTheme);
        Assert.Null(manager.Catalog.Find("fixture-lights-dark"));
        Assert.Equal(["classic", "modern-light", "modern-dark", "fixture-lights"], manager.Catalog.Entries.Select(e => e.Id));

        StyledThemeResult reload = manager.ReloadActive();
        Assert.False(reload.Success);
        Assert.Equal("Reload failed: theme 'fixture-lights-dark' is no longer in the themes directory; keeping the last good version.", reload.Message);
        StyledThemeResult apply = manager.Apply("fixture-lights-dark");
        Assert.Equal((false, "Theme 'fixture-lights-dark' is not available."), (apply.Success, apply.Message));
        Assert.Same(live, manager.ActiveTheme);
        Assert.Equal(swaps, target.Applied.Count);               // nothing was swapped by the failures

        // Re-installing it makes it selectable again.
        files.Install("fixture-lights-dark");
        Assert.True(manager.Rescan().Success);
        Assert.True(manager.Apply("fixture-lights-dark").Success);
        Assert.Equal(PackagedThemes.LightsDark, manager.ActiveTheme);
    }

    [Theory]
    [InlineData("fixture-bevel")]
    [InlineData("fixture-lights-dark")]
    public void A_custom_theme_over_a_data_theme_works_when_it_is_installed_and_reports_it_when_absent(string baseId)
    {
        using var files = new ThemeTestFiles();
        files.Theme("brand", ThemeTestFiles.Json("brand", baseTheme: baseId, extra: """ "colors": { "accent": "#123456" } """, name: "Brand"));
        StyledThemeEntry absent = StyledThemeCatalog.Discover(files.Root).Find("brand")!;
        Assert.False(absent.IsValid);
        Assert.Equal($"base theme '{baseId}' not found in the themes directory (deploy the theme folder that defines it)", absent.Errors.Single());

        files.Install(baseId);
        StyledThemeEntry present = StyledThemeCatalog.Discover(files.Root).Find("brand")!;
        Assert.True(present.IsValid, string.Join("; ", present.Errors));
        Assert.Equal(PackagedThemes.Get(baseId) with { Id = "brand", Name = "Brand", Description = "", BaseId = baseId, Accent = 0x123456FF }, present.Theme);
    }

    [Fact]
    public void The_fixtures_that_extend_another_need_its_folder_and_resolve_transitively()
    {
        using var files = new ThemeTestFiles();
        foreach (string fixture in new[] { "fixture-bevel-child", "scrollbar-thickness-fixture" }) files.Install(fixture);
        StyledThemeCatalog without = StyledThemeCatalog.Discover(files.Root);
        Assert.All(new[] { "fixture-bevel-child", "scrollbar-thickness-fixture" }, id =>
            Assert.Contains("base theme 'fixture-bevel' not found", without.Find(id)!.Errors.Single()));

        files.Install("fixture-bevel");
        StyledThemeCatalog with = StyledThemeCatalog.Discover(files.Root);
        StyledTheme teal = with.Find("fixture-bevel-child")!.Theme!;
        Assert.Equal("fixture-bevel", teal.BaseId);
        Assert.Equal(PackagedThemes.Bevel.Decoration, teal.Decoration);   // bevels, sizing frames, ... inherited
        Assert.Equal(0.9f, teal.Typography.TitleSizeScale);
        Assert.Equal(PackagedThemes.Bevel.Typography with { TitleSizeScale = 0.9f }, teal.Typography);
        Assert.Equal(PackagedThemes.Get("fixture-bevel-child"), teal);
        // A third level resolves through two data themes.
        files.Theme("teal-plus", ThemeTestFiles.Json("teal-plus", baseTheme: "fixture-bevel-child", extra: """ "colors": { "link": "#004040" } """));
        StyledTheme plus = StyledThemeCatalog.Discover(files.Root).Find("teal-plus")!.Theme!;
        Assert.Equal((teal.Desktop, PackagedThemes.Bevel.CellPalette, 0x004040FFu), (plus.Desktop, plus.CellPalette, plus.Link));
    }

    // ── Broken packages ──────────────────────────────────────────────────────

    [Fact]
    public void Broken_duplicate_cyclic_and_impostor_packages_are_listed_invalid_and_never_applied()
    {
        using var files = new ThemeTestFiles();
        files.Install("fixture-bevel");
        // A second folder claiming fixture-bevel (folders are read in ordinal order: "fixture-bevel" < "fixture-bevel-copy").
        files.Theme("fixture-bevel-copy", ThemeTestFiles.Json("fixture-bevel", name: "Impostor"));
        files.Theme("zz-bad-json", "{ \"schemaVersion\": 1, ");
        files.Theme("cycle-a", ThemeTestFiles.Json("cycle-a", baseTheme: "cycle-b"));
        files.Theme("cycle-b", ThemeTestFiles.Json("cycle-b", baseTheme: "cycle-a"));
        files.Theme("fake-modern", ThemeTestFiles.Json("modern-light", name: "Fake"));
        files.Theme("over-missing", ThemeTestFiles.Json("over-missing", baseTheme: "fixture-lights-dark"));
        Directory.CreateDirectory(Path.Combine(files.Root, "empty-folder"));

        StyledThemeCatalog c = StyledThemeCatalog.Discover(files.Root);
        Assert.Equal(PackagedThemes.Bevel, c.Find("fixture-bevel")!.Theme);    // the first folder wins
        StyledThemeEntry dup = c.Entries.Single(e => e.FolderName == "fixture-bevel-copy");
        Assert.Equal("duplicate id 'fixture-bevel' (already defined in folder 'fixture-bevel')", dup.Errors.Single());
        Assert.Contains("not valid JSON", c.Find("invalid:zz-bad-json")!.Errors.Single());
        Assert.StartsWith("inheritance cycle:", c.Find("cycle-a")!.Errors.Single());
        Assert.Equal("id 'modern-light' is reserved for a built-in theme", c.Find("invalid:fake-modern")!.Errors.Single());
        Assert.Contains("base theme 'fixture-lights-dark' not found", c.Find("over-missing")!.Errors.Single());
        Assert.Equal("theme.json not found", c.Find("invalid:empty-folder")!.Errors.Single());
        Assert.Same(StyledTheme.Light, c.Find("modern-light")!.Theme);        // a custom file can never replace a built-in

        var target = new ThemeTestFiles.Target();
        var manager = new StyledThemeManager(target, files.Root);
        Assert.True(manager.Apply("fixture-bevel").Success);
        StyledTheme good = manager.ActiveTheme!;
        foreach (string id in new[] { "invalid:zz-bad-json", "cycle-a", "over-missing", "invalid:empty-folder" })
        {
            Assert.False(manager.Apply(id).Success);
            Assert.Same(good, manager.ActiveTheme);
        }
        Assert.Single(target.Applied);
    }

    // ── Loader extensions ────────────────────────────────────────────────────

    [Fact]
    public void A_font_list_uses_the_first_reference_that_resolves()
    {
        using var files = new ThemeTestFiles();
        files.WriteFile("bundled", "fonts/ui.ttf", ThemeTestFiles.FakeFont());
        StyledThemeLoadResult r = Load(files, "bundled", """ "typography": { "uiFont": ["system:no-such-font-e7.ttf", "fonts/ui.ttf", "system:also-missing.ttf"] } """);
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Empty(r.Definition!.Warnings);
        Assert.Equal(Path.Combine(files.Root, "bundled", "fonts", "ui.ttf"), r.Definition.Typography!.UiFont);

        StyledThemeLoadResult none = Load(files, "none", """ "typography": { "uiFont": ["system:no-such-font-e7.ttf", "system:nor-this-e7.otf"] } """);
        Assert.True(none.IsValid, string.Join("; ", none.Errors));
        Assert.Null(none.Definition!.Typography!.UiFont);
        Assert.True(none.Definition.Typography.SetsUiFont);
        Assert.Equal("typography.uiFont: none of the system fonts 'no-such-font-e7.ttf', 'nor-this-e7.otf' is installed; the system UI font is used",
            none.Definition.Warnings.Single());

        // The single-string form is unchanged.
        StyledThemeLoadResult one = Load(files, "one", """ "typography": { "uiFont": "system:no-such-font-e7.ttf" } """);
        Assert.Equal("typography.uiFont: system font 'no-such-font-e7.ttf' is not installed; the system UI font is used", one.Definition!.Warnings.Single());

        // uiFontSemibold takes a list too.
        StyledThemeLoadResult semi = Load(files, "bundled", """ "typography": { "uiFont": "fonts/ui.ttf", "uiFontSemibold": ["system:no-such-font-e7.ttf", "fonts/ui.ttf"] } """);
        Assert.True(semi.IsValid, string.Join("; ", semi.Errors));
        Assert.Equal(semi.Definition!.Typography!.UiFont, semi.Definition.Typography.UiFontSemibold);
    }

    [Theory]
    [InlineData(""" "typography": { "uiFont": [] } """, "typography.uiFont: a font list has 1 to 8 entries")]
    [InlineData(""" "typography": { "uiFont": ["a.ttf","b.ttf","c.ttf","d.ttf","e.ttf","f.ttf","g.ttf","h.ttf","i.ttf"] } """, "typography.uiFont: a font list has 1 to 8 entries")]
    [InlineData(""" "typography": { "uiFont": ["cell"] } """, "typography.uiFont: \"cell\" cannot be part of a font list")]
    [InlineData(""" "typography": { "uiFont": ["system:arial.ttf", 3] } """, "typography.uiFont must be a string or a list of strings")]
    [InlineData(""" "typography": { "uiFont": ["system:../x.ttf"] } """, "typography.uiFont: 'system:' takes a font file name such as system:arial.ttf")]
    [InlineData(""" "typography": { "uiFont": ["system:arial.ttf", "missing.ttf"] } """, "typography.uiFont: 'missing.ttf' not found in the theme folder")]
    [InlineData(""" "typography": { "uiFont": ["font.woff"] } """, "typography.uiFont: expected a .ttf, .otf, .ttc or .tvf file")]
    [InlineData(""" "description": "line\u0007bell" """, "description must be at most 512 printable characters")]
    [InlineData(""" "description": 7 """, "description must be a string")]
    public void Bad_font_lists_and_descriptions_are_errors(string extra, string error)
    {
        using var files = new ThemeTestFiles();
        StyledThemeLoadResult r = Load(files, "t", extra);
        Assert.False(r.IsValid);
        Assert.Contains(error, r.Errors);
    }

    [Fact]
    public void A_description_is_kept_trimmed_and_is_not_inherited()
    {
        using var files = new ThemeTestFiles();
        files.Theme("parent", ThemeTestFiles.Json("parent", extra: """ "description": "  Parent theme.  " """));
        files.Theme("child", ThemeTestFiles.Json("child", baseTheme: "parent"));
        files.Theme("long", ThemeTestFiles.Json("long", extra: $"\"description\": \"{new string('x', 513)}\""));
        StyledThemeCatalog c = StyledThemeCatalog.Discover(files.Root);
        Assert.Equal("Parent theme.", c.Find("parent")!.Theme!.Description);
        Assert.Equal("", c.Find("child")!.Theme!.Description);
        Assert.Equal("description must be at most 512 printable characters", c.Find("invalid:long")!.Errors.Single());
    }

    [Fact]
    public void Cell_palettes_compare_by_their_colours()
    {
        StyledCellPalette a = StyledCellPalette.FromRgb(PackagedThemes.Bevel.CellPalette.ArgbSpan.ToArray());
        StyledCellPalette b = PackagedThemes.Bevel.CellPalette;
        Assert.NotSame(a, b);
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, a.With(new Dictionary<int, uint> { [1] = 0x123456 }));
        Assert.Equal(a, a.With(new Dictionary<int, uint> { [1] = a[1] & 0xFFFFFF }));
        Assert.NotEqual(StyledCellPalette.Vga, a);
        // A resolved theme equal in every value is equal as a record, so an unchanged reload keeps the live instance.
        Assert.Equal(PackagedThemes.Bevel with { CellPalette = a }, PackagedThemes.Bevel);
    }

    private static StyledThemeLoadResult Load(ThemeTestFiles files, string folder, string extra) =>
        StyledThemeLoader.Load(files.Theme(folder, ThemeTestFiles.Json(folder, extra: extra)));

    /// <summary>
    /// The JSON Schema (draft 2020-12) keywords <c>theme.schema.json</c> uses, with the specification's semantics:
    /// type (integer = a number with no fractional part, so 1.0 is an integer), properties, additionalProperties: false,
    /// required, enum and const (JSON equality: numbers compare by value), pattern (ECMAScript syntax, unanchored),
    /// minimum, maximum, minLength, maxLength (code points), items, minItems, maxItems, oneOf, anyOf, allOf, not,
    /// dependentSchemas, dependentRequired, $ref to <c>#/$defs/...</c>. Annotations ($schema, $id, title,
    /// description) are ignored. Any other keyword fails the validation instead of being skipped, so the schema cannot
    /// grow a rule this validator would silently ignore. Enough to prove the agreement without a schema package.
    /// </summary>
    internal static class SchemaSubset
    {
        private static readonly HashSet<string> Supported = new(StringComparer.Ordinal)
        {
            "type", "properties", "additionalProperties", "required", "enum", "const", "pattern", "minimum", "maximum",
            "minLength", "maxLength", "items", "minItems", "maxItems", "oneOf", "anyOf", "allOf", "not",
            "dependentSchemas", "dependentRequired", "$ref", "$defs", "$schema", "$id", "title", "description",
        };

        public static void Validate(JsonElement schema, JsonElement value, string path, List<string> errors) =>
            Validate(schema, schema, value, path, errors);

        private static void Validate(JsonElement root, JsonElement schema, JsonElement value, string path, List<string> errors)
        {
            foreach (JsonProperty keyword in schema.EnumerateObject())
                if (!Supported.Contains(keyword.Name))
                    throw new NotSupportedException($"schema keyword '{keyword.Name}' is not supported by SchemaSubset ({path})");
            if (schema.TryGetProperty("$ref", out JsonElement reference)) Validate(root, Resolve(root, reference.GetString()!), value, path, errors);
            if (schema.TryGetProperty("oneOf", out JsonElement oneOf))
            {
                int matches = oneOf.EnumerateArray().Count(option => Matches(root, option, value, path));
                if (matches != 1) errors.Add($"{path}: matches {matches} of the oneOf options");
            }
            if (schema.TryGetProperty("anyOf", out JsonElement anyOf) && !anyOf.EnumerateArray().Any(option => Matches(root, option, value, path)))
                errors.Add($"{path}: matches none of the anyOf options");
            if (schema.TryGetProperty("allOf", out JsonElement allOf))
                foreach (JsonElement part in allOf.EnumerateArray()) Validate(root, part, value, path, errors);
            if (schema.TryGetProperty("not", out JsonElement not) && Matches(root, not, value, path))
                errors.Add($"{path}: matches a value the schema excludes");
            if (schema.TryGetProperty("type", out JsonElement type))
            {
                string[] types = type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().Select(t => t.GetString()!).ToArray() : [type.GetString()!];
                if (!types.Any(t => IsType(value, t))) { errors.Add($"{path}: expected {string.Join("|", types)}"); return; }
            }
            if (schema.TryGetProperty("const", out JsonElement c) && !JsonEquals(c, value)) errors.Add($"{path}: expected {c.GetRawText()}");
            if (schema.TryGetProperty("enum", out JsonElement e) && !e.EnumerateArray().Any(x => JsonEquals(x, value)))
                errors.Add($"{path}: {value.GetRawText()} is not one of the allowed values");
            if (value.ValueKind == JsonValueKind.String)
            {
                string s = value.GetString()!;
                int length = CodePoints(s);
                if (schema.TryGetProperty("pattern", out JsonElement p) && !Regex.IsMatch(s, p.GetString()!, RegexOptions.ECMAScript))
                    errors.Add($"{path}: '{s}' does not match {p.GetString()}");
                if (schema.TryGetProperty("minLength", out JsonElement min) && length < min.GetInt32()) errors.Add($"{path}: too short");
                if (schema.TryGetProperty("maxLength", out JsonElement max) && length > max.GetInt32()) errors.Add($"{path}: too long");
            }
            if (value.ValueKind == JsonValueKind.Number)
            {
                double d = value.GetDouble();
                if (schema.TryGetProperty("minimum", out JsonElement min) && d < min.GetDouble()) errors.Add($"{path}: below {min.GetDouble().ToString(CultureInfo.InvariantCulture)}");
                if (schema.TryGetProperty("maximum", out JsonElement max) && d > max.GetDouble()) errors.Add($"{path}: above {max.GetDouble().ToString(CultureInfo.InvariantCulture)}");
            }
            if (value.ValueKind == JsonValueKind.Array)
            {
                int n = value.GetArrayLength();
                if (schema.TryGetProperty("minItems", out JsonElement min) && n < min.GetInt32()) errors.Add($"{path}: fewer than {min.GetInt32()} items");
                if (schema.TryGetProperty("maxItems", out JsonElement max) && n > max.GetInt32()) errors.Add($"{path}: more than {max.GetInt32()} items");
                if (schema.TryGetProperty("items", out JsonElement items))
                {
                    int i = 0;
                    foreach (JsonElement item in value.EnumerateArray()) Validate(root, items, item, $"{path}[{i++}]", errors);
                }
            }
            if (value.ValueKind == JsonValueKind.Object)
            {
                schema.TryGetProperty("properties", out JsonElement props);
                if (schema.TryGetProperty("required", out JsonElement req))
                    foreach (JsonElement r in req.EnumerateArray())
                        if (!value.TryGetProperty(r.GetString()!, out _)) errors.Add($"{path}: '{r.GetString()}' is required");
                if (schema.TryGetProperty("dependentRequired", out JsonElement dependentRequired))
                    foreach (JsonProperty dependency in dependentRequired.EnumerateObject())
                        if (value.TryGetProperty(dependency.Name, out _))
                            foreach (JsonElement r in dependency.Value.EnumerateArray())
                                if (!value.TryGetProperty(r.GetString()!, out _)) errors.Add($"{path}: '{r.GetString()}' is required with '{dependency.Name}'");
                if (schema.TryGetProperty("dependentSchemas", out JsonElement dependentSchemas))
                    foreach (JsonProperty dependency in dependentSchemas.EnumerateObject())
                        if (value.TryGetProperty(dependency.Name, out _)) Validate(root, dependency.Value, value, path, errors);
                foreach (JsonProperty member in value.EnumerateObject())
                {
                    if (props.ValueKind == JsonValueKind.Object && props.TryGetProperty(member.Name, out JsonElement sub))
                        Validate(root, sub, member.Value, $"{path}.{member.Name}", errors);
                    else if (schema.TryGetProperty("additionalProperties", out JsonElement ap) && ap.ValueKind == JsonValueKind.False)
                        errors.Add($"{path}.{member.Name}: not allowed");
                }
            }
        }

        private static bool Matches(JsonElement root, JsonElement schema, JsonElement value, string path)
        {
            var sub = new List<string>();
            Validate(root, schema, value, path, sub);
            return sub.Count == 0;
        }

        private static JsonElement Resolve(JsonElement root, string reference)
        {
            if (!reference.StartsWith("#/", StringComparison.Ordinal)) throw new NotSupportedException($"$ref '{reference}' is not a local JSON pointer");
            JsonElement at = root;
            foreach (string part in reference[2..].Split('/')) at = at.GetProperty(part.Replace("~1", "/").Replace("~0", "~"));
            return at;
        }

        // JSON Schema equality: numbers by mathematical value (1 equals 1.0), strings ordinal, arrays and objects deeply.
        internal static bool JsonEquals(JsonElement a, JsonElement b)
        {
            if (a.ValueKind == JsonValueKind.Number && b.ValueKind == JsonValueKind.Number)
                return decimal.TryParse(a.GetRawText(), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal x)
                    && decimal.TryParse(b.GetRawText(), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal y)
                    ? x == y : a.GetDouble() == b.GetDouble();
            if (a.ValueKind != b.ValueKind) return false;
            return a.ValueKind switch
            {
                JsonValueKind.String => a.GetString() == b.GetString(),
                JsonValueKind.Array => a.GetArrayLength() == b.GetArrayLength() && a.EnumerateArray().Zip(b.EnumerateArray()).All(p => JsonEquals(p.First, p.Second)),
                JsonValueKind.Object => a.EnumerateObject().Count() == b.EnumerateObject().Count()
                    && a.EnumerateObject().All(p => b.TryGetProperty(p.Name, out JsonElement q) && JsonEquals(p.Value, q)),
                _ => true,
            };
        }

        private static int CodePoints(string s)
        {
            int n = 0;
            for (int i = 0; i < s.Length; i++, n++)
                if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) i++;
            return n;
        }

        private static bool IsType(JsonElement v, string t) => t switch
        {
            "object" => v.ValueKind == JsonValueKind.Object,
            "array" => v.ValueKind == JsonValueKind.Array,
            "string" => v.ValueKind == JsonValueKind.String,
            "number" => v.ValueKind == JsonValueKind.Number,
            "integer" => v.ValueKind == JsonValueKind.Number && double.IsFinite(v.GetDouble()) && v.GetDouble() == Math.Floor(v.GetDouble()),
            "boolean" => v.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "null" => v.ValueKind == JsonValueKind.Null,
            _ => throw new NotSupportedException($"type '{t}'"),
        };
    }
}
