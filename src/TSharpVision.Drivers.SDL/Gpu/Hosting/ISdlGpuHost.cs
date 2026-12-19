namespace TSharpVision.Drivers.SDL.Gpu.Hosting;

// TV20-R3b.3, experimental and internal: an application that owns its SDL window, GPU device, event loop and presentation
// shows the interface of this library inside its own picture. No supported API: it exists for the architecture analysis and
// the sample TSharpVision.Samples.SDLHostedUI. Nothing here runs in an ordinary application.

/// <summary>
/// Where the interface is in the host's window, in drawable pixels, and how large the texture is that it is drawn into:
/// the same size for exact pixels, another one when the host scales it.
/// </summary>
internal readonly record struct SdlHostedArea(int X, int Y, int Width, int Height, int SurfaceWidth, int SurfaceHeight, float Density)
{
    public static SdlHostedArea Exact(int x, int y, int width, int height, float density) => new(x, y, width, height, width, height, density);

    public bool Contains(float px, float py) => px >= X && py >= Y && px < X + Width && py < Y + Height;

    /// <summary>A drawable pixel of the window as a pixel of the texture; also outside, for a captured pointer.</summary>
    public (float X, float Y) ToSurface(float px, float py) => Width > 0 && Height > 0
        ? ((px - X) * SurfaceWidth / Width, (py - Y) * SurfaceHeight / Height) : (-1f, -1f);
}

/// <summary>
/// What the host lends and what it is asked to do. Everything is used and called on one thread, the one that created the
/// window. Window and device stay the host's: they are never closed, claimed, released or configured here, and must
/// outlive the interface, and so must the cursor that is set when it is shown. Whenever the host calls the interface
/// (create, run, area, dispose) and whenever it returns to it, it has no command buffer open.
/// </summary>
internal interface ISdlGpuHost
{
    IntPtr Window { get; }
    IntPtr Device { get; }

    /// <summary>The host has started SDL_shadercross and ends it after the interface: it is neither started nor ended here.</summary>
    bool ProvidesShaderCross { get; }

    SdlHostedArea Area { get; }

    /// <summary>
    /// One turn of the host's loop, called by every loop of the running interface, also those of modal dialogs, menus and
    /// drags: the host polls SDL, hands events to <see cref="SdlGpuHostedUi.HandleEvent"/>, draws and presents its own
    /// frame. No command buffer of the interface is open meanwhile, and the host must have none open when it returns: the
    /// interface may wait for the device to be idle, and may release the texture of a picture. An exception ends the interface's loops and leaves through
    /// <see cref="SdlGpuHostedUi.Run"/>. When the interface is hidden every loop of the library ends; application code that
    /// repeats a dialog until it is answered with OK would never end, as when an application is closed.
    /// </summary>
    void Pump();

    /// <summary>
    /// Nothing is to be done: the host waits until there is an SDL event, which it handles as in <see cref="Pump"/>,
    /// <paramref name="wake"/> is signalled or the time is over (-1: as long as it likes). It may return at any time.
    /// </summary>
    void Wait(int timeoutMilliseconds, WaitHandle wake);
}
