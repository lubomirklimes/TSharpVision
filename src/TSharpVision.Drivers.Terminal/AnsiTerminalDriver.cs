// Source: tvision/linux/* (NB: not present in this checkout — the upstream
// Linux driver lives in `tvision/win32/winntcli.cc` for the redirected-stdin
// fallback path; the runtime sequences here are standard xterm/VT220 from
// `man console_codes`).
//
// Selected by the factory on Linux/macOS.
//
// Lifecycle expectations:
//  * Initialize/Shutdown switch the controlling TTY between cooked and
//    raw mode via termios (libc P/Invoke). When stdin or stdout is not a TTY
//    the driver leaves itself unattached and short-circuits every call,
//    matching the Win32 driver's headless-CI behaviour.
//  * Output uses xterm escape sequences emitted on stdout via Console.Out
//    so we don't compete with .NET buffering.
//  * Input uses unistd `read(0, …)` through libc and feeds the byte stream
//    through AnsiKeyDecoder + AnsiMouseDecoder.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Drivers;

namespace TSharpVision.Drivers.Terminal;

/// <summary>ANSI/VT terminal backend with POSIX raw-mode input; initialization remains inactive on Windows or without an attached terminal.</summary>
[ScreenDriver(System = Platform.Linux,   Driver = nameof(AnsiTerminalDriver), Priority = 50)]
[ScreenDriver(System = Platform.MacOS,   Driver = nameof(AnsiTerminalDriver), Priority = 50)]
// Priority = 10 on Windows: below Win32ConsoleDriver (50) so the native driver wins
// by default. TSHARPVISION_DRIVER="AnsiTerminalDriver" can override for decoder testing.
// Initialize() short-circuits on Windows, so no TTY side-effects occur.
[ScreenDriver(System = Platform.Windows, Driver = nameof(AnsiTerminalDriver), Priority = 10)]
public sealed class AnsiTerminalDriver : IDriver, IIdleWaitDriver, IDisposable
{
    // Opaque native termios storage: 128 bytes covers Darwin's 72-byte structure
    // and the supported Linux layouts. Native cfmakeraw owns flag/offset details.
    private const int TermiosBytes = 128;
    private const int STDIN_FILENO = 0;
    private const int STDOUT_FILENO = 1;

    // ---- driver state --------------------------------------------------
    private bool   _attached;
    private volatile bool _stopped;
    private IntPtr _savedTermios = IntPtr.Zero;
    private readonly Lock _savedTermiosLock = new(); // a termination signal arrives on a thread of its own
    private readonly Lock _transition = new(); // held while the terminal is taken or given back, so a signal finds one or the other
    private readonly int _inputFd = STDIN_FILENO;
    private readonly int _outputFd = STDOUT_FILENO;
    private readonly Func<int, bool>? _isForegroundForTesting;
    private bool _withoutJobControl; // found at the start: a terminal lost later belongs to somebody else
    private IDisposable? _terminationSignals;
    private IDisposable? _continueSignal;
    private volatile bool _continued; // PumpMessages takes the terminal: after a stop, or because it could not be taken when asked
    private bool _undecided; // PumpMessages could not take a released terminal yet: its input is that of the shell
    private Thread? _releasing; // gives the terminal back for a termination signal; until Resume nothing else is written
    private long _releasedAt;
    private int _signalsNotAwaited; // counts signals that gave up waiting for _transition; changed under _savedTermiosLock
    private volatile bool _settingsGivenBack; // by such a signal (in the background nothing is changed), or never taken at the start; until the driver takes the terminal
    private ushort _cols = 80;
    private ushort _rows = 25;
    private ushort _cursorType;
    private int _caretX;
    private int _caretY;
    private bool _installedClipboardService;
    private readonly Queue<TEvent> _pendingKeys = new();
    private readonly TerminalInputDecoder _input = new();

    /// <summary>Creates the driver for standard input and output; nothing happens to the terminal before <see cref="Initialize"/>.</summary>
    public AnsiTerminalDriver() { }

    /// <summary>For tests: a pseudo-terminal that is not the controlling terminal of the test process.</summary>
    internal AnsiTerminalDriver(int terminal, Func<int, bool> isForeground)
    {
        _inputFd = _outputFd = terminal;
        _isForegroundForTesting = isForeground;
    }

