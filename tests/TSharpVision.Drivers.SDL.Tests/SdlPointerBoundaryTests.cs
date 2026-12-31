using System.Runtime.InteropServices;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Hosting;

namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>
/// <c>meOutside</c> in both SDL drivers: with SDL's event structures but no window, and with real, hidden windows. The real pointer
/// is not moved and no real button is pressed.
/// </summary>
[Collection("SDL initialization")]
public sealed unsafe partial class SdlPointerBoundaryTests : IDisposable
{
    private const uint Moved = Events.meMouseMoved, Outside = Events.meOutside;

    /// <summary>Cells of 10 x 20, 80 x 25 of them, and beside them a strip of 7 x 11 window units that belongs to no cell.</summary>
    private sealed class Rig
    {
        private readonly SDLDriver? _renderer;
        private readonly SDLGpuDriver? _gpu;

        public Rig(bool gpu, float density = 1, ISdlGpuHost? host = null)
        {
            SdlCellMetrics metrics = SdlCellMetrics.ForDensity(10, 20, density);
            // The window is larger than the grid by less than a cell, whatever the density makes of the cell.
            Width = (int)(80 * metrics.PixelWidth / density) + 7;
            Height = (int)(25 * metrics.PixelHeight / density) + 11;
            var scale = SdlDisplayScale.Create(Width, Height, (int)(Width * density), (int)(Height * density), density);
            if (gpu) { _gpu = new SDLGpuDriver { Host = host }; _gpu.AttachForTest(metrics, scale, 80, 25); }
            else { _renderer = new SDLDriver(); _renderer.AttachForTest(metrics, scale, 80, 25); }
            Clear();
        }

        public int Width { get; }
        public int Height { get; }
        public IDriver Driver => (IDriver?)_gpu ?? _renderer!;
        public IPointerBoundaryDriver Boundary => (IPointerBoundaryDriver)Driver;

        public void Scale(SdlDisplayScale scale)
        {
            if (_gpu != null) _gpu.ApplyDisplayScale(scale); else _renderer!.ApplyDisplayScale(scale);
            Read(); // the command of the resize
        }

        /// <summary>One drain of SDL's queue, and what the application then reads from the public queue.</summary>
        public List<MouseSeen> Send(params SDL3.SDL.Event[] events)
        {
            if (_gpu != null) _gpu.DrainForTesting(events); else _renderer!.DrainForTesting(events);
            return Read();
        }

        public void Press(byte button = 1) => Assert.Equal(Events.evMouseDown, Assert.Single(Send(Down(105, 45, button))).What);

        public static List<MouseSeen> Read()
        {
            var seen = new List<MouseSeen>();
            while (true)
            {
                TEvent ev = default;
                TEventQueue.GetNextEvent(ref ev);
                if (ev.What == Events.evNothing) return seen;
                if ((ev.What & (Events.evMouse | Events.evMouseWheel)) != 0)
                    seen.Add(new(ev.What, ev.mouse.where, ev.mouse.eventFlags, ev.mouse.buttons));
            }
        }

        public static void Clear()
        {
            TEventQueue.Resume();
            Read();
            TEventQueue.Resume();
        }
    }

    public readonly record struct MouseSeen(ushort What, TPoint Where, uint Flags, byte Buttons)
    {
        public bool IsOutside => (Flags & Events.meOutside) != 0;
    }

    private static SDL3.SDL.Event Move(float x, float y)
    {
        SDL3.SDL.Event e = default;
        e.Type = (uint)SDL3.SDL.EventType.MouseMotion;
        (e.Motion.X, e.Motion.Y) = (x, y);
        return e;
    }

    private static SDL3.SDL.Event Down(float x, float y, byte button = 1, byte clicks = 1) => Button(SDL3.SDL.EventType.MouseButtonDown, x, y, button, clicks);
    private static SDL3.SDL.Event Up(float x, float y, byte button = 1) => Button(SDL3.SDL.EventType.MouseButtonUp, x, y, button, 1);

