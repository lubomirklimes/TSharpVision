using System.Diagnostics;
using System.Runtime.InteropServices;
using TSharpVision.Drivers.SDL.Graphics;

namespace TSharpVision.Drivers.SDL.Gpu;

/// <summary>
/// Pixels read back from a frame the GPU renderer actually rendered. RGBA8 (R = byte 0), top row
/// first, <see cref="Width"/> x <see cref="Height"/> device pixels.
/// </summary>
internal sealed record GpuFrameCapture(
    int    Width,
    int    Height,
    string NativeFormat,
    byte[] Rgba,
    string Mode,
    string Backend,
    long   Frame,
    int    Columns,
    int    Rows,
    int    CursorX,
    int    CursorY,
    ushort CursorType,
    long   FramesPresented,
    long   FramesSkipped,
    TimeSpan GpuWait,
    GpuDisplayEffect Effect = GpuDisplayEffect.Default,
    bool Styled = false);

/// <summary>
/// Native-pixel qualification seams. Nothing here runs unless a capture is requested: a frame checks one field.
/// </summary>
internal sealed partial class SDLGpuRenderer
{
    /// <summary>
    /// Makes <see cref="TryCreateGpuPipeline"/> fail inside its own try block so the production
    /// CPU-compositing fallback is selected. False in normal operation.
    /// </summary>
    internal bool SimulatePipelineFailureForTesting { get; set; }

    /// <summary>True when frames go through the shader pipeline, false on the CPU-compositing fallback.</summary>
    internal bool ShaderPipelineActive => _termPipeline != null;

    /// <summary>The SDL_GPU device handle (zero before <see cref="Initialize"/>).</summary>
    internal IntPtr DeviceForTesting => _device;

    // Frames submitted with a swapchain image / attempts that found none (the frame then waits).
    private long _framesPresented;
    private long _framesSkipped;

    internal long FramesPresented => _framesPresented;
    internal long FramesSkipped   => _framesSkipped;

    // ── Capture request lifecycle ─────────────────────────────────────────────
    //
    // One slot. A request waits for the next submitted frame, which pins an exact copy of itself into it, so a later frame
    // can never be captured in its place. Right after that frame's presentation, whatever became of it, the request is
    // claimed: the pinned frame is drawn a second time into a readable target and its download is submitted with a fence.
    // The fence is asked again by every later pump (ServiceCapture) and never waited for, so a capture does not hold the
    // application. One capture is in flight at most; the next one stays pinned until it is done.
    //
    // Whoever waits for the task on the window's thread must keep pumping: nothing else completes it.
    //
    // An unclaimed request can be cancelled from any thread; a claimed one ends with its fence, its GPU timeout or its
    // token. The readable texture and download buffer are freed at once before the submission, or once the fence is known
    // signalled and waited. When submission or completion is uncertain (no fence, fence timeout or cancellation, failed
    // wait) the GPU may still write them, so they are retained instead: released when a later claim finds their fence
    // signalled, or at device teardown after WaitForGPUIdle. With MaximumRetainedCaptures retained, further claims fail
    // rather than allocate more.

    private sealed class CaptureRequest
    {
        public required long MinFrame { get; init; }
        public required uint TargetWidth { get; init; }
        public required uint TargetHeight { get; init; }
        public required TimeSpan GpuTimeout { get; init; }
        public required CancellationToken Cancellation { get; init; }
        public TaskCompletionSource<GpuFrameCapture> Done { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        // Set by the first submitted frame at or after MinFrame.
        public volatile PinnedFrame? Pinned;
    }

    private readonly record struct RetainedCapture(IntPtr Fence, IntPtr Texture, IntPtr Transfer);

    /// <summary>Retained captures at which new claims fail instead of allocating more GPU memory.</summary>
    internal const int MaximumRetainedCaptures = 2;

    /// <summary>Longest GPU fence poll a request may ask for.</summary>
    internal static readonly TimeSpan MaximumGpuTimeout = TimeSpan.FromSeconds(30);

    private readonly List<RetainedCapture> _retainedCaptures = new();

