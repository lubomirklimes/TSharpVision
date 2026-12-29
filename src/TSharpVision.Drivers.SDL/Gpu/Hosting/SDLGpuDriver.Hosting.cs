using TSharpVision.Config;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Config;
using TSharpVision.Drivers.SDL.Gpu.Hosting;

namespace TSharpVision.Drivers.SDL.Gpu;

// TV20-R3b.3: the driver inside a host's window (see ISdlGpuHost). The same translation, layout, themes and renderer; only
// what belongs to the window's owner is left out or asked of the host.
public partial class SDLGpuDriver
{
    /// <summary>Null in an ordinary application. Set before <see cref="Initialize()"/>.</summary>
    internal ISdlGpuHost? Host { get; init; }

    private bool _hostedActive, _hostedPointerInside, _hostTextInput;
    private IntPtr _hostCursor;
    private IClipboardService? _hostClipboard;
    private readonly HashSet<SDL3.SDL.Scancode> _hostedKeys = []; // pressed for the interface
    private (SDL3.SDL.Rect Area, int Cursor)? _hostTextInputArea;
    private bool _hostsRepeat; // the last key press was the repeat of a key held for the host

    private void InitializeHosted(ISdlGpuHost host)
    {
        if (_attached) return;
        try
        {
            _window = host.Window;
            FontFit = ScreenDriverFactory.Configuration?.Graphics.FontFit ?? FontFitMode.Condense;
            SDLGpuOptions options = CreateRenderer();
            _metrics = _gpuRenderer!.Metrics;
            _scale = HostedScale(host);
            (_cols, _rows) = _metrics.GridForDrawable(_scale.PixelWidth, _scale.PixelHeight);
            _gpuRenderer.HostedSize = (_scale.PixelWidth, _scale.PixelHeight);
            _hostClipboard = ClipboardService.Current;
            ClipboardService.Current = new SdlClipboardService();
            _attached = true;
            TScreen.ScreenWidth = _cols;
            TScreen.ScreenHeight = _rows;
            ApplyConfiguredStyle(_styledTheme ?? ResolveConfiguredStyle(options));
        }
        catch (Exception ex)
        {
            _gpuRenderer?.Dispose();
            _gpuRenderer = null;
            _window = IntPtr.Zero;
            _attached = false;
            RestoreClipboard();
            throw new InvalidOperationException($"{GetType().Name} could not start in its host: {ex.Message}", ex);
        }
    }

    // One "window coordinate" is one pixel of the surface: HandleHostedEvent converts before anything else sees a position.
    private static SdlDisplayScale HostedScale(ISdlGpuHost host)
    {
        SdlHostedArea area = host.Area;
        return SdlDisplayScale.Create(area.SurfaceWidth, area.SurfaceHeight, area.SurfaceWidth, area.SurfaceHeight, area.Density);
    }

    internal void RefreshHostedArea()
    {
        FlushPendingMotion();
        RefreshDisplayScale();
    }

    internal void ActivateHosted()
    {
        if (!_attached || _hostedActive) return;
        _hostedActive = true;
        _hostCursor = SDL3.SDL.GetCursor();
        _textInputArea.Forget();
        _hostTextInputArea = SDL3.SDL.GetTextInputArea(_window, out SDL3.SDL.Rect area, out int cursor) ? (area, cursor) : null;
        _hostTextInput = SDL3.SDL.TextInputActive(_window);
        if (!_hostTextInput) SDL3.SDL.StartTextInput(_window);
        RequestFullRepaint();
    }

    // Nothing of the input that belonged to the interface reaches it when it is shown again, and nothing held stays held.
    internal void DeactivateHosted()
    {
        if (!_hostedActive) return;
        _hostedActive = _hostedPointerInside = false;
        ProcessModifierFocusLost();
        FlushPendingMotion();
        _pendingKeys.Clear();
        _heldButtons = 0;
        _lastModState = 0;
        _pointerCaptured = false;
        _captureDx = _captureDy = 0;
        _hostedKeys.Clear();
        _hostsRepeat = false;
        TEventQueue.DiscardInput();
        if (StyledInputActive) { UpdateStyledHover(-1, -1); PointerLeft(); }
        if (_hostTextInputArea is { } kept) SDL3.SDL.SetTextInputArea(_window, in kept.Area, kept.Cursor);
        if (!_hostTextInput) SDL3.SDL.StopTextInput(_window);
        if (_hostCursor != IntPtr.Zero) SDL3.SDL.SetCursor(_hostCursor);
    }