    private static SDL3.SDL.Event Button(SDL3.SDL.EventType type, float x, float y, byte button, byte clicks)
    {
        SDL3.SDL.Event e = default;
        e.Type = (uint)type;
        (e.Button.Button, e.Button.Clicks) = (button, clicks);
        (e.Button.X, e.Button.Y) = (x, y);
        return e;
    }

    private readonly (ushort Width, ushort Height) _screen = (TScreen.ScreenWidth, TScreen.ScreenHeight);
    private readonly int _repeatDelay = TEventQueue.RepeatDelay;

    public void Dispose()
    {
        Rig.Clear();
        TEventQueue.RepeatDelay = _repeatDelay;
        (TScreen.ScreenWidth, TScreen.ScreenHeight) = _screen;
    }

    public static TheoryData<bool> Drivers => [false, true];

    public static TheoryData<bool, float> Densities => new()
    {
        { false, 1f }, { false, 1.25f }, { false, 1.5f }, { false, 2f }, { true, 1f }, { true, 1.25f }, { true, 1.5f }, { true, 2f },
    };

    // ── geometry ────────────────────────────────────────────────────────────

    [Theory, MemberData(nameof(Densities))]
    public void The_client_area_is_half_open_on_all_four_sides(bool gpu, float density)
    {
        var rig = new Rig(gpu, density);
        rig.Press();
        float w = rig.Width, h = rig.Height, e = density == 1 ? 1 : 1 / density;
        (float X, float Y)[] inside = [(0, 45), (105, 0), (0, 0), (w - e, 45), (105, h - e), (w - e, h - e), (0, h - e), (w - 0.01f, 45), (105, h - 0.01f)];
        (float X, float Y)[] outside =
        [
            (-e, 45), (-0.01f, 45), (-40, 45), (-3000, 45), (105, -e), (105, -0.01f), (105, -3000),
            (w, 45), (w + 0.5f, 45), (w + 3000, 45), (105, h), (105, h + 3000), (-1, -1), (w, -1), (-1, h), (w, h),
        ];
        foreach (var (x, y) in inside)
            Assert.False(Assert.Single(rig.Send(Move(x, y))).IsOutside, $"inside at {x}, {y}");
        foreach (var (x, y) in outside)
        {
            Assert.True(Assert.Single(rig.Send(Move(x, y))).IsOutside, $"outside at {x}, {y}");
            Assert.False(Assert.Single(rig.Send(Move(105, 45))).IsOutside); // back inside
        }
    }

    [Theory, MemberData(nameof(Drivers))]
    public void The_cell_is_what_it_always_was(bool gpu)
    {
        var rig = new Rig(gpu); // 807 x 511
        rig.Press();
        (float X, float Y, int Column, int Row, bool Outside)[] expected =
        [
            (0, 45, 0, 2, false), (-1, 45, 0, 2, true), (-900, 45, 0, 2, true),
            (105, 0, 10, 0, false), (105, -1, 10, 0, true), (105, -900, 10, 0, true),
            (799, 45, 79, 2, false), (800, 45, 80, 2, false), (806, 45, 80, 2, false), (807, 45, 80, 2, true), (1000, 45, 100, 2, true),
            (105, 499, 10, 24, false), (105, 510, 10, 25, false), (105, 511, 10, 25, true), (105, 700, 10, 35, true),
        ];
        foreach (var (x, y, column, row, outside) in expected)
            Assert.Equal([new(Events.evMouseMove, new TPoint(column, row), Moved | (outside ? Outside : 0), 1)], rig.Send(Move(x, y)));
    }

    [Theory, MemberData(nameof(Drivers))]
    public void The_size_is_the_windows_not_the_drawables_and_follows_a_resize(bool gpu)
    {
        var rig = new Rig(gpu, 2);
        rig.Press();
        Assert.False(Assert.Single(rig.Send(Move(rig.Width - 1, 45))).IsOutside);
        Assert.True(Assert.Single(rig.Send(Move(rig.Width + 1, 45))).IsOutside); // well inside the drawable's number of pixels

        rig.Scale(SdlDisplayScale.Create(1920, 1009, 3840, 2018, 2)); // maximized
        Assert.False(Assert.Single(rig.Send(Move(1919, 1008))).IsOutside);
        Assert.True(Assert.Single(rig.Send(Move(1920, 45))).IsOutside);
        rig.Scale(SdlDisplayScale.Create(400, 300, 400, 300, 1)); // a smaller window on another display
        Assert.True(Assert.Single(rig.Send(Move(400, 45))).IsOutside);
        Assert.False(Assert.Single(rig.Send(Move(399, 45))).IsOutside);
        rig.Scale(SdlDisplayScale.Create(0, 0, 0, 0, 1)); // unknown, or minimized: nothing is claimed
        Assert.False(Assert.Single(rig.Send(Move(-50, 45))).IsOutside);
    }

