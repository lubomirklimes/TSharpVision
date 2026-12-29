using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using TSharpVision.Drivers.SDL.Tests.Unicode;
using TSharpVision.Drivers.SDL.Themes;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>TV20e-8d-3 without a GPU: the format, the document and the glyph rules of <c>typography.cellFont</c>.</summary>
[Collection("SDL initialization")]
public sealed class CellFontE8d3Tests
{
    private const string Key = "typography.cellFont";

    private static string Computer => PackagedThemes.ComputerFontPath;
    private static string Display => PackagedThemes.LinedFontPath;
    private static string Eight => Path.Combine(AtariAssets.Directory!, "atari-8", "atarcc__.ttf");
    private static string Gem => Path.Combine(AtariAssets.Directory!, "atari-st-gem", "SF Atarian System.ttf");

    // The faces of the fixture themes; the Atari themes' as well while they are there.
    private static IEnumerable<string> Bundled =>
        [Computer, Display, .. AtariAssets.Among("atari-8", "atari-st-gem").Select(id => PackagedThemes.Get(id).CellFace!.Path)];

    private static string Typo(string value) => $$""" "typography": { "cellFont": {{value}} } """;

    private static StyledThemeLoadResult Load(ThemeTestFiles files, string value) =>
        StyledThemeLoader.Load(files.Theme("brand", ThemeTestFiles.Json("brand", extra: Typo(value))));

    // ── Format and inheritance ───────────────────────────────────────────────

    [Fact]
    public void Neither_a_built_in_nor_a_theme_without_the_key_has_a_cell_font()
    {
        Assert.Null(StyledTheme.Light.CellFace);
        Assert.Null(StyledTheme.Dark.CellFace);
        Assert.DoesNotContain(PackagedThemes.Catalog.Entries, e => e.Theme?.CellFace != null);
        Assert.Equal(Computer, PackagedThemes.Computer.CellFace!.Path);
        Assert.Equal(Display, PackagedThemes.Lined.CellFace!.Path);
    }

    [AtariFact]
    public void The_Atari_themes_have_their_own_cell_fonts()
    {
        Assert.Equal(Eight, PackagedThemes.Get("atari-8").CellFace!.Path);
        Assert.Equal(Gem, PackagedThemes.Get("atari-st-gem").CellFace!.Path);
    }

    [Theory]
    [InlineData("fixture-computer", "fixture-lined")]
    [AtariInlineData("atari-8", "atari-st-gem")]
    public void A_childs_reference_is_its_own_folders_and_an_inherited_one_the_parents(string computer, string lined)
    {
        using var files = new ThemeTestFiles();
        files.Theme("parent", ThemeTestFiles.Json("parent", extra: Typo("\"face.ttf\"")));
        files.WriteFile("parent", "face.ttf", File.ReadAllBytes(PackagedThemes.FontPathOf(computer)));
        files.Theme("heir", ThemeTestFiles.Json("heir", "parent"));
        files.Theme("own", ThemeTestFiles.Json("own", "parent", Typo("\"face.ttf\"")));
        files.WriteFile("own", "face.ttf", File.ReadAllBytes(PackagedThemes.FontPathOf(lined)));
        files.Theme("off", ThemeTestFiles.Json("off", "parent", Typo("\"cell\"")));
        files.Theme("off-heir", ThemeTestFiles.Json("off-heir", "off"));
        files.Theme("ui", ThemeTestFiles.Json("ui", "parent", """ "typography": { "uiFont": "cell" } """));

        StyledThemeCatalog catalog = StyledThemeCatalog.Discover(files.Root);
        StyledTheme Theme(string id) => catalog.Find(id)!.Theme!;
        string parents = Path.Combine(files.Root, "parent", "face.ttf");
        Assert.Equal(parents, Theme("heir").CellFace!.Path);
        Assert.Equal(Path.Combine(files.Root, "own", "face.ttf"), Theme("own").CellFace!.Path);
        Assert.Null(Theme("off").CellFace);
        Assert.Null(Theme("off-heir").CellFace);

        // The two fonts are independent.
        Assert.Equal(parents, Theme("ui").CellFace!.Path);
        Assert.True(Theme("ui").Typography.CellFont);
        Assert.Equal(StyledTheme.Light.Typography, Theme("parent").Typography);
    }