    internal int RetainedCaptureCount => _retainedCaptures.Count;

    private CaptureRequest? _captureRequest;

    /// <summary>Native calls that finish a capture; tests substitute deterministic faults here only.</summary>
    internal CaptureGpuCalls CaptureCallsForTesting { get; init; } = CaptureGpuCalls.Sdl;

    /// <summary>
    /// Teardown: cancels the unclaimed request and the capture in flight, whose resources are retained until the GPU is
    /// idle.
    /// </summary>
    internal void CancelDiagnosticCapture()
    {
        Interlocked.Exchange(ref _captureRequest, null)?.Done.TrySetCanceled();
        if (_readback is not { } readback) return;
        _readback = null;
        Retain(new RetainedCapture(readback.Fence, readback.Target, readback.Download));
        _inFlight?.Request.Done.TrySetCanceled();
        _inFlight = null;
    }

    /// <summary>Cancels <paramref name="pending"/> if it is still unclaimed; never touches a later request.</summary>
    internal void CancelDiagnosticCapture(Task<GpuFrameCapture> pending)
    {
        CaptureRequest? request = Volatile.Read(ref _captureRequest);
        if (request != null && request.Done.Task == pending
            && Interlocked.CompareExchange(ref _captureRequest, null, request) == request)
            request.Done.TrySetCanceled();
    }

    /// <summary>
    /// False while <paramref name="pending"/> still waits for a frame to be submitted; true once a
    /// submitted frame was pinned for it, or it has already left the slot.
    /// </summary>
    internal bool CaptureFramePinned(Task<GpuFrameCapture> pending)
    {
        CaptureRequest? request = Volatile.Read(ref _captureRequest);
        return request == null || request.Done.Task != pending || request.Pinned != null;
    }

    /// <summary>
    /// Asks to read back the next frame submitted after this call. The frame is
    /// rendered a second time, by the same production code (shader pipeline or CPU fallback, same
    /// cursor, same buffer), into a readable texture of the swapchain's format and size
    /// <paramref name="targetWidth"/> x <paramref name="targetHeight"/>, then downloaded.
    /// Swapchain textures are not used as a copy source: SDL_GPU does not guarantee that.
    /// Geometry, timeout and cancellation are validated before anything is allocated.
    /// </summary>
    internal Task<GpuFrameCapture> RequestCaptureForTesting(uint targetWidth, uint targetHeight, TimeSpan gpuTimeout,
        CancellationToken cancellation = default)
    {
        if (targetWidth > int.MaxValue || targetHeight > int.MaxValue)
            throw new NotSupportedException("Native capture exceeds the 16 MiB RGBA image limit.");
        DiagnosticCaptureLimits.Validate((int)targetWidth, (int)targetHeight);
        if (gpuTimeout <= TimeSpan.Zero || gpuTimeout > MaximumGpuTimeout)
            throw new ArgumentOutOfRangeException(nameof(gpuTimeout));
        cancellation.ThrowIfCancellationRequested();
        if (_disposed || _stopped != null)
            throw new InvalidOperationException("GPU renderer is shutting down.");
        var request = new CaptureRequest
        {
            MinFrame = _submittedFrames + 1, TargetWidth = targetWidth, TargetHeight = targetHeight, GpuTimeout = gpuTimeout,
            Cancellation = cancellation,
        };
        if (Interlocked.CompareExchange(ref _captureRequest, request, null) != null)
            throw new InvalidOperationException("A capture is already pending.");
        return request.Done.Task;
    }

    // SubmitFrame, once _frame is complete.
    private void PinCaptureFrame()
    {
        CaptureRequest? request = Volatile.Read(ref _captureRequest);
        if (request == null || request.Pinned != null || _frame.Frame < request.MinFrame) return;
        request.Pinned = _frame.Copy();
    }

