using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>TV20-R3c inventory findings F1 to F3: details the classic drawing shows and a styled frame did not.</summary>
[Collection("SDL initialization")]
public sealed class ControlDetailsR3cTests
{
    private sealed class HintLine(TRect r, TStatusDef defs) : TStatusLine(r, defs)
    {
        public string Text = "Move the selected control";
        public override string Hint(ushort context) => Text;
    }

    private static StyledInstanceBatch Project(VisualClosureE6bScene scene, bool text = true)
    {
        var state = new TerminalGpuPipeline.StyledCpuState { Text = text ? new StyledTextAtlas(new FakeTextRasterizer()) : null };
        state.CellPalette = StyledTheme.Light.CellPalette;
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(scene.Capture(), StyledTheme.Light, scene.Screen, scene.Screen.Width, scene.Screen.Height,
            10, 20, 1f, -1, -1, 0, state));
        return state.Batch;
    }

    private static StyledTextQuad[] TextIn(StyledInstanceBatch batch, CellRect r) =>
        [.. batch.Text.ToArray().Where(q => q.X0 >= r.X * 10 - 2 && q.X1 <= r.Right * 10 + 2 && (q.Y0 + q.Y1) / 2 > r.Y * 20 && (q.Y0 + q.Y1) / 2 < r.Bottom * 20)];

    private static SemanticPart[] Parts(VisualClosureE6bScene scene, TView view)
    {
        SemanticSnapshot snapshot = scene.Capture();
        return snapshot.PartsOf(snapshot.Nodes.ToArray().Single(n => n.TypeName == view.GetType().Name)).ToArray();
    }

    [Fact]
    public void The_status_hint_is_a_part_on_the_cells_draw_writes_it_to()
    {
        using var scene = new VisualClosureE6bScene();
        scene.App.Remove(scene.App.StatusLine!);
        var line = new HintLine(new TRect(0, 24, 80, 25), new TStatusDef(0, 0xFFFF, new TStatusItem("~Alt+X~ Exit", Keys.kbAltX, Views.cmQuit)));
        scene.App.Insert(line);
        scene.App.Redraw();
        SemanticPart hint = Parts(scene, line).Single(p => p.Role == SemanticRole.Label);
        Assert.Equal(line.Text, hint.Text);
        string row = string.Concat(Enumerable.Range(0, 80).Select(x => scene.Screen.GetChar((uint)x, 24).Character));
        Assert.Equal(row.IndexOf(line.Text, StringComparison.Ordinal), hint.Bounds.X);
        StyledTextQuad[] drawn = TextIn(Project(scene), hint.Bounds);
        Assert.NotEmpty(drawn);
        Assert.InRange(drawn.Min(q => q.X0), hint.Bounds.X * 10 - 2, hint.Bounds.X * 10 + 4);
        line.Text = "";
        Assert.DoesNotContain(Parts(scene, line), p => p.Role == SemanticRole.Label);
    }

    [Fact]
    public void A_multi_state_box_carries_its_own_mark_and_an_on_off_box_a_check()
    {
        using var scene = new VisualClosureE6bScene();
        var three = new TMultiCheckBoxes(new TRect(2, 2, 27, 5), new TSItem("a", new TSItem("b", new TSItem("c", null))),
            3, TMultiCheckBoxes.cfTwoBits, " ~x") { value = 0b10_01_00 };
        var dialog = new TDialog(new TRect(0, 0, 40, 10), "states");
        dialog.Insert(three);
        scene.Show(dialog);
        SemanticPart[] parts = Parts(scene, three);
        Assert.Equal([" ", "~", "x"], parts.Select(p => p.Detail));
        // The mark is text on the item's column 2, over a box that no overlay covers.
        StyledInstanceBatch batch = Project(scene);
        for (int i = 0; i < 3; i++)
        {
            var box = new CellRect(parts[i].Bounds.X + 1, parts[i].Bounds.Y, 3, 1);
            Assert.Equal(i > 0, TextIn(batch, box).Length > 0);
            Assert.DoesNotContain(batch.Overlay.ToArray(), s => s.FillRgba == StyledTheme.Light.Accent && s.X0 >= box.X * 10 && s.X1 <= box.Right * 10 && s.Y0 >= box.Y * 20 && s.Y1 <= box.Bottom * 20);
        }
        // Without UI text a check mark is left (the box, then the mark, both over the cells).
        Assert.True(Project(scene, text: false).OverlayCount > batch.OverlayCount);

        // The first state can have a mark of its own, and a state without one is blank as in the classic drawing.
        three = new TMultiCheckBoxes(new TRect(2, 2, 27, 4), new TSItem("a", new TSItem("b", null)), 3, TMultiCheckBoxes.cfTwoBits, "-+?") { value = 0b11_00 };
        dialog = new TDialog(new TRect(0, 0, 40, 10), "states");
        dialog.Insert(three);
        scene.Show(dialog);
        parts = Parts(scene, three);
        Assert.Equal(["-", " "], parts.Select(p => p.Detail));
        batch = Project(scene);
        Assert.NotEmpty(TextIn(batch, new CellRect(parts[0].Bounds.X + 1, parts[0].Bounds.Y, 3, 1)));
        Assert.Empty(TextIn(batch, new CellRect(parts[1].Bounds.X + 1, parts[1].Bounds.Y, 3, 1)));

        var two = new TMultiCheckBoxes(new TRect(2, 2, 27, 3), new TSItem("a", null), 2, TMultiCheckBoxes.cfOneBit, " x") { value = 1 };
        dialog = new TDialog(new TRect(0, 0, 40, 10), "on or off");
        dialog.Insert(two);
        scene.Show(dialog);
        Assert.Null(Assert.Single(Parts(scene, two)).Detail);
    }

    [Theory]
    [InlineData(ButtonConstants.bfNormal, false)]
    [InlineData(ButtonConstants.bfLeftJust, true)]
    public void A_button_says_where_its_caption_starts(int flags, bool left)
    {
        using var scene = new VisualClosureE6bScene();
        var button = new TButton(new TRect(2, 2, 24, 4), "Go", Views.cmOK, (ushort)flags);
        var dialog = new TDialog(new TRect(0, 0, 40, 10), "button");
        dialog.Insert(button);
        scene.Show(dialog);
        SemanticPart face = Parts(scene, button).Single(p => p.Role == SemanticRole.ButtonFace);
        Assert.Equal(left, face.Value != 0);
        var cells = new CellRect(face.Bounds.X - 1, face.Bounds.Y, face.Bounds.Width + 2, 1);
        Assert.Equal(left, TextIn(Project(scene), cells).Min(q => q.X0) < (face.Bounds.X + 3) * 10);
    }
}