    // ── gestures ────────────────────────────────────────────────────────────

    [Theory, MemberData(nameof(Drivers))]
    public void Leaving_and_returning_are_both_reported_although_the_cell_is_the_same(bool gpu)
    {
        var rig = new Rig(gpu);
        rig.Press();
        var cell = new TPoint(0, 2);
        MouseSeen inside = new(Events.evMouseMove, cell, Moved, 1), outside = inside with { Flags = Moved | Outside };
        Assert.Equal([inside], rig.Send(Move(1, 45)));
        Assert.Equal([outside], rig.Send(Move(-1, 45)));
        Assert.Equal([inside], rig.Send(Move(1, 45)));
        // In one drain as well, while motion on one side is still joined.
        Assert.Equal([inside, outside, inside, outside],
            rig.Send(Move(2, 45), Move(1, 45), Move(-1, 45), Move(-9, 45), Move(-2, 45), Move(3, 45), Move(-1, 45)));
        Assert.Equal([outside], rig.Send(Move(-5, 45), Move(-6, 45), Move(-7, 45)));
        // The release in the same drain comes after them.
        Assert.Equal([inside, new(Events.evMouseUp, cell, 0, 0)], rig.Send(Move(1, 45), Up(1, 45)));
    }

    [Theory, MemberData(nameof(Drivers))]
    public void A_release_says_where_it_happened_and_leaves_nothing_behind(bool gpu)
    {
        var rig = new Rig(gpu);
        rig.Press();
        rig.Send(Move(rig.Width + 5, 45));
        MouseSeen up = Assert.Single(rig.Send(Up(rig.Width + 5, 45)));
        Assert.Equal((Events.evMouseUp, Outside, (byte)0), (up.What, up.Flags, up.Buttons));

        // Without a button the pointer is not captured, wherever SDL says it is.
        Assert.Equal(Moved, Assert.Single(rig.Send(Move(-5, 45))).Flags);
        Assert.Equal(0u, Assert.Single(rig.Send(Up(-5, 45))).Flags); // of a press that was not seen
        // The next gesture begins clean, also with a press that SDL reports beyond the edge.
        Assert.Equal((Events.evMouseDown, 0u), Assert.Single(rig.Send(Down(-1, 45))) is var down ? (down.What, down.Flags) : default);
        Assert.Equal(0u, Assert.Single(rig.Send(Up(0, 45))).Flags); // the last pixel inside
    }

    [Theory, MemberData(nameof(Drivers))]
    public void Any_held_button_captures_until_the_last_one_is_up(bool gpu)
    {
        var rig = new Rig(gpu);
        rig.Press(3);
        Assert.True(Assert.Single(rig.Send(Move(-5, 45))).IsOutside);
        MouseSeen second = Assert.Single(rig.Send(Down(-5, 65)));    // the queue makes a movement of it, as always
        Assert.Equal((Events.evMouseMove, Moved | Outside), (second.What, second.Flags));
        Assert.True(Assert.Single(rig.Send(Up(-5, 65))).IsOutside);
        Assert.Equal((byte)Events.mbRightButton, Assert.Single(rig.Send(Move(-6, 65))) is { IsOutside: true } held ? held.Buttons : (byte)0);
        // The queue takes the buttons for up after any release; the next press is one, and never outside.
        Rig.Clear();
        Assert.Equal((Events.evMouseDown, 0u), Assert.Single(rig.Send(Down(-6, 65))) is var down ? (down.What, down.Flags) : default);
        rig.Send(Up(-6, 65));
        Assert.True(Assert.Single(rig.Send(Up(-6, 65, 3))).IsOutside);
        Assert.False(Assert.Single(rig.Send(Move(-6, 65))).IsOutside);
    }