    // Claims a pinned request and submits its capture, unless one is in flight.
    private void ServeCaptureRequest()
    {
        if (_readback != null) return;
        CaptureRequest? request = Volatile.Read(ref _captureRequest);
        PinnedFrame? pinned = request?.Pinned;
        if (request == null || pinned == null) return;
        if (Interlocked.CompareExchange(ref _captureRequest, null, request) != request) return;
        if (request.Cancellation.IsCancellationRequested || _disposed)
        {
            request.Done.TrySetCanceled();
            return;
        }
        try
        {
            if (DeviceGone(null)) throw new InvalidOperationException($"The graphics device is lost: {_deviceLost}");
            ReclaimRetainedCaptures();
            if (RetainedCaptureCount >= MaximumRetainedCaptures)
                throw new InvalidOperationException(
                    "Earlier captures with unknown GPU completion are retained; capture is refused until they complete or the device is torn down.");
            StartCapture(request, pinned);
        }
        catch (OperationCanceledException) { request.Done.TrySetCanceled(); }
        catch (Exception ex)
        {
            DeviceGone(ex.Message); // the caller stops the renderer then (StopIfDeviceLost)
            request.Done.TrySetException(ex);
        }
    }

    /// <summary>How long the event loop waits at most while a capture is in flight.</summary>
    internal const int CapturePollMilliseconds = 1;

    /// <summary>
    /// Once per pump: asks whether the capture in flight is done and then completes its task, and claims the next request.
    /// One field test when there is none.
    /// </summary>
    internal void ServiceCapture()
    {
        if (_disposed || _drawing || (_readback == null && _captureRequest == null)) return;
        AssertOwner();
        if (_readback is { } readback && _inFlight is { } capture)
        {
            byte[]? rgba = null;
            Exception? failure = null;
            try { rgba = PollReadback(readback); }
            catch (Exception ex)
            {
                if (ex is not OperationCanceledException) DeviceGone(ex.Message);
                failure = ex;
            }
            if (rgba == null && failure == null) return;
            (_readback, _inFlight) = (null, null);
            switch (failure)
            {
                case null: capture.Request.Done.TrySetResult(capture.Complete(rgba!, readback.Waited)); break;
                case OperationCanceledException: capture.Request.Done.TrySetCanceled(); break;
                default: capture.Request.Done.TrySetException(failure); break;
            }
        }
        if (_device == IntPtr.Zero) return;
        _drawing = true;
        try { ServeCaptureRequest(); }
        finally { _drawing = false; }
        StopIfDeviceLost();
    }

    private GpuReadback? _readback;
    private CaptureInFlight? _inFlight;

    // What is known of a submitted capture before its pixels are.
    private sealed record CaptureInFlight(CaptureRequest Request, bool Bgra, GpuFrameCapture Description)
    {
        public GpuFrameCapture Complete(byte[] rgba, TimeSpan waited)
        {
            if (Bgra)
                for (int i = 0; i < rgba.Length; i += 4)
                    (rgba[i], rgba[i + 2]) = (rgba[i + 2], rgba[i]);
            return Description with { Rgba = rgba, GpuWait = waited };
        }
    }

    private static bool ShowsTheSamePreviews(PinnedFrame a, PinnedFrame b)
    {
        if (a.Embedded.Length != b.Embedded.Length) return false;
        for (int i = 0; i < a.Embedded.Length; i++)
            if (!ReferenceEquals(a.Embedded[i].Link, b.Embedded[i].Link) || !ReferenceEquals(a.Embedded[i].Content, b.Embedded[i].Content)) return false;
        return true;
    }

