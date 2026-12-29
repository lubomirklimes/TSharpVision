using TSharpVision.Constants;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.Views;
using static TSharpVision.ThemeDesigner.Tests.ColourScript;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20-R2d: Name and Value can be read beside a docked preview, and nothing about the parent is lost.</summary>
public sealed class DesignerColumnsR2dTests
{
    private const string Extra = """ "colors": { "accent": "#123456", "focusRing": "#12345680" }, "metrics": { "controlRadius": 7 } """;

    private static DesignerHarness Opened(Workspace work, ushort columns, ushort rows) =>
        new(work.Root, () => new RecordingService(Path.Combine(work.Root, "staging")), work.Theme("brand", Extra), columns, rows);

    private static string RowOf(DesignerHarness h, string key)
    {
        RowList list = h.Editor.Properties;
        TPoint at = list.MakeGlobal(new TPoint(1, h.Editor.Rows.ToList().FindIndex(row => row.Key == key) - list.topItem));
        return h.Screen().Split('\n')[at.y].Substring(at.x, list.size.x - 1);
    }

    [Theory]
    [InlineData(120, 37, true)]
    [InlineData(120, 25, true)]
    [InlineData(130, 40, true)]
    [InlineData(80, 25, false)]
    [InlineData(78, 23, false)]
    public void In_a_narrow_table_most_names_and_every_colour_are_whole(ushort columns, ushort rows, bool docked)
    {
        using var work = new Workspace();
        using var h = Opened(work, columns, rows);
        if (docked) h.Key(Keys.kbF9).Do(() => Assert.True(h.App.Live.IsDocked));
        Select(h, "colors.focusRing").Do(() =>
        {
            TableColumns c = h.Editor.Columns;
            Assert.False(c.HasParent);
            Assert.Contains("[   ]#12345680 ", RowOf(h, "colors.focusRing")); // the longest colour there is
            Assert.Contains("Own", RowOf(h, "colors.focusRing"));
            int cut = ThemeProperties.Rows.Count(row => Cells.Width(row.Label) >= c.Name.Width);
            Assert.True(cut <= 8, $"{cut} names are cut in {c.Name.Width} cells");
            AssertLayout(h.Editor);
        });
        h.Alt('X').Run();
    }

    [Fact]
    public void Undocking_and_a_wide_window_bring_the_parent_back()
    {
        using var work = new Workspace();
        using var h = Opened(work, 120, 37);
        h.Do(() => Assert.True(h.Editor.Columns.HasParent))
            .Key(Keys.kbF9).Do(() => Assert.False(h.Editor.Columns.HasParent))
            .Do(() => Assert.DoesNotContain(DesignerHarness.Find<RowSwatch>(h.Editor),
                s => s.OfParent && (s.state & Constants.Views.sfVisible) != 0))
            .Resize(200, 60).Do(() =>
            {
                Assert.True(h.App.Live.IsDocked);
                Assert.True(h.Editor.Columns.HasParent);
                Assert.NotNull(h.Editor.SwatchOf(h.Editor.Rows.First(r => r.IsColour).Key, ofParent: true));
            })
            .Resize(120, 37).Do(() => Assert.False(h.Editor.Columns.HasParent))
            .Key(Keys.kbF8).Do(() => Assert.True(h.Editor.Columns.HasParent))
            .Alt('X').Run();
    }

    [Theory]
    [InlineData("colors.accent")]
    [InlineData("metrics.controlRadius")]
    public void The_parents_value_is_below_the_table_and_whole_in_its_dialog(string key)
    {
        using var work = new Workspace();
        using var h = Opened(work, 120, 37);
        string parent = "";
        Select(h, key).Key(Keys.kbF9)
            .Do(() =>
            {
                parent = h.Editor.Session.WholeParent(h.Editor.Current!)!;
                Assert.Contains($"Parent {parent}", h.Screen());
            })
            .Click(() =>
            {
                string[] lines = h.Screen().Split('\n');
                int y = Array.FindIndex(lines, line => line.Contains($"Parent {parent}", StringComparison.Ordinal));
                return new TPoint(lines[y].IndexOf($"Parent {parent}", StringComparison.Ordinal) + 2, y);
            })
            .Do(() => Assert.Contains(DesignerHarness.Find<TInputLine>(Assert.IsType<ValueDialog>(h.Modal())), i => i.Data == parent))
            .Key(Keys.kbEsc)
            // An inherited value is the parent's: nothing more to say.
            .Key(Keys.kbF4)
            .Do(() =>
            {
                Assert.DoesNotContain($"Parent {parent}", h.Screen());
                Assert.Contains($"Effective {parent}", h.Screen());
            })
            .Alt('X').Type("d").Run();
    }

    [Fact]
    public void The_keys_walk_the_same_rows_with_and_without_the_column()
    {
        using var work = new Workspace();
        using var h = Opened(work, 120, 37);
        string? key = null;
        h.Key(Keys.kbDown, 7).Do(() => key = h.Editor.Current!.Key)
            .Key(Keys.kbF9).Do(() => Assert.Equal(key, h.Editor.Current!.Key))
            .Key(Keys.kbDown).Key(Keys.kbUp).Do(() => Assert.Equal(key, h.Editor.Current!.Key))
            .Alt('X').Run();
    }
}
