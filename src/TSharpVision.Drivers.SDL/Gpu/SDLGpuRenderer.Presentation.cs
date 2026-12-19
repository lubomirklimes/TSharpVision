using System.Diagnostics;
using System.Runtime.CompilerServices;
using TSharpVision.Drivers.SDL.Graphics;
using TSharpVision.Drivers.SDL.Rendering.Fonts;

namespace TSharpVision.Drivers.SDL.Gpu;

/// <summary>What became of the frame that waited to be presented.</summary>
internal enum GpuPresentOutcome
{
    /// <summary>No frame waits, the renderer has no device or is closed, or it is drawing already.</summary>
    None,
    /// <summary>Submitted with a swapchain image, and SDL accepted the submission.</summary>
    Presented,
    /// <summary>No swapchain image now. The frame waits and is tried again after a pause.</summary>
    Deferred,
    /// <summary>The window is hidden, minimized or reported covered. The frame waits until it is not.</summary>
    NotVisible,
    /// <summary>The frame could not be laid out, recorded or submitted; see <see cref="SDLGpuRenderer"/>'s failure rules.</summary>
    Failed,
}

// TV20-R3b: everything here runs on one thread, the one that called Initialize: SDL allows a window's swapchain to be
// acquired only on the thread that created the window, wants a command buffer recorded and submitted where it was acquired,
// and SDL_ttf wants a font used where it was opened. There is no render thread.
//
// One frame waits at most: the newest. SubmitFrame copies the cells with everything that belongs to them into _frame and
// tries to present it once. A frame that got no image stays and is tried again by RetryPresentation, after a pause that
// grows (WorkDelayMilliseconds caps the driver's wait), so a busy swapchain does not make the loop spin. A newer
// SubmitFrame replaces it. We never ask SDL to wait for an image, but SDL can wait by itself: on Vulkan until the
// presentation engine gives up an image, and while the swapchain is made again (GpuFrameCalls.AcquireImage). That holds this
// thread, and nothing on our side can limit it; a window known to show nothing is therefore not asked for an image at all.
//
// Failures, each with a bounded number of attempts:
//   recording (an exception): the picture is given up, the shader pipeline is built again and the frame is tried again;
//     when that fails as well, the CPU compositing takes over; when that fails, the renderer stops.
//   native (no command buffer, acquire or submit reports an error): the same frame is tried again with growing pauses,
//     up to one attempt per second and for about half a minute (MaxNativeFailures in a row), so that a display change that
//     passes does not end the application; then the renderer stops.
//   lost device (GpuDeviceLoss): final at once. SDL's Direct3D 12 code crashes when a lost device is used on, and frees the
//     swapchain's textures twice when an acquire that failed is repeated, so nothing is tried again and the device is not
//     even torn down (Dispose): it stays until the process ends.
//   stopping: one exception that says why, out of the pump. Later frames are ignored, so the application can still end.
internal sealed partial class SDLGpuRenderer
{
    // ── ownership ───────────────────────────────────────────────────────────────────────────────────────────

    private int _ownerThread; // 0: not initialized (tests without a device use the renderer from any one thread)

