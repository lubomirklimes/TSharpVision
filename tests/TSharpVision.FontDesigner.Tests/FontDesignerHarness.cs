using System.Text;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>
/// Runs the real Font Designer and its real event loops, modal ones included, on the null driver or a given one. A
/// script is consumed one step per idle pass. Also compiled into TSharpVision.Drivers.SDL.Tests.
/// </summary>
internal sealed class FontDesignerHarness : IDisposable
{
    private readonly IDriver? _previousDriver;
    private readonly TCommandSet _previousCommands = new();
    private readonly Queue<(string What, Action Run)> _steps = new();
    private string _last = "(start)";
    private bool _shutDown;

    public FontDesignerHarness(string? openPath = null, ushort columns = 120, ushort rows = 37, IDriver? screen = null)
    {
        _previousDriver = TDisplay.driver;
        TView.GetCommands(_previousCommands);
        if (screen == null)
        {
            var driver = new NullDriver(columns, rows);
            driver.Initialize();
            screen = driver;
        }
        TDisplay.driver = screen;
        TScreen.ScreenBuffer = screen.AllocateScreenBuffer();
        ResetQueue();
        THelpFile.RegisterStreamableTypes();
        App = new ScriptedApp(openPath, Next);
    }

    public ScriptedApp App { get; }

    public Views.FontWindow Editor => App.Editor ?? throw new InvalidOperationException($"No editor after {_last}.");

    public FontDesignerHarness Do(Action action, string what = "action")
    {
        _steps.Enqueue((what, action));
        return this;
    }

    public FontDesignerHarness Key(ushort code, int times = 1)
    {
        for (int i = 0; i < times; i++)
        {
            Do(() =>
            {
                TEvent key = default;
                key.What = Events.evKeyDown;
                key.keyDown.keyCode = code;
                key.keyDown.charScan = new CharScanType(code);
                TEventQueue.Enqueue(key);
            }, $"key 0x{code:X4}");
        }
        return this;
    }

    public FontDesignerHarness Type(string text) => Do(() =>
    {
        foreach (char c in text)
        {
            TEvent key = default;
            key.What = Events.evKeyDown;
            key.keyDown.keyCode = c < 128 ? c : (ushort)0;
            key.keyDown.charScan = new CharScanType(c < 128 ? (byte)c : (byte)0, 0);
            key.keyDown.text = c.ToString();
            TEventQueue.Enqueue(key);
        }
    }, $"type '{text}'");

    public FontDesignerHarness Command(ushort command) => Do(() =>
    {
        TEvent message = default;
        message.What = Events.evCommand;
        message.message.command = command;
        TEventQueue.Enqueue(message);
    }, $"command {command}");

    /// <summary>A press at the first cell, moves over the others and a release at the last.</summary>
    public FontDesignerHarness Drag(Func<TPoint[]> cells, byte button = (byte)Events.mbLeftButton) => Do(() =>
    {
        TPoint[] at = cells();
        Send(Events.evMouseDown, at[0], button);
        foreach (TPoint point in at.Skip(1)) Send(Events.evMouseMove, point, button);
        Send(Events.evMouseUp, at[^1], 0);
    }, "drag");

    public FontDesignerHarness Click(Func<TPoint> cell) => Drag(() => [cell()]);

    public FontDesignerHarness ClickButton(string title) => Click(() =>
    {
        TView scope = (TView?)Modal() ?? App.DeskTop!.current ?? App;
        TButton button = Find<TButton>(scope).FirstOrDefault(b => b.Title.Replace("~", "") == title)
            ?? throw new InvalidOperationException($"No button '{title}' after {_last}.\n{Screen()}");
        return button.MakeGlobal(new TPoint(button.size.x / 2, 0));
    });

    /// <summary>A blank, saved-looking 8x8 document, for a test of the editor and not of how one begins.</summary>
    public FontDesignerHarness Blank() =>
        Do(() => App.ShowDocument(new Editing.FontSession(Editing.FontEdits.New(8, 8, 7, 128, "Untitled"))), "blank font");

    /// <summary>Waits for a worker's result, delivering its posts as the event loop does.</summary>
    public FontDesignerHarness WaitFor(Func<bool> done, string what = "a result") => Do(() =>
    {
        long until = Environment.TickCount64 + 20_000;
        while (true)
        {
            while (TEventQueue.PostedCount > 0 && TEventQueue.DeliverPostedEvent()) { }
            if (done()) return;
            if (Environment.TickCount64 > until) throw new InvalidOperationException($"Timed out waiting for {what}.\n{Screen()}");
            Thread.Sleep(2);
        }
    }, $"wait for {what}");

    /// <summary>Step 3 of the import has a preview that Next accepts.</summary>
    public FontDesignerHarness WaitForPreview() =>
        WaitFor(() => Modal() is Wizard.ConfigureStep { Blocker: null }, "the preview");

    /// <summary>Waits until the steps 3 and 4 can be accepted, and accepts them.</summary>
    public FontDesignerHarness FinishImport() => WaitForPreview().Key(Keys.kbEnter).Key(Keys.kbEnter);

    public void Run()
    {
        App.Run();
        if (_steps.Count > 0)
            throw new InvalidOperationException($"The application ended after {_last}, with {_steps.Count} steps left.");
    }

    public TWindow? Modal()
    {
        TWindow? front = null;
        App.DeskTop!.ForEachView(v =>
        {
            if (front == null && v is TWindow w && (w.state & Tv.sfModal) != 0) front = w;
        });
        return front;
    }

    public static List<T> Find<T>(TView root) where T : TView
    {
        var found = new List<T>();
        Visit(root);
        return found;

        void Visit(TView view)
        {
            if (view is T match) found.Add(match);
            if (view is TGroup group) group.ForEachView(Visit);
        }
    }

    public string Screen()
    {
        if (TScreen.ScreenBuffer is not { } buffer) return "";
        var text = new StringBuilder();
        for (uint y = 0; y < buffer.Height; y++)
        {
            for (uint x = 0; x < buffer.Width; x++)
            {
                char c = buffer.GetChar(x, y).Character;
                text.Append(c < ' ' ? ' ' : c);
            }
            text.Append('\n');
        }
        return text.ToString();
    }

    public void Dispose()
    {
        if (_shutDown) return;
        _shutDown = true;
        App.ShutDown();
        ResetQueue();
        TView.SetCommands(_previousCommands);
        TDisplay.driver = _previousDriver;
    }

    private void Next()
    {
        if (!_steps.TryDequeue(out var step))
            throw new InvalidOperationException($"The script ended while the application still waits (last: {_last}).\n{Screen()}");
        _last = step.What;
        step.Run();
        TEventQueue.WakeEventLoop();
    }

    private static void Send(ushort what, TPoint at, byte buttons)
    {
        TEvent mouse = default;
        mouse.What = what;
        mouse.mouse.where = at;
        mouse.mouse.buttons = buttons;
        TEventQueue.Enqueue(mouse);
    }

    private static void ResetQueue()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        TEvent drained = default;
        do TEventQueue.GetNextEvent(ref drained); while (drained.What != Events.evNothing);
    }

    internal sealed class ScriptedApp : FontDesignerApp
    {
        private readonly Action _next;
        private bool _first = true;

        public ScriptedApp(string? openPath, Action next) : base(openPath) => _next = next;

        public override void Idle()
        {
            bool first = _first;
            _first = false;
            base.Idle();
            if (first) TEventQueue.WakeEventLoop();
            else _next();
        }
    }
}
