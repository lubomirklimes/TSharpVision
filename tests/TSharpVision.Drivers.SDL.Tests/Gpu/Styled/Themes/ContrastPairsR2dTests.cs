using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Editing;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R2d (R0-036): the cell pairs of cyan and gray windows that had no contrast rule: who draws them, that they are
/// notes, and that the driver's rules and the designer's wording are one list.
/// </summary>
[Collection("SDL initialization")]
public sealed class ContrastPairsR2dTests
{
    private static readonly int[] Added = [0x21, 0x37, 0x3A, 0x7A, 0x7F];

    private static int Attribute(string ink, string paper) =>
        Array.IndexOf(StyledCellPalette.Names, paper["cellPalette.".Length..]) << 4
        | Array.IndexOf(StyledCellPalette.Names, ink["cellPalette.".Length..]);

    private static bool IsCell(string key) => key.StartsWith("cellPalette.", StringComparison.Ordinal);

    [Fact]
    public void The_named_views_draw_the_named_attributes()
    {
        using var host = new VisualClosureE6bScene();
        // Selection of an editor and a table's cursor; its lines and muted rows; its NULL; its header and errors.
        foreach ((short palette, int selection, int line, int special, int header) in new[]
                 {
                     ((short)Views.wpCyanWindow, 0x21, 0x37, 0x3A, 0x3F),
                     ((short)Views.wpGrayWindow, 0x7F, 0x70, 0x7A, 0x7F),
                     ((short)-1, 0x70, 0x70, 0x7A, 0x7F), // a dialog
                 })
        {
            var bounds = new TRect(0, 0, 40, 12);
            TWindow window = palette < 0 ? new TDialog(bounds, "dialog") : new TWindow(bounds, "window", 0) { palette = palette };
            var editor = new TEditor(new TRect(1, 1, 38, 5), null, null, null, 64);
            var table = new TSharpVision.TableView.TTableView(new TRect(1, 6, 38, 11), null, null);
            window.Insert(editor);
            window.Insert(table);
            host.Show(window);
            Assert.Equal((selection, selection), (Of(editor, 2), Of(table, 4)));
            Assert.Equal((line, line), (Of(table, 8), Of(table, 10)));
            Assert.Equal(special, Of(table, 6));
            Assert.Equal((header, header), (Of(table, 2), Of(table, 7)));
        }

        static int Of(TView view, ushort index) => view.GetColor(index) & 0xFF;
    }

    [Fact]
    public void The_added_pairs_are_notes_at_the_end_of_the_table()
    {
        StyledContrastRule[] last = StyledContrastRules.All[^Added.Length..];
        Assert.Equal(Added, last.Select(rule => Attribute(rule.Ink, rule.Background)));
        Assert.All(last, rule => Assert.Equal((4.5, true), (rule.Minimum, rule.Advisory)));
        Assert.All(last, rule => Assert.Null(rule.Applies));
    }

    [Theory]
    [InlineData("modern-light")]
    [InlineData("fixture-computer")] // its memo keeps the cell pairs
    [AtariInlineData("atari-8")]
    public void The_drivers_rules_and_the_designers_wording_are_one_list(string id)
    {
        StyledTheme theme = StyledTheme.FromId(id) ?? PackagedThemes.Get(id);
        int[] driver = [.. StyledContrastRules.All.Where(rule => IsCell(rule.Ink) && rule.IsDrawnBy(theme))
            .Select(rule => Attribute(rule.Ink, rule.Background))];
        Assert.Equal(driver.Order(), CellPairs.All.Select(pair => pair.Attribute).Order());
        Assert.Equal(driver.Length, driver.Distinct().Count());
        Assert.Equal(Added, CellPairs.All.Select(pair => pair.Attribute).TakeLast(Added.Length));
        // The palette table's row holds 39 cells of text after the attribute, the verdict, the ratio and the role.
        Assert.All(CellPairs.All.TakeLast(Added.Length), pair => Assert.InRange(pair.DrawnBy.Length, 1, 39));
    }

    [Fact]
    public void A_low_added_pair_is_a_note_and_never_a_load_warning()
    {
        StyledThemeDocument document = StyledThemeDocument.Create("x", "X", "", "modern-light", null);
        foreach (string key in new[] { "lightGray", "white", "lightGreen" }) Assert.True(document.SetColor("cellPalette." + key, "#C0C0C0"));
        StyledThemeContrast[] low = [.. document.GetContrast()!.Where(pair => IsCell(pair.ForegroundKey) && pair.Ratio < pair.Minimum
            && Added.Contains(Attribute(pair.ForegroundKey, pair.BackgroundKey)))];
        Assert.Contains(low, pair => pair.Usage.Contains("on gray", StringComparison.Ordinal));
        Assert.All(low, pair => Assert.True(pair.IsAdvisory, pair.Usage));
        Assert.DoesNotContain(document.Warnings, warning => warning.Contains("cellPalette", StringComparison.Ordinal));
    }
}
