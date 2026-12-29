using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Themes;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>TV20e-8b-3 Checkpoint C: the shared contrast pairs, their order and what each shipped and fixture theme gets.</summary>
public sealed class ThemeContrastE8b3Tests
{
    private static StyledThemeDocument Of(string id) => StyledTheme.FromId(id) != null
        ? StyledThemeDocument.Create("probe", "Probe", "", id, null)
        : StyledThemeDocument.Open(Path.Combine(PackagedThemes.FolderOf(id), "theme.json"));

    private static IReadOnlyList<StyledThemeContrast> Pairs(StyledThemeDocument document) => document.GetContrast()!;

    private static string[] Low(StyledThemeDocument document, bool advisory) => Pairs(document)
        .Where(p => p.IsAdvisory == advisory && p.Ratio < p.Minimum)
        .Select(p => $"{Name(p.ForegroundKey)}>{Name(p.BackgroundKey)}")
        .ToArray();

    private static string Name(string key) => key[(key.IndexOf('.') + 1)..];

    // TV20-R2d: the light inks of cyan and gray windows, low in every shipped theme.
    private const string CyanAndGray = "lightGray>cyan lightGreen>cyan lightGreen>lightGray white>lightGray";

    // The intentional exceptions (docs/theme-designer.md). No palette is changed to silence one.
    [Theory]
    [InlineData("modern-light", "", "focusRing>panel black>cyan yellow>cyan black>green blue>green " + CyanAndGray)]
    [InlineData("modern-dark", "", "black>cyan yellow>cyan white>cyan black>green white>green blue>green " + CyanAndGray)]
    [InlineData("fixture-computer", "", "blue>green " + CyanAndGray)]
    [InlineData("fixture-lined", "", "yellow>cyan white>cyan white>green blue>green " + CyanAndGray)]
    [AtariInlineData("atari-8", "", "blue>green " + CyanAndGray)]
    [AtariInlineData("atari-st-gem", "", "yellow>cyan white>cyan white>green " + CyanAndGray)]
    [InlineData("fixture-bevel", "", "black>cyan black>green blue>green " + CyanAndGray)]
    [InlineData("fixture-lights", "", "focusRing>panel black>cyan yellow>cyan black>green blue>green " + CyanAndGray)]
    [InlineData("fixture-lights-dark", "", "focusRing>panel textDisabled>button black>cyan yellow>cyan white>cyan black>green blue>green " + CyanAndGray)]
    [InlineData("fixture-bevel-child", "barHotkey>statusBar", "black>cyan black>green blue>green " + CyanAndGray)]
    [InlineData("fixture-brand",
        "onAccent>accentHover hotkeyOnAccent>accentHover barHotkey>menuBar barHotkey>statusBar barHotkey>barHover barHotkey>barOpen barHotkey>barHover",
        "icon>barHover black>cyan yellow>cyan black>green blue>green " + CyanAndGray)]
    public void Each_shipped_theme_has_exactly_the_documented_findings(string id, string warnings, string notes)
    {
        StyledThemeDocument document = Of(id);
        Assert.Equal(warnings, string.Join(' ', Low(document, advisory: false)));
        Assert.Equal(notes, string.Join(' ', Low(document, advisory: true)));
    }

    [Theory]
    [InlineData("#000000", "#FFFFFF", 21)]
    [InlineData("#FFFFFF", "#FFFFFF", 1)]
    [InlineData("#767676", "#FFFFFF", 4.5422)]
    [InlineData("#777777", "#FFFFFF", 4.4781)]
    [InlineData("#00000080", "#FFFFFF", 4.0037)] // composited: #7F7F7F
    public void Ratios_are_the_WCAG_ones(string ink, string paper, double expected)
    {
        StyledThemeDocument document = Of("modern-light");
        Assert.True(document.SetColor("colors.text", ink));
        Assert.True(document.SetColor("colors.panel", paper));
        StyledThemeContrast pair = Pairs(document)[0];
        Assert.Equal(("colors.text", "colors.panel", 4.5, false),
            (pair.ForegroundKey, pair.BackgroundKey, pair.Minimum, pair.IsAdvisory));
        Assert.Equal(expected, pair.Ratio, 3);
    }

    [Fact]
    public void A_translucent_surface_is_composited_over_what_is_below_it()
    {
        StyledThemeDocument document = Of("modern-light");
        document.SetColor("colors.text", "#000000");
        document.SetColor("colors.menu", "#FFFFFF");
        document.SetColor("colors.barHover", "#00000000");
        Assert.Equal(21, Pairs(document).Single(p => p.Usage == "menu item, hover").Ratio, 3);
    }

    [Fact]
    public void The_rules_differ_by_what_is_drawn()
    {
        IReadOnlyList<StyledThemeContrast> pairs = Pairs(Of("modern-light"));
        Assert.All(pairs.Where(p => p.ForegroundKey == "colors.textDisabled"),
            p => Assert.Equal((1.5, true), (p.Minimum, p.IsAdvisory)));
        Assert.All(pairs.Where(p => p.ForegroundKey is "colors.focusRing" or "colors.caret"),
            p => Assert.Equal((3.0, true), (p.Minimum, p.IsAdvisory)));
        Assert.All(pairs.Where(p => !p.IsAdvisory), p => Assert.Equal(4.5, p.Minimum));
        Assert.Contains(pairs, p => p.ForegroundKey.StartsWith("cellPalette.", StringComparison.Ordinal) && !p.IsAdvisory);
    }

