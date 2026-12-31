using System.Runtime.InteropServices;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using Type = SDL3.SDL.EventType;

namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>TV-DND-1: SDL's drop events become one report for each drop, given to the application by its event loop.</summary>
[Collection("SDL initialization")]
public sealed class SdlFileDropTests : IDisposable
{
    private sealed class App : TProgram
    {
        public List<Exception> Failures { get; } = [];
        public override void HandleAsyncFailure(TView source, Exception exception) => Failures.Add(exception);

        public void Turn()
        {
            TEvent ev = default;
            GetEvent(ref ev);
        }
    }

    private readonly IDriver? _previous = TDisplay.driver;
    private readonly List<IntPtr> _strings = [];
    private readonly List<FilesDroppedEventArgs> _drops = [];
    private readonly App _app;

    public SdlFileDropTests()
    {
        var screen = new NullDriver(80, 25);
        screen.Initialize();
        TDisplay.driver = screen;
        TScreen.ScreenBuffer = screen.AllocateScreenBuffer();
        _app = new App();
    }

    public void Dispose()
    {
        _app.ShutDown();
        TDisplay.driver = _previous;
        foreach (IntPtr text in _strings) Marshal.FreeCoTaskMem(text);
    }

    public static TheoryData<bool> Drivers => [false, true];

    private (IFileDropDriver Drops, Action<SDL3.SDL.Event[]> Send, IDriver Driver) Start(bool gpu, float density = 1)
    {
        SdlCellMetrics metrics = SdlCellMetrics.ForDensity(10, 20, density);
        int width = 80 * metrics.PixelWidth, height = 25 * metrics.PixelHeight;
        SdlDisplayScale scale = SdlDisplayScale.Create((int)(width / density), (int)(height / density), width, height, density);
        if (gpu)
        {
            var driver = new SDLGpuDriver();
            driver.AttachForTest(metrics, scale, 80, 25);
            driver.FilesDropped += (_, e) => _drops.Add(e);
            return (driver, driver.DrainForTesting, driver);
        }
        else
        {
            var driver = new SDLDriver();
            driver.AttachForTest(metrics, scale, 80, 25);
            driver.FilesDropped += (_, e) => _drops.Add(e);
            return (driver, driver.DrainForTesting, driver);
        }
    }

    private SDL3.SDL.Event Drop(Type type, string? data = null, float x = 0, float y = 0, uint window = 0)
    {
        SDL3.SDL.Event e = default;
        e.Type = (uint)type;
        e.Drop.WindowID = window;
        (e.Drop.X, e.Drop.Y) = (x, y);
        if (data != null) _strings.Add(e.Drop.Data = Marshal.StringToCoTaskMemUTF8(data));
        return e;
    }

    private SDL3.SDL.Event[] Files(params string[] files) =>
        [Drop(Type.DropBegin), Drop(Type.DropPosition, x: 105, y: 45), .. files.Select(f => Drop(Type.DropFile, f)), Drop(Type.DropComplete, x: 105, y: 45)];

    [Theory, MemberData(nameof(Drivers))]
    public void One_drop_is_one_report_with_order_repeats_and_unicode_kept(bool gpu)
    {
        var (_, send, _) = Start(gpu);
        string[] files = [@"C:\b b.txt", @"C:\příliš 日本 🙂.txt", @"C:\b b.txt", @"\\server\share\x"];
        send(Files(files));
        Assert.Empty(_drops); // never inside the handling of SDL's events
        _app.Turn();
        FilesDroppedEventArgs drop = Assert.Single(_drops);
        Assert.Equal(files, drop.Paths);
        Assert.Equal(new TPoint(10, 2), drop.Position);
        _app.Turn();
        Assert.Single(_drops);
    }

    [Theory, MemberData(nameof(Drivers))]
    public void Strings_are_copied_while_the_event_lives(bool gpu)
    {
        var (_, send, _) = Start(gpu);
        SDL3.SDL.Event file = Drop(Type.DropFile, "first");
        send([Drop(Type.DropBegin), file]);
        for (int i = 0; i < 5; i++) Marshal.WriteByte(file.Drop.Data, i, (byte)'x'); // as if SDL had reused its memory
        send([Drop(Type.DropComplete)]);
        _app.Turn();
        Assert.Equal(["first"], Assert.Single(_drops).Paths);
        Assert.Null(_drops[0].Position); // SDL never said where
    }

    [Theory, MemberData(nameof(Drivers))]
    public void What_brings_no_files_or_is_not_for_this_window_reports_nothing(bool gpu)
    {
        var (_, send, _) = Start(gpu);
        send([Drop(Type.DropBegin), Drop(Type.DropPosition, x: 5, y: 5), Drop(Type.DropComplete)]); // taken away again
        send([Drop(Type.DropBegin), Drop(Type.DropText, "secret"), Drop(Type.DropComplete)]);
        send([Drop(Type.DropComplete)]);
        send([Drop(Type.DropBegin, window: 7), Drop(Type.DropFile, "other", window: 7), Drop(Type.DropComplete, window: 7)]);
        send([Drop(Type.DropBegin), Drop(Type.DropFile, ""), Drop(Type.DropFile), Drop(Type.DropComplete)]);
        _app.Turn();
        Assert.Empty(_drops);
        send([Drop(Type.DropBegin), Drop(Type.DropFile, "mine"), Drop(Type.DropText, "text"), Drop(Type.DropFile, "other", window: 7), Drop(Type.DropComplete)]);
        _app.Turn();
        Assert.Equal(["mine"], Assert.Single(_drops).Paths);
    }

