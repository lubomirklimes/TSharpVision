// Records what an application sees when the pointer is dragged out of its window, through the public API only.
//
//   PointerConsumer null                 no window: synthetic events reach the view; the driver does not have the capability
//   PointerConsumer gpu|sdl              open a window and drag by hand; Alt+X ends
//   PointerConsumer gpu|sdl --auto       Windows: moves the REAL pointer for about ten seconds, checks and ends
//   ... --maximized                      the same in a maximized window; sides at the edge of the desktop cannot be left
//   ... --log FILE                       where the trace goes as well
//
// Exit codes: 0 passed or nothing to check, 1 a check failed, 3 the automatic run could not use the desktop.
using System.Runtime.InteropServices;
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL;
using TSharpVision.Drivers.SDL.Gpu;

internal static class Program
{
#if BASELINE
    public const uint Outside = 0x40;
    public static bool Reports => false;
#else
    public const uint Outside = Events.meOutside;
    // The discovery an application needs: no reflection, and false for a driver without the interface.
    public static bool Reports => TDisplay.driver is IPointerBoundaryDriver { ReportsPointerOutside: true };
#endif

    private static readonly List<string> s_log = [];
    public static bool Failed { get; private set; }
    public static bool Unusable { get; set; }

    public static void Note(string text) { lock (s_log) s_log.Add(text); }

    public static void Check(bool ok, string what)
    {
#if BASELINE
        Note($"baseline, {(ok ? "holds" : "does not hold")}: {what}");
#else
        Note($"{(ok ? "ok" : "FAILED")}: {what}");
        Failed |= !ok;
#endif
    }

    [STAThread]
    private static int Main(string[] args)
    {
        string kind = args.FirstOrDefault(a => !a.StartsWith('-')) ?? "gpu";
        bool auto = args.Contains("--auto"), maximized = args.Contains("--maximized");
        int log = Array.IndexOf(args, "--log");
        Note($"{RuntimeInformation.FrameworkDescription} dynamicCode={System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported} " +
            $"{RuntimeInformation.OSDescription} driver={kind} backend={Environment.GetEnvironmentVariable("TSHARPVISION_SDLGPU_BACKEND") ?? "default"} " +
            $"TSharpVision={typeof(TView).Assembly.GetName().Version}");
        string title = "Pointer consumer " + Environment.ProcessId;
        TSharpVisionRuntime.UseDriver(() => kind switch { "gpu" => new SDLGpuDriver(), "sdl" => new SDLDriver(), _ => new NullDriver() });
        int code = TSharpVisionRuntime.Run(() =>
        {
            var app = new App();
            Note($"grid={TScreen.ScreenWidth}x{TScreen.ScreenHeight} reportsPointerOutside={Reports}");
            if (kind == "null") app.Synthetic();
            else if (auto && OperatingSystem.IsWindows()) new Thread(() => Pointer.Drive(app, title, maximized)) { IsBackground = true }.Start();
            return app;
        }, title);
        Check(code == 0, $"exit code {code}");
        Note(Unusable ? "pointer consumer: NOT RUN" : Failed ? "pointer consumer: FAILED" : "pointer consumer: ok");
        if (log >= 0) File.WriteAllLines(args[log + 1], s_log);
        foreach (string line in s_log) Console.WriteLine(line);
        return Failed ? 1 : Unusable ? 3 : 0;
    }
}

/// <summary>One mouse event, as the event loop of the application got it.</summary>
internal readonly record struct Seen(ushort What, TPoint Where, byte Buttons, uint Flags)
{
    public bool IsOutside => (Flags & Program.Outside) != 0;
    public override string ToString() => $"{What switch
    {
        Events.evMouseDown => "down",
        Events.evMouseUp => "up",
        Events.evMouseMove => "move",
        Events.evMouseAuto => "auto",
        _ => $"0x{What:X}",
    },-4} cell=({Where.x},{Where.y}) buttons={Buttons} flags=0x{Flags:X2}{(IsOutside ? " OUTSIDE" : "")}";
}

internal sealed class App : TApplication
{
    public List<Seen> Log { get; } = [];
    public Row Files { get; }

    public App()
    {
        var window = new TWindow(new TRect(10, 4, 60, 14), "Files", 0);
        window.Insert(Files = new Row(new TRect(2, 2, 40, 6)));
        DeskTop!.Insert(window);
    }

    protected override int GetIdleWaitTimeout() => 10;

    private volatile int _idle;

    public override void Idle()
    {
        base.Idle();
        _idle++;
    }

    /// <summary>From another thread: waits until the application has read everything that had been sent to it.</summary>
    public void Settle()
    {
        Thread.Sleep(20); // the system delivers the input
        int before = _idle;
        for (int i = 0; i < 400 && _idle < before + 3; i++) Thread.Sleep(5);
        if (_idle < before + 3) throw new OperationCanceledException("the application does not answer");
    }