    /// <inheritdoc />
    public bool SupportsMouse    => true;
    /// <inheritdoc />
    public bool SupportsTrueColor => true;
    /// <inheritdoc />
    public bool SupportsGraphics  => false;
    /// <summary>
    /// Gets keyboard features confirmed at runtime through Kitty protocol negotiation;
    /// legacy ANSI mode reports <see cref="KeyboardCapabilities.None"/>, so the value can
    /// change while the application runs.
    /// </summary>
    public KeyboardCapabilities KeyboardCapabilities => _input.KeyboardCapabilities;

    /// <inheritdoc />
    public void Initialize()
    {
        _stopped = false;
        if (OperatingSystem.IsWindows()) return;
        if (_attached) return;
        using Lock.Scope transition = _transition.EnterScope();
        int signals = Volatile.Read(ref _signalsNotAwaited);
        try
        {
            // Both stdin and stdout must be a real TTY.
            if (TerminalNative.IsATty(_inputFd) == 0 || TerminalNative.IsATty(_outputFd) == 0) return;

            _withoutJobControl = TerminalNative.IsWithoutJobControl(_inputFd);
            // Free any previously saved termios (double-call / Resume guard).
            IntPtr saved = Marshal.AllocHGlobal(TermiosBytes);
            bool known = TerminalNative.GetAttributes(_inputFd, saved) == 0;
            lock (_savedTermiosLock) // a signal may ask for them at any time, but only for complete ones
            {
                if (_savedTermios != IntPtr.Zero) Marshal.FreeHGlobal(_savedTermios);
                _savedTermios = known ? saved : IntPtr.Zero;
            }
            if (!known)
            {
                Marshal.FreeHGlobal(saved);
                return;
            }

            // Before raw mode: from here on a signal waits for the end of this method and then gives the terminal back.
            _terminationSignals ??= TerminationSignals.Register(ReleaseForSignal);
            // The runtime keeps the settings it finds at the first registration, now those of the shell, and sets them again on
            // SIGCONT after its handlers. That could undo the raw mode this driver has just taken again, so it is cancelled.
            _continueSignal ??= PosixSignalRegistration.Create(PosixSignal.SIGCONT, signal =>
            {
                signal.Cancel = true;
                _continued = true;
                TEventQueue.Wake();
            });

            // Not if a signal has given up waiting: the process ends, or PumpMessages takes the terminal later.
            bool taken = !TerminationSignals.MayStillEndProcess && SetRawMode(signals);
            if (!taken) _continued = _settingsGivenBack = true; // PumpMessages takes the terminal; nothing is drawn before
            if (taken)
            {
                // Enable alternate screen + xterm SGR button-motion mouse + hide cursor.
                Write("\x1b[?1049h");           // alt screen
                Write("\x1b[?25l");              // hide cursor
                Write("\x1b[?7l");               // autowrap off: a cell can never wrap or scroll the screen
                Write("\x1b[?1002h\x1b[?1006h"); // mouse press/drag + SGR encoding
            }

            // Query window size.
            if (TerminalNative.GetWindowSize(_outputFd, out var ws) == 0
                && ws.Columns > 0 && ws.Rows > 0)
            {
                _cols = ws.Columns;
                _rows = ws.Rows;
                TScreen.ScreenWidth  = _cols;
                TScreen.ScreenHeight = _rows;
            }

            _attached = true;
            AppDomain.CurrentDomain.ProcessExit -= OnProcessEnding;
            AppDomain.CurrentDomain.ProcessExit += OnProcessEnding;
            AppDomain.CurrentDomain.UnhandledException -= OnProcessEnding;
            AppDomain.CurrentDomain.UnhandledException += OnProcessEnding;

            if (taken) WriteControl(_input.BeginKeyboardNegotiation());

            if (ScreenDriverFactory.WindowTitle is { } title)
                Write($"\x1b]0;{title}\x07");

            ClipboardService.Current = new TerminalClipboardService();
            _installedClipboardService = true;
        }
        catch
        {
            _input.EndKeyboardMode();
            _pendingKeys.Clear();
            lock (_savedTermiosLock)
            {
                if (_savedTermios != IntPtr.Zero)
                {
                    TerminalNative.SetAttributesNow(_inputFd, _savedTermios);
                    Marshal.FreeHGlobal(_savedTermios);
                    _savedTermios = IntPtr.Zero;
                }
            }
            if (_installedClipboardService)
            {
                ClipboardService.Reset();
                _installedClipboardService = false;
            }
            _attached = false;
            _terminationSignals?.Dispose();
            _terminationSignals = null;
            _continueSignal?.Dispose();
            _continueSignal = null;
        }
    }

