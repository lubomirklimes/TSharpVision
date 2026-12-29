using System.Diagnostics;
using TSharpVision.Drivers.SDL.Gpu.Hosting;

namespace TSharpVision.Drivers.SDL.Gpu;

// TV20-R3b.3: the renderer on a borrowed device. The frame is prepared and drawn by the same code as for a window
// (PrepareFrame, DrawFrame), into a texture of our own and in a command buffer of our own, submitted before the host records
// its frame: SDL executes submitted buffers in their order, so the host samples a finished picture without a fence.
internal sealed partial class SDLGpuRenderer
{
    internal const SDL3.SDL.GPUTextureFormat HostedFormat = SDL3.SDL.GPUTextureFormat.R8G8B8A8Unorm;

    /// <summary>Null: the renderer owns its device and claims its window.</summary>
    internal ISdlGpuHost? Host { get; init; }

    /// <summary>The size of the picture for the frames submitted from now on.</summary>
    internal (int Width, int Height) HostedSize { get; set; }

    /// <summary>The last finished picture, or zero.</summary>
    internal IntPtr HostedTexture => _hosted.Texture;

    private (IntPtr Texture, uint Width, uint Height) _hosted, _hostedNext;

    /// <summary>The host knows that its device is lost; <see cref="Dispose"/> does not wait for it then.</summary>
    internal void HostDeviceLost(string reason)
    {
        AssertOwner();
        _deviceLost ??= reason;
    }

    /// <summary>Why the device is taken for lost, or null.</summary>
    internal string? DeviceLostReason => _deviceLost;

    private void BorrowDevice(ISdlGpuHost host)
    {
        _device = host.Device;
        if (_device == IntPtr.Zero || host.Window == IntPtr.Zero) throw new InvalidOperationException("The host has no window or GPU device.");
        _backend = SDL3.SDL.GetGPUDeviceDriver(_device) ?? "(unknown)";
        _targetFormat = HostedFormat;
        LoadFont(host.Area.Density);
        _activeDensity = _requestedDensity = _metrics.Density;
        TryCreateGpuPipeline();
    }

    private GpuPresentOutcome PresentHosted()
    {
        if (_waiting == Waiting.Clear) return GpuPresentOutcome.Presented; // no cells yet: the host shows its own picture
        long start = Stopwatch.GetTimestamp();
        PrepareFrame(_frame);
        (uint width, uint height) = ((uint)Math.Max(1, _frame.Surface.Width), (uint)Math.Max(1, _frame.Surface.Height));
        // A new size gets a new texture, which replaces the old one only once it holds a picture.
        bool resized = _hosted.Texture == IntPtr.Zero || _hosted.Width != width || _hosted.Height != height;
        if (resized && (_hostedNext.Texture == IntPtr.Zero || _hostedNext.Width != width || _hostedNext.Height != height))
        {
            ReleaseHosted(ref _hostedNext);
            _hostedNext = (CreateHostedTexture(width, height), width, height);
        }
        IntPtr target = resized ? _hostedNext.Texture : _hosted.Texture;

        var commands = new GpuCommandBuffer(FrameCallsForTesting);
        if (!commands.Acquire(_device)) return NativeFailure("SDL_AcquireGPUCommandBuffer");
        DrawnFrame drawn;
        try
        {
            drawn = DrawFrame(commands.Handle, target, width, height, _frame);
            RecordingForTesting?.Invoke();
        }
        catch (Exception ex)
        {
            if (DeviceGone(ex.Message)) throw; // the command buffer is left alone too
            commands.Abandon(); // no swapchain image: cancelled, and the old picture stays
            _uploadsLost = true;
            throw;
        }
        if (!commands.Submit())
        {
            _uploadsLost = true;
            return NativeFailure("SDL_SubmitGPUCommandBuffer");
        }
        if (resized)
        {
            ReleaseHosted(ref _hosted); // SDL frees it when no submitted frame uses it any more
            (_hosted, _hostedNext) = (_hostedNext, default);
        }
        _presentedEffect = drawn.Effect;
        _presentedPaletteStage = drawn.Palette;
        _framesPresented++;
        _deviceSeen = Stopwatch.GetTimestamp();
        if (_options.DiagnosticsEnabled)
        {
            if (drawn.Shader) _diag.RecordVertexBuild(drawn.VertexBuild);
            _diag.RecordRenderPass(drawn.Record);
            if (drawn.Styled) _diag.RecordStyledBuild(_termPipeline!.LastStyledBuild);
            _diag.RecordFrame(Stopwatch.GetElapsedTime(start));
            _diag.MaybeReportSummary();
        }
        return GpuPresentOutcome.Presented;
    }

    private IntPtr CreateHostedTexture(uint width, uint height)
    {
        IntPtr texture = SDL3.SDL.CreateGPUTexture(_device, new SDL3.SDL.GPUTextureCreateInfo
        {
            Type = SDL3.SDL.GPUTextureType.TextureType2D, Format = HostedFormat,
            Usage = SDL3.SDL.GPUTextureUsageFlags.ColorTarget | SDL3.SDL.GPUTextureUsageFlags.Sampler,
            Width = width, Height = height, LayerCountOrDepth = 1, NumLevels = 1, SampleCount = SDL3.SDL.GPUSampleCount.SampleCount1,
        });
        return texture != IntPtr.Zero ? texture
            : throw new InvalidOperationException($"SDL_CreateGPUTexture (hosted picture {width}x{height}) failed: {SDL3.SDL.GetError()}");
    }

    private void ReleaseHosted(ref (IntPtr Texture, uint Width, uint Height) surface)
    {
        if (surface.Texture != IntPtr.Zero) SDL3.SDL.ReleaseGPUTexture(_device, surface.Texture);
        surface = default;
    }
}