    // Every loop of the application reads its events here, also those of a drag, a menu or a window that is moved.
    public override void GetEvent(ref TEvent ev)
    {
        base.GetEvent(ref ev);
        if ((ev.What & Events.evMouse) == 0) return;
        var seen = new Seen(ev.What, ev.mouse.where, ev.mouse.buttons, ev.mouse.eventFlags);
        lock (Log)
        {
            if (Log.Count != 0 && Log[^1] == seen) return;
            Log.Add(seen);
        }
        Program.Note("  " + seen);
    }

    public void Synthetic()
    {
        TPoint row = Files.MakeGlobal(new TPoint(1, 1));
        void Add(ushort what, byte buttons, uint flags)
        {
            TEvent ev = default;
            ev.What = what;
            (ev.mouse.where, ev.mouse.buttons, ev.mouse.eventFlags) = (row, buttons, flags);
            TEventQueue.Enqueue(ev);
        }
        Program.Check(!Program.Reports, "a driver without a window does not have the capability");
        Add(Events.evMouseDown, 1, 0);
        Add(Events.evMouseMove, 1, Program.Outside | Events.meMouseMoved);
        Add(Events.evMouseMove, 1, Events.meMouseMoved);
        Add(Events.evMouseMove, 1, Program.Outside | Events.meMouseMoved);
        Add(Events.evMouseUp, 0, Program.Outside);
        TEvent quit = default;
        quit.What = Events.evCommand;
        quit.message.command = Views.cmQuit;
        TEventQueue.Enqueue(quit);
        Files.Released = () =>
        {
            lock (Log) Program.Check(Log.Select(e => e.IsOutside).SequenceEqual([false, true, false, true, true]), "leaving, returning and the release arrive");
            Program.Check(Files.Starts == 1, "one start for the press");
        };
    }
}

/// <summary>What a file manager does: a press on it that leaves the window starts one drag to other applications.</summary>
internal sealed class Row(TRect bounds) : TView(bounds)
{
    public int Starts { get; private set; }
    public Action? Released { get; set; }

    public override void Draw() { for (int y = 0; y < size.y; y++) WriteStr(0, y, $"file {y}: drag me out".PadRight(size.x), 1); }

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        if (ev.What != Events.evMouseDown || (ev.mouse.buttons & Events.mbLeftButton) == 0) return;
        bool started = false;
        while (MouseEvent(ref ev, Events.evMouseMove | Events.evMouseAuto))
        {
            if (started || (ev.mouse.eventFlags & Program.Outside) == 0) continue;
            started = true; // here an application calls IFileDragDriver.StartFileDrag, once
            Starts++;
            Program.Note("  START");
        }
        Released?.Invoke();
        ClearEvent(ref ev);
    }
}