    /// <inheritdoc />
    public void Suspend()
    {
        using Lock.Scope transition = _transition.EnterScope();
        if (!_attached || Released) return;
        if (_input.EndKeyboardMode() is { } restoreKeyboard)
            WriteControl(restoreKeyboard);
        _pendingKeys.Clear();
        WriteControl(RestoreSequence);
        if (_savedTermios != IntPtr.Zero)
            TerminalNative.SetAttributesNow(_inputFd, _savedTermios);
        _settingsGivenBack = _continued = false; // the host decides when the terminal is taken again
    }

    /// <inheritdoc />
    public void Resume()
    {
        using Lock.Scope transition = _transition.EnterScope();
        if (TerminationSignals.MayStillEndProcess || Volatile.Read(ref _releasing) is { IsAlive: true })
            _continued = true; // the process may end at any moment; if it goes on, PumpMessages takes the terminal
        else
            Resume(Volatile.Read(ref _signalsNotAwaited));
    }

    private bool Resume(int signals)
    {
        using Lock.Scope transition = _transition.EnterScope();
        if (!_attached) return false;
        // Re-apply raw mode without re-saving termios. _savedTermios still holds
        // the original cooked state captured by Initialize(). The OS may have
        // restored the saved (cooked) termios after SIGTSTP, so we must
        // re-apply cfmakeraw.
        _continued = false; // a stop from here on is seen again
        if (_savedTermios != IntPtr.Zero && !SetRawMode(signals)) return false;
        Volatile.Write(ref _releasing, null);
        WriteControl("\x1b[?1049h\x1b[?25l\x1b[?7l\x1b[?1002h\x1b[?1006h"
            + _input.BeginKeyboardNegotiation());
        return true;
    }

    /// <summary>
    /// Applies a raw clone of the saved termios, but not if a signal has given the settings back without waiting for
    /// <see cref="_transition"/> since <paramref name="signals"/> was read: the process may end at any moment, and nobody
    /// would undo raw mode.
    /// </summary>
    private bool SetRawMode(int signals)
    {
        IntPtr raw = Marshal.AllocHGlobal(TermiosBytes);
        try
        {
            lock (_savedTermiosLock)
            {
                if (_signalsNotAwaited != signals) return false;
                unsafe
                {
                    Buffer.MemoryCopy(
                        (void*)_savedTermios, (void*)raw,
                        TermiosBytes, TermiosBytes);
                }
                TerminalNative.MakeRaw(raw);
                if (TerminalNative.SetAttributesNow(_inputFd, raw) != 0)
                    throw new IOException($"tcsetattr failed (errno={Marshal.GetLastPInvokeError()}).");
                _settingsGivenBack = false;
                return true;
            }
        }
        finally { Marshal.FreeHGlobal(raw); }
    }

    /// <inheritdoc />
    public void Shutdown()
    {
        _stopped = true;
        TEventQueue.Wake();
        if (!_attached) return;
        using Lock.Scope transition = _transition.EnterScope();
        Volatile.Read(ref _releasing)?.Join(ReleaseLimit); // it still needs the saved settings
        Suspend();
        AppDomain.CurrentDomain.ProcessExit -= OnProcessEnding;
        AppDomain.CurrentDomain.UnhandledException -= OnProcessEnding;
        _terminationSignals?.Dispose();
        _terminationSignals = null;
        _continueSignal?.Dispose();
        _continueSignal = null;
        _continued = false;
        lock (_savedTermiosLock)
        {
            if (_savedTermios != IntPtr.Zero)
            {
                // A release that still waits for the terminal to read has not come to the settings.
                if (Released) TerminalNative.SetAttributesNow(_inputFd, _savedTermios);
                Marshal.FreeHGlobal(_savedTermios);
                _savedTermios = IntPtr.Zero;
            }
        }
        if (_installedClipboardService)
        {
            ClipboardService.Reset();
            _installedClipboardService = false;
        }
        _attached = false;
        _settingsGivenBack = false;
        Volatile.Write(ref _releasing, null);
    }