    /// <summary>True: the event was for the interface. Its position is converted from the window to the surface here.</summary>
    internal bool HandleHostedEvent(SDL3.SDL.Event e)
    {
        if (!_attached || !_hostedActive || Host is not { } host) return false;
        var type = (SDL3.SDL.EventType)e.Type;
        switch (type)
        {
            case SDL3.SDL.EventType.KeyDown:
                if (!OfWindow(e)) return false;
                _hostsRepeat = e.Key.Repeat && !_hostedKeys.Contains(e.Key.Scancode);
                if (_hostsRepeat) return false;
                _hostedKeys.Add(e.Key.Scancode);
                ProcessSdlEvent(e);
                return true;

            case SDL3.SDL.EventType.TextInput:
                if (!OfWindow(e) || _hostsRepeat) return false;
                ProcessSdlEvent(e);
                return true;

            case SDL3.SDL.EventType.KeyUp:
                // Text without a key, from an input method, is the interface's again.
                if (OfWindow(e)) _hostsRepeat = false;
                // The release of a key pressed before the interface was shown is the host's, which holds it for pressed.
                if (!OfWindow(e) || !_hostedKeys.Remove(e.Key.Scancode)) return false;
                ProcessSdlEvent(e);
                return true;

            case SDL3.SDL.EventType.WindowFocusLost:
                if (OfWindow(e)) ProcessSdlEvent(e);
                return false;

            case SDL3.SDL.EventType.WindowMouseLeave:
                if (OfWindow(e)) LeaveHostedArea(e);
                return false;

            case SDL3.SDL.EventType.MouseMotion:
                if (!OfWindow(e)) return false;
                if (!ToSurface(host, ref e.Motion.X, ref e.Motion.Y) && _heldButtons == 0)
                {
                    e.Type = (uint)SDL3.SDL.EventType.WindowMouseLeave;
                    LeaveHostedArea(e);
                    return false;
                }
                _hostedPointerInside = true;
                ProcessSdlEvent(e);
                return true;

            case SDL3.SDL.EventType.MouseButtonDown:
                // A press outside is the host's, unless a button pressed inside is still held.
                if (!OfWindow(e) || !ToSurface(host, ref e.Button.X, ref e.Button.Y) && _heldButtons == 0) return false;
                ProcessSdlEvent(e);
                return true;

            case SDL3.SDL.EventType.MouseButtonUp:
                // The release of a press that was not the interface's (before it was shown, or outside) is not its either.
                if (!OfWindow(e) || (_heldButtons & SdlMouseTranslator.TranslateButton(e.Button.Button)) == 0) return false;
                ToSurface(host, ref e.Button.X, ref e.Button.Y);
                ProcessSdlEvent(e);
                return true;

            case SDL3.SDL.EventType.MouseWheel:
                if (!OfWindow(e) || !ToSurface(host, ref e.Wheel.MouseX, ref e.Wheel.MouseY)) return false;
                ProcessSdlEvent(e);
                return true;

            default:
                return false;
        }
    }

    private bool OfWindow(in SDL3.SDL.Event e) => SDL3.SDL.GetWindowFromEvent(in e) == _window;

    private void LeaveHostedArea(SDL3.SDL.Event leave)
    {
        if (!_hostedPointerInside) return;
        _hostedPointerInside = false;
        ProcessSdlEvent(leave);
        if (_hostCursor != IntPtr.Zero) SDL3.SDL.SetCursor(_hostCursor);
    }

    private bool ToSurface(ISdlGpuHost host, ref float x, ref float y)
    {
        SdlHostedArea area = host.Area;
        SdlDisplayScale window = SdlDisplayScale.Query(_window);
        (float px, float py) = (x * window.ScaleX, y * window.ScaleY);
        (x, y) = area.ToSurface(px, py);
        return area.Contains(px, py);
    }

    // The caret cell in the host's window: the picture of the interface may be moved and scaled there.
    private void ReportHostedTextInputArea(ISdlGpuHost host)
    {
        SdlHostedArea area = host.Area;
        if (!_hostedActive || area.Width <= 0 || area.Height <= 0) return;
        SdlDisplayScale window = SdlDisplayScale.Query(_window);
        (int x, int y, int w, int h) = SdlTextInputArea.OfCaret(_caretX, _caretY, _metrics.PixelWidth, _metrics.PixelHeight,
            area.SurfaceWidth * window.ScaleX / area.Width, area.SurfaceHeight * window.ScaleY / area.Height);
        _textInputArea.Report(_window, ((int)(area.X / window.ScaleX) + x, (int)(area.Y / window.ScaleY) + y, w, h));
    }

    private void ShutdownHosted()
    {
        DeactivateHosted();
        _gpuRenderer?.Dispose();
        _gpuRenderer = null;
        _window = IntPtr.Zero; // the host's, and so are SDL and the device
        _attached = false;
        RestoreClipboard();
    }

    private void RestoreClipboard()
    {
        if (_hostClipboard != null) ClipboardService.Current = _hostClipboard;
        _hostClipboard = null;
    }
}