    [Theory, MemberData(nameof(Drivers))]
    public void An_auto_event_has_the_boundary_of_its_own_position(bool gpu)
    {
        TEventQueue.RepeatDelay = 0;
        var rig = new Rig(gpu);
        rig.Press();
        rig.Send(Move(-5, 45));
        MouseSeen auto = Assert.Single(rig.Send(Down(-5, 45, 3)));
        Assert.Equal((Events.evMouseAuto, Outside), (auto.What, auto.Flags));
        rig.Send(Move(5, 45));
        auto = Assert.Single(rig.Send(Down(5, 45, 2)));
        Assert.Equal((Events.evMouseAuto, 0u), (auto.What, auto.Flags));
    }

    [Theory, MemberData(nameof(Drivers))]
    public void The_wheel_a_double_click_and_the_modifiers_are_untouched(bool gpu)
    {
        var rig = new Rig(gpu);
        rig.Press();
        rig.Send(Move(-5, 45));
        SDL3.SDL.Event wheel = default;
        wheel.Type = (uint)SDL3.SDL.EventType.MouseWheel;
        (wheel.Wheel.Y, wheel.Wheel.MouseX, wheel.Wheel.MouseY) = (1, -5, 45);
        Assert.Equal((Events.evMouseWheel, Events.meWheelUp), Assert.Single(rig.Send(wheel)) is var seen ? (seen.What, seen.Flags) : default);
        rig.Send(Up(5, 45));
        Assert.Equal(Events.meDoubleClick, Assert.Single(rig.Send(Down(105, 45, clicks: 2))).Flags);
    }

    [Theory, MemberData(nameof(Drivers))]
    public void Losing_the_focus_claims_nothing_and_a_later_position_is_judged_by_itself(bool gpu)
    {
        var rig = new Rig(gpu);
        rig.Press();
        rig.Send(Move(-5, 45));
        SDL3.SDL.Event lost = default;
        lost.Type = (uint)SDL3.SDL.EventType.WindowFocusLost;
        Assert.Empty(rig.Send(lost));
        // SDL ends a lost capture with a release at the last position it knows; without capture it keeps the pointer in the window.
        Assert.True(Assert.Single(rig.Send(Up(-5, 45))).IsOutside);
        Assert.False(Assert.Single(rig.Send(Move(0, 45))).IsOutside);

        rig.Press();
        rig.Send(Move(-5, 45));
        rig.Driver.Shutdown();
        Assert.False(rig.Boundary.ReportsPointerOutside);
        Assert.DoesNotContain(rig.Send(Move(-5, 45), Up(-5, 45)), e => e.IsOutside);
    }

    private sealed class EndedDrag(float x, float y) : ISdlFileDragNative
    {
        private byte _buttons = (byte)Events.mbLeftButton;
        public bool IsSupported => true;
        public bool IsThreadSuitable => true;
        public SdlDragPointer Pointer(IntPtr window) => new(x, y, _buttons);
        public FileDragResult Run(string[] files, FileDragEffects allowed)
        {
            _buttons = 0;
            return new(FileDragStatus.Dropped, FileDragEffects.Copy);
        }
        public void Synchronize(IntPtr window) { }
    }

    [WindowsTheory]
    [InlineData(false, -200f, true)]
    [InlineData(true, -200f, true)]
    [InlineData(false, 205f, false)]
    [InlineData(true, 205f, false)]
    public void The_release_after_a_file_drag_says_where_the_files_were_dropped(bool gpu, float x, bool outside)
    {
        var rig = new Rig(gpu);
        SdlFileDrag drag = (rig.Driver as SDLDriver)?.FileDragForTesting ?? ((SDLGpuDriver)rig.Driver).FileDragForTesting;
        drag.Native = new EndedDrag(x, 45);
        rig.Press();
        rig.Send(Move(-1, 45));
        ((IFileDragDriver)rig.Driver).StartFileDrag([typeof(SdlPointerBoundaryTests).Assembly.Location]);
        MouseSeen up = Assert.Single(Rig.Read());
        Assert.Equal((Events.evMouseUp, outside), (up.What, up.IsOutside));
        Assert.False(Assert.Single(rig.Send(Move(-1, 45))).IsOutside);
        rig.Press();
        Assert.True(Assert.Single(rig.Send(Move(-1, 45))).IsOutside);
    }

