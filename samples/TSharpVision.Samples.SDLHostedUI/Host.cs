using System.Diagnostics;
using SDL3;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu.Hosting;

namespace TSharpVision.Samples.SDLHostedUI;

internal enum OverlayLayout { Inset, Full, Scaled }

/// <summary>
/// The application: it creates and owns the window, the GPU device, the swapchain, the event loop and the clock. While the
/// interface is hidden this is an ordinary SDL GPU program and the interface costs nothing. F10 opens the interface: the
/// simulation pauses, its last picture stays, and the interface's synchronous loops call <see cref="Pump"/>, where the
/// host goes on polling, drawing and presenting.
/// </summary>
internal sealed class Host : ISdlGpuHost, IDisposable
{
    private readonly bool _wait;
    private HostRenderer _graphics;
    private bool _quit, _dirty = true;
    private bool _open;
    private bool _deviceLost;
    private int _width, _height;
    private SdlHostedArea _area;
    private long _shownRevision = -1, _lastPresent, _nextTitle;

    public Host(string title, int width = 1000, int height = 700, string? backend = null, SDL.WindowFlags flags = 0, bool wait = true)
    {
        _wait = wait;
        // SDL's hints are the host's. On macOS: Left Option is Alt, and a held letter repeats. The environment still wins.
        SDL.SetHint(SDL.Hints.MacOptionAsAlt, "only_left");
        SDL.SetHint(SDL.Hints.MacPressAndHold, "0");
        if (!SDL.Init(SDL.InitFlags.Video)) throw Error("SDL_Init");
        if (!ShaderCross.Init()) throw Error("SDL_ShaderCross_Init");
        Window = SDL.CreateWindow(title, width, height, SDL.WindowFlags.Resizable | SDL.WindowFlags.HighPixelDensity | flags);
        if (Window == IntPtr.Zero) throw Error("SDL_CreateWindow");
        Device = SDL.CreateGPUDevice(ShaderCross.GetSPIRVShaderFormats(), false, backend);
        if (Device == IntPtr.Zero) throw Error("SDL_CreateGPUDevice");
        if (!SDL.ClaimWindowForGPUDevice(Device, Window)) throw Error("SDL_ClaimWindowForGPUDevice");
        if (!wait && SDL.WindowSupportsGPUPresentMode(Device, Window, SDL.GPUPresentMode.Immediate))
            SDL.SetGPUSwapchainParameters(Device, Window, SDL.GPUSwapchainComposition.SDR, SDL.GPUPresentMode.Immediate);
        Backend = SDL.GetGPUDeviceDriver(Device) ?? "?";
        _graphics = new HostRenderer(Device, SDL.GetGPUSwapchainTextureFormat(Device, Window));
        Title = title;
        UpdateArea();
        Simulation.Resume();
    }

    public IntPtr Window { get; }
    public IntPtr Device { get; private set; }
    public bool ProvidesShaderCross => true;
    public SdlHostedArea Area => _area;
    public string Backend { get; }
    public string Title { get; set; }

    public Simulation Simulation { get; } = new();

    /// <summary>The session of the interface, or null: created when it is first opened, kept while it is hidden.</summary>
    public SdlGpuHostedUi? Ui { get; private set; }

    public DemoUi? Application => Ui?.Application as DemoUi;

    public bool Quitting => _quit;

    public OverlayLayout Layout { get; private set; }

    // ── evidence ────────────────────────────────────────────────────────────

    public long Presented { get; private set; }
    public long NoImage { get; private set; }
    public long Pumps { get; private set; }
    public int Sessions { get; private set; }

    /// <summary>The longest time between two turns of the host's loop since it was reset, in milliseconds.</summary>
    public double LongestGap { get; set; }

    public string? LastFault { get; private set; }

    /// <summary>Called once in every turn, before the host polls. Tests and measurements.</summary>
    public Action? Turn { get; set; }

    /// <summary>Called for every event the host kept for itself. Tests.</summary>
    public Action<SDL.Event>? Kept { get; set; }

    // ── the host's loop ─────────────────────────────────────────────────────

    public void Run()
    {
        while (!_quit) Step();
    }

    /// <summary>One turn with the interface hidden. When the interface is opened, this returns after it is hidden again.</summary>
    public void Step()
    {
        BeginTurn();
        Poll();
        if (_open) RunInterface();
        if (_quit) return;
        Simulation.Advance();
        Present();
    }

    private long _lastTurn;

