namespace TSharpVision.Drivers.SDL.Gpu;

/// <summary>
/// The native calls of one presented frame. <see cref="Sdl"/> is production; tests replace single calls to make a step
/// fail. A replacement stands for the call itself: the lifecycle around it stays the production one.
/// </summary>
internal sealed class GpuFrameCalls
{
    internal delegate bool AcquireImageCall(IntPtr commandBuffer, IntPtr window, out IntPtr texture, out uint width, out uint height);

    internal static readonly GpuFrameCalls Sdl = new();

    internal Func<IntPtr, IntPtr> AcquireCommandBuffer { get; init; } = static device =>
    {
        SdlNativeCalls.Record("SDL_AcquireGPUCommandBuffer");
        SDL3.SDL.ClearError(); // an older error must not pass for this call's
        return SDL3.SDL.AcquireGPUCommandBuffer(device);
    };

    // The call that does not wait for a frame in flight. It can still wait inside: on Vulkan for the presentation
    // engine to give up an image, and for the device while it recreates the swapchain.
    internal AcquireImageCall AcquireImage { get; init; } = static (IntPtr buffer, IntPtr window, out IntPtr texture, out uint width, out uint height) =>
    {
        SdlNativeCalls.Record("SDL_AcquireGPUSwapchainTexture");
        SDL3.SDL.ClearError();
        return SDL3.SDL.AcquireGPUSwapchainTexture(buffer, window, out texture, out width, out height);
    };

    internal Func<IntPtr, bool> Submit { get; init; } = static buffer =>
    {
        SdlNativeCalls.Record("SDL_SubmitGPUCommandBuffer");
        SDL3.SDL.ClearError(); // a failed presentation on Direct3D 12 sets none
        return SDL3.SDL.SubmitGPUCommandBuffer(buffer);
    };

    internal Func<IntPtr, bool> Cancel { get; init; } = static buffer =>
    {
        SdlNativeCalls.Record("SDL_CancelGPUCommandBuffer");
        return SDL3.SDL.CancelGPUCommandBuffer(buffer);
    };

    /// <summary>Null when the device can still create a buffer, else SDL's error.</summary>
    internal Func<IntPtr, string?> CheckDevice { get; init; } = static device =>
    {
        SDL3.SDL.ClearError();
        IntPtr buffer = SDL3.SDL.CreateGPUTransferBuffer(device,
            new SDL3.SDL.GPUTransferBufferCreateInfo { Usage = SDL3.SDL.GPUTransferBufferUsage.Upload, Size = 256 });
        if (buffer == IntPtr.Zero) return SDL3.SDL.GetError() ?? "";
        SDL3.SDL.ReleaseGPUTransferBuffer(device, buffer);
        return null;
    };

    internal Func<string> Error { get; init; } = static () => SDL3.SDL.GetError() ?? "";
}

/// <summary>
/// Recognizes a lost graphics device by SDL's error text, the only thing SDL reports. Code that replaces something it could
/// not create by something simpler must let such an error through: every further call with the device can crash.
/// </summary>
internal static class GpuDeviceLoss
{
    // DXGI_ERROR_DEVICE_REMOVED, _HUNG, _RESET, _DRIVER_INTERNAL_ERROR
    private static readonly string[] s_signs = ["0x887A0005", "0x887A0006", "0x887A0007", "0x887A0020", "VK_ERROR_DEVICE_LOST"];

    public static bool In(string? error) =>
        error != null && Array.Exists(s_signs, sign => error.Contains(sign, StringComparison.OrdinalIgnoreCase));

    public static bool In(Exception error) => In(error.Message);
}

/// <summary>
/// One command buffer of a presented frame, from its acquisition to its only end. SDL forbids to cancel a buffer that
/// holds a swapchain texture, and to touch one that was submitted or cancelled:
/// <code>
/// None --Acquire--> Recording --AcquireImage(texture)--> HoldsImage
/// Recording --Abandon--> Ended (cancelled)
/// Recording, HoldsImage --Submit--> Ended (submitted, whatever the call answers)
/// HoldsImage --Abandon--> Ended (submitted: the only way to give the image back)
/// </code>
/// </summary>
internal struct GpuCommandBuffer(GpuFrameCalls calls)
{
    internal enum Stage { None, Recording, HoldsImage, Ended }

    private IntPtr _handle;

    public Stage State { get; private set; }

    public readonly IntPtr Handle => State is Stage.Recording or Stage.HoldsImage ? _handle
        : throw new InvalidOperationException($"The GPU command buffer is not open ({State}).");

    public bool Acquire(IntPtr device)
    {
        if (State != Stage.None) throw new InvalidOperationException($"A GPU command buffer was already acquired ({State}).");
        _handle = calls.AcquireCommandBuffer(device);
        if (_handle == IntPtr.Zero) return false;
        State = Stage.Recording;
        return true;
    }

    /// <summary>
    /// False: SDL reported an error. True with a zero <paramref name="texture"/>: no image now, which is no error. In both
    /// cases the buffer holds no image and is cancelled by <see cref="Abandon"/>.
    /// </summary>
    public bool AcquireImage(IntPtr window, out IntPtr texture, out uint width, out uint height)
    {
        if (State != Stage.Recording) throw new InvalidOperationException($"No swapchain image can be acquired now ({State}).");
        bool ok = calls.AcquireImage(_handle, window, out texture, out width, out height);
        if (texture != IntPtr.Zero) State = Stage.HoldsImage;
        return ok;
    }

    public bool Submit()
    {
        IntPtr buffer = Handle;
        State = Stage.Ended; // also when the call fails: SDL then still owns the buffer
        return calls.Submit(buffer);
    }

    /// <summary>Ends the buffer without a frame: cancelled, or submitted when it holds an image. Nothing when it has ended.</summary>
    public void Abandon()
    {
        if (State is Stage.None or Stage.Ended) return;
        bool holdsImage = State == Stage.HoldsImage;
        IntPtr buffer = _handle;
        State = Stage.Ended;
        if (holdsImage) calls.Submit(buffer);
        else calls.Cancel(buffer);
    }
}