    /// <inheritdoc />
    public ushort GetCols() => _cols;
    /// <inheritdoc />
    public ushort GetRows() => _rows;
    /// <inheritdoc />
    public TDisplay.SM GetScreenMode() => TDisplay.SM.CO80;
    /// <summary>Accepts a logical screen-mode request without changing this backend's display mode.</summary>
    public void SetScreenMode(TDisplay.SM mode) { /* TTY size is OS-driven */ }
    /// <inheritdoc />
    public ScreenBuffer AllocateScreenBuffer() => new ScreenBuffer(_cols, _rows);

    /// <inheritdoc />
    public void ClearScreen(ushort cols, ushort rows)
    {
        if (!_attached || ShellHasTerminal) return;
        Write("\x1b[2J\x1b[H");
        Console.Out.Flush();
    }

    /// <inheritdoc />
    public ushort GetCursorType() => _cursorType;

    /// <inheritdoc />
    public void SetCursorType(ushort cursorType)
    {
        _cursorType = cursorType;
        if (!_attached || ShellHasTerminal) return;
        Write(cursorType == 0 ? "\x1b[?25l" : "\x1b[?25h");
        Console.Out.Flush();
    }

    /// <inheritdoc />
    public void SetCaretPosition(int x, int y)
    {
        _caretX = x;
        _caretY = y;
        if (!_attached || ShellHasTerminal) return;
        // CSI rows are 1-based.
        Write($"\x1b[{y + 1};{x + 1}H");
        Console.Out.Flush();
    }

    /// <inheritdoc />
    public void WriteBuf(int x, int y, int w, int h, Span<TScreenChar> buf)
    {
        if (!_attached || ShellHasTerminal || w <= 0 || h <= 0) return;
        Write(FormatBuffer(x, y, w, h, buf, _caretX, _caretY, _cols,
            TSharpVision.Text.TextLayout.DefaultProfile == TSharpVision.Text.TextWidthProfile.Legacy));
        Console.Out.Flush();
    }

    /// <summary>
    /// Gets how grapheme clusters are drawn: each cluster's whole text is written once over its cells and the
    /// cursor is re-anchored to the core's column after it, so the terminal's own width rules cannot shift later
    /// cells. Colour glyphs depend on the terminal and its fonts and are not claimed.
    /// </summary>
    public TextCapabilities TextCapabilities => TextCapabilities.WideCells | TextCapabilities.ClusterText;

    // Each redraw owns its scratch buffer. Session output can cause a redraw on
    // a reader task while the UI thread is drawing a move or resize.
    internal static string FormatBuffer(int x, int y, int w, int h, Span<TScreenChar> buf,
        int caretX, int caretY)
        => FormatBuffer(x, y, w, h, buf, caretX, caretY, 0,
            TSharpVision.Text.TextLayout.DefaultProfile == TSharpVision.Text.TextWidthProfile.Legacy);

    /// <summary>
    /// Formats a redraw. With <paramref name="legacy"/> (the legacy cell-width profile) every cell is written as
    /// its <see cref="TScreenChar.Character"/>, as before clusters existed; otherwise rows go through the shared
    /// width-authoritative VT formatter. <paramref name="screenCols"/> (0 = unknown) is the column no cluster may cross.
    /// </summary>
    internal static string FormatBuffer(int x, int y, int w, int h, Span<TScreenChar> buf,
        int caretX, int caretY, int screenCols, bool legacy)
    {
        var sb = new System.Text.StringBuilder();
        sb.EnsureCapacity(Math.Min(Math.Max(w * h + 32, 256), 64 * 1024));
        TColorAttr lastAttr = default;
        bool first = true;
        if (!legacy)
        {
            bool haveAttr = false;
            for (int row = 0; row < h; row++)
                VtCellFormatter.AppendRow(sb, x, y + row, buf.Slice(row * w, w), screenCols, s_sgr,
                    ref lastAttr, ref haveAttr);
            sb.Append("\x1b[0m");
            AppendCaretPosition(sb, caretX, caretY);
            return sb.ToString();
        }
        for (int row = 0; row < h; row++)
        {
            AppendCaretPosition(sb, x, y + row);
            for (int col = 0; col < w; col++)
            {
                var sc = buf[row * w + col];
                if (first || (byte)sc.Attr != (byte)lastAttr)
                {
                    sb.Append(AttrToSgr(sc.Attr));
                    lastAttr = sc.Attr;
                    first = false;
                }
                // Cell literals may never introduce terminal controls; generated ANSI above stays intact.
                sb.Append(char.IsControl(sc.Character) ? ' ' : sc.Character);
            }
        }
        sb.Append("\x1b[0m");
        AppendCaretPosition(sb, caretX, caretY);
        return sb.ToString();
    }

