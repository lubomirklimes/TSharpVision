using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.Semantics;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.Tests;
using TSharpVision.ThemeDesigner.Views;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>TV20e-8b-4: what the designer says about colours, held to the driver and to the views it names.</summary>
[Collection("SDL initialization")]
public sealed class ThemeDesignerE8b4Tests
{
    [Fact]
    public void The_cell_pair_wording_names_the_attributes_those_views_draw()
    {
        using var files = new ThemeTestFiles();
        string file = Path.Combine(files.Theme(Path.Combine("themes", "x"), ThemeTestFiles.Json("x")), "theme.json");
        using var h = new DesignerHarness(files.Root, openPath: file);
        h.Do(() =>
        {
            var bounds = new TRect(1, 1, 20, 5);
            var blue = new TWindow(new TRect(0, 0, 30, 10), "blue", 0);
            var cyan = new TWindow(new TRect(0, 0, 30, 10), "cyan", 0) { palette = (short)Constants.Views.wpCyanWindow };
            var dialog = new TDialog(new TRect(0, 0, 30, 10), "dialog");
            var editor = new TEditor(bounds, null, null, null, 64);
            var table = new TSharpVision.TableView.TTableView(bounds, null, null);
            var hex = new TSharpVision.HexView.THexView(bounds, null);
            var cyanEditor = new TEditor(bounds, null, null, null, 64);
            var cyanTable = new TSharpVision.TableView.TTableView(bounds, null, null);
            var memo = new TMemo(bounds, null, null, null, 64);
            var plain = new TEditor(bounds, null, null, null, 64);
            blue.Insert(editor);
            blue.Insert(table);
            blue.Insert(hex);
            cyan.Insert(cyanEditor);
            cyan.Insert(cyanTable);
            dialog.Insert(memo);
            dialog.Insert(plain);
            foreach (TWindow window in new[] { blue, cyan, dialog }) h.App.DeskTop!.Insert(window);

            Assert.Equal((0x1E, 0x71), (Attr(editor, 1), Attr(editor, 2)));
            Assert.Equal((0x1E, 0x71), (Attr(hex, 1), Attr(hex, 2)));
            Assert.Equal((0x1F, 0x1F), (Attr(table, 2), Attr(table, 7))); // header, errors
            Assert.Equal(0x1A, Attr(table, 6));                           // NULL, special
            Assert.Equal((0x17, 0x17), (Attr(table, 8), Attr(table, 10))); // lines, muted
            Assert.Equal(0x3E, Attr(cyanEditor, 1));
            Assert.Equal(0x3F, Attr(cyanTable, 2));
            Assert.Equal((0x30, 0x2F), (Attr(memo, 1), Attr(memo, 2)));
            Assert.Equal(0x70, Attr(plain, 1));

            // TV20e-8b-5: a memo has an adapter; an editor's cells still go through the cell palette.
            SemanticSnapshot snapshot = SemanticCapture.BuilderFor(h.App).Capture(h.App, ScreenGeneration.Current);
            Assert.Contains(snapshot.Nodes.ToArray(), node => node.Role == SemanticRole.Memo);
            Assert.Contains(snapshot.Nodes.ToArray(), node => node.Role == SemanticRole.Unknown && node.Treatment == CellTreatment.Keep);

            foreach (TWindow window in new[] { blue, cyan, dialog })
            {
                h.App.DeskTop!.Remove(window);
                window.ShutDown();
            }
        }).Alt('X').Run();

        Assert.Equal(CellPairRole.Text, Pair(0x30).Role);
        Assert.Equal(("memo text", "memo selection"), (Pair(0x30).StockText, Pair(0x2F).StockText));
        Assert.DoesNotContain("memo", Pair(0x2F).DrawnBy); // the note is for raw cells

        static int Attr(TView view, ushort index) => view.GetColor(index) & 0xFF;

        static CellPair Pair(int attribute) => CellPairs.All.Single(pair => pair.Attribute == attribute);
    }

    [Fact]
    public void The_pickers_parser_and_spelling_are_the_loaders()
    {
        string[] inputs =
        [
            "#000000", "#FFFFFF", "#0A0B0C", "#abcdef", "#00000000", "#11223301", "#112233FE", "#112233FF",
            "", "#FFF", "112233", " #112233", "#112233 ", "#12345G", "#1234567", "#1122334455", "#-12233", "#+12233",
        ];
        StyledThemeDocument document = StyledThemeDocument.Create("x", "X", "", "modern-light", null);
        foreach (string input in inputs)
        {
            bool loader = StyledThemeLoader.TryParseColor(input, out uint rgba);
            Assert.Equal(loader, Colours.TryParse(input, out TColorRGB colour, out byte alpha));
            if (!loader) continue;
            Assert.Equal(rgba, (uint)(colour.R << 24 | colour.G << 16 | colour.B << 8 | alpha));
            Assert.True(document.SetColor("colors.accent", input));
            Assert.Equal(document.GetColor("colors.accent"), Colours.Format(colour, alpha));
        }
    }
}