/// <summary>The real pointer and the real left button, on the window of this process only.</summary>
internal static unsafe partial class Pointer
{
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public int Type, Padding, X, Y, Data, Flags, Time; public IntPtr Extra; }
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial IntPtr FindWindowW(string? type, string title);
    [LibraryImport("user32.dll")] private static partial int ClientToScreen(IntPtr window, ref POINT point);
    [LibraryImport("user32.dll")] private static partial int GetClientRect(IntPtr window, out RECT rect);
    [LibraryImport("user32.dll")] private static partial int SetCursorPos(int x, int y);
    [LibraryImport("user32.dll")] private static partial int GetCursorPos(out POINT point);
    [LibraryImport("user32.dll")] private static partial IntPtr WindowFromPoint(POINT point);
    [LibraryImport("user32.dll")] private static partial int SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [LibraryImport("user32.dll")] private static partial int ShowWindow(IntPtr window, int command);
    [LibraryImport("user32.dll")] private static partial int SetForegroundWindow(IntPtr window);
    [LibraryImport("user32.dll")] private static partial uint GetDpiForWindow(IntPtr window);
    [LibraryImport("user32.dll")] private static partial int GetSystemMetrics(int index);
    [LibraryImport("user32.dll")] private static partial uint SendInput(uint count, INPUT* inputs, int size);

    private static IntPtr s_window;
    private static bool s_held;

    public static void Drive(App app, string title, bool maximized)
    {
        GetCursorPos(out POINT before);
        try { Run(app, title, maximized); }
        catch (OperationCanceledException ex) { Program.Unusable = true; Program.Note("not run: " + ex.Message); }
        finally
        {
            Button(false);
            SetCursorPos(before.X, before.Y);
            TEvent quit = default;
            quit.What = Events.evCommand;
            quit.message.command = Views.cmQuit;
            TEventQueue.Enqueue(quit);
        }
    }

    private static void Run(App app, string title, bool maximized)
    {
        for (int i = 0; i < 100 && (s_window = FindWindowW(null, title)) == 0; i++) Thread.Sleep(50);
        if (s_window == 0) throw new OperationCanceledException("the window was not found");
        Thread.Sleep(700);
        if (maximized) { ShowWindow(s_window, 3); Thread.Sleep(700); }
        SetWindowPos(s_window, -1, 0, 0, 0, 0, 0x0043); // on top, so that nothing else gets the press
        SetForegroundWindow(s_window);
        Thread.Sleep(300);
        GetClientRect(s_window, out RECT client);
        POINT origin = default;
        ClientToScreen(s_window, ref origin);
        int w = client.Right, h = client.Bottom;
        int cellWidth = w / TScreen.ScreenWidth, cellHeight = h / TScreen.ScreenHeight;
        Program.Note($"client={w}x{h} at ({origin.X},{origin.Y}) dpi={GetDpiForWindow(s_window)} cell={cellWidth}x{cellHeight} " +
            $"desktop={GetSystemMetrics(78)}x{GetSystemMetrics(79)} at ({GetSystemMetrics(76)},{GetSystemMetrics(77)}) maximized={maximized}");
        TPoint cell = app.Files.MakeGlobal(new TPoint(3, 1));
        int x = cell.x * cellWidth + cellWidth / 2, y = cell.y * cellHeight + cellHeight / 2;

        bool At(int cx, int cy) // false: the desktop ends before it
        {
            SetCursorPos(origin.X + cx, origin.Y + cy);
            app.Settle();
            GetCursorPos(out POINT now);
            return now.X == origin.X + cx && now.Y == origin.Y + cy;
        }
        bool Outside() { lock (app.Log) return app.Log.Count != 0 && app.Log[^1].IsOutside; }
        void Press(int cx, int cy)
        {
            At(cx, cy);
            if (WindowFromPoint(new POINT { X = origin.X + cx, Y = origin.Y + cy }) != s_window) throw new OperationCanceledException("another window is in front");
            Button(true);
            app.Settle();
        }

        Program.Check(Program.Reports, "the driver reports the pointer outside");
        (string Name, int InX, int InY, int OutX, int OutY, int Dx, int Dy)[] edges =
            [("left", 0, y, -1, y, -60, 0), ("top", x, 0, x, -1, 0, -60), ("right", w - 1, y, w, y, 60, 0), ("bottom", x, h - 1, x, h, 0, 60)];
        foreach (var e in edges)
        {
            Program.Note($"gesture: {e.Name} edge, released outside");
            int starts = app.Files.Starts;
            Press(x, y);
            At(e.InX, e.InY);
            Program.Check(!Outside(), $"{e.Name}: the last pixel of the window is inside");
            if (!At(e.OutX, e.OutY))
            {
                Program.Note($"NOT AVAILABLE: {e.Name}: the desktop ends at this side of the window");
                Program.Check(!Outside(), $"{e.Name}: nothing is claimed at the edge of the desktop");
                At(x, y);
                Button(false);
                app.Settle();
                continue;
            }
            Program.Check(Outside(), $"{e.Name}: the first pixel beyond is outside");
            At(e.OutX + e.Dx, e.OutY + e.Dy);
            Program.Check(Outside(), $"{e.Name}: farther away as well");
            At(e.InX, e.InY);
            Program.Check(!Outside(), $"{e.Name}: back inside");
            At(e.OutX, e.OutY);
            Program.Check(Outside(), $"{e.Name}: outside again");
            Button(false);
            app.Settle();
            Seen last;
            lock (app.Log) last = app.Log.LastOrDefault(s => s.What == Events.evMouseUp);
            Program.Check(last.IsOutside && last.Buttons == 0, $"{e.Name}: the release is outside");
            Program.Check(app.Files.Starts == starts + 1, $"{e.Name}: one start for the press");
        }
        Program.Note("gesture: left edge, released inside");
        Press(x, y);
        At(-1, y);
        At(0, y);
        Button(false);
        app.Settle();
        Program.Check(!Outside(), "released inside: no flag");
        Program.Note("gesture: without a button");
        At(-1, y);
        At(-40, y);
        At(x, y);
        lock (app.Log) Program.Check(app.Log.TakeLast(2).All(s => !s.IsOutside), "without a button nothing is outside");

        int count = app.Files.Starts;
        foreach (var (name, px, py) in new[] { ("menu bar", w / 2, cellHeight / 2), ("status line", w / 2, h - cellHeight / 2 - h % cellHeight), ("frame", x, 4 * cellHeight + cellHeight / 2 + cellHeight) })
        {
            Program.Note($"gesture: {name}");
            Press(px, py);
            At(-1, py);
            At(px, py);
            Button(false);
            app.Settle();
        }
        Program.Check(app.Files.Starts == count, "a press on the menu bar, the status line or a frame starts nothing");
    }

    private static void Button(bool down)
    {
        if (s_held == down) return;
        s_held = down;
        bool swapped = GetSystemMetrics(23) != 0; // the primary button, whichever it is
        var input = new INPUT { Flags = down ? swapped ? 0x8 : 0x2 : swapped ? 0x10 : 0x4 };
        SendInput(1, &input, sizeof(INPUT));
    }
}