    /// <inheritdoc />
    public void MakeBeep()
    {
        if (_attached && !ShellHasTerminal) Write("\a");
    }

    /// <inheritdoc />
    public void WaitForEvent(int timeoutMilliseconds, WaitHandle wakeSignal)
    {
        ObjectDisposedException.ThrowIf(_stopped, this);
        if (_pendingKeys.Count != 0) return;
        int timeout = ComputeWaitTimeout(timeoutMilliseconds, _input.NextWaitTimeout);
        if (!_attached || _undecided) wakeSignal.WaitOne(timeout); // a line typed for the shell must not keep the loop awake
        else TerminalNative.WaitForInput(_inputFd, wakeSignal, timeout);
        ObjectDisposedException.ThrowIf(_stopped, this);
    }

    // Resize has no existing SIGWINCH integration: a 100 ms deadline preserves
    // responsiveness while avoiding the previous per-loop zero-timeout probing.
    internal static int ComputeWaitTimeout(int applicationTimeout, int decoderTimeout)
    {
        int timeout = applicationTimeout < 0 ? 100 : Math.Min(applicationTimeout, 100);
        return decoderTimeout < 0 ? timeout : Math.Min(timeout, decoderTimeout);
    }

    /// <inheritdoc />
    public unsafe void PumpMessages()
    {
        if (!_attached) return;
        int signals = Volatile.Read(ref _signalsNotAwaited); // before the state is looked at: a later signal wins
        _undecided = true;
        if (Released)
        {
            if (Volatile.Read(ref _releasing) is { IsAlive: true } || Environment.TickCount64 - _releasedAt < ReleaseEndsAfter) return;
            // Another signal may come now: it is known before it waits for the lock, or it finds the terminal taken.
            using Lock.Scope transition = _transition.EnterScope();
            // That the process still runs is no answer: the application may save its files in its handler for any time.
            if (TerminationSignals.MayStillEndProcess || !IsForeground()) return;
            if (Resume(signals)) RequestRedraw();
        }
        else if (_continued || _settingsGivenBack)
        {
            if (_settingsGivenBack && Environment.TickCount64 - Volatile.Read(ref _releasedAt) < ReleaseEndsAfter) return; // as above
            // A termination signal may come with SIGCONT: it releases the terminal before this or after it, never in between.
            using Lock.Scope transition = _transition.EnterScope();
            if (TerminationSignals.MayStillEndProcess) return;
            if (!Released && IsForeground())
            {
                _continued = false;
                if (_input.EndKeyboardMode() is { } restoreKeyboard) WriteControl(restoreKeyboard); // Resume enters the mode again
                if (Resume(signals)) RequestRedraw();
            }
        }
        _undecided = false;
        // Non-blocking input drain. poll() with timeout=0 checks whether stdin
        // has data before each read() call, preventing the blocking stall that
        // cfmakeraw VMIN=1 (its default) would otherwise cause on idle frames.
        Span<byte> tmp = stackalloc byte[256];
        fixed (byte* p = tmp)
        {
            while (TerminalNative.IsInputReady(_inputFd))
            {
                nint n = TerminalNative.Read(_inputFd, p, (nuint)tmp.Length);
                if (n <= 0) break;
                _input.Feed(tmp[..checked((int)n)], WriteControl);
            }
        }
        PublishNextInputEvent();
        PollResize();
    }

