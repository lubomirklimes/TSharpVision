using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled;

/// <summary>A program for the device-free styled tests: no menu or status line unless asked, no idle wait.</summary>
internal sealed class StyledTestApp : TProgram
{
    public StyledTestApp() { Pending = default; }
    protected override int GetIdleWaitTimeout() => 0;
}

/// <summary>A custom view with no adapter: it must stay classic (<c>Keep</c>).</summary>
internal sealed class CustomFillView(TRect bounds, char glyph) : TView(bounds)
{
    public override void Draw()
    {
        Span<TScreenChar> row = stackalloc TScreenChar[Math.Max(1, size.x)];
        var b = new TDrawBuffer(row);
        b.moveChar(0, glyph, 0x4E, size.x);
        WriteLine(0, 0, size.x, size.y, b);
    }
}

/// <summary>
/// NullDriver + a real program and real controls (TV20b POC dialog shape plus an overlapping window, a custom view and
/// wide/emoji text). Disposing restores <see cref="TDisplay.driver"/> and the event queue.
/// </summary>
internal sealed class StyledTestScene : IDisposable
{
    private readonly IDriver? _previousDriver;
    public readonly NullDriver Driver;
    public readonly StyledTestApp App;
    public TDialog Dialog = null!;
    public TWindow Window = null!;
    public TButton Ok = null!;
    public TListBox List = null!;
    public CustomFillView Custom = null!;
    public TStaticText Wide = null!;

    public StyledTestScene(ushort cols = 80, ushort rows = 25)
    {
        _previousDriver = TDisplay.driver;
        Driver = new NullDriver(cols, rows);
        Driver.Initialize();
        TDisplay.driver = Driver;
        TScreen.ScreenBuffer = Driver.AllocateScreenBuffer();
        ResetQueue();
        App = new StyledTestApp();
    }

    public static void ResetQueue()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        TEvent ev = default;
        do TEventQueue.GetNextEvent(ref ev); while (ev.What != Events.evNothing);
    }

    /// <summary>The POC dialog, a window overlapping its right edge (shadows on), a custom view and wide text.</summary>
    public StyledTestScene Populate()
    {
        Dialog = new TDialog(new TRect(4, 2, 58, 21), "Styled POC");
        var name = new TInputLine(new TRect(14, 2, 40, 3), 40) { Data = "Ada" };
        Dialog.Insert(name);
        Dialog.Insert(new TLabel(new TRect(2, 2, 13, 3), "~N~ame", name));
        Dialog.Insert(new TCheckBoxes(new TRect(3, 4, 22, 6), new TSItem("~B~old", new TSItem("~I~talic", null))));
        Dialog.Insert(new TRadioButtons(new TRect(24, 4, 44, 7), new TSItem("~L~eft", new TSItem("~C~enter", null))));
        var bar = new TScrollBar(new TRect(31, 8, 32, 13));
        Dialog.Insert(bar);
        List = new TListBox(new TRect(3, 8, 31, 13), 1, bar);
        var items = new TStringCollection();
        foreach (string s in new[] { "alpha", "beta", "gamma", "delta", "epsilon", "zeta", "eta" }) items.Insert(s);
        List.NewList(items);
        Dialog.Insert(List);
        // Wide CJK and a colour emoji: clusters inside a GlyphOnly node.
        Wide = new TStaticText(new TRect(34, 8, 52, 9), "漢字 ok \U0001F600");
        Dialog.Insert(Wide);
        Custom = new CustomFillView(new TRect(34, 10, 44, 12), '▒');
        Dialog.Insert(Custom);
        Ok = new TButton(new TRect(30, 14, 40, 16), "~O~K", Views.cmOK, ButtonConstants.bfDefault);
        Dialog.Insert(Ok);
        Dialog.Insert(new TButton(new TRect(41, 14, 51, 16), "Cancel", Views.cmCancel, ButtonConstants.bfNormal));
        Dialog.SelectNext(false);
        App.DeskTop!.Insert(Dialog);

        Window = new TWindow(new TRect(50, 6, 75, 16), "Over", 1);
        App.DeskTop.Insert(Window);
        App.Redraw();
        return this;
    }

    public SemanticSnapshot Capture() => SemanticCapture.Capture(App);

    public ScreenBuffer Screen => TScreen.ScreenBuffer!;

    public void Dispose()
    {
        TDisplay.driver = Driver;
        App.ShutDown();
        ResetQueue();
        TDisplay.driver = _previousDriver;
    }
}
