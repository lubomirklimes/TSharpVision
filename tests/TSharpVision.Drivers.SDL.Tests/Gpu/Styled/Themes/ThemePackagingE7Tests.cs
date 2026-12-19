using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-7: theme packaging and externalization. The SDL driver keeps Classic, Modern Light and Modern Dark built in;
/// Windows 3.1, Atari ST GEM, macOS Light and macOS Dark are data-only <c>themes/&lt;id&gt;/theme.json</c> folders that
/// an application deploys or not. These tests prove the migration is lossless (record parity with the frozen
/// pre-migration definitions, except the Atari ST GEM UI font that TV20e-8b-2 bundles), that the files are schema-valid, that discovery, inheritance, install/remove and every
/// failure are deterministic and safe, and that the driver assembly carries no theme data.
/// </summary>
public sealed class ThemePackagingE7Tests
{
    private static readonly string[] OptionalIds = PackagedThemes.Ids;

    private static string BaseOf(string id) => id == "macos-dark" ? "modern-dark" : "modern-light";

    // TV20e-8b-2: GEM's UI font is the file in its folder, no longer the cell font. TV20e-8d-3: and so is its cell font.
    private static StyledTheme Expected(string id)
    {
        StyledTheme former = LegacyThemeOracle.ById[id];
        if (id != "atari-st-gem") return former;
        string font = Path.Combine(PackagedThemes.Directory, id, "SF Atarian System.ttf");
        return former with
        {
            CellFace = new StyledCellFace(font,
                Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(font)))),
            Typography = former.Typography with
            {
                CellFont = false, RegularPath = Path.Combine(PackagedThemes.Directory, id, "SF Atarian System.ttf"),
            },
        };
    }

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
        StyledThemeResult r = manager.Apply("windows-31");
        Assert.False(r.Success);
        Assert.Equal("Theme 'windows-31' is not available.", r.Message);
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
            foreach (string id in OptionalIds)
                Assert.False(text.Contains($"\"{id}\"", StringComparison.Ordinal), $"{Path.GetFileName(file)} names the data theme {id}");
        }
        string csproj = File.ReadAllText(Path.Combine(sdl, "TSharpVision.Drivers.SDL.csproj"));
        Assert.DoesNotContain("theme", csproj, StringComparison.OrdinalIgnoreCase);
    }

    // ── Lossless migration ───────────────────────────────────────────────────

    [Theory]
    [InlineData("windows-31")]
    [InlineData("atari-st-gem")]
    [InlineData("macos-light")]
    [InlineData("macos-dark")]
    public void Each_data_theme_resolves_exactly_to_its_former_built_in(string id)
    {
        StyledThemeEntry entry = PackagedThemes.Catalog.Find(id)!;
        Assert.True(entry.IsValid, string.Join("; ", entry.Errors));
        Assert.Empty(entry.Warnings);
        Assert.Equal((StyledThemeSource.External, id), (entry.Source, entry.FolderName));
        StyledTheme t = entry.Theme!;
        StyledTheme oracle = Expected(id);

        // Field by field first, for a readable failure ...
        Assert.Equal((oracle.Id, oracle.Name, oracle.Description, oracle.IsDark), (t.Id, t.Name, t.Description, t.IsDark));
        foreach (StyledThemeTokens.ColorToken token in StyledThemeTokens.Colors)
            Assert.True(token.Get(oracle) == token.Get(t), $"{id} colors.{token.Name}: {token.Get(t):X8} != {token.Get(oracle):X8}");
        Assert.True(oracle.CellPalette.SameColors(t.CellPalette), $"{id} cellPalette: {t.CellPalette} != {oracle.CellPalette}");
        Assert.Equal(oracle.Metrics, t.Metrics);
        Assert.Equal(oracle.Decoration, t.Decoration);
        Assert.Equal(oracle.Typography, t.Typography);
        Assert.Equal(oracle.Logo, t.Logo);
        // ... then the whole record: identical apart from where it came from.
        Assert.Equal(oracle with { Source = StyledThemeSource.External, BaseId = BaseOf(id) }, t);
    }

    [Fact]
    public void Each_shipped_theme_file_writes_back_to_an_equal_theme()
    {
        using var files = new ThemeTestFiles();
        foreach ((string id, string b, object? font) in ThemeExportE7.Exports)
        {
            StyledTheme shipped = PackagedThemes.Get(id);
            files.Install(id); // the assets the file names
            files.Theme(id, ThemeJsonWriter.Write(shipped, b, font));
        }
        StyledThemeCatalog again = StyledThemeCatalog.Discover(files.Root);
        foreach (string id in OptionalIds) Assert.Equal(PackagedThemes.InDirectory(id, files.Root), again.Find(id)!.Theme);
        // The committed files are exactly the writer's output (no hand edit drifted from the data model).
        foreach ((string id, string b, object? font) in ThemeExportE7.Exports)
            Assert.Equal(ThemeJsonWriter.Write(PackagedThemes.Get(id), b, font),
                File.ReadAllText(Path.Combine(PackagedThemes.Directory, id, StyledThemeLoader.FileName)).Replace("\r\n", "\n"));
    }

    [Fact]
    public void Every_shipped_theme_file_is_valid_against_the_editor_schema()
    {
        using JsonDocument schema = JsonDocument.Parse(File.ReadAllText(Path.Combine(PackagedThemes.Directory, "theme.schema.json")));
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
        Assert.Equal(9, checkedFiles);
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
    public void The_full_deployment_lists_seven_styled_themes_and_the_fixtures_in_a_deterministic_order()
    {
        StyledThemeCatalog c = PackagedThemes.Catalog;
        Assert.Equal(["classic", "modern-light", "modern-dark",
                "acme-example", "atari-8", "atari-st-gem", "macos-dark", "macos-light", "scrollbar-thickness-fixture", "square-bevel-fixture",
                "win31-teal-example", "windows-31"],
            c.Entries.Select(e => e.Id));
        Assert.All(c.Entries, e => Assert.True(e.IsValid, $"{e.Id}: {string.Join("; ", e.Errors)}"));
        Assert.All(c.Entries.Skip(3), e => Assert.Equal(StyledThemeSource.External, e.Source));
        Assert.Equal(["Windows 3.1", "Atari ST GEM", "macOS Light", "macOS Dark"], OptionalIds.Select(id => c.Find(id)!.Name));
        Assert.Equal(("Atari 8-bit", "modern-dark", "atari-8"),
            (c.Find("atari-8")!.Name, c.Find("atari-8")!.Theme!.BaseId, c.Find("atari-8")!.FolderName));
        // Seven styled themes beside the four examples and fixtures; a font in a theme's folder is never an entry.
        Assert.Equal(7, c.Entries.Count(e => !e.IsClassic) - 4);
        Assert.DoesNotContain(c.Entries, e => e.Id.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase));
        // The public face reports them as External, with their folder, base and description.
        foreach (string id in OptionalIds)
        {
            Drivers.PresentationThemeInfo info = SDLGpuDriver.Describe(c.Find(id)!);
            Assert.Equal((Drivers.PresentationThemeSource.External, id, BaseOf(id), true), (info.Source, info.FolderName, info.BaseThemeId, info.IsValid));
            Assert.Equal(LegacyThemeOracle.ById[id].Description, info.Description);
        }
        // Discovery is deterministic: a second scan gives equal entries in the same order.
        StyledThemeCatalog again = StyledThemeCatalog.Discover(PackagedThemes.Directory);
        Assert.Equal(c.Entries.Select(e => (e.Id, e.Theme)), again.Entries.Select(e => (e.Id, e.Theme)));
    }

    [Fact]
    public void A_configured_style_selects_a_data_theme_by_its_former_id_in_any_case()
    {
        // Parsing stays silent: the id is resolved against the themes directory by the driver.
        Assert.Null(SDLGpuOptions.ParseStyle("windows-31", TextWriter.Null));
        Assert.True(new SDLGpuOptions { StyleId = " Windows-31 " }.StyleNamesExternalTheme);
        Assert.Same(PackagedThemes.Windows31, PackagedThemes.Catalog.Find(" Windows-31 ")!.Theme);
        Assert.Same(PackagedThemes.MacOSDark, PackagedThemes.Catalog.Find("MACOS-DARK")!.Theme);
        // Built-in aliases are unchanged.
        Assert.Same(StyledTheme.Light, PackagedThemes.Catalog.Find("experimental")!.Theme);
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
            Assert.Equal($"Theme: {LegacyThemeOracle.ById[id].Name}.", applied.Message);
            StyledTheme live = manager.ActiveTheme!;
            Assert.Equal(PackagedThemes.InDirectory(id, files.Root), live);
            Assert.True(manager.CanReload);

            StyledThemeResult reloaded = manager.ReloadActive();
            Assert.Equal((true, $"Reloaded: {live.Name} (unchanged)."), (reloaded.Success, reloaded.Message));
            Assert.Same(live, manager.ActiveTheme);            // the live instance is kept (no reprojection)
            Assert.Same(live, target.Applied[^1]);

            StyledThemeResult rescanned = manager.Rescan();
            Assert.Equal((true, "Found 4 external theme(s)."), (rescanned.Success, rescanned.Message));
            Assert.Same(live, manager.ActiveTheme);
        }
        Assert.Equal(1 + 2 * OptionalIds.Length, manager.DiskScans);   // only the explicit commands read the disk
    }

    [Fact]
    public void Editing_an_installed_data_theme_and_reloading_takes_effect_without_new_binaries()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Install("windows-31");
        var manager = new StyledThemeManager(new ThemeTestFiles.Target(), files.Root);
        Assert.True(manager.Apply("windows-31").Success);
        string path = Path.Combine(folder, StyledThemeLoader.FileName);
        string original = File.ReadAllText(path);
        File.WriteAllText(path, original.Replace("\"desktop\": \"#A0A0A4\"", "\"desktop\": \"#008080\""));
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
        files.Install("macos-dark");
        files.Install("macos-light");
        var target = new ThemeTestFiles.Target();
        var manager = new StyledThemeManager(target, files.Root);
        Assert.True(manager.Apply("macos-dark").Success);
        StyledTheme live = manager.ActiveTheme!;
        int swaps = target.Applied.Count;

        files.Uninstall("macos-dark");
        StyledThemeResult rescan = manager.Rescan();
        Assert.Equal((true, "Found 1 external theme(s)."), (rescan.Success, rescan.Message));
        // Last-known-good policy: a rescan never changes the active theme; the list has no stale entry.
        Assert.Equal("macos-dark", manager.ActiveId);
        Assert.Same(live, manager.ActiveTheme);
        Assert.Null(manager.Catalog.Find("macos-dark"));
        Assert.Equal(["classic", "modern-light", "modern-dark", "macos-light"], manager.Catalog.Entries.Select(e => e.Id));

        StyledThemeResult reload = manager.ReloadActive();
        Assert.False(reload.Success);
        Assert.Equal("Reload failed: theme 'macos-dark' is no longer in the themes directory; keeping the last good version.", reload.Message);
        StyledThemeResult apply = manager.Apply("macos-dark");
        Assert.Equal((false, "Theme 'macos-dark' is not available."), (apply.Success, apply.Message));
        Assert.Same(live, manager.ActiveTheme);
        Assert.Equal(swaps, target.Applied.Count);               // nothing was swapped by the failures

        // Re-installing it makes it selectable again.
        files.Install("macos-dark");
        Assert.True(manager.Rescan().Success);
        Assert.True(manager.Apply("macos-dark").Success);
        Assert.Equal(PackagedThemes.MacOSDark, manager.ActiveTheme);
    }

    [Theory]
    [InlineData("windows-31")]
    [InlineData("macos-dark")]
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
    public void The_fixtures_that_extend_windows_31_need_its_folder_and_resolve_transitively()
    {
        using var files = new ThemeTestFiles();
        foreach (string fixture in new[] { "win31-teal-example", "scrollbar-thickness-fixture" }) files.Install(fixture);
        StyledThemeCatalog without = StyledThemeCatalog.Discover(files.Root);
        Assert.All(new[] { "win31-teal-example", "scrollbar-thickness-fixture" }, id =>
            Assert.Contains("base theme 'windows-31' not found", without.Find(id)!.Errors.Single()));

        files.Install("windows-31");
        StyledThemeCatalog with = StyledThemeCatalog.Discover(files.Root);
        StyledTheme teal = with.Find("win31-teal-example")!.Theme!;
        Assert.Equal("windows-31", teal.BaseId);
        Assert.Equal(PackagedThemes.Windows31.Decoration, teal.Decoration);   // bevels, sizing frames, ... inherited
        Assert.Equal(0.9f, teal.Typography.TitleSizeScale);
        Assert.Equal(PackagedThemes.Windows31.Typography with { TitleSizeScale = 0.9f }, teal.Typography);
        Assert.Equal(PackagedThemes.Get("win31-teal-example"), teal);
        // A third level resolves through two data themes.
        files.Theme("teal-plus", ThemeTestFiles.Json("teal-plus", baseTheme: "win31-teal-example", extra: """ "colors": { "link": "#004040" } """));
        StyledTheme plus = StyledThemeCatalog.Discover(files.Root).Find("teal-plus")!.Theme!;
        Assert.Equal((teal.Desktop, PackagedThemes.Windows31.CellPalette, 0x004040FFu), (plus.Desktop, plus.CellPalette, plus.Link));
    }

    // ── Broken packages ──────────────────────────────────────────────────────

    [Fact]
    public void Broken_duplicate_cyclic_and_impostor_packages_are_listed_invalid_and_never_applied()
    {
        using var files = new ThemeTestFiles();
        files.Install("windows-31");
        // A second folder claiming windows-31 (folders are read in ordinal order: "windows-31" < "windows-31-copy").
        files.Theme("windows-31-copy", ThemeTestFiles.Json("windows-31", name: "Impostor"));
        files.Theme("zz-bad-json", "{ \"schemaVersion\": 1, ");
        files.Theme("cycle-a", ThemeTestFiles.Json("cycle-a", baseTheme: "cycle-b"));
        files.Theme("cycle-b", ThemeTestFiles.Json("cycle-b", baseTheme: "cycle-a"));
        files.Theme("fake-modern", ThemeTestFiles.Json("modern-light", name: "Fake"));
        files.Theme("over-missing", ThemeTestFiles.Json("over-missing", baseTheme: "atari-st-gem"));
        Directory.CreateDirectory(Path.Combine(files.Root, "empty-folder"));

        StyledThemeCatalog c = StyledThemeCatalog.Discover(files.Root);
        Assert.Equal(PackagedThemes.Windows31, c.Find("windows-31")!.Theme);    // the first folder wins
        StyledThemeEntry dup = c.Entries.Single(e => e.FolderName == "windows-31-copy");
        Assert.Equal("duplicate id 'windows-31' (already defined in folder 'windows-31')", dup.Errors.Single());
        Assert.Contains("not valid JSON", c.Find("invalid:zz-bad-json")!.Errors.Single());
        Assert.StartsWith("inheritance cycle:", c.Find("cycle-a")!.Errors.Single());
        Assert.Equal("id 'modern-light' is reserved for a built-in theme", c.Find("invalid:fake-modern")!.Errors.Single());
        Assert.Contains("base theme 'atari-st-gem' not found", c.Find("over-missing")!.Errors.Single());
        Assert.Equal("theme.json not found", c.Find("invalid:empty-folder")!.Errors.Single());
        Assert.Same(StyledTheme.Light, c.Find("modern-light")!.Theme);        // a custom file can never replace a built-in

        var target = new ThemeTestFiles.Target();
        var manager = new StyledThemeManager(target, files.Root);
        Assert.True(manager.Apply("windows-31").Success);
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
        StyledCellPalette a = StyledCellPalette.FromRgb(PackagedThemes.Windows31.CellPalette.ArgbSpan.ToArray());
        StyledCellPalette b = PackagedThemes.Windows31.CellPalette;
        Assert.NotSame(a, b);
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, a.With(new Dictionary<int, uint> { [1] = 0x123456 }));
        Assert.Equal(a, a.With(new Dictionary<int, uint> { [1] = a[1] & 0xFFFFFF }));
        Assert.NotEqual(StyledCellPalette.Vga, a);
        // A resolved theme equal in every value is equal as a record, so an unchanged reload keeps the live instance.
        Assert.Equal(PackagedThemes.Windows31 with { CellPalette = a }, PackagedThemes.Windows31);
    }

    private static StyledThemeLoadResult Load(ThemeTestFiles files, string folder, string extra) =>
        StyledThemeLoader.Load(files.Theme(folder, ThemeTestFiles.Json(folder, extra: extra)));

    /// <summary>
    /// The JSON Schema keywords <c>theme.schema.json</c> uses (type, properties, additionalProperties: false, required,
    /// enum, const, pattern, minimum, maximum, minLength, maxLength, items, minItems, maxItems, oneOf). Enough to prove
    /// the shipped files match the editor schema without a schema package.
    /// </summary>
    internal static class SchemaSubset
    {
        public static void Validate(JsonElement schema, JsonElement value, string path, List<string> errors)
        {
            if (schema.TryGetProperty("oneOf", out JsonElement oneOf))
            {
                int matches = 0;
                foreach (JsonElement option in oneOf.EnumerateArray())
                {
                    var sub = new List<string>();
                    Validate(option, value, path, sub);
                    if (sub.Count == 0) matches++;
                }
                if (matches != 1) errors.Add($"{path}: matches {matches} of the oneOf options");
            }
            if (schema.TryGetProperty("type", out JsonElement type))
            {
                string[] types = type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().Select(t => t.GetString()!).ToArray() : [type.GetString()!];
                if (!types.Any(t => IsType(value, t))) { errors.Add($"{path}: expected {string.Join("|", types)}"); return; }
            }
            if (schema.TryGetProperty("const", out JsonElement c) && c.GetRawText() != value.GetRawText()) errors.Add($"{path}: expected {c.GetRawText()}");
            if (schema.TryGetProperty("enum", out JsonElement e) && !e.EnumerateArray().Any(x => x.GetRawText() == value.GetRawText()))
                errors.Add($"{path}: {value.GetRawText()} is not one of the allowed values");
            if (value.ValueKind == JsonValueKind.String)
            {
                string s = value.GetString()!;
                if (schema.TryGetProperty("pattern", out JsonElement p) && !Regex.IsMatch(s, p.GetString()!)) errors.Add($"{path}: '{s}' does not match {p.GetString()}");
                if (schema.TryGetProperty("minLength", out JsonElement min) && s.Length < min.GetInt32()) errors.Add($"{path}: too short");
                if (schema.TryGetProperty("maxLength", out JsonElement max) && s.Length > max.GetInt32()) errors.Add($"{path}: too long");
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
                    foreach (JsonElement item in value.EnumerateArray()) Validate(items, item, $"{path}[{i++}]", errors);
                }
            }
            if (value.ValueKind == JsonValueKind.Object)
            {
                schema.TryGetProperty("properties", out JsonElement props);
                if (schema.TryGetProperty("required", out JsonElement req))
                    foreach (JsonElement r in req.EnumerateArray())
                        if (!value.TryGetProperty(r.GetString()!, out _)) errors.Add($"{path}: '{r.GetString()}' is required");
                foreach (JsonProperty member in value.EnumerateObject())
                {
                    if (props.ValueKind == JsonValueKind.Object && props.TryGetProperty(member.Name, out JsonElement sub))
                        Validate(sub, member.Value, $"{path}.{member.Name}", errors);
                    else if (schema.TryGetProperty("additionalProperties", out JsonElement ap) && ap.ValueKind == JsonValueKind.False)
                        errors.Add($"{path}.{member.Name}: not allowed");
                }
            }
        }

        private static bool IsType(JsonElement v, string t) => t switch
        {
            "object" => v.ValueKind == JsonValueKind.Object,
            "array" => v.ValueKind == JsonValueKind.Array,
            "string" => v.ValueKind == JsonValueKind.String,
            "number" => v.ValueKind == JsonValueKind.Number,
            "integer" => v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out _),
            "boolean" => v.ValueKind is JsonValueKind.True or JsonValueKind.False,
            _ => false,
        };
    }
}
