using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using TSharpVision.Config;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Config;
using TSharpVision.Drivers.SDL.Gpu;

namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>
/// API-05 and API-10 on both SDL drivers, and TV-DND-1 and TV-ICON-1 on real, hidden windows. Nothing here moves the pointer, presses
/// a real button, drops on the desktop or touches the user's clipboard: only messages and drops for the test's own window.
/// </summary>
[Collection("SDL initialization")]
public sealed unsafe partial class SdlDriverLifetimeTests : IDisposable
{
    private sealed class FakeClipboard : IClipboardService
    {
        public bool IsAvailable => true;
        public string? GetText() => null;
        public bool TryGetText(out string text) { text = ""; return false; }
        public bool SetText(string text) => false;
    }

    private readonly IClipboardService _clipboard = ClipboardService.Current;
    private readonly TSharpVisionConfiguration? _configuration = ScreenDriverFactory.Configuration;

    public SdlDriverLifetimeTests()
    {
        ClipboardService.Reset();
        ScreenDriverFactory.Configuration = null;
    }

    public void Dispose()
    {
        ClipboardService.Reset();
        ClipboardService.Current = _clipboard;
        ScreenDriverFactory.Configuration = _configuration;
    }

    private static IDriver Create(string kind) => kind == "renderer"
        ? new SDLDriver { ExtraWindowFlagsForTesting = SDL3.SDL.WindowFlags.Hidden }
        : new SDLGpuDriver { ExtraWindowFlagsForTesting = SDL3.SDL.WindowFlags.Hidden };

    private static IntPtr Window(IDriver driver) => (driver as SDLDriver)?.WindowForTesting ?? ((SDLGpuDriver)driver).WindowForTesting;
    private static SdlFileDrag Drag(IDriver driver) => (driver as SDLDriver)?.FileDragForTesting ?? ((SDLGpuDriver)driver).FileDragForTesting;
    private static bool SdlRuns => SDL3.SDL.WasInit(SDL3.SDL.InitFlags.Video) != 0;

    // ── without a window ────────────────────────────────────────────────────

    [Theory]
    [InlineData("renderer")]
    [InlineData("gpu")]
    public void Disposing_is_shutting_down_any_number_of_times_in_any_state(string kind)
    {
        IDriver driver = Create(kind);
        ((IDisposable)driver).Dispose(); // never started
        if (driver is SDLDriver renderer) renderer.AttachForTest(SdlCellMetrics.ForDensity(8, 16, 1), SdlDisplayScale.Identity, 80, 25);
        else ((SDLGpuDriver)driver).AttachForTest(SdlCellMetrics.ForDensity(8, 16, 1), SdlDisplayScale.Identity, 80, 25);
        Assert.Equal(OperatingSystem.IsWindows() ? FileDragAvailability.RequiresSta : FileDragAvailability.NotSupported,
            ((IFileDragDriver)driver).FileDragAvailability); // attached, on a thread of the test runner
        ((IDisposable)driver).Dispose();
        if (OperatingSystem.IsWindows()) Assert.Equal(FileDragAvailability.NotInitialized, ((IFileDragDriver)driver).FileDragAvailability);
        using var signal = new ManualResetEvent(false);
        Assert.Throws<ObjectDisposedException>(() => ((IIdleWaitDriver)driver).WaitForEvent(0, signal));
        ((IDisposable)driver).Dispose();
        driver.Shutdown();
    }

    [Theory]
    [InlineData("renderer")]
    [InlineData("gpu")]
    public void A_failed_start_leaves_the_clipboard_as_it_was(string kind)
    {
        IClipboardService before = ClipboardService.Current;
        for (int i = 0; i < 2; i++)
        {
            IDriver driver = Create(kind);
            Action fails = () => throw new InvalidOperationException("no video");
            Assert.ThrowsAny<InvalidOperationException>(() =>
            {
                if (driver is SDLDriver renderer) renderer.Initialize(fails); else ((SDLGpuDriver)driver).Initialize(fails);
            });
            Assert.Same(before, ClipboardService.Current);
            ((IDisposable)driver).Dispose();
            Assert.Same(before, ClipboardService.Current);
            before = new FakeClipboard();
            ClipboardService.Current = before;
        }
    }

    // ── real windows ────────────────────────────────────────────────────────

