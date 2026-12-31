using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu;

/// <summary>
/// TV20-R3b: the presentation lifecycle on a real device and a shown window. Single native calls are made to fail
/// through <see cref="GpuFrameCalls"/>; everything around them, and every other call, is real.
/// </summary>
[Collection("SDL initialization")]
public sealed class PresentationNativeTests(ITestOutputHelper output)
{
    private const int Columns = 40, Rows = 12;

    private sealed class Rig : IDisposable
    {
        private readonly IntPtr _window;
        public SDLGpuRenderer Renderer { get; }
        public int Buffers, Images, NoImages, Submits, Cancels;
        public bool NoImage, ImageError, BufferError;
        public int FailSubmits;
        /// <summary>What SDL gives as its error, and what the device answers when it is asked; null: the real answer.</summary>
        public string? ErrorText, DeviceError;
        private IntPtr _open;
        private bool _openHoldsImage;
        private static int s_rigs;

        public Rig(bool cpu = false, SDLGpuOptions? options = null, int failurePause = 100)
        {
            Assert.True(SDL3.SDL.Init(SDL3.SDL.InitFlags.Video), SDL3.SDL.GetError());
            s_rigs++;
            _window = SDL3.SDL.CreateWindow("TV20-R3b presentation", 640, 320, 0);
            Assert.NotEqual(IntPtr.Zero, _window);
            GpuFrameCalls sdl = GpuFrameCalls.Sdl;
            Renderer = new SDLGpuRenderer(_window, options ?? SDLGpuOptions.FromEnvironment())
            {
                SimulatePipelineFailureForTesting = cpu,
                MaxFailurePauseMilliseconds = failurePause, // a second in use; the number of attempts is the same
                FrameCallsForTesting = new GpuFrameCalls
                {
                    AcquireCommandBuffer = device =>
                    {
                        if (BufferError) return IntPtr.Zero;
                        Buffers++;
                        _openHoldsImage = false;
                        return _open = sdl.AcquireCommandBuffer(device);
                    },
                    AcquireImage = (IntPtr buffer, IntPtr window, out IntPtr texture, out uint w, out uint h) =>
                    {
                        if (NoImage || ImageError)
                        {
                            (texture, w, h) = (IntPtr.Zero, 0, 0);
                            NoImages++;
                            return !ImageError;
                        }
                        bool ok = sdl.AcquireImage(buffer, window, out texture, out w, out h);
                        _openHoldsImage = texture != IntPtr.Zero;
                        if (texture == IntPtr.Zero) NoImages++; else Images++;
                        return ok;
                    },
                    Submit = buffer => { Submits++; _open = IntPtr.Zero; bool ok = sdl.Submit(buffer); return FailSubmits-- <= 0 && ok; },
                    Cancel = buffer => { Cancels++; _open = IntPtr.Zero; Assert.True(sdl.Cancel(buffer), SDL3.SDL.GetError()); return true; },
                    CheckDevice = device => DeviceError ?? sdl.CheckDevice(device),
                    Error = () => ErrorText ?? sdl.Error(),
                },
            };
            Renderer.Initialize();
            Settle();
        }

        public static ScreenBuffer Cells(char ch)
        {
            var cells = new ScreenBuffer(Columns, Rows);
            for (uint y = 0; y < Rows; y++)
                for (uint x = 0; x < Columns; x++) cells.SetChar(x, y, new TScreenChar(ch, (TColorAttr)0x1F));
            return cells;
        }

        public void Submit(char ch) => Renderer.Render(Cells(ch), 0, 0, Columns, Rows);

        /// <summary>Pumps as the driver does until no frame waits.</summary>
        public void Settle()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            do
            {
                while (SDL3.SDL.PollEvent(out _)) { }
                Renderer.RetryPresentation();
                if (Renderer.FrameWaiting) Thread.Sleep(1);
            }
            while (Renderer.FrameWaiting && clock.Elapsed.TotalSeconds < 10);
            Assert.False(Renderer.FrameWaiting, "the frame was not presented");
        }

        public GpuFrameCapture Capture(char ch)
        {
            Task<GpuFrameCapture> pending = Renderer.RequestCaptureForTesting((uint)(Renderer.CellWidth * Columns),
                (uint)(Renderer.CellHeight * Rows), TimeSpan.FromSeconds(10));
            Submit(ch);
            Assert.True(Renderer.Completes(pending));
            return pending.Result;
        }

        public void AssertEveryBufferEndedOnce() => Assert.Equal(Buffers, Submits + Cancels);

        public bool Direct3D12 => Renderer.Backend == "direct3d12";

