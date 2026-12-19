using TSharpVision.CodeEditor;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using static TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes.ExtensionViewsR3cScene;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R3d: a stock editor under the shadow of a dialog. Turbo Vision writes a dark attribute into those cells; the styled
/// text must keep its own colours there, plain and selected, because the styled frame draws a shadow of its own.
/// </summary>
[Collection("SDL initialization")]
public sealed class EditorShadowR3dTests
{
    [Theory]
    [InlineData("modern-light", false)]
    [InlineData("modern-dark", false)]
    [InlineData("fixture-bevel", false)]
    [InlineData("fixture-lined", false)]
    [InlineData("modern-light", true)]
    [InlineData("fixture-computer", true)]
    public void Text_of_a_stock_editor_under_a_dialogs_shadow_keeps_its_colours(string id, bool selected)
    {
        StyledTheme theme = Theme(id);
        using var scene = new VisualClosureE6bScene();
        TEditWindow window = EditorsR3dTests.Editor();
        scene.Show(window, center: false);
        window.MoveTo(0, 0);
        if (selected) window.editor!.SetSelect(0, window.editor.bufLen, false);
        scene.App.DeskTop!.Insert(new TDialog(new TRect(5, 3, 15, 6), "d"));
        scene.App.Redraw();
        var frame = new Frame(scene, theme);
        (int x0, int y) = frame.Find("line 6 of the text");
        int shadowed = 0;
        for (int x = x0; x < x0 + "line 6 of the text".Length; x++)
        {
            Assert.Equal(CellTreatmentMask.GlyphOnly, frame.Treatment(x, y));
            Assert.Equal(selected ? (theme.SelectionText, theme.Selection) : (theme.FieldText, theme.Field), frame.At(x, y));
            if ((byte)scene.Screen.GetChar((uint)x, (uint)y).Attr == 0x08) shadowed++;
        }
        Assert.InRange(shadowed, 5, 12); // the row really lies under the shadow, but not all of it
    }

    private sealed class PlainCode(TRect r) : TCodeEditor(r, null, null, null, null);

    private sealed class RowCode(TRect r) : TCodeEditor(r, null, null, null, null)
    {
        public override void WriteLine(int x, int y, int w, int h, Span<TScreenChar> b) => base.WriteLine(x, y, w, h, b);
    }

    [Fact]
    public void A_view_that_describes_itself_is_not_trusted_when_a_subclass_writes_the_rows()
    {
        using var scene = new VisualClosureE6bScene();
        var at = new TRect(1, 1, 40, 10);
        foreach ((TView view, bool fallback) in new (TView, bool)[] { (new PlainCode(at), false), (new RowCode(at), true) })
        {
            var window = new TWindow(new TRect(0, 0, 50, 12), "w", 0);
            window.Insert(view);
            scene.Show(window);
            SemanticNode node = scene.Capture().Nodes.ToArray().Single(n => n.TypeName == view.GetType().Name);
            Assert.Equal(fallback, (node.State & SemanticState.Fallback) != 0);
        }
    }
}
