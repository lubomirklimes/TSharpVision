using System.Text.RegularExpressions;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.Views;
using static TSharpVision.ThemeDesigner.Tests.ColourScript;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20e-8d-1b: the details under the Properties table, and American English.</summary>
public sealed class DesignerDetailsTests
{
    private static readonly Regex s_british = new(
        @"colour|centre|centred|centring|cancelled|behaviour|neighbour|\bgrey|licence|\bmaximise|\bminimise",
        RegexOptions.IgnoreCase);

    [Theory]
    [InlineData(120, 37, "cellPalette.magenta")]
    [InlineData(160, 50, "cellPalette.magenta")]
    [InlineData(240, 70, "cellPalette.magenta")]
    [InlineData(120, 37, "colors.focusRing")]
    [InlineData(120, 37, "metrics.horizontalScrollBarThickness")]
    [InlineData(120, 37, "typography.uiFont")]
    [InlineData(120, 37, "assets.logo.opacity")]
    [InlineData(120, 37, "description")]
    public void A_blank_row_the_key_a_blank_row_and_then_the_value(ushort columns, ushort rows, string key)
    {
        using var work = new Workspace();
        using var h = new DesignerHarness(work.Root, openPath: work.Theme("brand"), columns: columns, rows: rows);
        Select(h, key)
            .Do(() =>
            {
                EditorWindow e = h.Editor;
                string[] screen = h.Screen().Split('\n');
                TPoint table = e.Properties.MakeGlobal(new TPoint(0, 0));
                int under = table.y + e.Properties.size.y, right = e.MakeGlobal(new TPoint(e.size.x - 1, 0)).x;

                Assert.Equal("", screen[under][table.x..right].Trim());
                string heading = screen[under + 1][table.x..right];
                Assert.StartsWith(key + " ", heading);
                Assert.NotEqual("", heading[key.Length..].Trim()); // the explanation starts beside the key
                int left = Math.Max(31, (e.size.x - 2 - e.Properties.origin.x) * 2 / 5) - 1;
                Assert.Equal("", screen[under + 2].Substring(table.x, left).Trim());
                Assert.StartsWith("Value", screen[under + 3][table.x..]);
                Assert.Equal(under + 3, e.Value.MakeGlobal(new TPoint(0, 0)).y);
                AssertLayout(e);
            })
            .Alt('X').Run();
    }

    [Theory]
    [InlineData(120, 37)]
    [InlineData(160, 50)]
    public void A_cell_colors_explanation_is_whole_on_the_headings_row(ushort columns, ushort rows)
    {
        using var work = new Workspace();
        using var h = new DesignerHarness(work.Root, openPath: work.Theme("brand"), columns: columns, rows: rows);
        Select(h, "cellPalette.magenta")
            .Do(() =>
            {
                string row = h.Screen().Split('\n').Single(line => line.Contains("A cell color, shared", StringComparison.Ordinal));
                Assert.Contains("cellPalette.magenta", row);
                Assert.Contains("A cell color, shared by every cell of its index. F7: table", row);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void Every_property_is_headed_by_its_whole_key_and_described_in_American_English()
    {
        using var work = new Workspace();
        using var h = new DesignerHarness(work.Root, openPath: work.Theme("brand"));
        h.Do(() =>
            {
                Heading heading = DesignerHarness.Find<Heading>(h.Editor).Single();
                foreach (ThemeProperty row in ThemeProperties.Rows)
                {
                    h.Editor.ShowProperty(row.Key);
                    Assert.Equal(row.Key, heading.Caption);
                    Assert.True(heading.size.x > row.Key.Length, row.Key);
                    AssertLayout(h.Editor);
                    Assert.DoesNotMatch(s_british, h.Screen().Replace(work.Root, "", StringComparison.Ordinal));
                    if (row.Help is { } help) Assert.DoesNotMatch(s_british, $"{help.Label} {help.Summary} {help.Explain()}");
                }
            })
            .Alt('X').Run();
    }
}
