using System.Text.RegularExpressions;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Themes;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R2b (R2A-N01, R1C-F13): the static typography rules by their ids (TypographyWarningRules.csv), their severity,
/// the property they are reported on, inheritance (declaredBy, note instead of warning) and silence on ordinary themes.
/// The catalog/document agreement of the same findings is SchemaAgreementR2bTests'.
/// </summary>
public sealed class TypographyDiagnosticsR2bTests
{
    // Severity as a bool (true = note): the enum is internal and xunit theories are public.
    private const bool W = false, N = true;

    public static TheoryData<string, string, bool, string> Rules => new()
    {
        { "\"uiFont\": \"pixel.ttf\", \"pixelScaling\": \"uniform\", \"pixelGridWidth\": 8", "TW02", W, "pixelGridWidth" },
        { "\"cellFont\": \"pixel.ttf\", \"pixelGridHeight\": 16", "TW02", W, "pixelGridHeight" },
        { "\"cellFont\": \"cell.tvf\", \"pixelScaling\": \"uniform\", \"pixelGridWidth\": 8, \"pixelGridHeight\": 16", "TW01", W, "pixelGridWidth" },
        { "\"uiFont\": \"pixel.ttf\", \"pixelGridWidth\": 8, \"pixelGridHeight\": 16", "TW04", W, "pixelGridWidth" },
        { "\"uiFont\": \"ui.ttf\", \"pixelScaling\": \"uniform\"", "TW03", W, "pixelScaling" },
        { "\"uiFont\": \"ui.ttf\", \"cellFont\": \"cell.tvf\", \"pixelScaling\": \"independent\"", "TW03", N, "pixelScaling" },
        { "\"cellGrid\": \"font\"", "TW05", W, "cellGrid" },
        { "\"cellFont\": \"pixel.ttf\", \"cellGrid\": \"font\"", "TW06", W, "cellGrid" },
        { "\"graphicGlyphs\": \"fontOnly\"", "TW07", W, "graphicGlyphs" },
        { "\"uiFont\": \"ui.ttf\", \"boldSynthesis\": \"none\"", "TW08", N, "boldSynthesis" },
        { "\"uiFont\": \"cell\", \"boldSynthesis\": \"none\"", "TW08", N, "boldSynthesis" },
        { "\"uiFont\": \"cell.tvf\", \"boldSynthesis\": \"none\"", "TW09", N, "boldSynthesis" },
        { "\"cellFont\": \"pixel.ttf\", \"graphicGlyphs\": \"fontOnly\"", "TW10", N, "graphicGlyphs" },
    };