    /// <summary>
    /// Poll the terminal size via ioctl(TIOCGWINSZ). When dimensions change,
    /// updates TScreen and enqueues cmScreenResized, mirroring the Win32
    /// WINDOW_BUFFER_SIZE_EVENT behaviour.
    /// </summary>
    private void PollResize()
    {
        if (!_attached) return;
        if (TerminalNative.GetWindowSize(_outputFd, out var ws) != 0) return;
        if (ws.Columns == 0 || ws.Rows == 0) return;
        if (ws.Columns == _cols && ws.Rows == _rows) return;
        _cols = ws.Columns;
        _rows = ws.Rows;
        TScreen.ScreenWidth  = _cols;
        TScreen.ScreenHeight = _rows;
        RequestRedraw();
    }

    private void RequestRedraw()
    {
        TScreen.ScreenBuffer = AllocateScreenBuffer();
        TEvent resEv = default;
        resEv.What = Events.evCommand;
        resEv.message.command = Views.cmScreenResized;
        TEventQueue.Enqueue(resEv);
    }

    private void PublishNextInputEvent()
    {
        // Publish one native event per framework pump. Holding later mouse input
        // behind a pending key preserves the original byte/event order despite
        // the framework's separate mouse and keyboard retrieval paths.
        if (_pendingKeys.Count != 0 || !_input.TryRead(out TEvent ev)) return;
        if ((ev.What & Events.evMouse) != 0)
            TEventQueue.Enqueue(ev);
        else
            _pendingKeys.Enqueue(ev);
    }

    /// <inheritdoc />
    public bool ReadKeyEvent(out TEvent ev)
    {
        if (_pendingKeys.Count > 0) { ev = _pendingKeys.Dequeue(); return true; }
        ev = default;
        return false;
    }

    /// <summary>Shuts down the backend and releases its display and input resources.</summary>
    public void Dispose() => Shutdown();

    internal string BeginKeyboardNegotiationForTesting() => _input.BeginKeyboardNegotiation();
    internal void FeedInputForTesting(ReadOnlySpan<byte> bytes, Action<string> output)
        => _input.Feed(bytes, output);

    /// <summary>
    /// Marks the output side attached at a fixed size without touching the TTY, so output
    /// methods write their real sequences to <see cref="Console.Out"/> for driver-output
    /// qualification (which redirects it). Raw mode, keyboard negotiation and resize polling
    /// are not started.
    /// </summary>
    internal void AttachOutputForTesting(ushort cols, ushort rows)
    {
        _cols = cols;
        _rows = rows;
        _attached = true;
    }

    /// <summary>Releases the attachment made by <see cref="AttachOutputForTesting"/>; nothing is written.</summary>
    internal void DetachOutputForTesting() => _attached = false;

    // ---- helpers -------------------------------------------------------

    private static void Write(string s) => Console.Write(s);

    private static void WriteControl(string value)
    {
        try
        {
            Console.Write(value);
            Console.Out.Flush();
        }
        catch (IOException)
        {
            // Capability and restore writes are best-effort. A failed outer
            // terminal transport must not break the application input loop.
        }
    }

    private static void AppendCaretPosition(System.Text.StringBuilder sb, int x, int y)
    {
        // CSI rows/columns are 1-based.
        sb.Append("\x1b[");
        sb.Append(y + 1);
        sb.Append(';');
        sb.Append(x + 1);
        sb.Append('H');
    }

    /// <summary>
    /// Translate a tvision <see cref="TColorAttr"/> (FG nibble | BG nibble)
    /// into an SGR escape sequence using the same VGA palette as the SDL driver.
    /// </summary>
    internal static string AttrToSgr(TColorAttr attr)
        => SgrCache[(byte)attr];

    private static string[] BuildSgrCache()
    {
        var cache = new string[256];
        for (int raw = 0; raw < cache.Length; raw++)
        {
            int fg = raw & 0x0F;
            int bg = (raw >> 4) & 0x0F;
            cache[raw] = $"\x1b[0;{VgaToSgr(fg, background: false)};{VgaToSgr(bg, background: true)}m";
        }
        return cache;
    }

    private static string VgaToSgr(int color, bool background)
    {
        uint rgb = Vga16[color & 0x0F];
        byte r = (byte)((rgb >> 16) & 0xFF);
        byte g = (byte)((rgb >> 8) & 0xFF);
        byte b = (byte)(rgb & 0xFF);
        return background
            ? $"48;2;{r};{g};{b}"
            : $"38;2;{r};{g};{b}";
    }

