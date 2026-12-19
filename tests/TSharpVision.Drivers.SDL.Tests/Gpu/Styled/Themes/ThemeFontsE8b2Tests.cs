using System.Security.Cryptography;
using System.Text.Json;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Themes;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8b-2: fonts beside a theme file, the readability of a dark data theme and the document's font import, device-free.
/// TV20-R3d: on the two fixture themes, and on the Atari themes while they are there.
/// Every test that writes works in its own temporary directory.
/// </summary>
public sealed class ThemeFontsE8b2Tests
{
    private const string UiFont = "typography.uiFont";
    private const string Semibold = "typography.uiFontSemibold";

    private static byte[] Font(byte tag = 0) => [0, 1, 0, 0, tag, 0, 0, 0];

    private static string Source(ThemeTestFiles files, string name, byte tag = 0)
    {
        files.WriteFile("downloads", name, Font(tag));
        return Path.Combine(files.Root, "downloads", name);
    }

    private static string FileOf(string folder) => Path.Combine(folder, StyledThemeLoader.FileName);

    private static string Themes(ThemeTestFiles files) => Path.Combine(files.Root, "themes");

    private static StyledThemeDocument Opened(ThemeTestFiles files, string extra = "") =>
        StyledThemeDocument.Open(FileOf(files.Theme(Path.Combine("themes", "brand"), ThemeTestFiles.Json("brand", extra: extra))));

    private static void Use(StyledThemeDocument document, params string[] fonts) =>
        Assert.True(document.SetProperty(UiFont, StyledThemeValue.FromFonts(fonts), out string? error), error);

    private static string Import(StyledThemeDocument document, string source)
    {
        string reference = document.ImportFont(source);
        Use(document, reference);
        return reference;
    }

    private static string[] Names(string folder) =>
        Directory.GetFileSystemEntries(folder).Select(p => Path.GetFileName(p)!).Order(StringComparer.Ordinal).ToArray();

    private static StyledTheme Resolved(string directory, string id)
    {
        StyledThemeEntry entry = StyledThemeCatalog.Discover(directory).Find(id)!;
        Assert.True(entry.IsValid, string.Join("; ", entry.Errors));
        return entry.Theme!;
    }

    // ── The bundled fonts and the theme ──────────────────────────────────────