    internal void AssertOwner([CallerMemberName] string operation = "")
    {
        if (_ownerThread != 0 && _ownerThread != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException(
                $"SDL GPU renderer: {operation} was called on another thread than the one that created the window. " +
                "SDL allows its window, swapchain and font calls only there; post the work to the application's event loop instead.");
    }

    /// <summary>Whether <see cref="Dispose"/> would be refused now; asked before anything else is shut down.</summary>
    internal void AssertCanClose()
    {
        AssertOwner();
        if (_drawing) throw new InvalidOperationException("SDL GPU renderer: it cannot be closed while it draws a frame.");
    }

    // ── the frame ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Cells and everything that is drawn with them, taken together: a scene is only pinned with the cells it describes, and
    /// neither changes until the frame is presented. A capture keeps a copy of its own.
    /// </summary>
    private sealed class PinnedFrame
    {
        public ScreenBuffer Buffer { get; private set; } = new(1, 1);
        public uint Columns { get; private set; }
        public uint Rows { get; private set; }
        public long Frame { get; set; }
        public int CursorX { get; set; }
        public int CursorY { get; set; }
        public ushort CursorType { get; set; }
        public PixelGraphicsFrame Graphics { get; set; } = PixelGraphicsFrame.Empty;
        public Semantics.SemanticSnapshot? Scene { get; set; }
        public Styled.StyledTheme Theme { get; set; } = Styled.StyledTheme.Light;
        public GpuEmbeddedFrame[] Embedded { get; set; } = [];
        public float Density { get; set; } = 1f;
        public (int Width, int Height) Surface { get; set; } // hosted only
        public SdlBitmapGrid? Grid { get; set; }
        public GpuPhysicalPalette Palette { get; set; } = GpuPhysicalPalette.Default;
        public GpuDisplayEffect Effect { get; set; }
        public (int X, int Y) Hover { get; set; } = (-1, -1);

        public void CopyCells(ScreenBuffer source, uint columns, uint rows)
        {
            if (Columns != columns || Rows != rows)
            {
                Buffer = new ScreenBuffer((ushort)columns, (ushort)rows);
                (Columns, Rows) = (columns, rows);
            }
            for (uint row = 0; row < rows; row++)
                for (uint col = 0; col < columns; col++)
                    Buffer.SetChar(col, row, source.GetChar(col, row));
        }

        /// <summary>A copy with cells of its own; everything else is immutable and shared.</summary>
        public PinnedFrame Copy()
        {
            var copy = new PinnedFrame
            {
                Frame = Frame, CursorX = CursorX, CursorY = CursorY, CursorType = CursorType, Graphics = Graphics,
                Scene = Scene, Theme = Theme, Embedded = Embedded, Density = Density, Surface = Surface, Grid = Grid, Palette = Palette, Effect = Effect, Hover = Hover,
            };
            copy.CopyCells(Buffer, Columns, Rows);
            return copy;
        }
    }

    private enum Waiting { Nothing, Cells, Clear }

    private readonly PinnedFrame _frame = new();
    private Waiting _waiting;
    private bool _drawing;
    private long _submittedFrames;

    /// <summary>
    /// Whether the window can show a frame, set by the driver, which owns the window. False keeps the newest frame waiting
    /// without any attempt; captures and the preview surfaces they show are drawn all the same.
    /// </summary>
    internal bool WindowVisible
    {
        get => _windowVisible;
        set
        {
            if (value && !_windowVisible) (_attempts, _nextAttempt) = (0, 0); // shown again: at once
            _windowVisible = value;
        }
    }

    private bool _windowVisible = true;

    /// <summary>True while a submitted frame has not been presented yet.</summary>
    internal bool FrameWaiting => _waiting != Waiting.Nothing;

    /// <summary>The native calls of a presented frame; tests make single ones fail.</summary>
    internal GpuFrameCalls FrameCallsForTesting { get; init; } = GpuFrameCalls.Sdl;

    /// <summary>Called after the frame is pinned and before anything is drawn, with the cells and their scene. Tests.</summary>
    internal Action<ScreenBuffer, Semantics.SemanticSnapshot?>? FrameConsumedForTesting { get; set; }

    /// <summary>Called before a frame's resources are prepared, outside of any command buffer; may throw. Tests.</summary>
    internal Action? PreparingForTesting { get; set; }

    /// <summary>Called while a frame is recorded, after its drawing and before the submission; may throw. Tests.</summary>
    internal Action? RecordingForTesting { get; set; }

    /// <summary>
    /// Pins the cells with the state that belongs to them and tries once to present them. Called while a frame is being
    /// drawn (a callback that pumps messages) it changes nothing: <see cref="TakeMissedFrame"/> then asks for a new one.
    /// </summary>
    internal GpuPresentOutcome SubmitFrame(ScreenBuffer screenBuffer, uint cols, uint rows)
    {
        ReportStop();
        if (_disposed || _stopped != null) return GpuPresentOutcome.None;
        AssertOwner();
        if (_drawing)
        {
            _missedFrame = true;
            return GpuPresentOutcome.None;
        }
        _frame.CopyCells(screenBuffer, cols, rows);
        (_frame.CursorX, _frame.CursorY, _frame.CursorType) = (_cursorX, _cursorY, _cursorType);
        _frame.Graphics = GraphicsFrame;
        _frame.Embedded = EmbeddedFrames;
        _frame.Scene = PinScene(cols, rows);
        _frame.Theme = _styledTheme;
        (_frame.Density, _frame.Grid) = (_requestedDensity, _requestedGrid);
        _frame.Surface = HostedSize;
        _frame.Palette = _physicalPalette;
        _frame.Effect = _displayEffect;
        _frame.Hover = StyledHover;
        _frame.Frame = ++_submittedFrames;
        PinCaptureFrame();
        FrameConsumedForTesting?.Invoke(_frame.Buffer, _frame.Scene);
        if (_device == IntPtr.Zero) return GpuPresentOutcome.None;
        _waiting = Waiting.Cells;
        // While SDL reports errors a new frame does not shorten the pause: the attempts stay a matter of time. Otherwise the
        // pauses count from the newest frame, so that the last one of a burst does not inherit the long pauses of the others.
        bool failing = _nativeFailures > 0 && LastOutcome == GpuPresentOutcome.Failed;
        if (!failing) _attempts = 0;
        return failing && RetryDelayMilliseconds() > 0 ? GpuPresentOutcome.Failed : PresentWaiting();
    }

    /// <summary>Presents only a cleared window: what is shown before the application has cells.</summary>
    public bool RenderFrame()
    {
        if (_disposed || _stopped != null || _drawing || _device == IntPtr.Zero) return false;
        AssertOwner();
        _waiting = Waiting.Clear;
        return PresentWaiting() == GpuPresentOutcome.Presented;
    }

    private bool _missedFrame;

    /// <summary>True once when a frame was submitted while another one was drawn, and was therefore not taken.</summary>
    internal bool TakeMissedFrame()
    {
        bool missed = _missedFrame;
        _missedFrame = false;
        return missed;
    }

    /// <summary>Tries the waiting frame again when its pause is over. The driver calls it once per pump that has no new frame.</summary>
    internal GpuPresentOutcome RetryPresentation()
    {
        ReportStop();
        if (_waiting == Waiting.Nothing || _drawing || _disposed || _stopped != null || !WindowVisible) return GpuPresentOutcome.None;
        AssertOwner();
        return RetryDelayMilliseconds() > 0 ? GpuPresentOutcome.None : PresentWaiting();
    }

    private GpuPresentOutcome PresentWaiting()
    {
        GpuPresentOutcome outcome = GpuPresentOutcome.None;
        Exception? stop = null;
        _drawing = true;
        try
        {
            if (DeviceCheckDue() && DeviceGone(null)) outcome = GpuPresentOutcome.Failed;
            else if (_waiting == Waiting.Cells && !ApplyFrameCell()) outcome = GpuPresentOutcome.Failed;
            else if (!WindowVisible) outcome = GpuPresentOutcome.NotVisible;
            else
            {
                try { outcome = Host != null ? PresentHosted() : Present(); }
                catch (Exception ex)
                {
                    outcome = GpuPresentOutcome.Failed;
                    stop = RecoverFromRecordingFailure(ex);
                }
            }
            LastOutcome = outcome;
            Schedule(outcome);
            if (_deviceLost == null) ServeCaptureRequest(); // not bound to the window: a hidden one is captured too
        }
        finally { _drawing = false; }
        StopIfDeviceLost();
        if (stop != null) throw Stop(stop.Message, stop);
        if (_nativeFailures >= MaxNativeFailures) throw Stop(_nativeFailure!, null);
        return outcome;
    }

    /// <summary>What became of the last attempt. Diagnostics and tests.</summary>
    internal GpuPresentOutcome LastOutcome { get; private set; }

    // ── one presentation: the only place that acquires a swapchain image ────────────────────────────────────

    private GpuPresentOutcome Present()
    {
        bool measured = _options.DiagnosticsEnabled;
        long start = measured ? Stopwatch.GetTimestamp() : 0;
        bool clear = _waiting == Waiting.Clear;

        // What may wait for the GPU or allocate comes first: no image is held meanwhile.
        if (!clear) PrepareFrame(_frame);

        var commands = new GpuCommandBuffer(FrameCallsForTesting);
        if (!commands.Acquire(_device)) return NativeFailure("SDL_AcquireGPUCommandBuffer");

        long acquire = measured ? Stopwatch.GetTimestamp() : 0;
        bool answered = commands.AcquireImage(_window, out IntPtr image, out uint width, out uint height);
        if (image == IntPtr.Zero)
        {
            string error = answered ? "" : FrameCallsForTesting.Error();
            // Not to be repeated on Direct3D 12, whatever the reason: see the failure rules above.
            if (!answered && _backend == Direct3D12) _deviceLost ??= $"SDL_AcquireGPUSwapchainTexture failed: {error}";
            if (_deviceLost == null && !GpuDeviceLoss.In(error)) commands.Abandon(); // left alone with the device
            if (!answered)
            {
                return NativeFailure("SDL_AcquireGPUSwapchainTexture", error);
            }
            _diag.RecordSwapchainSkipped();
            _framesSkipped++;
            return GpuPresentOutcome.Deferred;
        }
        if (measured) _diag.RecordAcquireSwapchain(Stopwatch.GetElapsedTime(acquire));

        DrawnFrame drawn = default;
        try
        {
            if (clear) ClearTarget(commands.Handle, image, _clearColor);
            else drawn = DrawFrame(commands.Handle, image, width, height, _frame);
            RecordingForTesting?.Invoke();
        }
        catch (Exception ex)
        {
            if (DeviceGone(ex.Message)) throw; // the command buffer is left alone too
            // The image must go back, and that shows it: black, not half a picture.
            ClearTarget(commands.Handle, image, s_black);
            commands.Abandon();
            throw; // the pipeline is built again (RecoverFromRecordingFailure)
        }

        long submit = measured ? Stopwatch.GetTimestamp() : 0;
        if (!commands.Submit())
        {
            _uploadsLost = true; // the atlases and pictures recorded in it may never have reached the GPU
            return NativeFailure("SDL_SubmitGPUCommandBuffer");
        }
        if (!clear)
        {
            _presentedEffect = drawn.Effect;
            _presentedPaletteStage = drawn.Palette;
        }
        _framesPresented++;
        _deviceSeen = Stopwatch.GetTimestamp();
        if (measured)
        {
            if (!clear)
            {
                if (drawn.Shader) _diag.RecordVertexBuild(drawn.VertexBuild);
                _diag.RecordRenderPass(drawn.Record);
                if (drawn.Styled) _diag.RecordStyledBuild(_termPipeline!.LastStyledBuild);
            }
            _diag.RecordSubmit(Stopwatch.GetElapsedTime(submit));
            _diag.RecordFrame(Stopwatch.GetElapsedTime(start));
            _diag.MaybeReportSummary();
        }
        return GpuPresentOutcome.Presented;
    }

    // ── scheduling ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The longest pause between two attempts for an image. A window event or a new frame is tried at once.</summary>
    internal const int MaxRetryMilliseconds = 100;

    /// <summary>The longest pause between two attempts while SDL reports errors.</summary>
    internal int MaxFailurePauseMilliseconds { get; init; } = 1000;

    // The usual wait for an image is one to three refreshes: looked at closely that long, then ever more rarely.
    private const int CloseAttempts = 12, ClosePauseMilliseconds = 4;

    private int _attempts;      // of the newest frame, without being presented
    private long _nextAttempt;  // Stopwatch time

    private void Schedule(GpuPresentOutcome outcome)
    {
        switch (outcome)
        {
            case GpuPresentOutcome.Presented:
                _waiting = Waiting.Nothing;
                _attempts = _nativeFailures = _recordingFailures = 0;
                break;
            case GpuPresentOutcome.Deferred or GpuPresentOutcome.Failed:
                // Without an image but without an error SDL works again: close attempts, also after errors.
                bool failing = outcome == GpuPresentOutcome.Failed && _nativeFailures > 0;
                int attempt = failing ? _attempts = 0 : _attempts++;
                int pause = failing ? Math.Min(MaxFailurePauseMilliseconds, 1 << Math.Min(_nativeFailures - 1, 10))
                    : attempt < CloseAttempts ? Math.Min(ClosePauseMilliseconds, 1 << Math.Min(attempt, 7))
                    : Math.Min(MaxRetryMilliseconds, ClosePauseMilliseconds << Math.Min(attempt - CloseAttempts + 1, 7));
                _nextAttempt = Stopwatch.GetTimestamp() + pause * Stopwatch.Frequency / 1000;
                break;
        }
    }

    private int RetryDelayMilliseconds()
    {
        long left = _nextAttempt - Stopwatch.GetTimestamp();
        return left <= 0 ? 0 : (int)(left * 1000 / Stopwatch.Frequency + 1);
    }

    /// <summary>
    /// How long the event loop may wait before it must pump again for the renderer: until the waiting frame is tried again
    /// or a capture's fence is asked again. -1: nothing is pending, wait as long as wanted.
    /// </summary>
    internal int WorkDelayMilliseconds
    {
        get
        {
            if (_stopToReport != null) return 0;
            if (_disposed || _stopped != null) return -1;
            int delay = _waiting != Waiting.Nothing && WindowVisible ? RetryDelayMilliseconds() : -1;
            if (_readback != null) delay = delay < 0 ? CapturePollMilliseconds : Math.Min(delay, CapturePollMilliseconds);
            return delay;
        }
    }

    // ── failures ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Attempts in a row that may fail in SDL before the renderer stops: with their pauses about half a minute.</summary>
    internal const int MaxNativeFailures = 40;

    private int _nativeFailures, _recordingFailures;
    private string? _nativeFailure;
    private string? _stopped;

    /// <summary>Why the renderer gave up and draws nothing any more, or null.</summary>
    internal string? StoppedReason => _stopped;

    /// <summary>Frames that failed in SDL or while they were recorded. Diagnostics and tests.</summary>
    internal long FramesFailed { get; private set; }

    private GpuPresentOutcome NativeFailure(string call, string? error = null)
    {
        FramesFailed++;
        _nativeFailure = $"{call} failed: {error ?? FrameCallsForTesting.Error()}";
        if (DeviceGone(_nativeFailure)) return GpuPresentOutcome.Failed;
        if (++_nativeFailures == 1) Console.Error.WriteLine($"[SDLGpu] {_nativeFailure}; the frame is tried again.");
        return GpuPresentOutcome.Failed;
    }

    // Null: something was changed and the frame is tried again. Otherwise nothing is left to try.
    private Exception? RecoverFromRecordingFailure(Exception ex)
    {
        FramesFailed++;
        if (DeviceGone(ex.Message)) return ex; // also a loss met before the recording, by a resource that could not be made
        _recordingFailures++;
        if (_termPipeline == null) return _recordingFailures > 1 ? ex : null; // CPU compositing: once more, then stop
        try
        {
            if (_recordingFailures == 1)
            {
                Console.Error.WriteLine($"[SDLGpu] A frame could not be drawn ({ex.Message}); the shader pipeline is built again.");
                RebuildPipeline();
                if (_termPipeline == null) _recordingFailures = 0; // as below
                return null;
            }
            Console.Error.WriteLine($"[SDLGpu] A frame could not be drawn again ({ex.Message}); using CPU compositing.");
            SDL3.SDL.WaitForGPUIdle(_device);
            ReleaseEmbedded();
            ReleaseCellFace();
            TerminalGpuPipeline failed = _termPipeline;
            _termPipeline = null;
            failed.Dispose();
            _recordingFailures = 0; // the compositing gets its own two attempts
            return null;
        }
        catch (Exception recovery)
        {
            DeviceGone(recovery.Message);
            return new AggregateException(ex, recovery);
        }
    }

    private const string Direct3D12 = "direct3d12";

    /// <summary>How long after the last sign of life the device is asked for one before it is drawn with.</summary>
    private const int DeviceCheckMilliseconds = 250;

    private string? _deviceLost;

    /// <summary>The device is lost, and <see cref="Dispose"/> leaves it alone.</summary>
    internal bool DeviceLeftForTesting => _deviceLost != null;

    private long _deviceSeen; // Stopwatch time

    // Only Direct3D 12: a lost device answers "no image now" there for ever, and recording with it can crash in SDL. Vulkan
    // reports the loss itself.
    private bool DeviceCheckDue() => _backend == Direct3D12 && _device != IntPtr.Zero
        && Stopwatch.GetElapsedTime(_deviceSeen).TotalMilliseconds > DeviceCheckMilliseconds;

    /// <summary>
    /// Whether the graphics device is lost, as <paramref name="error"/> says or the device itself when it is asked now: SDL
    /// does not say why a presentation failed on Direct3D 12.
    /// </summary>
    private bool DeviceGone(string? error)
    {
        if (_deviceLost != null) return true;
        if (GpuDeviceLoss.In(error)) _deviceLost = error;
        else if (_backend == Direct3D12 && _device != IntPtr.Zero)
        {
            string? answer = FrameCallsForTesting.CheckDevice(_device);
            if (GpuDeviceLoss.In(answer)) _deviceLost = answer;
            else _deviceSeen = Stopwatch.GetTimestamp();
        }
        return _deviceLost != null;
    }

    private void StopIfDeviceLost()
    {
        if (_deviceLost != null && _stopped == null) throw Stop(_deviceLost, null);
    }

    private InvalidOperationException? _stopException, _stopToReport;

    /// <summary>
    /// The stop reached somebody who asked for a picture and not the application: the next pump throws it once more.
    /// </summary>
    internal void ReportStopToPump() => _stopToReport = _stopException;

    private void ReportStop()
    {
        if (_stopToReport is not { } stop || _disposed) return;
        _stopToReport = null;
        throw new InvalidOperationException(stop.Message, stop);
    }

    private InvalidOperationException Stop(string why, Exception? cause)
    {
        _stopped = why;
        _waiting = Waiting.Nothing;
        CancelDiagnosticCapture();
        return _stopException = new InvalidOperationException(
            $"The SDL GPU renderer cannot continue ({_backend}): {why}. The graphics device may have been lost; restart the " +
            "application, or select another backend with TSHARPVISION_SDLGPU_BACKEND or the SDL renderer driver.", cause);
    }
}
