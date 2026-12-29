using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Editing;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20e-8b-3: the contrast findings in Validation and the way from a finding to its colours.</summary>
public sealed class DesignerContrastTests
{
    private static EditSession NewSession(string parent = "modern-light") =>
        new(StyledThemeDocument.Create("x", "X", "", parent, null), overwriteConfirmed: false);

    private static ThemeProperty Row(string key) => ThemeProperties.Rows.Single(r => r.Key == key);

    [Fact]
    public void Findings_are_grouped_not_a_row_per_pair()
    {
        EditSession session = NewSession();
        session.Edit(Row("colors.hotkey"), "#F6F7F9"); // the panel's colour
        Problem row = Assert.Single(session.Problems, p => p.Key == "colors.hotkey");
        Assert.True(row.IsWarning);
        Assert.Matches(@"^low contrast: hotkey on \w+ 1\.0\d*:1, needs 4\.5 \(\+\d\)$", row.Text);
        Assert.Equal("colors.hotkey", row.Keys![0]);
        Assert.Contains("colors.menu", row.Keys);
        Assert.False(session.HasErrors);
    }

    [Theory]
    [InlineData("modern-light")]
    [InlineData("modern-dark")]
    public void A_built_in_parent_gives_notes_and_no_warnings(string parent)
    {
        EditSession session = NewSession(parent);
        Assert.All(session.Problems, p => Assert.True(p.IsNote, p.Text));
        Assert.InRange(session.Problems.Count, 1, 3);
    }

    [Fact]
    public void Even_a_theme_of_one_colour_gives_a_short_list_warnings_first()
    {
        EditSession session = NewSession();
        foreach (ThemeProperty row in ThemeProperties.Rows.Where(r => r.IsColour)) session.Edit(row, "#808080");
        session.EndEdit();
        IReadOnlyList<Problem> found = session.Problems;
        Assert.InRange(found.Count, 10, 32);
        Assert.Equal(found.Count, found.Select(p => p.Text).Distinct().Count());
        int firstNote = found.ToList().FindIndex(p => p.IsNote);
        Assert.All(found.Skip(firstNote), p => Assert.True(p.IsNote));
    }

    [Fact]
    public void The_runtimes_own_warning_is_not_listed_twice()
    {
        EditSession session = NewSession();
        session.Edit(Row("colors.titleText"), session.Document.GetColor("colors.titleActive")!);
        Assert.Contains(session.Document.Warnings, w => w.Contains("titleText", StringComparison.Ordinal));
        Assert.Single(session.Problems, p => p.Text.Contains("titleText ", StringComparison.Ordinal));
    }

    [Fact]
    public void An_invalid_colour_keeps_the_last_valid_evaluation_and_says_so()
    {
        EditSession session = NewSession();
        session.Edit(Row("colors.link"), "#FFFFF0");
        session.EndEdit();
        string low = session.Problems.Single(p => p.Key == "colors.link").Text;

        session.Edit(Row("colors.link"), "#12");
        Assert.Contains(session.Problems, p => p.Text == low); // not recomputed from a prefix
        Assert.Contains(session.Problems, p => p.IsNote && p.Text.Contains("last valid colors.link", StringComparison.Ordinal));
    }

    [Fact]
    public void Without_a_resolved_theme_the_last_evaluation_stays_marked_out_of_date()
    {
        EditSession session = NewSession();
        Assert.Null(session.SetFonts(Row(ThemeProperties.UiFontKey), ["system:tsv-none.ttf"]));
        Assert.Null(session.SetFonts(Row(ThemeProperties.SemiboldKey), ["system:tsv-none-2.ttf"]));
        int before = session.Problems.Count(p => p.Keys != null);
        Assert.True(session.Reset(Row(ThemeProperties.UiFontKey))); // semibold without its UI font
        Assert.True(session.HasErrors);
        Assert.Contains(session.Problems, p => p.IsNote && p.Text.Contains("out of date", StringComparison.Ordinal));
        Assert.Equal(before, session.Problems.Count(p => p.Keys != null));
    }

    [Theory]
    [InlineData(80, 25)]
    [InlineData(120, 37)]
    public void Enter_goes_to_the_colour_then_to_its_surface(int columns, int rows)
    {
        using var work = new Workspace();
        string file = work.Theme("brand", """ "colors": { "link": "#FFFFF0" } """);
        using var h = new DesignerHarness(work.Root, openPath: file, columns: (ushort)columns, rows: (ushort)rows);
        h.Alt('O').Key(Keys.kbCtrlPgUp)
            .Do(() =>
            {
                string row = h.Screen().Split('\n').Single(line => line.Contains("Warning low contrast"));
                Assert.Contains("link on list", row);
                Assert.Contains("needs 4.5", row); // not cut at 80 columns
            })
            .Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal("colors.link", h.Editor.Current!.Key);
                Assert.Contains("low contrast", h.Editor.StatusText);
            })
            .Alt('O').Key(Keys.kbEnter)
            .Do(() => Assert.Equal("colors.list", h.Editor.Current!.Key))
            .Alt('O').Key(Keys.kbEnter)
            .Do(() => Assert.Equal("colors.link", h.Editor.Current!.Key))
            .Alt('X').Run();
    }

    [Fact]
    public void Fixing_and_undoing_a_colour_updates_the_list()
    {
        using var work = new Workspace();
        using var h = new DesignerHarness(work.Root, openPath: work.Theme("brand"));
        h.Key(Keys.kbCtrlF).Type("colors.link").Key(Keys.kbEnter).Alt('V').Type("#FFFFF0")
            .Do(() => Assert.Contains("Warning low contrast: link", h.Screen()))
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.DoesNotContain("Warning low contrast", h.Screen()))
            .Alt('X').Run();
    }

    [Theory]
    [InlineData("colors.panel")]
    [InlineData("colors.barHover")]
    [InlineData("colors.textDisabled")]
    [InlineData("colors.hotkey")]
    [InlineData("colors.desktop")]
    public void Explain_lists_a_colours_pairs_inside_80x25(string key)
    {
        using var work = new Workspace();
        using var h = new DesignerHarness(work.Root, openPath: work.Theme("brand"), columns: 80, rows: 25);
        h.Key(Keys.kbCtrlF).Type(key).Key(Keys.kbEnter).Key(Keys.kbCtrlPgUp).Key(Keys.kbShiftF1)
            .Do(() =>
            {
                string last = h.Editor.Session.DescribeContrast(key).Split('\n')[^1];
                if (last.Length > 0) Assert.Contains(last, h.Screen());
            })
            .Key(Keys.kbEsc).Alt('X').Run();
    }
}