    private void BeginTurn()
    {
        long now = Stopwatch.GetTimestamp();
        if (_lastTurn != 0) LongestGap = Math.Max(LongestGap, Stopwatch.GetElapsedTime(_lastTurn, now).TotalMilliseconds);
        _lastTurn = now;
        Turn?.Invoke();
        if (now < _nextTitle) return;
        _nextTitle = now + Stopwatch.Frequency / 4;
        SDL.SetWindowTitle(Window, $"{Title} | {Backend} | ticks {Simulation.Ticks} {(_open ? "PAUSED" : "running")} | frames {Presented} | sessions {Sessions}");
    }

    private void Poll()
    {
        while (SDL.PollEvent(out SDL.Event e)) Dispatch(e);
    }

    private void Dispatch(SDL.Event e)
    {
        var type = (SDL.EventType)e.Type;
        switch (type)
        {
            case SDL.EventType.Quit or SDL.EventType.WindowCloseRequested:
                Quit();
                return;

            // The host's keys come before the interface, the release as well as the press.
            case SDL.EventType.KeyDown or SDL.EventType.KeyUp when e.Key.Key is SDL.Keycode.F9 or SDL.Keycode.F10 or SDL.Keycode.F11:
                if (type == SDL.EventType.KeyDown && !e.Key.Repeat) HostKey(e.Key.Key);
                Kept?.Invoke(e);
                return;

            case SDL.EventType.WindowResized or SDL.EventType.WindowPixelSizeChanged or SDL.EventType.WindowDisplayScaleChanged
                or SDL.EventType.WindowDisplayChanged:
                UpdateArea();
                break;

            case SDL.EventType.WindowExposed or SDL.EventType.WindowShown or SDL.EventType.WindowRestored:
                _dirty = true;
                break;
        }
        if (Ui?.HandleEvent(e) != true) Kept?.Invoke(e);
    }

    private void HostKey(SDL.Keycode key)
    {
        switch (key)
        {
            case SDL.Keycode.F9: SetLayout((OverlayLayout)(((int)Layout + 1) % 3)); break;
            case SDL.Keycode.F10 when _open: CloseInterface(); break;
            case SDL.Keycode.F10: OpenInterface(); break;
            case SDL.Keycode.F11: EndSession(); break;
        }
    }

    public void SetLayout(OverlayLayout layout)
    {
        Layout = layout;
        UpdateArea();
    }

    /// <summary>The program ends after this turn, also with a modal dialog open.</summary>
    public void Quit()
    {
        _quit = true;
        CloseInterface();
    }

    // ── the interface ───────────────────────────────────────────────────────

    private bool _endSession;

    public void OpenInterface() => _open = true;

    /// <summary>Hides the interface; its windows and the session stay for the next time.</summary>
    public void CloseInterface()
    {
        _open = false;
        Ui?.Hide();
    }

    /// <summary>Ends the interface and releases everything of it; the host goes on.</summary>
    public void EndSession()
    {
        CloseInterface();
        if (Ui is { Running: true }) _endSession = true; // when its loop has returned
        else DisposeInterface();
    }

    private void RunInterface()
    {
        Simulation.Pause();
        try
        {
            Ui ??= CreateInterface();
            _dirty = true;
            if (Ui.Run() == Views.cmQuit) _endSession = true; // its user left it
        }
        catch (HostFailure)
        {
            // Not the interface but this host, called from its loops.
            _endSession = true;
            throw;
        }
        catch (Exception ex)
        {
            // Whatever failed, all loops of the interface have ended. It is not used any further; the host is unharmed.
            LastFault = ex.Message;
            Console.WriteLine($"The interface has ended: {ex.Message}");
            _endSession = true;
            if (Ui?.DeviceLostReason != null)
            {
                // This sample ends with its device. Another host could create a new one here, and then a new session.
                _deviceLost = true;
                _quit = true;
            }
        }
        finally
        {
            _open = false;
            if (_endSession) DisposeInterface();
            _dirty = true;
            _shownRevision = -1;
            Simulation.Resume();
        }
    }

    private sealed class HostFailure(string message) : InvalidOperationException(message);

    private SdlGpuHostedUi CreateInterface()
    {
        DemoUi? app = null;
        var ui = new SdlGpuHostedUi(this, () => app = new DemoUi());
        app!.ReturnToHost = CloseInterface;
        app.FailDrawing = () => ui.Driver.RendererForTesting!.RecordingForTesting = () => throw new InvalidOperationException("drawing failed for good");
        Sessions++;
        return ui;
    }

    private void DisposeInterface()
    {
        _endSession = false;
        SdlGpuHostedUi? ui = Ui;
        Ui = null;
        ui?.Dispose();
    }

    // The interface's loops come here instead of the host's own loop.
    void ISdlGpuHost.Pump()
    {
        Pumps++;
        BeginTurn();
        Poll();
        // The simulation stands still, so there is something new to show only when the interface or the window has changed.
        if (!_quit && (_dirty || Ui is { } ui && ui.Revision != _shownRevision)) Present();
    }