    private static void OnStaThread(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() => failure = Record.Exception(test));
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Gpu.NativeGpuTheory]
    [InlineData("renderer")]
    [InlineData("gpu")]
    public void Dispose_closes_the_window_and_the_same_driver_can_start_again(string kind)
    {
        IDriver driver = Create(kind);
        for (int run = 0; run < 3; run++)
        {
            driver.Initialize();
            Assert.True(SdlRuns);
            Assert.NotEqual(IntPtr.Zero, Window(driver));
            Assert.IsNotType<NullClipboardService>(ClipboardService.Current);
            driver.PumpMessages();
            ((IDisposable)driver).Dispose();
            Assert.False(SdlRuns);
            Assert.Equal(IntPtr.Zero, Window(driver));
            Assert.IsType<NullClipboardService>(ClipboardService.Current);
            ((IDisposable)driver).Dispose();
        }
    }

    [Gpu.NativeGpuTheory]
    [InlineData("renderer")]
    [InlineData("gpu")]
    public void Dispose_on_another_thread_is_refused_like_Shutdown(string kind)
    {
        IDriver driver = Create(kind);
        driver.Initialize();
        try
        {
            Exception? thrown = null;
            FileDragAvailability availability = default;
            var thread = new Thread(() =>
            {
                thrown = Record.Exception(((IDisposable)driver).Dispose);
                availability = ((IFileDragDriver)driver).FileDragAvailability;
            });
            thread.Start();
            thread.Join();
            Assert.IsType<InvalidOperationException>(thrown);
            Assert.True(SdlRuns);
            if (OperatingSystem.IsWindows()) Assert.Equal(FileDragAvailability.WrongThread, availability);
        }
        finally { ((IDisposable)driver).Dispose(); }
    }

    [Gpu.NativeGpuTheory]
    [InlineData("renderer")]
    [InlineData("gpu")]
    public void A_clipboard_of_the_application_survives_runs_and_a_reset_brings_SDLs_back(string kind)
    {
        var chosen = new FakeClipboard();
        ClipboardService.Current = chosen;
        IDriver driver = Create(kind);
        for (int run = 0; run < 2; run++)
        {
            driver.Initialize();
            Assert.Same(chosen, ClipboardService.Current);
            driver.Shutdown();
            Assert.Same(chosen, ClipboardService.Current);
        }
        ClipboardService.Reset();
        driver.Initialize();
        Assert.IsNotType<NullClipboardService>(ClipboardService.Current);
        Assert.NotSame(chosen, ClipboardService.Current);
        ClipboardService.Current = chosen; // while it runs
        ((IDisposable)driver).Dispose();
        Assert.Same(chosen, ClipboardService.Current);
    }

    [Gpu.NativeGpuTheory]
    [InlineData("renderer")]
    [InlineData("gpu")]
    public void The_icon_is_set_once_in_each_run_and_only_when_there_is_one(string kind)
    {
        int set = 0;
        SdlNativeCalls.ObserverForTesting = call => set += call == "SDL_SetWindowIcon" ? 1 : 0;
        try
        {
            IDriver driver = Create(kind);
            driver.Initialize();
            IntPtr none = Icon(driver);
            driver.Shutdown();
            Assert.Equal(0, set);

            var section = ScreenDriverFactory.RegisterConfigSection<SdlDriverConfiguration>();
            section.WindowIcon = SdlWindowIcon.FromPng([.. new[] { 16, 32, 48, 256 }.Select(size => SdlWindowIconTests.Png(SdlWindowIconTests.Image(size)))]);
            for (int run = 1; run <= 3; run++)
            {
                driver.Initialize();
                Assert.Equal(run, set);
                if (OperatingSystem.IsWindows())
                {
                    Assert.NotEqual(IntPtr.Zero, Icon(driver));
                    Assert.NotEqual(none, Icon(driver));
                    int large = GetSystemMetrics(11); // SM_CXICON: Windows brings SDL's image to this size
                    Assert.Equal((large, large), IconSize(Icon(driver)));
                }
                driver.PumpMessages();
                if (driver is IPresentationThemeService themes)
                {
                    IntPtr icon = Icon(driver);
                    foreach (string theme in new[] { "modern-light", "modern-dark", "classic" }) { themes.Apply(theme); driver.PumpMessages(); }
                    Assert.Equal(icon, Icon(driver));
                    Assert.Equal(run, set);
                }
                ((IDisposable)driver).Dispose();
            }
            ScreenDriverFactory.Configuration = null; // another application
            driver.Initialize();
            Assert.Equal(3, set);
            Assert.Equal(none, Icon(driver));
            driver.Shutdown();
        }
        finally { SdlNativeCalls.ObserverForTesting = null; }
    }

    // Windows' own drag loop, cancelled at its first question: nothing is ever offered to, or dropped on, another window.
    [SupportedOSPlatform("windows")]
    private sealed class CancelledDrag : ISdlFileDragNative
    {
        private readonly WindowsFileDrag _windows = new();
        private static GUITHREADINFO s_info = new() { Size = sizeof(GUITHREADINFO) };
        public byte Buttons = (byte)Events.mbLeftButton;
        public int Queries;
        public Action? During;
        public bool IsSupported => true;
        public bool IsThreadSuitable => _windows.IsThreadSuitable;
        public SdlDragPointer Pointer(IntPtr window) => _windows.Pointer(window) with { Buttons = Buttons };
        public void Synchronize(IntPtr window) => _windows.Synchronize(window);
        public FileDragResult Run(string[] files, FileDragEffects allowed)
        {
            _windows.ContinueForTesting = (_, _) =>
            {
                During?.Invoke();
                Queries++;
                return WindowsFileDrag.DRAGDROP_S_CANCEL;
            };
            // OLE asks at the first mouse message. The real mouse stands still, so its own capture window gets one posted.
            using var ended = new ManualResetEventSlim();
            uint loop = GetCurrentThreadId();
            var mouse = new Thread(() =>
            {
                var info = new GUITHREADINFO { Size = sizeof(GUITHREADINFO) };
                while (!ended.Wait(20))
                    if (GetGUIThreadInfo(loop, ref info) && info.Capture != IntPtr.Zero) PostMessageW(info.Capture, WM_MOUSEMOVE, 1, 0);
            });
            mouse.Start();
            During += () => { Assert.True(GetGUIThreadInfo(loop, ref s_info)); Assert.NotEqual(IntPtr.Zero, s_info.Capture); };
            try { return _windows.Run(files, allowed); }
            finally
            {
                Buttons = 0;
                ended.Set();
                mouse.Join();
            }
        }
    }

    [NativeWindowsTheory, SupportedOSPlatform("windows")]
    [InlineData("renderer")]
    [InlineData("gpu")]
    public void Windows_own_drag_loop_runs_repeatedly_and_SDL_knows_afterwards_that_the_button_is_up(string kind) => OnStaThread(() =>
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("sv_drag_");
        string[] files = [Path.Combine(folder.FullName, "příklad 1.txt"), Path.Combine(folder.FullName, "two.txt")];
        foreach (string file in files) File.WriteAllText(file, "synthetic");
        IDriver driver = Create(kind);
        try
        {
            driver.Initialize();
            driver.PumpMessages();
            IntPtr handle = Handle(driver);
            for (int round = 0; round < 3; round++)
            {
                var native = new CancelledDrag();
                native.During = () => Assert.Equal(FileDragAvailability.Busy, ((IFileDragDriver)driver).FileDragAvailability);
                Drag(driver).Native = native;
                Queued();
                SendMessageW(handle, WM_LBUTTONDOWN, 1, Point(35, 40 + round));
                driver.PumpMessages();
                Assert.Contains(Queued(), e => e.What == Events.evMouseDown);
                Assert.NotEqual(0u, (uint)SDL3.SDL.GetMouseState(out _, out _));

                Assert.Equal(FileDragStatus.Cancelled, ((IFileDragDriver)driver).StartFileDrag(files, FileDragEffects.Copy | FileDragEffects.Link).Status);
                Assert.Equal(1, native.Queries);
                Assert.NotEqual("0", SDL3.SDL.GetHint(SDL3.SDL.Hints.MouseAutoCapture)); // as before
                Assert.Equal(Events.evMouseUp, Assert.Single(Queued(), e => e.What != Events.evMouseMove).What);
                Assert.Equal(0u, (uint)SDL3.SDL.GetMouseState(out _, out _));
                driver.PumpMessages();
                Assert.DoesNotContain(Queued(), e => e.What is Events.evMouseUp or Events.evMouseDown);
            }
            Assert.All(files, file => Assert.Equal("synthetic", File.ReadAllText(file)));
        }
        finally
        {
            ((IDisposable)driver).Dispose();
            folder.Delete(recursive: true);
        }
    });

    [NativeWindowsTheory, SupportedOSPlatform("windows")]
    [InlineData("renderer")]
    [InlineData("gpu")]
    public void The_shells_data_dropped_on_the_real_window_arrives_as_one_drop(string kind) => OnStaThread(() =>
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("sv_drop_"), other = Directory.CreateTempSubdirectory("sv_drop_");
        // Two folders, and not in alphabetical order: the order is the caller's.
        string[] files = [Path.Combine(other.FullName, "žluťoučký 日本.txt"), Path.Combine(folder.FullName, "b c.txt"), Path.Combine(folder.FullName, "a.txt")];
        foreach (string file in files) File.WriteAllText(file, "synthetic");
        IDriver driver = Create(kind);
        IDriver? previous = TDisplay.driver;
        TProgram? app = null;
        try
        {
            driver.Initialize();
            TDisplay.driver = driver;
            TScreen.ScreenBuffer = driver.AllocateScreenBuffer();
            app = new TProgram();
            var drops = new List<FilesDroppedEventArgs>();
            ((IFileDropDriver)driver).FilesDropped += (_, e) => drops.Add(e);
            IntPtr target = GetPropW(Handle(driver), "OleDropTargetInterface");
            Assert.NotEqual(IntPtr.Zero, target); // SDL's: the thread is an STA
            IntPtr data = WindowsFileDrag.CreateDataObject(files);
            try
            {
                for (int round = 1; round <= 2; round++)
                {
                    var point = new POINT { X = 60, Y = 50 };
                    ClientToScreen(Handle(driver), ref point);
                    void** table = *(void***)target;
                    uint effect = 1 | 4;
                    // A drag that comes and goes, then one that drops.
                    var enter = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, POINT, uint*, int>)table[3];
                    var leave = (delegate* unmanaged[Stdcall]<IntPtr, int>)table[5];
                    var drop = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, POINT, uint*, int>)table[6];
                    Assert.Equal(0, enter(target, data, 1, point, &effect));
                    Assert.Equal(0, leave(target));
                    Assert.Equal(0, enter(target, data, 1, point, &effect));
                    Assert.Equal(1u, effect); // SDL offers to copy, nothing else
                    Assert.Equal(0, drop(target, data, 0, point, &effect));
                    for (int turn = 0; turn < 20 && drops.Count < round; turn++)
                    {
                        TEvent ev = default;
                        app.GetEvent(ref ev);
                    }
                    Assert.Equal(round, drops.Count);
                    Assert.Equal(files, drops[^1].Paths);
                    TPoint cell = (driver as SDLDriver)?.WindowToCellForTest(60, 50) ?? ((SDLGpuDriver)driver).WindowToCellForTest(60, 50);
                    Assert.Equal(cell, drops[^1].Position);
                }
            }
            finally { Marshal.Release(data); }
        }
        finally
        {
            app?.ShutDown();
            TDisplay.driver = previous;
            ((IDisposable)driver).Dispose();
            folder.Delete(recursive: true);
            other.Delete(recursive: true);
        }
    });

    // ── Windows ─────────────────────────────────────────────────────────────

    private const uint WM_GETICON = 0x007F, WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201;

    private static List<TEvent> Queued()
    {
        var queue = (Queue<TEvent>)typeof(TEventQueue).GetField("_queue", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        List<TEvent> events = [.. queue];
        queue.Clear();
        return events;
    }

    private static IntPtr Point(int x, int y) => (y << 16) | x;

    private static IntPtr Handle(IDriver driver) =>
        SDL3.SDL.GetPointerProperty(SDL3.SDL.GetWindowProperties(Window(driver)), SDL3.SDL.Props.WindowWin32HWNDPointer, IntPtr.Zero);

    private static IntPtr Icon(IDriver driver) => OperatingSystem.IsWindows() ? SendMessageW(Handle(driver), WM_GETICON, 1, 0) : 0;

    private static (int Width, int Height) IconSize(IntPtr icon)
    {
        Assert.True(GetIconInfo(icon, out ICONINFO info));
        BITMAP bitmap;
        Assert.NotEqual(0, GetObjectW(info.Color, sizeof(BITMAP), &bitmap));
        DeleteObject(info.Color);
        DeleteObject(info.Mask);
        return (bitmap.Width, bitmap.Height);
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct ICONINFO { public int Icon, HotspotX, HotspotY; public IntPtr Mask, Color; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAP { public int Type, Width, Height, WidthBytes; public ushort Planes, BitsPixel; public IntPtr Bits; }

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO { public int Size, Flags; public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret; public int Left, Top, Right, Bottom; }

    [LibraryImport("kernel32.dll")] private static partial uint GetCurrentThreadId();
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool PostMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [LibraryImport("user32.dll")] private static partial IntPtr SendMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial IntPtr GetPropW(IntPtr window, string name);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool ClientToScreen(IntPtr window, ref POINT point);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetIconInfo(IntPtr icon, out ICONINFO info);
    [LibraryImport("user32.dll")] private static partial int GetSystemMetrics(int index);
    [LibraryImport("gdi32.dll")] private static partial int GetObjectW(IntPtr handle, int size, void* data);
    [LibraryImport("gdi32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteObject(IntPtr handle);
}

internal sealed class NativeWindowsTheoryAttribute : TheoryAttribute
{
    public NativeWindowsTheoryAttribute() => Skip = OperatingSystem.IsWindows()
        ? Gpu.NativeGpuFactAttribute.SkipReason(macOS: false, Environment.GetEnvironmentVariable(Gpu.NativeGpuFactAttribute.EnvironmentVariable))!
        : "Windows only.";
}