    [Theory, MemberData(nameof(Drivers))]
    public void An_unfinished_drop_never_mixes_with_the_next_one(bool gpu)
    {
        var (_, send, _) = Start(gpu);
        send([Drop(Type.DropBegin), Drop(Type.DropPosition, x: 5, y: 5), Drop(Type.DropFile, "stale")]);
        send([Drop(Type.DropBegin), Drop(Type.DropFile, "new"), Drop(Type.DropComplete)]);
        send([Drop(Type.DropFile, "without begin"), Drop(Type.DropComplete)]);
        for (int i = 0; i < 3; i++) _app.Turn();
        Assert.Equal(["new", "without begin"], _drops.Select(d => Assert.Single(d.Paths)));
        Assert.Null(_drops[0].Position);
    }

    [Theory]
    [InlineData(false, 1f)]
    [InlineData(true, 1f)]
    [InlineData(false, 2f)]
    [InlineData(true, 2f)]
    [InlineData(false, 1.25f)]
    [InlineData(true, 1.25f)]
    public void The_cell_is_the_one_under_the_pointer_or_none(bool gpu, float density)
    {
        var (_, send, _) = Start(gpu, density);
        SdlCellMetrics metrics = SdlCellMetrics.ForDensity(10, 20, density);
        float w = metrics.PixelWidth / density, h = metrics.PixelHeight / density; // a cell in SDL's window coordinates
        (float X, float Y, TPoint? Cell)[] cases =
            [(1, 1, new(0, 0)), (10.5f * w, 2.5f * h, new(10, 2)), (79.5f * w, 24.5f * h, new(79, 24)),
             (-1, 5, null), (5, -1, null), (81 * w, 5, null), (5, 26 * h, null)];
        foreach (var (x, y, cell) in cases)
        {
            _drops.Clear();
            send([Drop(Type.DropBegin), Drop(Type.DropPosition, x: 300, y: 300), Drop(Type.DropPosition, x: x, y: y), Drop(Type.DropFile, "f"), Drop(Type.DropComplete, x: x, y: y)]);
            _app.Turn();
            Assert.Equal(cell, Assert.Single(_drops).Position);
        }
    }

    [Theory, MemberData(nameof(Drivers))]
    public void A_drop_larger_than_the_limit_is_ignored_as_a_whole(bool gpu)
    {
        var (_, send, _) = Start(gpu);
        SDL3.SDL.Event file = Drop(Type.DropFile, "f");
        send([Drop(Type.DropBegin), .. Enumerable.Repeat(file, SdlFileDrops.MaxFiles + 1), Drop(Type.DropComplete)]);
        _app.Turn();
        Assert.Empty(_drops);
        send(Files("after"));
        _app.Turn();
        Assert.Single(_drops);
    }

    [Theory, MemberData(nameof(Drivers))]
    public void Handlers_can_go_and_fail_and_a_driver_that_was_shut_down_reports_nothing(bool gpu)
    {
        var (drops, send, driver) = Start(gpu);
        int calls = 0;
        EventHandler<FilesDroppedEventArgs> fails = (sender, _) => { calls++; Assert.Same(driver, sender); throw new InvalidOperationException("handler"); };
        drops.FilesDropped += fails;
        send(Files("a"));
        _app.Turn();
        _app.Turn(); // the failure is work of its own
        Assert.Equal("handler", Assert.Single(_app.Failures).Message);
        send(Files("b"));
        drops.FilesDropped -= fails; // between the drop and its report
        _app.Turn();
        Assert.Equal((1, 2), (calls, _drops.Count));

        send(Files("c"));
        send([Drop(Type.DropBegin), Drop(Type.DropFile, "half")]);
        driver.Shutdown();
        _app.Turn();
        Assert.Equal(2, _drops.Count);
    }

    [Theory, MemberData(nameof(Drivers))]
    public void A_modal_dialog_does_not_hold_a_drop_back(bool gpu)
    {
        var (drops, send, _) = Start(gpu);
        var dialog = new TDialog(new TRect(5, 5, 40, 15), "Modal");
        TView? running = null;
        drops.FilesDropped += (_, _) => { running = _app.TopView(); dialog.EndModal(Constants.Views.cmCancel); };
        _app.Post(() => send(Files("a"))); // while the dialog runs
        Assert.Equal(Constants.Views.cmCancel, _app.DeskTop!.ExecView(dialog));
        Assert.Same(dialog, running);
        Assert.Single(_drops);
        dialog.ShutDown();
    }

    [Theory, MemberData(nameof(Drivers))]
    public void Without_a_program_a_drop_is_nobodys(bool gpu)
    {
        var (_, send, _) = Start(gpu);
        _app.ShutDown();
        send(Files("a"));
        Assert.Empty(_drops);
    }
}
