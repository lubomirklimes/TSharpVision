// Trust selection of the built-in semantic adapters: a view is described by its adapter only while every drawing hook
// it runs (Draw, and for some controls DrawPos or GetPalette) is implemented by a type the adapter understands. The
// decision follows virtual dispatch, so it holds without member lookup by name (trimmed and Native AOT applications).
using TSharpVision.Constants;
using TSharpVision.Semantics;
using TSharpVision.Tests.Dialogs;
using TSharpVision.Tests.Infrastructure;
using Xunit;
using static TSharpVision.Tests.Semantics.SemanticTestSupport;

namespace TSharpVision.Tests.Semantics;

[Collection("NonParallel")]
public sealed class SemanticTrustTests : IDisposable
{
    private readonly DriverScope _driver = new(80, 25);
    private readonly ComboApp _app;

    public SemanticTrustTests()
    {
        ComboInput.ResetQueue();
        _app = new ComboApp();
    }

    public void Dispose()
    {
        _app.ShutDown();
        ComboInput.ResetQueue();
        _driver.Dispose();
    }

    private class PaletteMemo(TRect r) : TMemo(r, null, null, null, 256)
    {
        private static readonly TPalette Own = new("\x30\x2F", 2);
        public override TPalette GetPalette() => Own;
    }

    private sealed class PlainMemo(TRect r) : TMemo(r, null, null, null, 256);

    private class DrawingButton(TRect r) : TButton(r, "~D~raw", Views.cmOK, ButtonConstants.bfNormal)
    {
        public override void Draw() => base.Draw();
    }

    // Inherits DrawingButton's override without declaring one: still drawn by the application.
    private sealed class InheritsDrawingButton(TRect r) : DrawingButton(r);

    // A member that only hides Draw is never called by the framework: TButton.Draw still draws the view.
    private sealed class HidingButton(TRect r) : TButton(r, "~H~ide", Views.cmOK, ButtonConstants.bfNormal)
    {
        public new void Draw() { }
    }

    private sealed class PlainDialog(TRect r) : TDialog(r, "Plain");

    private sealed class DrawingDialog(TRect r) : TDialog(r, "Drawing")
    {
        public override void Draw() => base.Draw();
    }

    private TWindow Host(params TView[] views)
    {
        var window = new TWindow(new TRect(0, 0, 70, 22), null, Views.wnNoNumber);
        foreach (TView v in views) window.Insert(v);
        _app.DeskTop!.Insert(window);
        return window;
    }

    private static bool IsFallback(SemanticNode node) => (node.State & SemanticState.Fallback) != 0;

    [Fact]
    public void A_memo_with_its_own_palette_falls_back_and_a_plain_memo_subclass_is_described()
    {
        var own = new PaletteMemo(new TRect(2, 2, 30, 6));
        var plain = new PlainMemo(new TRect(2, 8, 30, 12));
        Host(own, plain);

        SemanticSnapshot snap = Capture(_app);
        SemanticNode o = Node(_app, snap, own), p = Node(_app, snap, plain);
        Assert.Equal((SemanticRole.Unknown, CellTreatment.Keep), (o.Role, o.Treatment));
        Assert.True(IsFallback(o));
        Assert.Equal(SemanticRole.Memo, p.Role);
        Assert.False(IsFallback(p));
    }

    [Fact]
    public void An_inherited_application_override_is_not_trusted()
    {
        var direct = new DrawingButton(new TRect(2, 2, 14, 4));
        var inherited = new InheritsDrawingButton(new TRect(2, 5, 14, 7));
        Host(direct, inherited);

        SemanticSnapshot snap = Capture(_app);
        Assert.True(IsFallback(Node(_app, snap, direct)));
        SemanticNode i = Node(_app, snap, inherited);
        Assert.Equal(SemanticRole.Unknown, i.Role);
        Assert.True(IsFallback(i));
    }

    [Fact]
    public void A_member_that_only_hides_Draw_keeps_the_built_in_description()
    {
        var hiding = new HidingButton(new TRect(2, 2, 14, 4));
        Host(hiding);

        SemanticNode h = Node(_app, Capture(_app), hiding);
        Assert.Equal((SemanticRole.Button, CellTreatment.Replace), (h.Role, h.Treatment));
        Assert.False(IsFallback(h));
    }

    [Fact]
    public void Dialog_subclasses_are_dialogs_unless_they_draw_themselves()
    {
        var plain = new PlainDialog(new TRect(2, 2, 30, 10));
        var drawing = new DrawingDialog(new TRect(32, 2, 60, 10));
        _app.DeskTop!.Insert(plain);
        _app.DeskTop!.Insert(drawing);

        SemanticSnapshot snap = Capture(_app);
        SemanticNode p = Node(_app, snap, plain), d = Node(_app, snap, drawing);
        Assert.Equal(SemanticRole.Dialog, p.Role);
        Assert.False(IsFallback(p));
        Assert.Equal(SemanticRole.Unknown, d.Role);
        Assert.True(IsFallback(d));
    }

    [Fact]
    public void The_decision_is_cached_per_runtime_type_and_does_not_depend_on_the_instance()
    {
        var first = new DrawingButton(new TRect(2, 2, 14, 4));
        var second = new DrawingButton(new TRect(2, 5, 14, 7));
        var stock = new TButton(new TRect(2, 8, 14, 10), "~S~tock", Views.cmOK, ButtonConstants.bfNormal);
        Host(first, second, stock);

        SemanticSnapshot snap = Capture(_app);
        Assert.True(IsFallback(Node(_app, snap, first)));
        Assert.True(IsFallback(Node(_app, snap, second)));
        Assert.Equal(SemanticRole.Button, Node(_app, snap, stock).Role);
        SemanticSnapshot again = Capture(_app);
        Assert.True(IsFallback(Node(_app, again, second)));
    }

    [Fact]
    public void Trust_selection_uses_no_member_lookup_by_name()
    {
        // Name-based lookup (Type.GetMethod over a view's runtime type) needs reflection metadata that trimming and
        // Native AOT do not keep, and the Native AOT compiler reports it (IL2070). Delegates bound to the view's own
        // overrides give the same answer from virtual dispatch.
        string source = File.ReadAllText(Path.Combine(RepositoryLayout.Root(typeof(SemanticTrustTests).Assembly),
            "src", "TSharpVision", "Semantics", "SemanticAdapters.cs"));
        Assert.DoesNotContain("GetMethod(", source);
        Assert.DoesNotContain("using System.Reflection", source);
        Assert.DoesNotContain("BindingFlags", source);
    }
}
