using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Rendering.Fonts;

namespace TSharpVision.Drivers.SDL.Tests.Gpu;

/// <summary>
/// TV20-R3b: what the driver itself decides about presentation: whether the window can show anything, how long the loop may
/// sleep, and what happens to the layout when a cell is refused. Real window and device; only the window's state flags are
/// replaced, because a test host cannot hold a window minimized or covered in a dependable way.
/// </summary>
[Collection("SDL initialization")]
public sealed class DriverPresentationNativeTests
{
    private sealed class Running : IDisposable
    {
        private readonly IDriver? _previous = TDisplay.driver;
        private readonly (ushort, ushort, ScreenBuffer?) _screen = (TScreen.ScreenWidth, TScreen.ScreenHeight, TScreen.ScreenBuffer);
        public SDLGpuDriver Driver { get; } = new();
        public SDL3.SDL.WindowFlags Flags;
        public SDLGpuRenderer Renderer => Driver.RendererForTesting!;

        public Running()
        {
            TDisplay.driver = Driver;
            Driver.PresentationFlagsForTesting = () => Flags;
            Driver.Initialize();
            (TScreen.ScreenWidth, TScreen.ScreenHeight) = (Driver.GetCols(), Driver.GetRows());
            TScreen.ScreenBuffer = Driver.AllocateScreenBuffer();
            Write(' ');
            Settle();
        }

        /// <summary>One changed cell, as the framework writes it.</summary>
        public void Write(char ch) => Driver.WriteBuf(0, 0, 1, 1, new[] { new TScreenChar(ch, (TColorAttr)0x1F) });

        public void Settle()
        {
            for (int i = 0; i < 20 || Renderer.FrameWaiting && i < 2000; i++) { Driver.PumpMessages(); Thread.Sleep(1); }
            Assert.False(Renderer.FrameWaiting);
        }

        /// <summary>How long the driver lets the loop sleep, up to <paramref name="limit"/>.</summary>
        public long Sleep(int limit)
        {
            using var wake = new ManualResetEvent(false);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Driver.WaitForEvent(limit, wake);
            return clock.ElapsedMilliseconds;
        }

        public void Event(SDL3.SDL.EventType type)
        {
            SDL3.SDL.Event e = default;
            e.Type = (uint)type;
            Driver.DrainForTesting(e);
        }

        public void Dispose()
        {
            Driver.Shutdown();
            TDisplay.driver = _previous;
            (TScreen.ScreenWidth, TScreen.ScreenHeight, TScreen.ScreenBuffer) = _screen;
        }
    }

    [NativeGpuTheory]
    [InlineData(SDL3.SDL.WindowFlags.Minimized, SDL3.SDL.EventType.WindowRestored)]
    [InlineData(SDL3.SDL.WindowFlags.Hidden, SDL3.SDL.EventType.WindowShown)]
    [InlineData(SDL3.SDL.WindowFlags.Occluded, SDL3.SDL.EventType.WindowExposed)]
    public void A_window_that_cannot_be_seen_is_not_drawn_the_loop_sleeps_and_the_newest_frame_follows(
        SDL3.SDL.WindowFlags state, SDL3.SDL.EventType back)
    {
        using var run = new Running();
        run.Flags = state;
        (long presented, long skipped) = (run.Renderer.FramesPresented, run.Renderer.FramesSkipped);
        for (int i = 0; i < 50; i++) { run.Write((char)('A' + i % 26)); run.Driver.PumpMessages(); }
        Assert.Equal((presented, skipped), (run.Renderer.FramesPresented, run.Renderer.FramesSkipped));
        Assert.True(run.Renderer.FrameWaiting);
        Assert.Equal(-1, run.Renderer.WorkDelayMilliseconds);
        // No wake-ups for the waiting frame.
        IdleLoop.AssertSleeps(run.Driver);
        Assert.Equal((presented, skipped), (run.Renderer.FramesPresented, run.Renderer.FramesSkipped));
        Assert.True(run.Renderer.FrameWaiting);

        char newest = '\0';
        run.Renderer.FrameConsumedForTesting = (cells, _) => newest = cells.GetChar(0, 0).Character;
        run.Flags = 0;
        run.Event(back);
        run.Settle();
        Assert.True(run.Renderer.FramesPresented > presented);
        Assert.Equal((char)('A' + 49 % 26), newest);
    }