        /// <summary>An error that may pass: on Direct3D 12 only the command buffer can have one.</summary>
        public bool PassingError { set { if (Direct3D12) BufferError = value; else ImageError = value; } }

        public void Dispose()
        {
            IntPtr device = Renderer.DeviceForTesting;
            Renderer.Dispose();
            bool left = Renderer.DeviceLeftForTesting;
            if (left)
            {
                // The renderer took it for lost and left it alone; here it is alive.
                if (_open != IntPtr.Zero) Assert.True(_openHoldsImage ? SDL3.SDL.SubmitGPUCommandBuffer(_open) : SDL3.SDL.CancelGPUCommandBuffer(_open));
                SDL3.SDL.WaitForGPUIdle(device);
                SDL3.SDL.ReleaseWindowFromGPUDevice(device, _window);
                SDL3.SDL.DestroyGPUDevice(device);
            }
            SDL3.SDL.DestroyWindow(_window);
            // The last rig ends SDL as the drivers do. SDL_QuitSubSystem alone, which is right while another rig is open, leaves
            // the hint callback of Cocoa's keyboard behind (SDL 3.4.10): the next SDL_MAC_OPTION_AS_ALT then crashes in
            // SDL_MacOptionAsAltChanged, and every driver sets that hint when it starts.
            if (--s_rigs > 0) SDL3.SDL.QuitSubSystem(SDL3.SDL.InitFlags.Video);
            else SDL3.SDL.Quit();
        }
    }

    /// <summary>Runs the assertions on a thread of their own and brings a failure back instead of ending the test host.</summary>
    internal static void OnAnotherThread(Action assertions)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { assertions(); } catch (Exception ex) { failure = ex; } });
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }

    private static string Errors(Action action)
    {
        TextWriter previous = Console.Error;
        using var log = new StringWriter();
        Console.SetError(log);
        try { action(); }
        finally { Console.SetError(previous); }
        return log.ToString();
    }

    [NativeGpuFact]
    public void The_last_rig_ends_SDL_and_its_hint_callbacks_so_that_a_driver_starts_after_it()
    {
        for (int i = 0; i < 3; i++)
        {
            using (new Rig())
            {
                using (new Rig()) { }
                Assert.True(SDL3.SDL.SetHint(SDL3.SDL.Hints.MacOptionAsAlt, "both")); // only SDL_Quit forgets it
                Assert.NotEqual((SDL3.SDL.InitFlags)0, SDL3.SDL.WasInit(SDL3.SDL.InitFlags.Video)); // the other one still draws
            }
            SdlLifetimeNativeTests.AssertEnded();
            SdlLifetimeNativeTests.StartAndEnd(i % 2 == 0 ? new SDLGpuDriver() : new SDLDriver());
        }
    }

    [NativeGpuTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_frame_without_an_image_waits_with_growing_pauses_and_the_newest_one_is_presented(bool cpu)
    {
        using var rig = new Rig(cpu);
        SDLGpuRenderer r = rig.Renderer;
        long presented = r.FramesPresented;
        var seen = new List<char>();
        r.FrameConsumedForTesting = (cells, _) => seen.Add(cells.GetChar(0, 0).Character);
        rig.NoImage = true;
        rig.Submit('A');
        Assert.Equal(GpuPresentOutcome.Deferred, r.LastOutcome);
        int attempts = rig.NoImages, delay = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 600)
        {
            delay = Math.Max(delay, r.WorkDelayMilliseconds);
            Assert.InRange(r.WorkDelayMilliseconds, 0, SDLGpuRenderer.MaxRetryMilliseconds + 1);
            r.RetryPresentation(); // as a loop that spins: the pause decides, not the caller
        }
        Assert.InRange(rig.NoImages - attempts, 12, 24);
        Assert.InRange(delay, 60, SDLGpuRenderer.MaxRetryMilliseconds + 1);
        Assert.Equal(presented, r.FramesPresented);

        rig.Submit('B');
        rig.NoImage = false;
        int images = rig.Images;
        rig.Settle();
        Assert.Equal((presented + 1, images + 1), (r.FramesPresented, rig.Images)); // one frame: B replaced A
        Assert.Equal(['A', 'B'], seen);
        Assert.Equal(-1, r.WorkDelayMilliseconds);
        rig.AssertEveryBufferEndedOnce();
    }

    [NativeGpuFact]
    public void The_last_frame_of_a_burst_does_not_inherit_the_pauses_of_the_others()
    {
        using var rig = new Rig();
        SDLGpuRenderer r = rig.Renderer;
        rig.NoImage = true;
        for (int i = 0; i < 40; i++) rig.Submit((char)('A' + i % 26));
        Assert.InRange(r.WorkDelayMilliseconds, 0, 5);
        rig.NoImage = false;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        rig.Settle();
        Assert.InRange(clock.ElapsedMilliseconds, 0, 60); // 100 and more when every deferred frame counted
    }

    [NativeGpuFact]
    public void Errors_that_pass_are_survived()
    {
        using var rig = new Rig();
        SDLGpuRenderer r = rig.Renderer;
        long presented = r.FramesPresented;
        string log = Errors(() =>
        {
            rig.PassingError = true;
            rig.Submit('A');
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 2500) { r.RetryPresentation(); Thread.Sleep(1); }
            Assert.Null(r.StoppedReason);
            Assert.Equal(presented, r.FramesPresented);
            rig.PassingError = false;
            rig.Settle();
        });
        Assert.Equal(presented + 1, r.FramesPresented);
        Assert.Equal(1, log.Split("the frame is tried again").Length - 1);
    }

    [NativeGpuFact]
    public void After_errors_a_busy_swapchain_is_asked_closely_again()
    {
        using var rig = new Rig(failurePause: 1000);
        SDLGpuRenderer r = rig.Renderer;
        Errors(() =>
        {
            rig.PassingError = true;
            rig.Submit('A');
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (r.WorkDelayMilliseconds < 200 && clock.Elapsed.TotalSeconds < 10) { r.RetryPresentation(); Thread.Sleep(1); }
            rig.PassingError = false;
            rig.NoImage = true;
            while (r.LastOutcome != GpuPresentOutcome.Deferred && clock.Elapsed.TotalSeconds < 10) { r.RetryPresentation(); Thread.Sleep(1); }
            Assert.InRange(r.WorkDelayMilliseconds, 0, 5);
            rig.Submit('B');
            Assert.Equal(GpuPresentOutcome.Deferred, r.LastOutcome); // tried at once, not held back
            rig.NoImage = false;
            rig.Settle();
        });
    }

    [NativeGpuFact]
    public void A_pipeline_that_cannot_be_built_again_leaves_the_compositing_two_attempts()
    {
        using var rig = new Rig();
        SDLGpuRenderer r = rig.Renderer;
        long presented = r.FramesPresented;
        int failures = 0;
        Errors(() =>
        {
            r.SimulatePipelineFailureForTesting = true;
            r.RecordingForTesting = () => { if (failures++ < 2) throw new InvalidOperationException("injected"); };
            rig.Submit('W');
            rig.Settle();
        });
        Assert.Equal((3, presented + 1), (failures, r.FramesPresented));
        Assert.False(r.ShaderPipelineActive);
        Assert.Null(r.StoppedReason);
    }

    [NativeGpuFact]
    public void A_late_capture_of_an_older_preview_asks_for_one_more_frame()
    {
        using var rig = new Rig();
        SDLGpuRenderer r = rig.Renderer;
        var link = new GpuEmbeddedLink(() => { });
        // No cell fits: nothing is drawn for it, and that is enough to tell one content from another.
        GpuEmbeddedFrame Preview(long generation) => new(link,
            new GpuEmbeddedContent(Rig.Cells('p'), 1, 1, null!, TSharpVision.Drivers.SDL.Gpu.Styled.StyledTheme.Light,
                new Dictionary<string, byte[]>(), 0, 0, 0, null!, default, generation), 0, 0, []);
        Errors(() =>
        {
            GpuEmbeddedFrame older = Preview(1);
            r.EmbeddedFrames = [older];
            Task<GpuFrameCapture> first = r.RequestCaptureForTesting(64, 64, TimeSpan.FromSeconds(10));
            rig.Submit('A');
            Task<GpuFrameCapture> second = r.RequestCaptureForTesting(64, 64, TimeSpan.FromSeconds(10));
            rig.Submit('B');
            r.EmbeddedFrames = [older with { X = 1 }]; // the same picture elsewhere
            rig.Submit('C');
            Assert.True(r.Completes(second));
            Assert.True(first.IsCompletedSuccessfully);
            Assert.False(r.TakeMissedFrame());

            first = r.RequestCaptureForTesting(64, 64, TimeSpan.FromSeconds(10));
            rig.Submit('A');
            second = r.RequestCaptureForTesting(64, 64, TimeSpan.FromSeconds(10));
            rig.Submit('B');
            r.EmbeddedFrames = [Preview(2)];
            rig.Submit('C');
            Assert.True(r.Completes(second));
            Assert.True(r.TakeMissedFrame());
            rig.Submit('C');
            for (int i = 0; i < 20; i++) r.ServiceCapture();
            Assert.False(r.TakeMissedFrame()); // one, not one after another
        });
    }

    // With the pauses of the product: 1, 2, 4 ... 512 ms and then one second each.
    [Fact]
    public void Errors_have_about_half_a_minute_to_pass()
    {
        int total = 0;
        for (int i = 0; i < SDLGpuRenderer.MaxNativeFailures - 1; i++) total += Math.Min(1000, 1 << Math.Min(i, 10));
        Assert.InRange(total, 25_000, 40_000);
        using var renderer = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions(), null, 20);
        Assert.Equal(1000, renderer.MaxFailurePauseMilliseconds);
    }

    [NativeGpuFact]
    public void A_stop_that_only_a_capture_saw_reaches_the_next_pump_once()
    {
        using var rig = new Rig();
        SDLGpuRenderer r = rig.Renderer;
        Errors(() =>
        {
            rig.BufferError = true;
            Assert.Throws<InvalidOperationException>(() => { for (int i = 0; i < 20_000; i++) { rig.Submit('A'); Thread.Sleep(1); } });
        });
        Assert.Equal(GpuPresentOutcome.None, r.RetryPresentation());
        r.ReportStopToPump();
        Assert.Equal(0, r.WorkDelayMilliseconds);
        Assert.Contains("cannot continue", Assert.Throws<InvalidOperationException>(() => r.RetryPresentation()).Message);
        Assert.Equal((GpuPresentOutcome.None, -1), (r.RetryPresentation(), r.WorkDelayMilliseconds));
    }

    [NativeGpuTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_window_that_shows_nothing_gets_no_attempt_but_a_capture_is_served(bool cpu)
    {
        using var rig = new Rig(cpu);
        SDLGpuRenderer r = rig.Renderer;
        GpuFrameCapture shown = rig.Capture('Q');
        rig.Settle();
        r.WindowVisible = false;
        int buffers = rig.Buffers;
        GpuFrameCapture hidden = rig.Capture('Q');
        Assert.True(shown.Rgba.AsSpan().SequenceEqual(hidden.Rgba));
        Assert.Equal(GpuPresentOutcome.NotVisible, r.LastOutcome);
        for (int i = 0; i < 100; i++) r.RetryPresentation();
        Assert.Equal(buffers, rig.Buffers);
        Assert.True(r.FrameWaiting);
        Assert.Equal(-1, r.WorkDelayMilliseconds); // the application may sleep
        long presented = r.FramesPresented;
        r.WindowVisible = true;
        Assert.Equal(0, r.WorkDelayMilliseconds);
        rig.Settle();
        Assert.Equal(presented + 1, r.FramesPresented);
    }

    [NativeGpuTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_failed_submission_is_no_presented_frame_and_the_same_frame_is_tried_again(bool cpu)
    {
        using var rig = new Rig(cpu);
        GpuFrameCapture before = rig.Capture('W');
        rig.Settle();
        long presented = rig.Renderer.FramesPresented;
        string log = Errors(() =>
        {
            rig.FailSubmits = 1;
            rig.Submit('\u0416'); // a character the atlas has not got: its upload is in the failed buffer
            Assert.Equal(GpuPresentOutcome.Failed, rig.Renderer.LastOutcome);
            Assert.Equal(presented, rig.Renderer.FramesPresented);
            Assert.True(rig.Renderer.FrameWaiting);
            rig.Settle();
        });
        Assert.Contains("SDL_SubmitGPUCommandBuffer failed", log);
        Assert.Equal(presented + 1, rig.Renderer.FramesPresented);
        GpuFrameCapture after = rig.Capture('\u0416');
        using (var fresh = new Rig(cpu))
            Assert.True(fresh.Capture('\u0416').Rgba.AsSpan().SequenceEqual(after.Rgba), "text is missing after the failed submission");
        Assert.True(before.Rgba.AsSpan().SequenceEqual(rig.Capture('W').Rgba));
        rig.AssertEveryBufferEndedOnce();
    }

    private const string Lost = "Error Code: simulated (0x887A0007)", LostVulkan = "vkQueueSubmit VK_ERROR_DEVICE_LOST";

    // One exception, then silence: nothing native is called any more, not even by closing.
    private static void AssertEndsAtOnce(Rig rig, Action pump, long failed = 1)
    {
        SDLGpuRenderer r = rig.Renderer;
        long presented = r.FramesPresented;
        string log = Errors(() => Assert.Contains("cannot continue", Assert.Throws<InvalidOperationException>(pump).Message));
        Assert.DoesNotContain("again", log);
        Assert.DoesNotContain("CPU compositing", log);
        Assert.Equal((presented, failed, true), (r.FramesPresented, r.FramesFailed, r.DeviceLeftForTesting));
        (int, int, int) calls = (rig.Buffers, rig.Submits, rig.Cancels);
        rig.Submit('B');
        Assert.Equal((GpuPresentOutcome.None, -1, false), (r.RetryPresentation(), r.WorkDelayMilliseconds, r.FrameWaiting));
        r.ServiceCapture();
        Action capture = () => _ = r.RequestCaptureForTesting(64, 64, TimeSpan.FromSeconds(1));
        Assert.Throws<InvalidOperationException>(capture);
        Assert.Equal(calls, (rig.Buffers, rig.Submits, rig.Cancels));
    }

    [NativeGpuTheory]
    [InlineData("buffer", Lost)]
    [InlineData("image", Lost)]
    [InlineData("submit", Lost)]
    [InlineData("buffer", LostVulkan)]
    [InlineData("image", LostVulkan)]
    [InlineData("submit", LostVulkan)]
    public void A_lost_device_ends_the_renderer_at_the_first_error(string call, string error)
    {
        using var rig = new Rig();
        (rig.BufferError, rig.ImageError, rig.FailSubmits) = (call == "buffer", call == "image", call == "submit" ? 1 : 0);
        rig.ErrorText = error;
        AssertEndsAtOnce(rig, () => rig.Submit('A'));
    }

    [NativeGpuFact]
    public void An_image_error_is_final_on_Direct3D_12()
    {
        using var rig = new Rig();
        if (!rig.Direct3D12) return; // Errors_that_pass_are_survived
        rig.ImageError = true;
        rig.ErrorText = "Could not resize swapchain buffers";
        AssertEndsAtOnce(rig, () => rig.Submit('A'));
    }

    [NativeGpuFact]
    public void A_presentation_that_failed_without_a_reason_asks_the_device()
    {
        using var rig = new Rig();
        if (!rig.Direct3D12) return; // Vulkan gives the reason
        (rig.FailSubmits, rig.ErrorText) = (1, "");
        rig.Renderer.RecordingForTesting = () => rig.DeviceError = Lost; // not before, or the check before a frame finds it
        AssertEndsAtOnce(rig, () => rig.Submit('A'));
    }

    [NativeGpuFact]
    public void A_lost_device_that_only_answers_no_image_is_found_out()
    {
        using var rig = new Rig();
        if (!rig.Direct3D12) return; // Vulkan reports it
        rig.NoImage = true;
        rig.Submit('A');
        rig.DeviceError = Lost;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        AssertEndsAtOnce(rig, () => { while (clock.Elapsed.TotalSeconds < 5) { rig.Renderer.RetryPresentation(); Thread.Sleep(1); } }, failed: 0);
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 2);
    }

    [NativeGpuTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_lost_device_found_while_recording_builds_nothing_again(bool cpu)
    {
        using var rig = new Rig(cpu);
        rig.Renderer.RecordingForTesting = () => throw new InvalidOperationException("CreateGPUBuffer failed: " + Lost);
        AssertEndsAtOnce(rig, () => rig.Submit('A'));
    }

    // TV20-R3b.3 (H1): a resource made before the command buffer is the first to meet the loss.
    [NativeGpuTheory]
    [InlineData(false, Lost)]
    [InlineData(true, Lost)]
    [InlineData(false, LostVulkan)]
    public void A_lost_device_found_while_preparing_builds_nothing_again(bool cpu, string error)
    {
        using var rig = new Rig(cpu);
        rig.Renderer.PreparingForTesting = () => throw new InvalidOperationException("CreateGPUBuffer failed: " + error);
        int buffers = rig.Buffers;
        AssertEndsAtOnce(rig, () => rig.Submit('A'));
        Assert.Equal(buffers, rig.Buffers);
    }

    [NativeGpuTheory]
    [InlineData(Lost)]
    [InlineData(LostVulkan)]
    public void A_capture_whose_resources_meet_the_loss_stops_the_renderer(string error)
    {
        using var rig = new Rig();
        SDLGpuRenderer r = rig.Renderer;
        r.WindowVisible = false; // only the capture prepares a frame
        Task<GpuFrameCapture> pending = r.RequestCaptureForTesting(64, 64, TimeSpan.FromSeconds(5));
        r.PreparingForTesting = () => throw new InvalidOperationException("CreateGPUTexture failed: " + error);
        AssertEndsAtOnce(rig, () => rig.Submit('A'), failed: 0);
        Assert.Contains(error, pending.Exception!.InnerException!.Message);
    }

    [NativeGpuFact]
    public void A_loss_nobody_has_met_is_found_by_closing()
    {
        var rig = new Rig();
        if (!rig.Direct3D12) { rig.Dispose(); return; } // Vulkan reports it, and only when it is used
        Thread.Sleep(300); // idle: no frame has asked the device
        rig.DeviceError = Lost;
        rig.Dispose();
        Assert.True(rig.Renderer.DeviceLeftForTesting);
    }

    [NativeGpuFact]
    public void A_theme_cell_font_that_meets_the_loss_is_not_replaced_by_the_built_in_one()
    {
        using var files = new Styled.Themes.ThemeTestFiles();
        string font = Path.Combine(files.Root, "cell8x10.tvf");
        File.WriteAllBytes(font, Styled.Themes.PixelFontFixture.Of(8, 10, 8).TvfBytes());
        var theme = TSharpVision.Drivers.SDL.Gpu.Styled.StyledTheme.Light with { CellFace = new(font) };
        using var rig = new Rig();
        SDLGpuRenderer r = rig.Renderer;
        System.Reflection.MethodInfo prepare = typeof(SDLGpuRenderer).GetMethod("PrepareCellFace",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        r.PreparingForTesting = () => prepare.Invoke(r, System.Reflection.BindingFlags.DoNotWrapExceptions, null, [theme], null);
        r.CellStepForTesting = at => { if (at == "face") throw new InvalidOperationException("CreateGPUTexture failed: " + Lost); };
        AssertEndsAtOnce(rig, () => rig.Submit('A'));
    }

    [NativeGpuFact]
    public void A_capture_that_finds_the_device_lost_fails_and_the_pump_says_so()
    {
        using var rig = new Rig();
        if (!rig.Direct3D12) return; // only there the device is asked
        SDLGpuRenderer r = rig.Renderer;
        r.WindowVisible = false; // no presentation finds it first
        Task<GpuFrameCapture> pending = r.RequestCaptureForTesting(64, 64, TimeSpan.FromSeconds(5));
        rig.DeviceError = Lost;
        AssertEndsAtOnce(rig, () => rig.Submit('A'), failed: 0);
        // Failed when the capture found it, cancelled when the check before the frame did.
        Assert.True(pending.IsCanceled || pending.Exception!.InnerException!.Message.Contains("lost"), pending.Status.ToString());
    }

    [NativeGpuTheory]
    [InlineData("buffer")]
    [InlineData("image")]
    [InlineData("submit")]
    public void Errors_that_do_not_end_stop_the_renderer_once_with_a_reason(string call)
    {
        using var rig = new Rig();
        if (call == "image" && rig.Direct3D12) return; // An_image_error_is_final_on_Direct3D_12
        SDLGpuRenderer r = rig.Renderer;
        long presented = r.FramesPresented;
        string log = Errors(() =>
        {
            (rig.BufferError, rig.ImageError, rig.FailSubmits) = (call == "buffer", call == "image", call == "submit" ? int.MaxValue : 0);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var stopped = Assert.Throws<InvalidOperationException>(() =>
            {
                while (clock.Elapsed.TotalSeconds < 60) { rig.Submit('A'); r.RetryPresentation(); }
            });
            output.WriteLine($"stopped after {clock.ElapsedMilliseconds} ms: {stopped.Message}");
            Assert.Contains("cannot continue", stopped.Message);
            Assert.Contains("TSHARPVISION_SDLGPU_BACKEND", stopped.Message);
            Assert.True(clock.Elapsed.TotalSeconds > 1, "a new frame per loop must not shorten the pauses");
        });
        Assert.Equal(1, log.Split("the frame is tried again").Length - 1); // reported once, not per attempt
        Assert.Equal((presented, SDLGpuRenderer.MaxNativeFailures), (r.FramesPresented, (int)r.FramesFailed));
        int buffers = rig.Buffers;
        rig.Submit('B'); // nothing more, and no second exception: the application can end
        Assert.False(r.FrameWaiting);
        Assert.Equal((buffers, -1), (rig.Buffers, r.WorkDelayMilliseconds));
        rig.AssertEveryBufferEndedOnce();
    }

    [NativeGpuTheory]
    [InlineData("copy")]
    [InlineData("render")]
    public void An_exception_inside_a_pass_ends_the_pass_and_the_frame_is_drawn_by_a_new_pipeline(string pass)
    {
        using var rig = new Rig();
        SDLGpuRenderer r = rig.Renderer;
        GpuFrameCapture before = rig.Capture('W');
        rig.Settle();
        TerminalGpuPipeline pipeline = r.PipelineForTesting!;
        long presented = r.FramesPresented;
        string log = Errors(() =>
        {
            pipeline.PassForTesting = at => { if (at == pass) throw new InvalidOperationException("injected"); };
            rig.Submit('W');
            Assert.Equal((GpuPresentOutcome.Failed, presented), (r.LastOutcome, r.FramesPresented));
            rig.Settle();
        });
        Assert.Contains("the shader pipeline is built again", log);
        Assert.NotSame(pipeline, r.PipelineForTesting);
        Assert.Equal(presented + 1, r.FramesPresented);
        Assert.True(before.Rgba.AsSpan().SequenceEqual(rig.Capture('W').Rgba));
        rig.AssertEveryBufferEndedOnce();
    }

    [NativeGpuFact]
    public void Recording_that_keeps_failing_goes_to_the_cpu_and_then_stops()
    {
        using var rig = new Rig();
        SDLGpuRenderer r = rig.Renderer;
        long presented = r.FramesPresented;
        int failures = 0;
        string log = Errors(() =>
        {
            r.RecordingForTesting = () => { if (failures++ < 2) throw new InvalidOperationException("injected"); };
            rig.Submit('W');
            rig.Settle();
        });
        Assert.Contains("using CPU compositing", log);
        Assert.False(r.ShaderPipelineActive);
        Assert.Equal(presented + 1, r.FramesPresented);
        Assert.Equal("cpu-composite", rig.Capture('W').Mode);

        Errors(() =>
        {
            r.RecordingForTesting = () => throw new InvalidOperationException("injected for good");
            var stopped = Assert.Throws<InvalidOperationException>(() =>
            {
                rig.Submit('X');
                for (int i = 0; i < 100; i++) { Thread.Sleep(2); r.RetryPresentation(); }
            });
            Assert.Contains("injected for good", stopped.Message);
        });
        Assert.Equal("injected for good", r.StoppedReason);
        rig.AssertEveryBufferEndedOnce();
    }

    [NativeGpuTheory]
    [InlineData("font", false)]
    [InlineData("pipeline", false)]
    [InlineData("font", true)]
    public void A_cell_that_cannot_be_built_keeps_the_old_one_complete(string step, bool cpu)
    {
        using var rig = new Rig(cpu);
        SDLGpuRenderer r = rig.Renderer;
        GpuFrameCapture before = rig.Capture('W');
        rig.Settle();
        SdlCellMetrics metrics = r.Metrics;
        r.CellStepForTesting = at => { if (at == step) throw new InvalidOperationException("injected"); };
        string log = Errors(() =>
        {
            Assert.NotEqual(metrics, r.RequestPixelDensity(2f));
            rig.Submit('W');
        });
        Assert.Contains("the pixel density could not be changed (injected)", log);
        Assert.Equal((metrics, metrics, 0), (r.Metrics, r.RequestedMetrics, r.DensityRebuilds));
        Assert.False(r.FrameWaiting); // laid out for the other cell: never drawn with this one
        Assert.Contains("injected", r.TakeCellRefusal()!.Value.Reason);
        Assert.Null(r.TakeCellRefusal());
        Assert.True(before.Rgba.AsSpan().SequenceEqual(rig.Capture('W').Rgba));
        Assert.Contains((byte)255, rig.Capture('\u0416').Rgba); // a new glyph still comes from the kept fonts

        r.CellStepForTesting = null;
        SdlCellMetrics doubled = r.RequestPixelDensity(2f);
        rig.Submit('W');
        Assert.Equal((doubled, 1, !cpu), (r.Metrics, r.DensityRebuilds, r.ShaderPipelineActive));
        r.RequestPixelDensity(1f);
        Assert.True(before.Rgba.AsSpan().SequenceEqual(CaptureAt(rig, metrics, 'W').Rgba));
    }

    private static GpuFrameCapture CaptureAt(Rig rig, SdlCellMetrics metrics, char ch)
    {
        Task<GpuFrameCapture> pending = rig.Renderer.RequestCaptureForTesting((uint)(metrics.PixelWidth * Columns),
            (uint)(metrics.PixelHeight * Rows), TimeSpan.FromSeconds(10));
        rig.Submit(ch);
        Assert.True(rig.Renderer.Completes(pending));
        return pending.Result;
    }

    [NativeGpuFact]
    public void A_frame_submitted_while_one_is_drawn_changes_nothing_and_is_asked_for_again()
    {
        using var rig = new Rig();
        SDLGpuRenderer r = rig.Renderer;
        long presented = r.FramesPresented;
        int nested = 0;
        r.RecordingForTesting = () =>
        {
            nested++;
            rig.Submit('B');
            Assert.False(r.RenderFrame());
            Assert.Equal(GpuPresentOutcome.None, r.RetryPresentation());
            r.ServiceCapture();
            Assert.Throws<InvalidOperationException>(r.Dispose);
        };
        GpuFrameCapture frame = rig.Capture('A');
        r.RecordingForTesting = null;
        rig.Settle();
        Assert.True(nested > 0);
        Assert.True(r.TakeMissedFrame());
        Assert.False(r.TakeMissedFrame());
        Assert.True(r.FramesPresented > presented);
        Assert.True(frame.Rgba.AsSpan().SequenceEqual(rig.Capture('A').Rgba));
    }

    [NativeGpuFact]
    public void Another_thread_is_refused_before_any_native_call()
    {
        using var rig = new Rig();
        SDLGpuRenderer r = rig.Renderer;
        int buffers = rig.Buffers;
        OnAnotherThread(() =>
        {
            Assert.Throws<InvalidOperationException>(() => rig.Submit('B'));
            Assert.Throws<InvalidOperationException>(() => r.RenderFrame());
            Assert.Throws<InvalidOperationException>(r.Dispose);
        });
        Assert.Equal(buffers, rig.Buffers);
        rig.Submit('A');
        rig.Settle();
    }

    [NativeGpuFact]
    public void A_capture_ends_in_later_pumps_and_the_next_one_waits_for_it()
    {
        using var rig = new Rig();
        SDLGpuRenderer r = rig.Renderer;
        uint w = (uint)(r.CellWidth * Columns), h = (uint)(r.CellHeight * Rows);
        Task<GpuFrameCapture> first = r.RequestCaptureForTesting(w, h, TimeSpan.FromSeconds(10));
        rig.Submit('A');
        Assert.False(first.IsCompleted); // the submit did not wait for the GPU
        Assert.InRange(r.WorkDelayMilliseconds, 0, SDLGpuRenderer.CapturePollMilliseconds);
        Task<GpuFrameCapture> second = r.RequestCaptureForTesting(w, h, TimeSpan.FromSeconds(10));
        rig.Submit('B');
        Assert.True(r.CaptureFramePinned(second));
        Assert.Throws<InvalidOperationException>(() => { _ = r.RequestCaptureForTesting(w, h, TimeSpan.FromSeconds(10)); });
        rig.Submit('C');
        Assert.True(r.Completes(second));
        Assert.True(first.IsCompletedSuccessfully);
        Assert.Equal(first.Result.Frame + 1, second.Result.Frame);
        Assert.False(first.Result.Rgba.AsSpan().SequenceEqual(second.Result.Rgba));
        Assert.True(second.Result.Rgba.AsSpan().SequenceEqual(rig.Capture('B').Rgba));
    }

    [NativeGpuFact]
    public void Closing_cancels_the_capture_in_flight_and_the_waiting_one()
    {
        Task<GpuFrameCapture> first, second;
        using (var rig = new Rig())
        {
            first = rig.Renderer.RequestCaptureForTesting(64, 64, TimeSpan.FromSeconds(10));
            rig.Submit('A');
            second = rig.Renderer.RequestCaptureForTesting(64, 64, TimeSpan.FromSeconds(10));
            rig.Submit('B');
            rig.NoImage = true;
            rig.Submit('C'); // and a frame that waits
        }
        Assert.True(first.IsCanceled);
        Assert.True(second.IsCanceled);
    }

    [NativeGpuFact]
    public void The_requested_and_the_effective_present_mode_are_told_apart()
    {
        using (var vsync = new Rig(options: Options("vsync")))
            Assert.Equal((SDL3.SDL.GPUPresentMode.VSync, SDL3.SDL.GPUPresentMode.VSync), (vsync.Renderer.RequestedPresentMode, vsync.Renderer.EffectivePresentMode));
        using var rig = new Rig(options: Options(null)); // the default asks for Immediate and takes what the display offers
        Assert.Equal(SDL3.SDL.GPUPresentMode.Immediate, rig.Renderer.RequestedPresentMode);
        output.WriteLine($"{rig.Renderer.Backend}: requested Immediate, effective {rig.Renderer.EffectivePresentMode}");
        rig.Submit('A');
        rig.Settle();

        static SDLGpuOptions Options(string? mode)
        {
            const string variable = "TSHARPVISION_SDLGPU_PRESENT_MODE";
            string? before = Environment.GetEnvironmentVariable(variable);
            Environment.SetEnvironmentVariable(variable, mode);
            try { return SDLGpuOptions.FromEnvironment(); }
            finally { Environment.SetEnvironmentVariable(variable, before); }
        }
    }

    [NativeGpuFact]
    public void Two_devices_live_side_by_side_and_close_in_any_order()
    {
        for (int round = 0; round < 3; round++)
        {
            var a = new Rig();
            var b = new Rig();
            a.Submit('A');
            b.Submit('B');
            a.Settle();
            b.Settle();
            (Rig first, Rig last) = round % 2 == 0 ? (a, b) : (b, a);
            first.Dispose();
            last.Submit('C');
            last.Settle();
            last.Dispose();
        }
    }
}