    // Records, submits and leaves the capture in flight.
    private void StartCapture(CaptureRequest request, PinnedFrame pinned)
    {
        if (_device == IntPtr.Zero) throw new InvalidOperationException("No GPU device.");
        // It was laid out for another cell when it waited for an earlier capture across a change.
        if (pinned.Density != _activeDensity || !Nullable.Equals(pinned.Grid, _activeGrid))
            throw new InvalidOperationException("The cell changed before the frame could be captured.");
        uint w = request.TargetWidth, h = request.TargetHeight;
        SDL3.SDL.GPUTextureFormat format = _targetFormat;
        string formatName = format.ToString();
        bool bgra = formatName.StartsWith("B8G8R8A8", StringComparison.Ordinal);
        if (!bgra && !formatName.StartsWith("R8G8B8A8", StringComparison.Ordinal))
            throw new NotSupportedException($"Swapchain format {formatName} is not an 8-bit RGBA/BGRA format.");

        PrepareFrame(pinned); // the same work as before a presentation
        // It waited for an earlier capture, and a preview changed meanwhile: its surface now shows the older content again
        // (a surface is only drawn when a frame is prepared), so the application is asked for one more frame.
        if (pinned.Frame != _frame.Frame && !ShowsTheSamePreviews(pinned, _frame)) _missedFrame = true;

        var texInfo = new SDL3.SDL.GPUTextureCreateInfo
        {
            Type              = SDL3.SDL.GPUTextureType.TextureType2D,
            Format            = format,
            Usage             = SDL3.SDL.GPUTextureUsageFlags.ColorTarget | SDL3.SDL.GPUTextureUsageFlags.Sampler,
            Width             = w,
            Height            = h,
            LayerCountOrDepth = 1,
            NumLevels         = 1,
            SampleCount       = SDL3.SDL.GPUSampleCount.SampleCount1,
        };
        IntPtr target = SDL3.SDL.CreateGPUTexture(_device, in texInfo);
        if (target == IntPtr.Zero)
            throw new InvalidOperationException($"CreateGPUTexture (readback target) failed: {SDL3.SDL.GetError()}");

        // Bounded at request time: w * h * 4 <= DiagnosticCaptureLimits.MaximumRgbaBytes.
        uint byteCount = w * h * 4;
        var dlInfo = new SDL3.SDL.GPUTransferBufferCreateInfo
        {
            Usage = SDL3.SDL.GPUTransferBufferUsage.Download,
            Size  = byteCount,
        };
        IntPtr download = SDL3.SDL.CreateGPUTransferBuffer(_device, in dlInfo);
        IntPtr cmdBuf = IntPtr.Zero;
        DrawnFrame drawn;
        CaptureGpuCalls calls = CaptureCallsForTesting;
        try
        {
            if (download == IntPtr.Zero)
                throw new InvalidOperationException($"CreateGPUTransferBuffer (download) failed: {SDL3.SDL.GetError()}");

            SdlNativeCalls.Record("SDL_AcquireGPUCommandBuffer");
            cmdBuf = SDL3.SDL.AcquireGPUCommandBuffer(_device);
            if (cmdBuf == IntPtr.Zero)
                throw new InvalidOperationException($"AcquireGPUCommandBuffer failed: {SDL3.SDL.GetError()}");

            drawn = DrawFrame(cmdBuf, target, w, h, pinned);

            SdlNativeCalls.Record("SDL_BeginGPUCopyPass");
            IntPtr copyPass = SDL3.SDL.BeginGPUCopyPass(cmdBuf);
            var source = new SDL3.SDL.GPUTextureRegion
            {
                Texture = target, MipLevel = 0, Layer = 0, X = 0, Y = 0, Z = 0, W = w, H = h, D = 1,
            };
            var destination = new SDL3.SDL.GPUTextureTransferInfo
            {
                TransferBuffer = download, Offset = 0, PixelsPerRow = w, RowsPerLayer = h,
            };
            SDL3.SDL.DownloadFromGPUTexture(copyPass, in source, in destination);
            SDL3.SDL.EndGPUCopyPass(copyPass);
        }
        catch (Exception ex) when (!DeviceGone(ex.Message))
        {
            // The GPU never saw this command buffer: cancel it and free everything now.
            if (cmdBuf != IntPtr.Zero)
            {
                calls.CancelCommandBuffer(cmdBuf);
                _uploadsLost = true;
            }
            if (download != IntPtr.Zero) calls.ReleaseTransferBuffer(_device, download);
            calls.ReleaseTexture(_device, target);
            throw;
        }

        GpuReadback readback = SubmitReadback(cmdBuf, target, download, byteCount, request.GpuTimeout, request.Cancellation);
        _inFlight = new CaptureInFlight(request, bgra, new GpuFrameCapture((int)w, (int)h, formatName, [], drawn.Shader ? "shader" : "cpu-composite", _backend,
            pinned.Frame, (int)pinned.Columns, (int)pinned.Rows, pinned.CursorX, pinned.CursorY, pinned.CursorType,
            FramesPresented, FramesSkipped, TimeSpan.Zero, drawn.Effect, drawn.Styled));
        _readback = readback;
    }

