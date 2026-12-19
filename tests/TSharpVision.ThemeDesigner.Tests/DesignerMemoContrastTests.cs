using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20e-8b-5: the stock memo's pairs in Validation, the pairs list and the cell palette table.</summary>
public sealed class DesignerMemoContrastTests
{
    private static EditSession Session() => new(StyledThemeDocument.Create("x", "X", "", "modern-light", null), overwriteConfirmed: false);

    private static ThemeProperty Row(string key) => ThemeProperties.Rows.Single(r => r.Key == key);

    [Theory]
    [InlineData("colors.fieldText", "#F0F0F0", "colors.field")]
    [InlineData("colors.selectionText", "#B0C0E0", "colors.selection")]
    public void A_low_memo_is_a_warning_that_leads_to_its_two_colours(string key, string colour, string surface)
    {
        EditSession session = Session();
        session.Edit(Row(key), colour);
        Problem problem = Assert.Single(session.Problems, p => p.Key == key);
        Assert.True(problem.IsWarning && !problem.IsNote, problem.Text);
        Assert.Equal([key, surface], problem.Keys);

        StyledThemeContrast pair = Assert.Single(ContrastReport.Of(session.Document.GetContrast()!, key));
        Assert.Contains("memo", ContrastReport.Meaning(pair));
        Assert.Equal("low", ContrastReport.Verdict(pair));
    }

    [Theory]
    [InlineData(false, "terminal selection")]
    [InlineData(true, "memo text")]
    public void The_palette_table_says_who_draws_the_pair_in_this_theme(bool readable, string expected)
    {
        using var work = new Workspace();
        string extra = readable ? """ "cellPalette": { "black": "#000000", "cyan": "#00AAAA" } """ : "";
        using var h = new DesignerHarness(work.Root, openPath: work.Theme("brand", extra: extra), columns: 80, rows: 25);
        h.Key(Keys.kbF7)
            .Do(() =>
            {
                var table = (PaletteDialog)h.Modal()!;
                string row = Enumerable.Range(0, CellPairs.All.Count).Select(i => table.PairList.GetText(i, 80))
                    .Single(text => text.Length > 3 && text.Substring(1, 2) == "30");
                Assert.Contains(expected, row);
                Assert.Contains("Field and Selection.", h.Screen());
            })
            .Key(Keys.kbEsc).Alt('X').Run();
    }
}