    [Theory]
    [MemberData(nameof(Rules))]
    public void Each_rule_fires_once_with_its_severity_and_property(string typography, string rule, bool note, string property)
    {
        using var files = new ThemeTestFiles();
        StyledTheme theme = Resolve(files, typography);

        StyledTypographyDiagnostic d = Assert.Single(Check(theme, typography));

        Assert.Equal(rule, d.Rule);
        Assert.Equal(note ? StyledDiagnosticSeverity.Note : StyledDiagnosticSeverity.Warning, d.Severity);
        Assert.Equal("typography." + property, d.Property);
        Assert.Equal("t", d.DeclaredBy);
        Assert.False(d.Inherited);
        Assert.DoesNotContain("(from ", d.Message);
        Assert.StartsWith("typography." + property + ": ", d.Message);
        Assert.Contains("fix: ", d.Message);
        Assert.Equal(note, StyledTypographyDiagnostics.Text(d).StartsWith(StyledTypographyDiagnostics.NotePrefix, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"uiFont\": \"ui.ttf\", \"uiFontSemibold\": \"bold.ttf\"")]
    [InlineData("\"uiFont\": \"pixel.ttf\", \"pixelScaling\": \"uniform\", \"pixelGridWidth\": 8, \"pixelGridHeight\": 16")]
    [InlineData("\"cellFont\": \"cell.tvf\", \"cellGrid\": \"font\", \"graphicGlyphs\": \"fontOnly\", \"pixelScaling\": \"uniform\"")]
    [InlineData("\"uiFont\": \"ui.ttf\", \"uiFontSemibold\": \"bold.ttf\", \"boldSynthesis\": \"none\"")]
    [InlineData("\"uiFont\": \"cell.tvf\", \"cellFont\": \"cell.tvf\", \"boldSynthesis\": \"auto\"")]
    [InlineData("\"cellFont\": \"pixel.ttf\", \"graphicGlyphs\": \"fontPreferred\"")]
    public void Ordinary_and_consistent_typography_is_silent(string typography)
    {
        using var files = new ThemeTestFiles();
        Assert.Empty(Check(Resolve(files, typography), typography));
    }

    [Fact]
    public void No_packaged_theme_has_a_typography_finding()
    {
        // R1C-F13: the shipped themes are the reference for "valid themes are silent".
        StyledThemeCatalog catalog = StyledThemeCatalog.Discover(PackagedThemes.Directory);
        var external = catalog.Entries.Where(e => e.Source == StyledThemeSource.External).ToList();
        Assert.NotEmpty(external);
        foreach (StyledThemeEntry entry in external)
        {
            Assert.True(entry.IsValid, entry.Id);
            Assert.Empty(entry.Notes);
            Assert.DoesNotContain(entry.Warnings, w => w.StartsWith("typography.", StringComparison.Ordinal) && !IsFontMissingHere(w));
        }
    }

    // A packaged theme may name a font of another system. That warning says something about this machine, not about the
    // theme, but only when none of the fonts it names can be found here.
    private static bool IsFontMissingHere(string warning)
    {
        Match m = Regex.Match(warning, @"^typography\.\w+: (?:system font|none of the system fonts) '([^']+)'(?:, '([^']+)')* is (?:not )?installed; the (?:system UI|built-in cell) font is used$");
        return m.Success && m.Groups[1].Captures.Concat(m.Groups[2].Captures).All(font => StyledThemePaths.FindSystemFont(font.Value) == null);
    }

    [Fact]
    public void Only_a_font_that_is_not_on_this_machine_is_no_finding_about_a_packaged_theme()
    {
        using var files = new ThemeTestFiles();
        StyledThemeEntry Entry(string id, string typography)
        {
            Seed(files, id, $$"""{ "schemaVersion": 1, "id": "{{id}}", "name": "T", "baseTheme": "modern-light", "typography": { {{typography}} } }""");
            return StyledThemeCatalog.Discover(files.Root).Find(id)!;
        }
        Assert.True(IsFontMissingHere(Assert.Single(Entry("one", "\"uiFont\": \"system:no-such-font.ttf\"").Warnings)));
        Assert.True(IsFontMissingHere(Assert.Single(Entry("list", "\"uiFont\": [\"system:no-such-a.ttf\", \"system:no-such-b.ttf\"]").Warnings)));
        Assert.Contains(Entry("both", "\"uiFont\": \"system:no-such-font.ttf\", \"cellGrid\": \"font\"").Warnings, w => !IsFontMissingHere(w));
    }

    [Fact]
    public void A_partial_grid_with_a_truetype_cell_font_is_reported_once_by_its_root_cause()
    {
        using var files = new ThemeTestFiles();
        const string typography = "\"cellFont\": \"pixel.ttf\", \"cellGrid\": \"font\", \"pixelScaling\": \"uniform\", \"pixelGridWidth\": 8";

        StyledTypographyDiagnostic d = Assert.Single(Check(Resolve(files, typography), typography));

        Assert.Equal("TW02", d.Rule);
        Assert.Contains("cellGrid font keeps the base cell", d.Reason);
    }

    [Fact]
    public void An_inherited_no_effect_value_is_a_note_that_names_its_theme_and_a_fallback_stays_a_warning()
    {
        using var files = new ThemeTestFiles();
        Seed(files, "p", """{ "schemaVersion": 1, "id": "p", "name": "P", "baseTheme": "modern-light", "typography": { "cellFont": "cell.tvf", "graphicGlyphs": "fontOnly", "pixelScaling": "uniform", "pixelGridWidth": 8 } }""");
        Seed(files, "c", """{ "schemaVersion": 1, "id": "c", "name": "C", "baseTheme": "p", "typography": { "cellFont": "cell" } }""");

        StyledThemeEntry child = StyledThemeCatalog.Discover(files.Root).Find("c")!;

        Assert.True(child.IsValid, string.Join("; ", child.Errors));
        string note = Assert.Single(child.Notes);
        Assert.StartsWith("typography.graphicGlyphs: fontOnly (from 'p') has no effect", note);
        Assert.Contains("inherited from 'p'", note);
        // The partial grid is inherited too, but it is a fallback the child can correct (set the other side): a warning.
        Assert.Contains(child.Warnings, w => w.StartsWith("typography.pixelGridWidth: 8 (from 'p') is declared without pixelGridHeight", StringComparison.Ordinal));
    }

    [Fact]
    public void A_grid_completed_by_the_child_without_a_truetype_role_is_a_warning_on_the_side_it_owns()
    {
        using var files = new ThemeTestFiles();
        Seed(files, "p", """{ "schemaVersion": 1, "id": "p", "name": "P", "baseTheme": "modern-light", "typography": { "pixelGridWidth": 8 } }""");
        Seed(files, "c", """{ "schemaVersion": 1, "id": "c", "name": "C", "baseTheme": "p", "typography": { "pixelGridHeight": 16 } }""");

        StyledThemeEntry child = StyledThemeCatalog.Discover(files.Root).Find("c")!;

        Assert.Empty(child.Notes);
        string warning = Assert.Single(child.Warnings, w => w.StartsWith("typography.pixelGridWidth: 8x16", StringComparison.Ordinal));
        Assert.Contains("fix: remove this theme's pixelGridHeight (the other side is inherited from 'p')", warning);
    }

    [Fact]
    public void An_inherited_regular_face_gives_the_restate_fix_for_a_missing_semibold()
    {
        using var files = new ThemeTestFiles();
        Seed(files, "p", """{ "schemaVersion": 1, "id": "p", "name": "P", "baseTheme": "modern-light", "typography": { "uiFont": "ui.ttf" } }""");
        Seed(files, "c", """{ "schemaVersion": 1, "id": "c", "name": "C", "baseTheme": "p", "typography": { "boldSynthesis": "none" } }""");

        StyledThemeEntry child = StyledThemeCatalog.Discover(files.Root).Find("c")!;

        string note = Assert.Single(child.Notes);
        Assert.StartsWith("typography.boldSynthesis: none turns synthetic bold off", note);
        Assert.Contains("restate uiFont in this theme and add uiFontSemibold", note);
    }

    [Fact]
    public void Declared_by_finds_the_nearest_theme_of_the_chain_that_states_the_key()
    {
        var own = new StyledThemeDefinition { Id = "c", Name = "C", BaseTheme = "p", FolderName = "c", Typography = new StyledTypographyOverride { CellGrid = StyledCellGrid.Font } };
        var parent = new StyledThemeDefinition { Id = "p", Name = "P", BaseTheme = "modern-light", FolderName = "p", Typography = new StyledTypographyOverride { CellGrid = StyledCellGrid.Base, PixelGridWidth = 8 } };

        Assert.Equal("c", StyledTypographyDiagnostics.DeclaredBy([own, parent], "cellGrid"));
        Assert.Equal("p", StyledTypographyDiagnostics.DeclaredBy([own, parent], "pixelGridWidth"));
        Assert.Null(StyledTypographyDiagnostics.DeclaredBy([own, parent], "graphicGlyphs"));
    }

    // ── Helpers ──

    // A single theme 't' over modern-light: every key named in its typography is its own, nothing is inherited.
    private static IReadOnlyList<StyledTypographyDiagnostic> Check(StyledTheme theme, string typography) =>
        StyledTypographyDiagnostics.Check(theme, "t", name => typography.Contains($"\"{name}\"", StringComparison.Ordinal) ? "t" : null);

    private static StyledTheme Resolve(ThemeTestFiles files, string typography)
    {
        Seed(files, "t", $$"""{ "schemaVersion": 1, "id": "t", "name": "T", "baseTheme": "modern-light", "typography": { {{typography}} } }""");
        StyledThemeEntry entry = StyledThemeCatalog.Discover(files.Root).Find("t")!;
        Assert.True(entry.IsValid, string.Join("; ", entry.Errors));
        return entry.Theme!;
    }

    private static void Seed(ThemeTestFiles files, string id, string json)
    {
        files.Theme(id, json);
        files.WriteFile(id, "ui.ttf", ThemeTestFiles.FakeFont());
        files.WriteFile(id, "bold.ttf", ThemeTestFiles.FakeFont());
        files.WriteFile(id, "pixel.ttf", PixelFontFixture.TtfBytes());
        files.WriteFile(id, "cell.tvf", PixelFontFixture.TvfBytes());
    }
}
