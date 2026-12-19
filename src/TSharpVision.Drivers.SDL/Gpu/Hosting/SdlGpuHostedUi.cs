using TSharpVision.Constants;

namespace TSharpVision.Drivers.SDL.Gpu.Hosting;

/// <summary>
/// One session of a hosted interface: the driver with its GPU resources and one application. It can be shown
/// (<see cref="Run"/>) and hidden (<see cref="Hide"/>) any number of times; <see cref="Dispose"/> ends it and leaves the host's
/// window and device as they are. One session at a time: the screen, the event queue and the driver are process-wide.
/// </summary>
internal sealed class SdlGpuHostedUi : IDisposable
{
    private readonly ISdlGpuHost _host;
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly SDLGpuDriver _driver;
    private bool _disposed, _failed;

    /// <summary>Starts the driver on the host's device and creates the application. Throws with everything released.</summary>
    public SdlGpuHostedUi(ISdlGpuHost host, Func<TProgram> create)
    {
        if (TDisplay.driver != null) throw new InvalidOperationException("Another TSharpVision application is active in this process.");
        _host = host;
        _driver = new SDLGpuDriver { Host = host };
        _driver.Initialize();
        TDisplay.driver = _driver;
        TProgram? earlier = TProgram.Newest;
        try { Application = create(); }
        catch
        {
            TProgram.EndUnfinished(earlier);
            Dispose();
            throw;
        }
    }

    public TProgram? Application { get; private set; }

    public SDLGpuDriver Driver => _driver;

    /// <summary>Whether <see cref="Run"/> is on the stack.</summary>
    public bool Running { get; private set; }

    /// <summary>
    /// The finished picture, R8G8B8A8 and opaque, or zero before the first one. It is the interface's and is replaced when
    /// the size changes: to be asked for in every frame, and used in command buffers submitted before the next pump ends.
    /// </summary>
    public IntPtr Texture => _driver.RendererForTesting?.HostedTexture ?? IntPtr.Zero;

    /// <summary>Counts the pictures drawn into <see cref="Texture"/>: unchanged, the host need not present for the interface.</summary>
    public long Revision => _driver.RendererForTesting?.FramesPresented ?? 0;

    /// <summary>
    /// Shows the interface: takes the keyboard's text input and runs the application's ordinary, synchronous loop until
    /// it ends or is hidden. Returns <see cref="Views.cmCancel"/> after <see cref="Hide"/> and <see cref="Views.cmQuit"/> when the
    /// application was left by its user. After an exception the session can only be disposed of;
    /// <see cref="DeviceLostReason"/> then says whether the host's device is lost.
    /// </summary>
    public ushort Run()
    {
        Check();
        if (Running) throw new InvalidOperationException("The hosted interface is running already.");
        if (_failed) throw new InvalidOperationException("The hosted interface has failed and cannot be shown again.");
        Running = _failed = true;
        try
        {
            _driver.ActivateHosted();
            if (!ReferenceEquals(Application!.buffer, TScreen.ScreenBuffer))
            {
                // The area has changed while hidden: laid out before the first picture. The queued event only lays it out once more.
                TEvent resized = default;
                resized.What = Events.evCommand;
                resized.message.command = Views.cmScreenResized;
                Application.HandleEvent(ref resized);
            }
            Application.Run();
            _failed = false;
            return Application.endState;
        }
        finally
        {
            Running = TGroup.LeavingLoops = false;
            // The cancel or the input put back by a view that was left; a command chosen in a menu waits for the next time.
            Application!.DiscardOwnPendingInput();
            _driver.DeactivateHosted();
        }
    }

    /// <summary>
    /// From <see cref="ISdlGpuHost.Pump"/>: ends all loops of the interface. Open modal views return
    /// <see cref="Views.cmCancel"/>; windows and their content stay for the next <see cref="Run"/>. No view is asked, not
    /// one with unsaved work either: nothing is closed.
    /// </summary>
    public void Hide()
    {
        Check();
        if (!Running) return;
        TGroup.LeavingLoops = true;
        Application!.EndModal(Views.cmCancel);
    }

    /// <summary>
    /// Offers an SDL event as the host polled it. True: it was the interface's, and the host should not act on it. Quit
    /// and close requests and everything about the window are never taken. While the interface is hidden nothing is.
    /// </summary>
    public bool HandleEvent(in SDL3.SDL.Event sdlEvent)
    {
        Check();
        return Running && _driver.HandleHostedEvent(sdlEvent);
    }

    /// <summary>The host has changed <see cref="ISdlGpuHost.Area"/>. Also while hidden.</summary>
    public void AreaChanged()
    {
        Check();
        _driver.RefreshHostedArea();
    }

    /// <summary>The host has found its device lost: nothing here will wait for it any more. Then dispose of the session.</summary>
    public void DeviceLost(string reason) => _driver.RendererForTesting?.HostDeviceLost(reason);

    /// <summary>Why the interface or the host takes the device for lost, or null.</summary>
    public string? DeviceLostReason => _driver.RendererForTesting?.DeviceLostReason;

    private void Check()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_thread != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException("The hosted interface belongs to the thread that created it.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        Check();
        if (Running) throw new InvalidOperationException("The hosted interface is still running: hide it first and let Run return.");
        _disposed = true;
        try
        {
            Application?.ShutDown();
            Application?.Dispose();
        }
        finally
        {
            Application = null;
            TDisplay.ForgetApplication();
            try { _driver.Shutdown(); }
            finally { if (ReferenceEquals(TDisplay.driver, _driver)) TDisplay.driver = null; }
        }
    }
}
