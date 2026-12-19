using System.Text;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.ThemeDesigner.Views;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>
/// Runs the real designer application and its real event loops, modal ones included, on the null driver. A script is
/// consumed one step per idle pass, so each step sees the state the previous events produced. Also compiled into
/// TSharpVision.Drivers.SDL.Tests for the tests with the real theme service and renderer.
/// </summary>
internal sealed class DesignerHarness : IDisposable
{
    private readonly IDriver? _previousDriver;
    private readonly TCommandSet _previousCommands = new();
    private readonly Queue<(string What, Action Run)> _steps = new();
    private string _last = "(start)";
    private bool _shutDown;
    private readonly NullDriver? _null;

    public DesignerHarness(string root, Func<IPresentationThemeService?>? service = null, string? openPath = null,
        ushort columns = 120, ushort rows = 37, IDriver? screen = null)
    {
        Root = root;
        Themes = Path.Combine(root, "themes");
        Staging = Path.Combine(root, "staging");
        Directory.CreateDirectory(Themes);
        Directory.CreateDirectory(Staging);

        _previousDriver = TDisplay.driver;
        TView.GetCommands(_previousCommands);
        if (screen == null)
        {
            _null = new NullDriver(columns, rows);
            _null.Initialize();
            screen = _null;
        }
        TDisplay.driver = screen; // given: an initialized real driver, which the caller shuts down
        TScreen.ScreenBuffer = screen.AllocateScreenBuffer();
        ResetQueue();
        THelpFile.RegisterStreamableTypes();
        App = new ScriptedApp(new DesignerOptions(Themes, openPath), service ?? (() => null), Staging, Next);
    }

    public string Root { get; }

    public string Themes { get; }

    public string Staging { get; }

    public ScriptedApp App { get; }

    public EditorWindow Editor => App.Editor ?? throw new InvalidOperationException($"No editor after {_last}.\n{Screen()}");

    // ── Script ───────────────────────────────────────────────────────────────

    public DesignerHarness Do(Action action, string what = "action")
    {
        _steps.Enqueue((what, action));
        return this;
    }

    public DesignerHarness Key(ushort code, int times = 1)
    {
        for (int i = 0; i < times; i++) Do(() => Send(code), $"key 0x{code:X4}");
        return this;
    }

    public DesignerHarness Alt(char letter) => Key(letter switch
    {
        'A' => 0x1E00, 'B' => 0x3000, 'C' => 0x2E00, 'D' => 0x2000, 'E' => 0x1200, 'F' => 0x2100, 'G' => 0x2200,
        'H' => 0x2300, 'I' => 0x1700, 'L' => 0x2600, 'M' => 0x3200, 'N' => 0x3100, 'O' => 0x1800, 'P' => 0x1900,
        'R' => 0x1300, 'S' => 0x1F00, 'T' => 0x1400, 'V' => 0x2F00, 'X' => 0x2D00,
        _ => throw new ArgumentOutOfRangeException(nameof(letter), letter, "add its scan code"),
    });

    public DesignerHarness Type(string text) => Do(() =>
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

    public DesignerHarness Command(ushort command) => Do(() =>
    {
        TEvent message = default;
        message.What = Events.evCommand;
        message.message.command = command;
        TEventQueue.Enqueue(message);
    }, $"command {command}");

    public DesignerHarness Click(Func<TPoint> where) => Do(() =>
    {
        TPoint at = where();
        foreach (ushort what in new[] { Events.evMouseDown, Events.evMouseUp })
        {
            TEvent mouse = default;
            mouse.What = what;
            mouse.mouse.where = at;
            mouse.mouse.buttons = what == Events.evMouseDown ? (byte)Events.mbLeftButton : (byte)0;
            TEventQueue.Enqueue(mouse);
        }
    }, "click");

    public DesignerHarness ClickButton(string title) => Click(() =>
    {
        TView scope = (TView?)Modal() ?? (TView?)Window() ?? App;
        TButton button = Find<TButton>(scope).FirstOrDefault(b => b.Title.Replace("~", "") == title)
            ?? throw new InvalidOperationException($"No button '{title}'.\n{Screen()}");
        return button.MakeGlobal(new TPoint(button.size.x / 2, 0));
    });

    public DesignerHarness Resize(ushort columns, ushort rows) => Do(() => _null!.SimulateResize(columns, rows), "resize");

    /// <summary>Runs the script in the application's event loop. It must end with a quit the application accepts.</summary>
    public void Run()
    {
        App.Run();
        if (_steps.Count > 0)
            throw new InvalidOperationException($"The application ended after {_last}, with {_steps.Count} steps left.");
    }

    private void Next()
    {
        if (!_steps.TryDequeue(out var step))
            throw new InvalidOperationException($"The script ended while the application still waits (last: {_last}).\n{Screen()}");
        _last = step.What;
        step.Run();
        TEventQueue.WakeEventLoop(); // a step without input must not park the loop
    }

    private static void Send(ushort code)
    {
        TEvent key = default;
        key.What = Events.evKeyDown;
        key.keyDown.keyCode = code;
        key.keyDown.charScan = new CharScanType(code);
        TEventQueue.Enqueue(key);
    }

    // ── Queries ──────────────────────────────────────────────────────────────

    /// <summary>The innermost modal window, or null.</summary>
    public TWindow? Modal()
    {
        // The modal window that was inserted last is in front.
        TWindow? front = null;
        App.DeskTop!.ForEachView(v =>
        {
            if (front == null && v is TWindow w && (w.state & Tv.sfModal) != 0) front = w;
        });
        return front;
    }

    public TWindow? Window() => App.DeskTop!.current as TWindow;

    public string? ModalTitle() => Modal()?.GetTitle(short.MaxValue);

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
        ScreenBuffer? buffer = TScreen.ScreenBuffer;
        if (buffer == null) return "";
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

    private static void ResetQueue()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        TEvent drained = default;
        do TEventQueue.GetNextEvent(ref drained); while (drained.What != Events.evNothing);
    }

    internal sealed class ScriptedApp : ThemeDesignerApp
    {
        private readonly Action _next;
        private bool _first = true;

        public ScriptedApp(DesignerOptions options, Func<IPresentationThemeService?> service, string staging, Action next)
            : base(options, service, staging) => _next = next;

        public override void Idle()
        {
            bool first = _first;
            _first = false;
            base.Idle();
            // The first pass posts the start command; the script begins once that has been handled or waits in its dialog.
            if (first) TEventQueue.WakeEventLoop();
            else _next();
        }
    }
}