    [Theory]
    [InlineData(PackagedThemes.LinedId, PackagedThemes.LinedFont, "3b8d52777c09f789b79ea30906d6be0e1ca123cf758a96b01a5beed07d408893")]
    [AtariInlineData("atari-st-gem", "SF Atarian System.ttf", "39fa6bba521bb6a164f53c61adf8317bfab59a3f0ebf92eb9fdebc82bea2b27c")]
    [InlineData(PackagedThemes.ComputerId, PackagedThemes.ComputerFont, "b404fcc1ddb8d3f50a26466b7bd60e946e8f89469eff4338efb4a3ee8d002242")]
    [AtariInlineData("atari-8", "atarcc__.ttf", "03bee8949352480cdfd4982456f3b43e8310b9b0e2b9be2b98d990a0b6845c79")]
    public void A_theme_selects_the_font_file_in_its_folder_by_a_relative_reference(string id, string font, string sha256)
    {
        string path = Path.Combine(PackagedThemes.FolderOf(id), font);
        Assert.Equal(sha256, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))));
        using JsonDocument json = JsonDocument.Parse(File.ReadAllBytes(FileOf(PackagedThemes.FolderOf(id))));
        Assert.Equal(font, json.RootElement.GetProperty("typography").GetProperty("uiFont").GetString());

        StyledTypography typography = PackagedThemes.Get(id).Typography;
        Assert.Equal((path, false, StyledTextRendering.Crisp), (typography.RegularPath, typography.CellFont, typography.Rendering));

        // A deployed copy uses its own file.
        using var files = new ThemeTestFiles();
        string copy = files.Install(id);
        Assert.Equal(Path.Combine(copy, font), Resolved(files.Root, id).Typography.RegularPath);
    }

    [Fact]
    public void The_fixture_fonts_are_what_the_generator_writes()
    {
        foreach ((string path, PixelFont font) in new[]
                 {
                     (PackagedThemes.ComputerFontPath, PixelFontFixture.Computer), (PackagedThemes.LinedFontPath, PixelFontFixture.Display),
                     (Path.Combine(PackagedThemes.FixtureDirectory, "..", "Fonts", "fixture-outline.ttf"), PixelFontFixture.Outline),
                 })
        {
            // TSV_WRITE_FIXTURE_FONTS=1 renews the files after a deliberate change of the generator.
            if (Environment.GetEnvironmentVariable("TSV_WRITE_FIXTURE_FONTS") == "1") File.WriteAllBytes(path, font.TtfBytes());
            Assert.Equal(font.TtfBytes(), File.ReadAllBytes(path));
        }
    }

    [Fact]
    public void The_driver_names_no_theme_or_font_of_these_tests()
    {
        string sdl = Path.Combine(StyledThemeEngineTests.RepositoryRoot(), "src", "TSharpVision.Drivers.SDL");
        foreach (string file in Directory.GetFiles(sdl, "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(sdl, file);
            if (relative.StartsWith("obj", StringComparison.Ordinal) || relative.StartsWith("bin", StringComparison.Ordinal)) continue;
            string text = File.ReadAllText(file);
            foreach (string name in new[] { "atari-8", "atarcc", "Atarian", PackagedThemes.ComputerId, PackagedThemes.LinedId, "Fixture Display" })
                Assert.False(text.Contains(name, StringComparison.OrdinalIgnoreCase), $"{relative} names {name}");
        }
    }

    [Fact]
    public void The_computer_fixture_is_a_valid_dark_square_theme()
    {
        StyledTheme t = PackagedThemes.Computer;
        Assert.Empty(StyledThemeCatalog.Discover(PackagedThemes.FixtureDirectory).Find(PackagedThemes.ComputerId)!.Warnings);
        Assert.Equal(("Computer fixture", "modern-dark", true), (t.Name, t.BaseId, t.IsDark));
        Assert.Equal((StyledCornerStyle.Square, StyledShadowStyle.None, StyledButtonStyle.Outline, StyledBarHighlightStyle.Inverse),
            (t.Decoration.Corners, t.Decoration.Shadows, t.Decoration.Buttons, t.Decoration.BarHighlight));
        Assert.NotEqual(StyledWindowButtonStyle.Traffic, t.Decoration.WindowButtons);
    }

    [AtariFact]
    public void Atari_8_is_a_valid_square_navy_theme()
    {
        StyledThemeEntry entry = StyledThemeCatalog.Discover(AtariAssets.Directory!).Find("atari-8")!;
        Assert.True(entry.IsValid, string.Join("; ", entry.Errors));
        Assert.Empty(entry.Warnings);
        StyledTheme t = entry.Theme!;
        Assert.Equal(("Atari 8-bit", "modern-dark", true, "atari-8"), (t.Name, t.BaseId, t.IsDark, entry.FolderName));
        Assert.Equal((StyledCornerStyle.Square, StyledShadowStyle.None, StyledButtonStyle.Outline, StyledBarHighlightStyle.Inverse),
            (t.Decoration.Corners, t.Decoration.Shadows, t.Decoration.Buttons, t.Decoration.BarHighlight));
        Assert.NotEqual(StyledWindowButtonStyle.Traffic, t.Decoration.WindowButtons);
    }

    [Theory]
    [InlineData("fixture-computer")]
    [AtariInlineData("atari-8")]
    public void Dark_theme_text_reads_at_4_5_on_the_surfaces_it_is_drawn_on(string id)
    {
        StyledTheme t = PackagedThemes.Get(id);
        (string Name, uint Ink, uint[] Surfaces)[] pairs =
        [
            ("text", t.Text, [t.Panel, t.Menu]),
            ("textSecondary", t.TextSecondary, [t.Panel, t.Menu, t.List]),
            ("titleText", t.TitleText, [t.TitleActive]),
            ("titleTextInactive", t.TitleTextInactive, [t.TitleInactive]),
            ("onAccent", t.OnAccent, [t.Accent, t.AccentHover, t.AccentPressed]),
            ("hotkeyOnAccent", t.HotkeyOnAccent, [t.Accent, t.AccentHover, t.AccentPressed]),
            ("hotkey", t.Hotkey, [t.Panel, t.Menu, t.Button, t.ButtonHover, t.CheckHover]),
            ("barText", t.BarText, [t.MenuBar, t.StatusBar, t.BarHover, t.BarOpen]),
            ("barHotkey", t.BarHotkey, [t.MenuBar, t.StatusBar, t.BarHover, t.BarOpen]),
            ("fieldText", t.FieldText, [t.Field]),
            ("selectionText", t.SelectionText, [t.Selection]),
            ("buttonText", t.ButtonText, [t.Button, t.ButtonHover, t.ButtonPressed]),
            ("listText", t.ListText, [t.List, t.ListHover]),
            ("listSelectedText", t.ListSelectedText, [t.ListSelected]),
            ("link", t.Link, [t.List]),
            ("icon", t.Icon, [t.Button, t.ButtonHover]),
            ("iconOnHover", t.IconOnHover, [t.CloseButtonHover]),
        ];
        foreach ((string name, uint ink, uint[] surfaces) in pairs)
            foreach (uint surface in surfaces)
                Assert.True(StyledThemeCatalog.Contrast(ink, surface) >= 4.5,
                    $"{name} on {surface:X8}: {StyledThemeCatalog.Contrast(ink, surface):F2}");
        Assert.True(StyledThemeCatalog.Contrast(t.PanelBorder, t.Panel) >= 3, "the outline on the panel");
    }

    // Editor / outline / table / hex, help (0x30 and 0x3E need opposite cyan lightness), classic green and red.
    public static IEnumerable<object[]> CellPairs() =>
        VisualClosureE6bTests.ContentPairs.Concat(new byte[] { 0x1B, 0x1C, 0x20, 0x2E, 0x2F, 0x30, 0x3E, 0x3F, 0x4E, 0x4F, 0x74 })
            .Distinct().Select(a => new object[] { a });

    [AtariTheory]
    [MemberData(nameof(CellPairs))]
    public void Atari_8_cell_pairs_read_at_4_5(byte attribute) => CellPairReads("atari-8", attribute);

    [Theory]
    [MemberData(nameof(CellPairs))]
    public void The_computer_fixtures_cell_pairs_read_at_4_5(byte attribute) => CellPairReads(PackagedThemes.ComputerId, attribute);

    private static void CellPairReads(string id, byte attribute)
    {
        StyledTheme t = PackagedThemes.Get(id);
        uint ink = t.CellPalette[attribute & 15] << 8 | 0xFF, paper = t.CellPalette[attribute >> 4] << 8 | 0xFF;
        Assert.True(StyledThemeCatalog.Contrast(ink, paper) >= 4.5, $"0x{attribute:X2}: {StyledThemeCatalog.Contrast(ink, paper):F2}");
    }

    // ── Import ───────────────────────────────────────────────────────────────

    [Fact]
    public void A_new_theme_holds_an_import_in_memory_until_Save_As()
    {
        using var files = new ThemeTestFiles();
        string source = Source(files, "My Pixel Font.ttf");
        var document = StyledThemeDocument.Create("mine", "Mine", "", "modern-dark", null);

        Assert.Equal("My Pixel Font.ttf", Import(document, source));
        Assert.Empty(document.Errors);
        Assert.Equal(["downloads"], Names(files.Root)); // nothing written

        document.SaveAs(Themes(files), "mine", "Mine");
        string folder = Path.Combine(Themes(files), "mine");
        Assert.Equal(["My Pixel Font.ttf", "theme.json"], Names(folder));
        Assert.Equal(Font(), File.ReadAllBytes(Path.Combine(folder, "My Pixel Font.ttf")));
        Assert.Equal(Font(), File.ReadAllBytes(source));
        Assert.DoesNotContain("downloads", File.ReadAllText(document.FilePath!)); // relative, never the source's path
        Assert.False(document.IsDirty);
        Assert.Equal(Path.Combine(folder, "My Pixel Font.ttf"), Resolved(Themes(files), "mine").Typography.RegularPath);
        Assert.Contains("mine/My Pixel Font.ttf", document.ReadSavedFiles().Keys);
    }

    [Fact]
    public void Save_writes_only_the_referenced_imports()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        string folder = Path.GetDirectoryName(document.FilePath!)!;
        document.ImportFont(Source(files, "unused.otf", 1));
        string used = Import(document, Source(files, "used.ttc", 2));
        Assert.True(document.IsDirty);
        Assert.Equal(["theme.json"], Names(folder));
        Assert.DoesNotContain("brand/used.ttc", document.ReadSavedFiles().Keys); // saved state only

        document.Save();
        Assert.Equal(["theme.json", "used.ttc"], Names(folder));
        Assert.Equal(used, StyledThemeDocument.Open(document.FilePath!).GetProperty(UiFont).Value!.Fonts.Single());
        Assert.Equal(Path.Combine(folder, used), Resolved(Themes(files), "brand").Typography.RegularPath);
    }

    [Fact]
    public void A_name_collision_gets_a_number_and_equal_content_the_same_file()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        files.WriteFile(Path.Combine("themes", "brand"), "face.ttf", Font(1));
        files.WriteFile(Path.Combine("themes", "brand", "fonts"), "inner.ttf", Font(9));

        Assert.Equal("face.ttf", document.ImportFont(Source(files, "FACE.TTF", 1)));          // the same file, its own spelling
        string second = document.ImportFont(Source(files, "face.ttf", 2));
        Assert.Equal("face-2.ttf", second);
        Use(document, second);
        Assert.Equal("face-2.ttf", document.ImportFont(Source(files, "face.ttf", 2)));        // staged already
        Assert.Equal("face-3.ttf", document.ImportFont(Source(files, "face.ttf", 3)), ignoreCase: true);
        Assert.Equal("fonts/inner.ttf",
            document.ImportFont(Path.Combine(Themes(files), "brand", "fonts", "inner.ttf")));   // already inside the theme

        document.Save();
        Assert.Equal(["face-2.ttf", "face.ttf", "fonts", "theme.json"], Names(Path.Combine(Themes(files), "brand")));
        Assert.Equal(Font(1), File.ReadAllBytes(Path.Combine(Themes(files), "brand", "face.ttf"))); // never overwritten
    }

    [Theory]
    [InlineData("Brand Regular.ttf", "Brand Regular.ttf")]
    [InlineData("Písmo č. 1.OTF", "Písmo č. 1.otf")]
    [InlineData("system:arial.ttf", "system-arial.ttf")]
    [InlineData("a|b?.ttc", "a-b-.ttc")]
    [InlineData(".hidden.ttf", "hidden.ttf")]
    [InlineData("..ttf", "font.ttf")]
    [InlineData("CON.ttf", "font.ttf")]
    public void A_file_name_is_kept_when_safe(string name, string expected)
    {
        (string stem, string extension) = ThemeFiles.SafeFontName(name);
        Assert.Equal(expected, stem + extension);
        Assert.True(StyledThemePaths.IsFontExtension(expected));
    }

    [Fact]
    public void A_long_file_name_still_fits_a_reference()
    {
        (string stem, string extension) = ThemeFiles.SafeFontName(new string('x', 240) + ".ttf");
        Assert.InRange(stem.Length + extension.Length, 5, 100);
    }

    [Fact]
    public void What_the_runtime_would_refuse_is_not_imported()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        files.WriteFile("downloads", "text.ttf", "hello, font"u8.ToArray());
        files.WriteFile("downloads", "empty.ttf", []);
        files.WriteFile("downloads", "font.woff", Font());
        string large = Path.Combine(files.Root, "downloads", "large.ttf");
        using (var stream = File.Create(large))
        {
            stream.Write(Font());
            stream.SetLength(StyledThemeLoader.MaxFontBytes + 1);
        }

        Refused("text.ttf", "not a TrueType");
        Refused("empty.ttf", "not a TrueType");
        Refused("font.woff", "not a .ttf");
        Refused("large.ttf", "larger than 32 MiB");
        Refused("missing.ttf", "does not exist");

        string target = Source(files, "target.ttf"), link = Path.Combine(files.Root, "downloads", "link.ttf");
        try
        {
            File.CreateSymbolicLink(link, target);
            Refused("link.ttf", "symbolic link");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // Windows without the privilege

        // A reference can still not be typed past the path rules.
        Assert.False(document.SetProperty(UiFont, StyledThemeValue.FromFonts(["../../downloads/target.ttf"]), out _));
        Assert.False(document.SetProperty(UiFont, StyledThemeValue.FromFonts([target]), out _));
        Assert.False(document.IsDirty);

        void Refused(string name, string reason) => Assert.Contains(reason,
            Assert.Throws<StyledThemeDocumentException>(() => document.ImportFont(Path.Combine(files.Root, "downloads", name))).Message);
    }

    [Fact]
    public void Cancel_and_revert_leave_nothing()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        byte[] json = File.ReadAllBytes(document.FilePath!);

        string cancelled = document.ImportFont(Source(files, "a.ttf", 1));
        Assert.False(document.IsDirty);
        document.DiscardUnusedImports();
        Assert.False(document.SetProperty(UiFont, StyledThemeValue.FromFonts([cancelled]), out _)); // forgotten
        Assert.Equal("a.ttf", Import(document, Source(files, "a.ttf", 2)));                        // and the name is free

        document.Revert();
        Assert.False(document.IsDirty);
        document.Save();
        Assert.Equal(["theme.json"], Names(Path.GetDirectoryName(document.FilePath!)!));
        Assert.Equal(json, File.ReadAllBytes(document.FilePath!));
    }

    [Fact]
    public void A_failed_save_takes_the_copy_back_and_a_retry_works()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        string file = document.FilePath!, folder = Path.GetDirectoryName(file)!;
        byte[] json = File.ReadAllBytes(file);
        Import(document, Source(files, "new.ttf"));

        File.SetAttributes(file, FileAttributes.ReadOnly);
        try
        {
            Assert.Throws<StyledThemeDocumentException>(document.Save);
            Assert.Equal(["theme.json"], Names(folder));
            Assert.Equal(json, File.ReadAllBytes(file));
            Assert.True(document.IsDirty);
        }
        finally { File.SetAttributes(file, FileAttributes.Normal); }
        document.Save();
        Assert.Equal(["new.ttf", "theme.json"], Names(folder));
    }

    [Fact]
    public void A_file_that_appeared_under_the_imports_name_is_never_overwritten()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        byte[] json = File.ReadAllBytes(document.FilePath!);
        Import(document, Source(files, "race.ttf", 1));
        files.WriteFile(Path.Combine("themes", "brand"), "race.ttf", Font(2));

        Assert.Contains("never overwritten", Assert.Throws<StyledThemeDocumentException>(document.Save).Message);
        Assert.Equal(Font(2), File.ReadAllBytes(Path.Combine(Themes(files), "brand", "race.ttf")));
        Assert.Equal(json, File.ReadAllBytes(document.FilePath!));
    }

    [Fact]
    public void Importing_again_restores_a_deleted_font_under_the_same_reference()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Folder(Path.Combine("themes", "brand"));
        File.WriteAllBytes(Path.Combine(folder, "face.ttf"), Font());
        StyledThemeDocument document = Opened(files, """ "typography": { "uiFont": "face.ttf" } """);
        File.Delete(Path.Combine(folder, "face.ttf"));

        Assert.Equal("face.ttf", Import(document, Source(files, "face.ttf", 5)));
        Assert.True(document.IsDirty);
        document.Save();
        Assert.Equal(Font(5), File.ReadAllBytes(Path.Combine(folder, "face.ttf")));
    }

    [Theory]
    [InlineData("fixture-computer", "fixture-lined")]
    [AtariInlineData("atari-8", "atari-st-gem")]
    public void Save_As_copies_existing_and_imported_fonts_and_leaves_the_source_theme_alone(string computer, string lined)
    {
        using var files = new ThemeTestFiles();
        string source = files.Install(lined);
        byte[] json = File.ReadAllBytes(FileOf(source));
        var document = StyledThemeDocument.Open(FileOf(source));
        string imported = document.ImportFont(PackagedThemes.FontPathOf(computer));
        Use(document, imported, PackagedThemes.FontOf(lined));

        document.SaveAs(Themes(files), "my-lined", "My lined");
        string saved = Path.Combine(Themes(files), "my-lined");
        Assert.Equal([PackagedThemes.FontOf(lined), PackagedThemes.FontOf(computer), "theme.json"], Names(saved));
        Assert.Equal(Path.Combine(saved, PackagedThemes.FontOf(computer)), Resolved(Themes(files), "my-lined").Typography.RegularPath);
        Assert.Equal([PackagedThemes.FontOf(lined), "theme.json"], Names(source));
        Assert.Equal(json, File.ReadAllBytes(FileOf(source)));
    }

    [Fact]
    public void A_refused_Save_As_writes_nothing_and_keeps_the_import()
    {
        using var files = new ThemeTestFiles();
        var document = StyledThemeDocument.Create("mine", "Mine", "", "modern-light", null);
        Import(document, Source(files, "kept.ttf"));
        string taken = files.Folder(Path.Combine("themes", "mine"));

        Assert.Throws<StyledThemeDocumentException>(() => document.SaveAs(Themes(files), "mine", "Mine"));
        Assert.Empty(Names(taken));
        Assert.Equal(["mine"], Names(Themes(files)));

        document.SaveAs(Themes(files), "mine-2", "Mine");
        Assert.Equal(["kept.ttf", "theme.json"], Names(Path.Combine(Themes(files), "mine-2")));
    }

    [Theory]
    [InlineData("fixture-lined")]
    [AtariInlineData("atari-st-gem")]
    [InlineData("fixture-computer")]
    [AtariInlineData("atari-8")]
    public void A_child_inherits_the_bundled_font_and_Save_As_copies_the_parent_with_it(string parent)
    {
        using var files = new ThemeTestFiles();
        var document = StyledThemeDocument.Create("child", "Child", "", parent, Path.GetDirectoryName(PackagedThemes.FolderOf(parent)));
        Assert.False(document.GetProperty(UiFont).IsOverridden);
        Assert.EndsWith(".ttf", document.GetProperty(UiFont).Value!.Fonts.Single(), StringComparison.Ordinal);

        document.SaveAs(Themes(files), "child", "Child", copyMissingBaseThemes: true);
        Assert.Equal(PackagedThemes.InDirectory(parent, Themes(files)).Typography, Resolved(Themes(files), "child").Typography);
    }

    [Fact]
    public void An_imported_semibold_keeps_the_own_ui_font_rule()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        string regular = Import(document, Source(files, "regular.ttf", 1));
        string bold = document.ImportFont(Source(files, "bold.ttf", 2));
        Assert.True(document.SetProperty(Semibold, StyledThemeValue.FromFonts([bold]), out string? error), error);
        Assert.Empty(document.Errors);

        document.ResetProperty(UiFont);
        Assert.Contains("needs typography.uiFont", string.Join(";", document.Errors));
        Assert.Throws<StyledThemeDocumentException>(document.Save);
        Assert.Equal(["theme.json"], Names(Path.Combine(Themes(files), "brand")));

        Use(document, regular);
        document.Save();
        StyledTypography saved = Resolved(Themes(files), "brand").Typography;
        Assert.Equal(("regular.ttf", "bold.ttf"), (Path.GetFileName(saved.RegularPath), Path.GetFileName(saved.SemiboldPath)));
    }
}