    // ── capability ──────────────────────────────────────────────────────────

    [Theory, MemberData(nameof(Drivers))]
    public void Only_a_driver_with_its_own_open_window_has_it(bool gpu)
    {
        IDriver driver = gpu ? new SDLGpuDriver() : new SDLDriver();
        Assert.False(((IPointerBoundaryDriver)driver).ReportsPointerOutside);
        Assert.True(new Rig(gpu).Boundary.ReportsPointerOutside);
    }

    private sealed class NoHost : ISdlGpuHost
    {
        public IntPtr Window => 0;
        public IntPtr Device => 0;
        public bool ProvidesShaderCross => false;
        public SdlHostedArea Area => default;
        public void Pump() { }
        public void Wait(int timeoutMilliseconds, WaitHandle wake) { }
    }

    [Fact]
    public void In_the_window_of_a_host_there_is_no_such_event()
    {
        var rig = new Rig(gpu: true, host: new NoHost());
        Assert.False(rig.Boundary.ReportsPointerOutside);
        rig.Press();
        Assert.False(Assert.Single(rig.Send(Move(-5, 45))).IsOutside);
    }

    [Theory]
    [InlineData("windows", true, true)]
    [InlineData("windows", false, false)]
    [InlineData("cocoa", true, true)]
    [InlineData("cocoa", false, false)]
    [InlineData("x11", true, true)]
    [InlineData("x11", false, false)]
    [InlineData("wayland", true, true)]
    [InlineData("wayland", false, true)]
    [InlineData("offscreen", true, false)]
    [InlineData("dummy", true, false)]
    [InlineData("kmsdrm", true, false)]
    [InlineData(null, true, false)]
    public void It_is_claimed_only_where_SDL_captures_the_pointer(string? videoDriver, bool autoCapture, bool expected) =>
        Assert.Equal(expected, SdlPointerBoundary.CanReport(videoDriver, autoCapture));

    // ── real windows ────────────────────────────────────────────────────────

    private sealed class DragView(TRect bounds) : TView(bounds)
    {
        public List<MouseSeen> Seen { get; } = [];
        public override void HandleEvent(ref TEvent ev)
        {
            base.HandleEvent(ref ev);
            if (ev.What != Events.evMouseDown) return;
            do Seen.Add(new(ev.What, ev.mouse.where, ev.mouse.eventFlags, ev.mouse.buttons));
            while (MouseEvent(ref ev, Events.evMouseMove | Events.evMouseAuto));
            Seen.Add(new(ev.What, ev.mouse.where, ev.mouse.eventFlags, ev.mouse.buttons));
            ClearEvent(ref ev);
        }
    }

    /// <summary>The driver with a real window, an application on it, and <paramref name="input"/>; returns what the view got.</summary>
    private static List<MouseSeen> InApplication(string kind, Action<IntPtr, int, int> input, Action<IPointerBoundaryDriver>? started = null)
    {
        IDriver driver = kind == "renderer"
            ? new SDLDriver { ExtraWindowFlagsForTesting = SDL3.SDL.WindowFlags.Hidden }
            : new SDLGpuDriver { ExtraWindowFlagsForTesting = SDL3.SDL.WindowFlags.Hidden };
        IDriver? previous = TDisplay.driver;
        TProgram? app = null;
        try
        {
            driver.Initialize();
            started?.Invoke((IPointerBoundaryDriver)driver);
            TDisplay.driver = driver;
            TScreen.ScreenBuffer = driver.AllocateScreenBuffer();
            app = new TProgram();
            var view = new DragView(new TRect(2, 2, 40, 10));
            app.Insert(view);
            Rig.Clear();
            IntPtr window = (driver as SDLDriver)?.WindowForTesting ?? ((SDLGpuDriver)driver).WindowForTesting;
            SDL3.SDL.SyncWindow(window); // X11 gives a new window the size of its grid only some time later
            driver.PumpMessages();
            SDL3.SDL.GetWindowSize(window, out int width, out int height);
            SdlDisplayScale scale = (driver as SDLDriver)?.DisplayScale ?? ((SDLGpuDriver)driver).DisplayScale;
            Assert.Equal((width, height), (scale.WindowWidth, scale.WindowHeight));
            Rig.Clear();
            input(window, width, height);
            driver.PumpMessages();
            for (int turn = 0; turn < 50 && view.Seen.LastOrDefault().What != Events.evMouseUp; turn++)
            {
                TEvent ev = default;
                app.GetEvent(ref ev);
                app.HandleEvent(ref ev);
            }
            return view.Seen;
        }
        finally
        {
            app?.ShutDown();
            TDisplay.driver = previous;
            ((IDisposable)driver).Dispose();
            Assert.False(((IPointerBoundaryDriver)driver).ReportsPointerOutside);
        }
    }

