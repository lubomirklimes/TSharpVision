// Native AOT check of the semantic adapters' trust selection. The same cases are unit-tested under JIT in
// tests/TSharpVision.Tests/Semantics/SemanticTrustTests.cs; this program proves the decision survives trimming and
// Native AOT compilation, where member metadata of application types is not kept for reflection.
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Semantics;

namespace TSharpVision.SemanticTrustProbe;

internal sealed class ProbeApp : TProgram
{
}

internal class DrawingButton(TRect r) : TButton(r, "~D~raw", Views.cmOK, ButtonConstants.bfNormal)
{
    public override void Draw() => base.Draw();
}

internal sealed class InheritsDrawingButton(TRect r) : DrawingButton(r);

internal sealed class PlainButton(TRect r) : TButton(r, "~P~lain", Views.cmOK, ButtonConstants.bfNormal);

internal sealed class HidingButton(TRect r) : TButton(r, "~H~ide", Views.cmOK, ButtonConstants.bfNormal)
{
    public new void Draw() { }
}

internal sealed class DrawPosScrollBar(TRect r) : TScrollBar(r)
{
    public override void DrawPos(int pos) => base.DrawPos(pos);
}

internal sealed class PaletteMemo(TRect r) : TMemo(r, null, null, null, 256)
{
    private static readonly TPalette Own = new("\x30\x2F", 2);
    public override TPalette GetPalette() => Own;
}

internal sealed class PlainMemo(TRect r) : TMemo(r, null, null, null, 256);

internal sealed class PlainDialog(TRect r) : TDialog(r, "Plain");

internal sealed class DrawingDialog(TRect r) : TDialog(r, "Drawing")
{
    public override void Draw() => base.Draw();
}

internal class DescribedView(TRect r) : TView(r)
{
    public override void Draw() => base.Draw();
    protected override void DescribeSurface(SurfaceDescription surface)
    {
        surface.SetRole(SurfaceRole.List);
        surface.AddRegion(SurfaceRegion.Heading, new TRect(0, 0, size.x, 1));
    }
}

internal sealed class RedrawnDescribedView(TRect r) : DescribedView(r)
{
    public override void Draw() => base.Draw();
}

internal sealed class DescribedStatusLine(TRect r) : TStatusLine(r, new TStatusDef(0, 0xFFFF, new TStatusItem("~F9~ Go", Keys.kbF9, Views.cmOK)))
{
    public override void Draw() => base.Draw();
    protected override void DescribeSurface(SurfaceDescription surface) => surface.UseBuiltInRole();
}

internal static class Program
{
    private static int _failures;

    private static int Main()
    {
        Console.WriteLine($"framework={System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
        var driver = new NullDriver(80, 25);
        driver.Initialize();
        TDisplay.driver = driver;
        TScreen.ScreenBuffer = driver.AllocateScreenBuffer();

        var app = new ProbeApp();
        try
        {
            var window = new TWindow(new TRect(0, 0, 70, 22), null, Views.wnNoNumber);
            var stock = new TButton(new TRect(2, 2, 14, 4), "~S~tock", Views.cmOK, ButtonConstants.bfNormal);
            var plain = new PlainButton(new TRect(2, 5, 14, 7));
            var drawing = new DrawingButton(new TRect(2, 8, 14, 10));
            var inherited = new InheritsDrawingButton(new TRect(2, 11, 14, 13));
            var hiding = new HidingButton(new TRect(2, 14, 14, 16));
            var bar = new DrawPosScrollBar(new TRect(16, 2, 17, 12));
            var paletteMemo = new PaletteMemo(new TRect(20, 2, 50, 6));
            var plainMemo = new PlainMemo(new TRect(20, 8, 50, 12));
            var described = new DescribedView(new TRect(52, 2, 62, 4));
            var redrawn = new RedrawnDescribedView(new TRect(52, 5, 62, 7));
            var status = new DescribedStatusLine(new TRect(52, 8, 68, 9));
            foreach (TView v in new TView[] { described, redrawn, status, stock, plain, drawing, inherited, hiding, bar, paletteMemo, plainMemo })
                window.Insert(v);
            app.DeskTop!.Insert(window);
            var plainDialog = new PlainDialog(new TRect(2, 2, 30, 10));
            var drawingDialog = new DrawingDialog(new TRect(32, 2, 60, 10));
            app.DeskTop.Insert(plainDialog);
            app.DeskTop.Insert(drawingDialog);

            SemanticSnapshotBuilder builder = SemanticCapture.BuilderFor(app);
            SemanticSnapshot snapshot = SemanticCapture.Capture(app);
            SemanticNode Node(TView view)
            {
                if (!builder.Ids.TryGet(view, out SemanticId id)) throw new InvalidOperationException(view.GetType().Name + " has no id");
                return snapshot.Nodes[snapshot.IndexOf(id)];
            }

            Expect("stock button", Node(stock), SemanticRole.Button, fallback: false);
            Expect("button subclass without Draw", Node(plain), SemanticRole.Button, fallback: false);
            Expect("button subclass with Draw", Node(drawing), SemanticRole.Unknown, fallback: true);
            Expect("inherited application Draw", Node(inherited), SemanticRole.Unknown, fallback: true);
            Expect("member that only hides Draw", Node(hiding), SemanticRole.Button, fallback: false);
            Expect("scroll bar with DrawPos", Node(bar), SemanticRole.Unknown, fallback: true);
            Expect("memo with its own palette", Node(paletteMemo), SemanticRole.Unknown, fallback: true);
            Expect("memo subclass without hooks", Node(plainMemo), SemanticRole.Memo, fallback: false);
            Expect("dialog subclass without Draw", Node(plainDialog), SemanticRole.Dialog, fallback: false);
            Expect("view that describes itself", Node(described), SemanticRole.CustomList, fallback: false);
            Expect("later Draw without a description", Node(redrawn), SemanticRole.Unknown, fallback: true);
            Expect("described status line with Draw", Node(status), SemanticRole.StatusLine, fallback: false);
            Expect("dialog subclass with Draw", Node(drawingDialog), SemanticRole.Unknown, fallback: true);
        }
        finally
        {
            app.ShutDown();
        }

        Console.WriteLine(_failures == 0 ? "PASSED semantic trust selection" : $"FAILED {_failures} semantic trust check(s)");
        return _failures == 0 ? 0 : 1;
    }

    private static void Expect(string what, SemanticNode node, SemanticRole role, bool fallback)
    {
        bool isFallback = (node.State & SemanticState.Fallback) != 0;
        bool ok = node.Role == role && isFallback == fallback;
        if (!ok) _failures++;
        Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}: {node.Role}{(isFallback ? " (fallback)" : "")}");
    }
}