    [Theory]
    [InlineData("\"missing.ttf\"", "typography.cellFont: 'missing.ttf' not found in the theme folder")]
    [InlineData("\"../face.ttf\"", "typography.cellFont: the path may not contain")]
    [InlineData("\"C:/face.ttf\"", "typography.cellFont: absolute paths are not allowed")]
    [InlineData("\"face.woff\"", "typography.cellFont: expected a .ttf, .otf, .ttc or .tvf file")]
    [InlineData("[]", "typography.cellFont: a font list has 1 to 8 entries")]
    [InlineData("[\"cell\"]", "typography.cellFont: \"cell\" cannot be part of a font list")]
    [InlineData("3", "typography.cellFont must be a string or a list of strings")]
    public void A_bad_reference_is_an_error(string value, string error)
    {
        using var files = new ThemeTestFiles();
        StyledThemeLoadResult result = Load(files, value);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.StartsWith(error, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("signature")]
    [InlineData("truncated")]
    [InlineData("no tables")]
    [InlineData("collection")]
    public void A_damaged_file_is_an_error_not_a_silent_replacement(string damage)
    {
        using var files = new ThemeTestFiles();
        byte[] font = File.ReadAllBytes(Computer);
        byte[] bytes = damage switch
        {
            "signature" => ThemeTestFiles.FakeFont(),
            "truncated" => font[..(font.Length / 2)],
            "no tables" => [0, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, .. "name"u8, 0, 0, 0, 0, 0, 0, 0, 28, 0, 0, 0, 0],
            _ => [.. "ttcf"u8, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0xFF, 0xFF],
        };
        files.WriteFile("brand", "face.ttf", bytes);
        Assert.Contains("damaged", Assert.Single(Load(files, "\"face.ttf\"").Errors));
    }

    [Fact]
    public void An_absent_system_font_is_a_warning_that_names_the_built_in_cell_font()
    {
        using var files = new ThemeTestFiles();
        StyledThemeLoadResult result = Load(files, "\"system:tsv-no-such-e8d3.ttf\"");
        Assert.True(result.IsValid);
        Assert.EndsWith("the built-in cell font is used", Assert.Single(result.Definition!.Warnings));
        Assert.Null(result.Definition.Typography!.CellFace);
        Assert.True(result.Definition.Typography.SetsCellFace);
    }

    [Theory]
    [InlineData("fixture-computer")]
    [AtariInlineData("atari-8")]
    public void A_list_takes_its_first_usable_entry(string computer)
    {
        using var files = new ThemeTestFiles();
        files.WriteFile("brand", "face.ttf", File.ReadAllBytes(PackagedThemes.FontPathOf(computer)));
        StyledThemeLoadResult result = Load(files, """["system:tsv-no-such-e8d3.ttf", "face.ttf"]""");
        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        Assert.Equal(Path.Combine(files.Root, "brand", "face.ttf"), result.Definition!.Typography!.CellFace!.Path);
    }

    [Theory]
    [InlineData("fixture-computer", "fixture-lined")]
    [AtariInlineData("atari-8", "atari-st-gem")]
    public void A_replaced_file_is_another_face(string computer, string lined)
    {
        using var files = new ThemeTestFiles();
        files.WriteFile("brand", "face.ttf", File.ReadAllBytes(PackagedThemes.FontPathOf(computer)));
        StyledCellFace first = Load(files, "\"face.ttf\"").Definition!.Typography!.CellFace!;
        Assert.Equal(first, Load(files, "\"face.ttf\"").Definition!.Typography!.CellFace);
        files.WriteFile("brand", "face.ttf", File.ReadAllBytes(PackagedThemes.FontPathOf(lined)));
        Assert.NotEqual(first, Load(files, "\"face.ttf\"").Definition!.Typography!.CellFace);
    }

    // ── Document ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("fixture-computer")]
    [AtariInlineData("atari-8")]
    public void An_import_is_a_snapshot_without_a_write_and_Save_undo_and_redo_follow(string computer)
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("brand", ThemeTestFiles.Json("brand"));
        StyledThemeDocument document = StyledThemeDocument.Open(Path.Combine(folder, "theme.json"));
        string[] before = Directory.GetFileSystemEntries(files.Root, "*", SearchOption.AllDirectories);

        string reference = document.ImportFont(PackagedThemes.FontPathOf(computer));
        Assert.True(document.SetProperty(Key, StyledThemeValue.FromFonts([reference]), out string? error), error);
        StyledThemeSnapshot staged = document.CreateSnapshot();
        Assert.Equal(File.ReadAllBytes(PackagedThemes.FontPathOf(computer)), staged.Fonts[staged.Theme.CellFace!.Path]);
        Assert.Equal(StyledTheme.Light.Typography, staged.Theme.Typography);
        Assert.Equal(before, Directory.GetFileSystemEntries(files.Root, "*", SearchOption.AllDirectories));

        Assert.True(document.CanUndo);
        document.Undo();
        Assert.Null(document.CreateSnapshot().Theme.CellFace);
        document.Redo();
        Assert.Equal(staged.Theme, document.CreateSnapshot().Theme); // equal content, one identity

        document.Save();
        Assert.Equal(File.ReadAllBytes(PackagedThemes.FontPathOf(computer)), File.ReadAllBytes(Path.Combine(folder, reference)));
        Assert.Equal(Path.Combine(folder, reference), StyledThemeCatalog.Discover(files.Root).Find("brand")!.Theme!.CellFace!.Path);
        Assert.Contains($"brand/{reference}", document.ReadSavedFiles().Keys); // Shift+F9's copy
        Assert.Equal(staged.Theme, document.CreateSnapshot().Theme);
    }