    /// <summary>A submitted download: its fence, what it writes, and how long it may take from the submission on.</summary>
    internal sealed class GpuReadback(IntPtr fence, IntPtr target, IntPtr download, uint byteCount, TimeSpan timeout,
        CancellationToken cancellation)
    {
        public IntPtr Fence { get; } = fence;
        public IntPtr Target { get; } = target;
        public IntPtr Download { get; } = download;
        public uint ByteCount { get; } = byteCount;
        public TimeSpan Timeout { get; } = timeout;
        public CancellationToken Cancellation { get; } = cancellation;
        public Stopwatch Clock { get; } = Stopwatch.StartNew();
        public TimeSpan Waited { get; set; }
    }

    /// <summary>
    /// Submits a recorded capture. Owns <paramref name="target"/> and <paramref name="download"/> from the call on; without
    /// a fence it retains them (see the lifecycle notes above) and throws.
    /// </summary>
    internal GpuReadback SubmitReadback(IntPtr cmdBuf, IntPtr target, IntPtr download, uint byteCount,
        TimeSpan gpuTimeout, CancellationToken cancellation)
    {
        CaptureGpuCalls calls = CaptureCallsForTesting;
        IntPtr fence = calls.SubmitAndAcquireFence(cmdBuf);
        // From here the command buffer belongs to SDL; completion is unknown until a fence says so.
        if (fence != IntPtr.Zero) return new GpuReadback(fence, target, download, byteCount, gpuTimeout, cancellation);
        _uploadsLost = true;
        Retain(new RetainedCapture(IntPtr.Zero, target, download));
        throw new InvalidOperationException(
            $"SubmitGPUCommandBufferAndAcquireFence failed: {calls.Error()}; completion unknown, target and transfer buffer retained until device teardown.");
    }

    /// <summary>
    /// The pixels once the fence is signalled, or null: not yet. Never waits. The resources are freed with the pixels, or
    /// retained when the capture is given up (timeout, cancellation, failed wait), which throws.
    /// </summary>
    internal byte[]? PollReadback(GpuReadback readback)
    {
        CaptureGpuCalls calls = CaptureCallsForTesting;
        var retained = new RetainedCapture(readback.Fence, readback.Target, readback.Download);
        if (!calls.QueryFence(_device, readback.Fence))
        {
            if (readback.Cancellation.IsCancellationRequested)
            {
                Retain(retained);
                throw new OperationCanceledException("GPU readback cancelled before its fence signalled; target and transfer buffer retained.");
            }
            if (readback.Clock.Elapsed > readback.Timeout)
            {
                Retain(retained);
                throw new TimeoutException($"GPU readback fence not signalled within {readback.Timeout.TotalSeconds:F0} s; target and transfer buffer retained.");
            }
            return null;
        }
        readback.Waited = readback.Clock.Elapsed;
        // The fence is signalled, so this returns at once — but it is what makes SDL clean up
        // the finished command buffer. On Direct3D 12 a download whose row pitch is not
        // 256-byte aligned is staged and only copied into the transfer buffer by that cleanup;
        // QueryGPUFence alone leaves the transfer buffer unwritten.
        if (!calls.WaitFence(_device, readback.Fence))
        {
            Retain(retained);
            throw new InvalidOperationException($"WaitForGPUFences failed: {calls.Error()}; target and transfer buffer retained.");
        }
        calls.ReleaseFence(_device, readback.Fence);

        try
        {
            byte[] rgba = new byte[readback.ByteCount];
            IntPtr mapped = calls.Map(_device, readback.Download);
            if (mapped == IntPtr.Zero)
                throw new InvalidOperationException($"MapGPUTransferBuffer (download) failed: {calls.Error()}");
            Marshal.Copy(mapped, rgba, 0, rgba.Length);
            calls.Unmap(_device, readback.Download);
            return rgba;
        }
        finally
        {
            calls.ReleaseTransferBuffer(_device, readback.Download);
            calls.ReleaseTexture(_device, readback.Target);
        }
    }