    private static readonly bool[] s_gesture = [false, false, true, false, true, false, true, false, true, true];

    // Down, then in and out over each edge, and the release beyond the last one.
    private static (int X, int Y)[] Path(int width, int height) =>
        [(100, 100), (0, 100), (-1, 100), (100, 0), (100, -1), (width - 1, 100), (width, 100), (100, height - 1), (100, height)];

    [Gpu.NativeGpuTheory]
    [InlineData("renderer")]
    [InlineData("gpu")]
    public void SDLs_events_of_a_real_window_reach_a_view(string kind)
    {
        bool reports = false;
        List<MouseSeen> seen = InApplication(kind, (window, width, height) =>
        {
            uint id = SDL3.SDL.GetWindowID(window);
            var path = Path(width, height);
            void Push(SDL3.SDL.Event e) { e.Motion.WindowID = id; Assert.True(SDL3.SDL.PushEvent(ref e), SDL3.SDL.GetError()); }
            Push(Down(path[0].X, path[0].Y));
            foreach (var (x, y) in path[1..]) Push(Move(x, y));
            Push(Up(path[^1].X, path[^1].Y));
        }, driver =>
        {
            reports = driver.ReportsPointerOutside;
            Assert.Equal(SdlPointerBoundary.CanReport(SDL3.SDL.GetCurrentVideoDriver(), true), reports);
            if (!OperatingSystem.IsLinux()) Assert.True(reports);
        });
        Assert.Equal(reports ? s_gesture : new bool[s_gesture.Length], seen.Select(e => e.IsOutside));
    }

    [NativeWindowsTheory, System.Runtime.Versioning.SupportedOSPlatform("windows")]
    [InlineData("renderer")]
    [InlineData("gpu")]
    public void Windows_own_mouse_messages_reach_a_view_through_SDLs_capture(string kind)
    {
        List<MouseSeen> seen = InApplication(kind, (window, width, height) =>
        {
            IntPtr handle = SDL3.SDL.GetPointerProperty(SDL3.SDL.GetWindowProperties(window), SDL3.SDL.Props.WindowWin32HWNDPointer, IntPtr.Zero);
            var path = Path(width, height);
            // The first movement makes SDL ask for the real buttons, so it comes before the press.
            SendMessageW(handle, 0x0200, 0, Position(path[0]));
            SendMessageW(handle, 0x0201, 1, Position(path[0]));
            foreach (var point in path[1..]) SendMessageW(handle, 0x0200, 1, Position(point));
            SendMessageW(handle, 0x0202, 0, Position(path[^1]));
        });
        Assert.Equal(s_gesture, seen.Select(e => e.IsOutside));
        Assert.Equal((Events.evMouseUp, (byte)0), (seen[^1].What, seen[^1].Buttons));
        Assert.Equal(seen[1].Where, seen[2].Where); // the same cell on both sides of the left and of the top edge
        Assert.Equal(seen[3].Where, seen[4].Where);
    }

    private static IntPtr Position((int X, int Y) at) => (IntPtr)(((at.Y & 0xFFFF) << 16) | (at.X & 0xFFFF));

    [LibraryImport("user32.dll")] private static partial IntPtr SendMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