    [Theory]
    [InlineData("fixture-computer")]
    [AtariInlineData("atari-8")]
    public void A_cancelled_import_and_Revert_leave_nothing(string computer)
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("brand", ThemeTestFiles.Json("brand"));
        StyledThemeDocument document = StyledThemeDocument.Open(Path.Combine(folder, "theme.json"));

        document.BeginEdit();
        Assert.True(document.SetProperty(Key, StyledThemeValue.FromFonts([document.ImportFont(PackagedThemes.FontPathOf(computer))]), out _));
        document.CancelEdit();
        document.DiscardUnusedImports();
        Assert.Empty(document.StagedImports);

        Assert.True(document.SetProperty(Key, StyledThemeValue.FromFonts([document.ImportFont(PackagedThemes.FontPathOf(computer))]), out _));
        document.Revert();
        Assert.Empty(document.StagedImports);
        Assert.Null(document.GetProperty(Key).Value);
        Assert.Equal([Path.Combine(folder, "theme.json")], Directory.GetFiles(folder));
    }

    [Fact]
    public void A_damaged_import_is_refused_and_blocks_nothing_else()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("brand", ThemeTestFiles.Json("brand"));
        files.WriteFile("downloads", "bad.ttf", ThemeTestFiles.FakeFont());
        StyledThemeDocument document = StyledThemeDocument.Open(Path.Combine(folder, "theme.json"));
        string reference = document.ImportFont(Path.Combine(files.Root, "downloads", "bad.ttf"));
        Assert.False(document.SetProperty(Key, StyledThemeValue.FromFonts([reference]), out string? error));
        Assert.Contains("damaged", error);
        Assert.Empty(document.Errors);
    }

    [Theory]
    [InlineData("fixture-computer")]
    [AtariInlineData("atari-8")]
    public void A_parent_relative_face_is_shown_as_inherited_and_SaveAs_takes_it_along(string computer)
    {
        using var files = new ThemeTestFiles();
        files.Install(computer);
        string folder = files.Theme("child", ThemeTestFiles.Json("child", computer));
        StyledThemeDocument document = StyledThemeDocument.Open(Path.Combine(folder, "theme.json"));
        StyledThemeProperty property = document.GetProperty(Key);
        Assert.False(property.IsOverridden);
        Assert.Equal([PackagedThemes.FontOf(computer)], property.Value!.Fonts);
        StyledThemeSnapshot snapshot = document.CreateSnapshot();
        Assert.Equal(File.ReadAllBytes(PackagedThemes.FontPathOf(computer)), snapshot.Fonts[snapshot.Theme.CellFace!.Path]);

        string target = files.Folder("elsewhere");
        document.SaveAs(target, "copy", "Copy", copyMissingBaseThemes: true);
        Assert.Equal(Path.Combine(target, computer, PackagedThemes.FontOf(computer)),
            StyledThemeCatalog.Discover(target).Find("copy")!.Theme!.CellFace!.Path);
    }

    [Theory]
    [InlineData("fixture-lined")]
    [AtariInlineData("atari-st-gem")]
    public void SaveAs_writes_an_import_that_was_never_saved(string lined)
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = StyledThemeDocument.Create("fresh", "Fresh", "", "modern-light", null);
        string reference = document.ImportFont(PackagedThemes.FontPathOf(lined));
        Assert.True(document.SetProperty(Key, StyledThemeValue.FromFonts([reference]), out string? error), error);
        Assert.Null(document.FilePath);

        document.SaveAs(files.Root, "fresh", "Fresh");
        string written = Path.Combine(files.Root, "fresh", reference);
        Assert.Equal(File.ReadAllBytes(PackagedThemes.FontPathOf(lined)), File.ReadAllBytes(written));
        Assert.Equal(written, StyledThemeCatalog.Discover(files.Root).Find("fresh")!.Theme!.CellFace!.Path);
        Assert.Empty(document.StagedImports);
    }

    [Theory]
    [InlineData("fixture-computer")]
    [AtariInlineData("atari-8")]
    public void Switching_an_inherited_face_off_round_trips(string computer)
    {
        using var files = new ThemeTestFiles();
        files.Install(computer);
        string folder = files.Theme("child", ThemeTestFiles.Json("child", computer));
        StyledThemeDocument document = StyledThemeDocument.Open(Path.Combine(folder, "theme.json"));
        Assert.True(document.SetProperty(Key, StyledThemeValue.FromFonts(["cell"]), out string? error), error);
        document.Save();
        Assert.Null(StyledThemeCatalog.Discover(files.Root).Find("child")!.Theme!.CellFace);

        document.ResetProperty(Key);
        document.Save();
        Assert.NotNull(StyledThemeCatalog.Discover(files.Root).Find("child")!.Theme!.CellFace);
    }

    // ── Glyphs ───────────────────────────────────────────────────────────────

    private sealed class Faces : IDisposable
    {
        public readonly SDLGpuRenderer BuiltIn;

        public Faces(int pointSize)
        {
            BuiltIn = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions(), null, pointSize);
            BuiltIn.LoadFontForTesting();
        }

        public SdlThemeCellGlyphs Open(byte[] bytes, StyledTextRendering rendering = StyledTextRendering.Crisp) =>
            new(bytes, BuiltIn, BuiltIn.GlyphsForTesting!, rendering);

        public static byte[]? Mask(IGpuGlyphSource source, char ch) =>
            source.GetAlpha(source.CreateKey(ch, GlyphPhase.Zero));

        public void Dispose() => BuiltIn.Dispose();
    }

    private static IEnumerable<char> Ascii() => Enumerable.Range('!', '~' - '!' + 1).Select(c => (char)c);

    [SystemFontsFact]
    public void A_computer_font_supplies_ASCII_but_its_pictures()
    {
        using var faces = new Faces(20);
        using SdlThemeCellGlyphs face = faces.Open(File.ReadAllBytes(Computer));
        Assert.True(face.IsFixedPitch);
        Assert.False(face.IsStandard);
        Assert.Equal("^`{}~", string.Concat(Ascii().Where(c => !face.Supplies(c)).Order()));
    }

    [SystemFontsFact]
    public void A_display_font_supplies_letters_alone()
    {
        using var faces = new Faces(20);
        using SdlThemeCellGlyphs face = faces.Open(File.ReadAllBytes(Display));
        Assert.False(face.IsFixedPitch);
        Assert.False(face.IsStandard);
        Assert.All(Ascii(), c => Assert.Equal(char.IsAsciiLetter(c), face.Supplies(c)));
    }

    [AtariSystemFontsFact]
    public void Atarcc_supplies_ASCII_but_its_pictures()
    {
        using var faces = new Faces(20);
        using SdlThemeCellGlyphs face = faces.Open(File.ReadAllBytes(Eight));
        Assert.True(face.IsFixedPitch);
        Assert.False(face.IsStandard);
        Assert.Equal("^`{}~", string.Concat(Ascii().Where(c => !face.Supplies(c)).Order()));
    }

    [AtariSystemFontsFact]
    public void SF_Atarian_supplies_letters_alone()
    {
        using var faces = new Faces(20);
        using SdlThemeCellGlyphs face = faces.Open(File.ReadAllBytes(Gem));
        Assert.False(face.IsFixedPitch);
        Assert.False(face.IsStandard);
        Assert.All(Ascii(), c => Assert.Equal(char.IsAsciiLetter(c), face.Supplies(c)));
    }

    [SystemFontsFact]
    public void What_a_face_does_not_supply_is_the_built_in_fonts_bytes()
    {
        const string others = "ÁČĎÉĚÍŇÓŘŠŤÚŮÝŽáčďéěíňóřšťúůýž\u00A0…–“”•Ω≈─│┌┐└┘├┤┬┴┼═║╔╗╚╝░▒▓█▀▄▌▐■►◄▲▼↑↓√\uE123\u0E01";
        using var faces = new Faces(20);
        foreach (string file in Bundled)
        {
            using SdlThemeCellGlyphs face = faces.Open(File.ReadAllBytes(file));
            foreach (char ch in others.Concat(Ascii().Where(c => !face.Supplies(c))))
            {
                Assert.False(face.Supplies(ch), $"U+{(int)ch:X4}");
                Assert.Equal(Faces.Mask(faces.BuiltIn, ch), Faces.Mask(face, ch));
            }
        }
    }

    public static TheoryData<int, bool> Sizes()
    {
        var data = new TheoryData<int, bool>();
        foreach (int size in new[] { 8, 12, 16, 20, 28, 40 })
        {
            data.Add(size, true);
            data.Add(size, false);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public void Every_glyph_stays_in_its_cell_and_no_two_look_the_same(int pointSize, bool crisp)
    {
        if (SdlFontLocator.ProbeFontPath() == null) return;
        using var faces = new Faces(pointSize);
        (int width, int height) = (faces.BuiltIn.CellWidth, faces.BuiltIn.CellHeight);
        foreach (string file in Bundled)
        {
            using SdlThemeCellGlyphs face =
                faces.Open(File.ReadAllBytes(file), crisp ? StyledTextRendering.Crisp : StyledTextRendering.Smooth);
            var seen = new Dictionary<string, char>();
            foreach (char ch in Ascii().Where(face.Supplies))
            {
                byte[] mask = Faces.Mask(face, ch)!;
                Assert.Equal(width * height, mask.Length);
                Assert.Contains(mask, a => a != 0);
                if (crisp) Assert.DoesNotContain(mask, a => a is not (0 or 255));
                Assert.True(seen.TryAdd(Convert.ToBase64String(mask), ch), $"{Path.GetFileName(file)} {pointSize}: '{ch}'");
            }
            Assert.Equal((width, height), (faces.BuiltIn.CellWidth, faces.BuiltIn.CellHeight));
            Assert.True(seen.Count >= 26, $"{Path.GetFileName(file)} {pointSize}: {seen.Count} glyphs");
            bool[] digits = "0123456789".Select(face.Supplies).ToArray();
            Assert.Single(digits.Distinct()); // all or none
        }
    }

    [SystemFontsFact]
    public void A_standard_face_supplies_its_signs_and_Czech_and_never_box_drawing()
    {
        using var faces = new Faces(20);
        using SdlThemeCellGlyphs face = faces.Open(File.ReadAllBytes(SdlFontLocator.ProbeFontPath()!));
        Assert.True(face.IsStandard);
        Assert.All("#*@^`{}~ÁČŽščů", c => Assert.True(face.Supplies(c), $"U+{(int)c:X4}"));
        // Graphics stay built-in by default; ► is an ordinary character since TV20-R1e.1 (supplied where the face has it).
        Assert.All("─│╬█", c => Assert.False(face.Supplies(c)));
    }

    [Theory]
    [InlineData("fixture-computer")]
    [AtariInlineData("atari-8")]
    public void A_glyph_that_is_resident_allocates_nothing(string computer)
    {
        if (SdlFontLocator.ProbeFontPath() == null) return;
        using var faces = new Faces(20);
        using SdlThemeCellGlyphs face = faces.Open(File.ReadAllBytes(PackagedThemes.FontPathOf(computer)));
        char[] used = [.. Ascii()];
        foreach (char ch in used) Faces.Mask(face, ch);
        Assert.Equal(0, AllocationMeter.Measure(() =>
        {
            for (int round = 0; round < 100; round++)
                foreach (char ch in used) Faces.Mask(face, ch);
        }));
    }

    [SystemFontsFact]
    public void Bytes_that_are_no_font_are_refused()
    {
        using var faces = new Faces(20);
        Assert.Throws<InvalidOperationException>(() => faces.Open(ThemeTestFiles.FakeFont()));
        Assert.Throws<InvalidOperationException>(() => faces.Open([]));
    }
}