    void ISdlGpuHost.Wait(int timeoutMilliseconds, WaitHandle wake)
    {
        if (wake.WaitOne(0)) return;
        // Input ends the wait at once; a wake from another thread is seen after this time at the latest.
        const int slice = 10;
        WaitForEvent(_dirty ? 1 : timeoutMilliseconds < 0 ? slice : Math.Min(timeoutMilliseconds, slice));
    }

    private void WaitForEvent(int milliseconds)
    {
        // SDL on Windows cuts the time down to whole milliseconds and does not wait at all for one, hence one more.
        if (SDL.WaitEventTimeout(out SDL.Event e, milliseconds > 0 ? milliseconds + 1 : 0)) Dispatch(e); // SDL has taken it out of the queue
    }

    // ── the host's picture ──────────────────────────────────────────────────

    private void UpdateArea()
    {
        SDL.GetWindowSizeInPixels(Window, out _width, out _height);
        _dirty = true;
        if (_width <= 0 || _height <= 0) return; // minimized: as it was
        float density = SDL.GetWindowPixelDensity(Window);
        if (!(density > 0)) density = 1;
        int mx = _width / 12, my = _height / 10;
        _area = Layout switch
        {
            OverlayLayout.Full => SdlHostedArea.Exact(0, 0, _width, _height, density),
            // Drawn for a larger surface and shown at two thirds of its size.
            OverlayLayout.Scaled => new SdlHostedArea(mx, my, _width - 2 * mx, _height - 2 * my, (_width - 2 * mx) * 3 / 2, (_height - 2 * my) * 3 / 2, density),
            _ => SdlHostedArea.Exact(mx, my, _width - 2 * mx, _height - 2 * my, density),
        };
        Ui?.AreaChanged();
    }

    private void Present()
    {
        if ((SDL.GetWindowFlags(Window) & (SDL.WindowFlags.Minimized | SDL.WindowFlags.Hidden | SDL.WindowFlags.Occluded)) != 0)
        {
            WaitForEvent(5);
            return;
        }
        IntPtr commands = SDL.AcquireGPUCommandBuffer(Device);
        if (commands == IntPtr.Zero) throw Failed($"SDL_AcquireGPUCommandBuffer: {SDL.GetError()}");
        // The host's pace while it runs alone; never a wait while the interface runs, whose loop must stay quick.
        bool ok = _wait && !_open
            ? SDL.WaitAndAcquireGPUSwapchainTexture(commands, Window, out IntPtr image, out uint width, out uint height)
            : SDL.AcquireGPUSwapchainTexture(commands, Window, out image, out width, out height);
        if (!ok || image == IntPtr.Zero)
        {
            string error = ok ? "" : SDL.GetError();
            SDL.CancelGPUCommandBuffer(commands);
            if (!ok) throw Failed($"No swapchain image: {error}");
            NoImage++;
            _dirty = true; // tried again in the next turn
            return;
        }
        SdlGpuHostedUi? ui = _open ? Ui : null;
        long revision = ui?.Revision ?? -1;
        var at = new SDL.GPUViewport { X = _area.X, Y = _area.Y, W = _area.Width, H = _area.Height, MinDepth = 0, MaxDepth = 1 };
        _graphics.Draw(commands, image, width, height, Simulation.Ticks % 100_000 / 1000f, (Simulation.State >> 24) / 2048f,
            ui?.Texture ?? IntPtr.Zero, at, Layout != OverlayLayout.Scaled, Layout == OverlayLayout.Full ? 1f : 0.93f);
        if (!SDL.SubmitGPUCommandBuffer(commands)) throw Failed($"SDL_SubmitGPUCommandBuffer: {SDL.GetError()}");
        Presented++;
        _lastPresent = Stopwatch.GetTimestamp();
        _dirty = false;
        _shownRevision = revision;
    }

    /// <summary>Stopwatch time of the last presented frame.</summary>
    public long LastPresent => _lastPresent;

    // The host's own frame failed: nobody may wait for the device any more, the interface neither.
    private HostFailure Failed(string error)
    {
        _deviceLost = true;
        Ui?.DeviceLost(error);
        return new HostFailure(error);
    }

    private static HostFailure Error(string call) => new($"{call} failed: {SDL.GetError()}");

    public void Dispose()
    {
        DisposeInterface();
        if (_deviceLost) return; // SDL's teardown of a lost device can crash: left to the end of the process
        SDL.WaitForGPUIdle(Device);
        _graphics.Dispose();
        SDL.ReleaseWindowFromGPUDevice(Device, Window);
        SDL.DestroyGPUDevice(Device);
        SDL.DestroyWindow(Window);
        ShaderCross.Quit();
        SDL.Quit();
    }
}