    [NativeGpuFact]
    public void Work_of_the_renderer_wakes_the_loop_without_an_event_and_does_not_make_it_spin()
    {
        using var run = new Running();
        SDLGpuRenderer r = run.Renderer;
        // A capture is asked for again every millisecond; it stands for any work the renderer still has.
        // One that is done within its first pump leaves nothing to wait for and is asked for again.
        Task<GpuFrameCapture> capture;
        int asked = 0;
        do
        {
            Assert.True(++asked <= 50, "every capture was done at once");
            capture = r.RequestCaptureForTesting(64, 64, TimeSpan.FromSeconds(10));
            run.Write('W');
            run.Driver.PumpMessages();
        }
        while (capture.IsCompleted);
        int passes = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!capture.IsCompleted && clock.Elapsed.TotalSeconds < 10) { run.Sleep(5000); run.Driver.PumpMessages(); passes++; }
        Assert.True(capture.IsCompletedSuccessfully);
        Assert.Equal(GpuPresentOutcome.Presented, r.LastOutcome);
        Assert.True(clock.ElapsedMilliseconds < 2000, "the loop slept over the renderer's work");
        Assert.InRange(passes, 1, 50 + (int)clock.ElapsedMilliseconds * 2);
    }

    /// <summary>
    /// TV20-R3d: the same with a fence that is held back, so that the number of passes does not depend on how fast the GPU is.
    /// SDL on Windows does not wait at all when it is asked for one millisecond; the loop then made some 30 passes in each.
    /// </summary>
    [NativeGpuFact]
    public void A_capture_that_takes_long_is_asked_for_at_most_once_a_millisecond()
    {
        using var run = new Running();
        SDLGpuRenderer r = run.Renderer;
        int queries = 0;
        bool held = true;
        SetCaptureCalls(r, new CaptureGpuCalls
        {
            QueryFence = (device, fence) => { queries++; return !held && SDL3.SDL.QueryGPUFence(device, fence); },
        });
        Task<GpuFrameCapture> capture = r.RequestCaptureForTesting(64, 64, TimeSpan.FromSeconds(10));
        run.Write('W');
        run.Driver.PumpMessages();
        for (int i = 0; i < 20; i++) { run.Sleep(1); run.Driver.PumpMessages(); } // the events of the new window
        Assert.False(capture.IsCompleted);

        queries = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 100; i++) { run.Sleep(5000); run.Driver.PumpMessages(); }
        double elapsed = clock.Elapsed.TotalMilliseconds;
        Assert.Equal(100, queries); // each pass looks at the fence once
        // Each pass waits a millisecond, except one that an event ends. More than half of them would have to be such ones.
        Assert.True(elapsed >= 50, $"100 passes in {elapsed:F1} ms: the loop does not wait between them");
        Assert.True(elapsed < 5000, "the loop slept over the renderer's work");

        held = false;
        for (int i = 0; i < 2000 && !capture.IsCompleted; i++) { run.Sleep(5000); run.Driver.PumpMessages(); }
        Assert.True(capture.IsCompletedSuccessfully);
        Assert.Equal(-1, r.WorkDelayMilliseconds); // and nothing is left that would wake the loop
    }

    private static void SetCaptureCalls(SDLGpuRenderer renderer, CaptureGpuCalls calls) => typeof(SDLGpuRenderer)
        .GetProperty(nameof(SDLGpuRenderer.CaptureCallsForTesting), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
        .SetValue(renderer, calls);

    [NativeGpuFact]
    public void A_refused_density_keeps_the_layout_and_is_not_asked_for_again_until_it_changes()
    {
        using var run = new Running();
        SDLGpuRenderer r = run.Renderer;
        SdlCellMetrics metrics = run.Driver.CellMetrics;
        SdlDisplayScale scale = run.Driver.DisplayScale;
        (ushort columns, ushort rows) = (TScreen.ScreenWidth, TScreen.ScreenHeight);
        int builds = 0;
        r.CellStepForTesting = step => { if (step == "font") { builds++; throw new InvalidOperationException("injected"); } };
        SdlDisplayScale twice = scale with { Density = scale.Density * 2 };

        run.Driver.ApplyDisplayScale(twice);
        Assert.NotEqual(metrics, run.Driver.CellMetrics);
        run.Settle();
        Assert.Equal(1, builds);
        Assert.Equal((metrics, metrics), (run.Driver.CellMetrics, r.Metrics));
        Assert.Equal((columns, rows), (TScreen.ScreenWidth, TScreen.ScreenHeight));

        run.Driver.ApplyDisplayScale(twice); // the same display reports again
        run.Settle();
        Assert.Equal(1, builds);

        r.CellStepForTesting = null;
        run.Driver.ApplyDisplayScale(scale);
        run.Driver.ApplyDisplayScale(twice); // left and entered again: another try
        run.Settle();
        Assert.Equal((1, r.Metrics), (r.DensityRebuilds, run.Driver.CellMetrics));
        Assert.NotEqual(metrics, r.Metrics);
    }

    [NativeGpuFact]
    public void Another_thread_cannot_pump_wait_resize_capture_or_close()
    {
        using var run = new Running();
        long presented = run.Renderer.FramesPresented;
        PresentationNativeTests.OnAnotherThread(() =>
        {
            Assert.Throws<InvalidOperationException>(run.Driver.PumpMessages);
            Assert.Throws<InvalidOperationException>(() => run.Sleep(1));
            Assert.Throws<InvalidOperationException>(() => run.Driver.SetGridSize(60, 20));
            Assert.Throws<InvalidOperationException>(() => { _ = run.Driver.BeginDiagnosticCapture(CancellationToken.None); });
            Assert.Throws<InvalidOperationException>(run.Driver.Shutdown);
        });
        run.Write('W');
        run.Settle();
        Assert.True(run.Renderer.FramesPresented > presented);
    }

    [NativeGpuFact]
    public void Closing_while_a_frame_is_drawn_is_refused_before_anything_is_stopped()
    {
        using var run = new Running();
        int refused = 0;
        run.Renderer.RecordingForTesting = () => { Assert.Throws<InvalidOperationException>(run.Driver.Shutdown); refused++; };
        run.Write('W');
        run.Driver.PumpMessages();
        run.Settle();
        run.Renderer.RecordingForTesting = null;
        Assert.True(refused > 0);
        long presented = run.Renderer.FramesPresented;
        run.Write('X'); // still a working driver
        run.Settle();
        Assert.True(run.Renderer.FramesPresented > presented);
        run.Sleep(1); // and its idle wait was not stopped
    }
}