    [Theory]
    [InlineData("decoration.hotkeyEmphasis", "underline", "button hotkey")]
    [InlineData("decoration.buttons", "outline", "button, pressed")]
    [InlineData("decoration.barHighlight", "inverse", "menu title, open")]
    [InlineData("decoration.defaultButton", "border", "default button, hover")]
    [InlineData("decoration.windowButtons", "traffic", "close button, hover")]
    public void A_pair_the_styles_do_not_draw_is_not_reported(string key, string value, string usage)
    {
        StyledThemeDocument document = Of("modern-light");
        Assert.Contains(Pairs(document), p => p.Usage == usage);
        Assert.True(document.SetProperty(key, StyledThemeValue.FromChoice(value), out _));
        Assert.DoesNotContain(Pairs(document), p => p.Usage == usage);
    }

    [Fact]
    public void Diagnostics_follow_unsaved_edits_inheritance_and_undo()
    {
        using var files = new ThemeTestFiles();
        files.Theme("parent", ThemeTestFiles.Json("parent", extra: """ "colors": { "link": "#FFFFF0" } """));
        var document = StyledThemeDocument.Open(Path.Combine(files.Theme("child", ThemeTestFiles.Json("child", "parent")), "theme.json"));
        Assert.Contains("link>list", Low(document, advisory: false)); // inherited

        document.SetColor("colors.link", "#1A5FB4");                  // unsaved
        Assert.DoesNotContain("link>list", Low(document, advisory: false));
        document.Undo();
        Assert.Contains("link>list", Low(document, advisory: false));
    }

    [Fact]
    public void Low_contrast_never_blocks_a_save()
    {
        using var files = new ThemeTestFiles();
        var document = StyledThemeDocument.Create("faint", "Faint", "", "modern-light", null);
        document.SetColor("colors.text", document.GetColor("colors.panel")!);
        Assert.Empty(document.Errors);
        document.SaveAs(files.Root, "faint", "Faint");
        Assert.False(document.IsDirty);
    }

    [Fact]
    public void Without_a_resolved_theme_there_is_no_evaluation()
    {
        StyledThemeDocument document = Of("modern-light");
        document.Name = "";
        Assert.Null(document.GetContrast());
    }

    [Fact]
    public void The_order_is_the_table_and_does_not_change_between_calls()
    {
        string[] Order() => Pairs(Of("fixture-lights-dark")).Select(p => $"{p.Usage}:{p.ForegroundKey}:{p.BackgroundKey}").ToArray();
        string[] first = Order();
        Assert.Equal(first, Order());
        Assert.Equal(first.Length, first.Distinct().Count());
        Assert.Equal("window text:colors.text:colors.panel", first[0]);
    }

    // The seven warnings of TV20e-1 as they were computed before the table existed.
    private static IEnumerable<string> EarlierWarnings(StyledTheme t)
    {
        foreach ((string fg, uint f, string bg, uint g) in new[]
        {
            ("text", t.Text, "panel", t.Panel), ("buttonText", t.ButtonText, "button", t.Button),
            ("onAccent", t.OnAccent, "accent", t.Accent), ("fieldText", t.FieldText, "field", t.Field),
            ("barText", t.BarText, "menuBar", t.MenuBar), ("titleText", t.TitleText, "titleActive", t.TitleActive),
            ("listText", t.ListText, "list", t.List),
        })
        {
            double ratio = StyledThemeCatalog.Contrast(f, g);
            if (ratio < 4.5) yield return $"low contrast: {fg} on {bg} is {ratio:0.00}:1 (WCAG AA needs {4.5}:1)";
        }
    }

    [Fact]
    public void The_catalogs_warnings_are_unchanged_for_the_repository_and_for_any_opaque_theme()
    {
        var random = new Random(8303);
        uint Next() => (uint)random.Next(0x1000000) << 8 | 0xFF;
        IEnumerable<StyledTheme> repository = StyledTheme.BuiltIns.Concat(
            PackagedThemes.Catalog.Entries.Where(e => e is { IsValid: true, Source: StyledThemeSource.External }).Select(e => e.Theme!));
        IEnumerable<StyledTheme> generated = Enumerable.Range(0, 2000).Select(_ => StyledTheme.Light with
        {
            Text = Next(), Panel = Next(), ButtonText = Next(), Button = Next(), OnAccent = Next(), Accent = Next(),
            FieldText = Next(), Field = Next(), BarText = Next(), MenuBar = Next(), TitleText = Next(), TitleActive = Next(),
            ListText = Next(), List = Next(),
        });
        foreach (StyledTheme theme in repository.Concat(generated))
            Assert.Equal(EarlierWarnings(theme), StyledThemeCatalog.ContrastWarnings(theme));
    }
}