    private void Retain(RetainedCapture capture) => _retainedCaptures.Add(capture);

    /// <summary>Frees retained captures whose fence is now signalled and waited.</summary>
    internal void ReclaimRetainedCaptures()
    {
        CaptureGpuCalls calls = CaptureCallsForTesting;
        for (int i = _retainedCaptures.Count - 1; i >= 0; i--)
        {
            RetainedCapture r = _retainedCaptures[i];
            if (r.Fence == IntPtr.Zero || !calls.QueryFence(_device, r.Fence) || !calls.WaitFence(_device, r.Fence))
                continue;
            calls.ReleaseFence(_device, r.Fence);
            calls.ReleaseTransferBuffer(_device, r.Transfer);
            calls.ReleaseTexture(_device, r.Texture);
            _retainedCaptures.RemoveAt(i);
        }
    }

    /// <summary>Teardown only, after WaitForGPUIdle returned: frees every retained capture.</summary>
    internal void ReleaseRetainedCapturesAfterIdle()
    {
        CaptureGpuCalls calls = CaptureCallsForTesting;
        foreach (RetainedCapture r in _retainedCaptures)
        {
            if (r.Fence != IntPtr.Zero) calls.ReleaseFence(_device, r.Fence);
            calls.ReleaseTransferBuffer(_device, r.Transfer);
            calls.ReleaseTexture(_device, r.Texture);
        }
        _retainedCaptures.Clear();
    }
}

/// <summary>
/// The native calls that submit, complete and release a capture. <see cref="Sdl"/> is production;
/// tests replace individual calls to inject submission, fence and wait faults without a GPU.
/// </summary>
internal sealed class CaptureGpuCalls
{
    internal static readonly CaptureGpuCalls Sdl = new();
    internal Func<IntPtr, IntPtr> SubmitAndAcquireFence { get; init; } = buffer =>
    {
        SdlNativeCalls.Record("SDL_SubmitGPUCommandBufferAndAcquireFence");
        return SDL3.SDL.SubmitGPUCommandBufferAndAcquireFence(buffer);
    };
    internal Func<IntPtr, IntPtr, bool> QueryFence { get; init; } = (device, fence) => SDL3.SDL.QueryGPUFence(device, fence);
    internal Func<IntPtr, IntPtr, bool> WaitFence { get; init; } = (device, fence) => SDL3.SDL.WaitForGPUFences(device, true, [fence], 1);
    internal Action<IntPtr, IntPtr> ReleaseFence { get; init; } = (device, fence) => SDL3.SDL.ReleaseGPUFence(device, fence);
    internal Func<IntPtr, IntPtr, IntPtr> Map { get; init; } = (device, buffer) => SDL3.SDL.MapGPUTransferBuffer(device, buffer, false);
    internal Action<IntPtr, IntPtr> Unmap { get; init; } = (device, buffer) => SDL3.SDL.UnmapGPUTransferBuffer(device, buffer);
    internal Action<IntPtr, IntPtr> ReleaseTransferBuffer { get; init; } = (device, buffer) => SDL3.SDL.ReleaseGPUTransferBuffer(device, buffer);
    internal Action<IntPtr, IntPtr> ReleaseTexture { get; init; } = (device, texture) => SDL3.SDL.ReleaseGPUTexture(device, texture);
    internal Action<IntPtr> CancelCommandBuffer { get; init; } = buffer => SDL3.SDL.CancelGPUCommandBuffer(buffer);
    internal Func<string> Error { get; init; } = () => SDL3.SDL.GetError() ?? "";
}