    /// <summary>16-color VGA palette as 0xAARRGGBB, matching SdlPalette.Vga16.</summary>
    private static readonly uint[] Vga16 =
    {
        0xFF000000, // 0  Black
        0xFF0000AA, // 1  Blue
        0xFF00AA00, // 2  Green
        0xFF00AAAA, // 3  Cyan
        0xFFAA0000, // 4  Red
        0xFFAA00AA, // 5  Magenta
        0xFFAA5500, // 6  Brown
        0xFFAAAAAA, // 7  Light Gray
        0xFF555555, // 8  Dark Gray
        0xFF5555FF, // 9  Bright Blue
        0xFF55FF55, // 10 Bright Green
        0xFF55FFFF, // 11 Bright Cyan
        0xFFFF5555, // 12 Bright Red
        0xFFFF55FF, // 13 Bright Magenta
        0xFFFFFF55, // 14 Yellow
        0xFFFFFFFF, // 15 White
    };

    private static readonly string[] SgrCache = BuildSgrCache();

    private static readonly Func<TColorAttr, string> s_sgr = AttrToSgr;

    /// <summary>Leaves the modes <see cref="Initialize"/> set: mouse, autowrap (DECAWM), cursor and the alternate screen.</summary>
    internal const string RestoreSequence = "\x1b[?1006l\x1b[?1002l\x1b[?7h\x1b[?25h\x1b[?1049l";

    // Autowrap and the alternate screen belong to the terminal the shell keeps using: restore them even when the
    // process ends without Shutdown (an unhandled exception outside AppLifecycleGuard, Environment.Exit, a signal).
    private void OnProcessEnding(object? sender, EventArgs e) => RestoreTerminal();

    private const int ReleaseLimit = 500;       // ms: a terminal that nobody reads must not keep the process alive
    private const int ReleaseEndsAfter = 1000;  // ms

    private bool Released => Volatile.Read(ref _releasing) != null;

    // Nothing is drawn: the screen is that of the shell, and PumpMessages asks for a redraw when it takes the terminal.
    private bool ShellHasTerminal => Released || _settingsGivenBack || _continued;

    private bool IsForeground() => _isForegroundForTesting?.Invoke(_inputFd) ?? (_withoutJobControl || TerminalNative.IsForeground(_inputFd));

    // On the runtime's signal thread. The process ends when all handlers have returned.
    private void ReleaseForSignal()
    {
        if (!_transition.TryEnter(ReleaseLimit))
        {
            // The driver itself hangs in a write to a terminal that nobody reads, or gets no processor time. It may still go on
            // before the process ends, so it must see that the settings are no longer its own.
            bool foreground = IsForeground();
            lock (_savedTermiosLock)
            {
                Volatile.Write(ref _releasedAt, Environment.TickCount64);
                _settingsGivenBack = true;
                Volatile.Write(ref _signalsNotAwaited, _signalsNotAwaited + 1); // last: PumpMessages reads it first, without this lock
                if (foreground) RestoreSettings();
            }
            return;
        }
        Thread? releasing;
        try
        {
            if (!_attached || !IsForeground()) return;
            // Another signal may have begun the release. This one ends the process as well, so it waits for it, too.
            releasing = Volatile.Read(ref _releasing);
            if (releasing == null)
            {
                releasing = new Thread(RestoreTerminal) { IsBackground = true, Name = "Terminal release" };
                _releasedAt = Environment.TickCount64;
                Volatile.Write(ref _releasing, releasing);
                releasing.Start();
            }
        }
        finally { _transition.Exit(); }
        if (!releasing.Join(ReleaseLimit)) RestoreSettings(); // nobody reads the terminal: at least its settings
    }

    private void RestoreTerminal()
    {
        if (!_attached) return;
        try { WriteControl(_input.KeyboardRestoreSequence() + RestoreSequence); }
        catch { /* best effort while the process ends */ }
        RestoreSettings();
    }

    private void RestoreSettings()
    {
        lock (_savedTermiosLock)
            if (_savedTermios != IntPtr.Zero) TerminalNative.SetAttributesNow(_inputFd, _savedTermios);
    }
}
