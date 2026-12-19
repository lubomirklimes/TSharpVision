// InputTrace — opt-in input-routing diagnostics for TSharpVision.
//
// Enable by setting the environment variable:
//   TSHARPVISION_TRACE_INPUT=1
//
// Output is written to  tsharpvision-input-trace.log  in the CWD. Keys that type are written without their identity;
//   TSHARPVISION_TRACE_INPUT_TEXT=1
// writes that too, and with it every password that is entered.
// All public methods are no-ops when tracing is disabled, so the flag can
// stay in shipped builds without runtime overhead.
using System;
using System.IO;
using System.Text;
using TSharpVision.Constants;

namespace TSharpVision;

/// <summary>
/// Opt-in input-routing trace.  Enabled at process start when the environment
/// variable <c>TSHARPVISION_TRACE_INPUT=1</c>.
/// Output goes to <c>tsharpvision-input-trace.log</c> in the working directory.
/// </summary>
/// <remarks>
/// What is typed is left out: an event of a key that can type is written with its modifiers only, without its text, key code
/// and scan codes. <c>TSHARPVISION_TRACE_INPUT_TEXT=1</c>, set as well, writes them. Such a trace holds everything that is
/// entered in readable form; never use it while entering real credentials.
/// </remarks>
public static class InputTrace
{
    // ---- public API -------------------------------------------------------

    /// <summary>True when TSHARPVISION_TRACE_INPUT=1 was set at process start.</summary>
    public static readonly bool Enabled = IsEnabled(Environment.GetEnvironmentVariable);

    /// <summary>The documented variable name; environment names are case-sensitive on macOS and Linux.</summary>
    internal const string EnvironmentVariable = "TSHARPVISION_TRACE_INPUT";
    // The mixed-case spelling the implementation once read, still honoured when the documented name is unset.
    internal const string LegacyEnvironmentVariable = "TSharpVision_TRACE_INPUT";
    internal const string TextEnvironmentVariable = "TSHARPVISION_TRACE_INPUT_TEXT";
    internal const string Redacted = "<withheld>";

    /// <summary>Whether the trace says which keys were typed.</summary>
    internal static readonly bool ShowsText = Enabled
        && string.Equals(Environment.GetEnvironmentVariable(TextEnvironmentVariable), "1", StringComparison.Ordinal);

    // Lowercase, so the name is the same on case-sensitive and case-insensitive file systems.
    internal const string LogFileName = "tsharpvision-input-trace.log";

    internal static bool IsEnabled(Func<string, string?> getVariable)
    {
        string? value = getVariable(EnvironmentVariable) ?? getVariable(LegacyEnvironmentVariable);
        return string.Equals(value, "1", StringComparison.Ordinal);
    }

    /// <summary>Write a free-form log line.</summary>
    public static void Log(string stage, string detail)
    {
        if (!Enabled) return;
        WriteRaw($"[{DateTime.Now:HH:mm:ss.fff}] {stage}: {detail}");
    }

    /// <summary>Write a log line that includes a formatted TEvent.</summary>
    public static void LogEvent(string stage, in TEvent ev)
    {
        if (!Enabled) return;
        WriteRaw($"[{DateTime.Now:HH:mm:ss.fff}] {stage}: {FormatEvent(ev)}");
    }

    // ---- formatting helpers -----------------------------------------------

    /// <summary>
    /// Human-readable TEvent summary (short one-liner). Of a key that can type it tells the modifiers only, unless the trace
    /// was started with <c>TSHARPVISION_TRACE_INPUT_TEXT=1</c>.
    /// </summary>
    public static string FormatEvent(in TEvent ev) => FormatEvent(ev, ShowsText);

    /// <summary>
    /// Whether a key event may tell what is typed: by text, by a character in one of its codes, as a digit of the keypad, or as a
    /// key without an identity. A letter with Ctrl and Alt may be an AltGr character or accent. A release does not say
    /// whether its press typed, so the release of a letter with Ctrl or Alt and of a keypad key counts as well.
    /// </summary>
    internal static bool TellsText(in TEvent ev)
    {
        ref readonly KeyDownEvent key = ref ev.keyDown;
        if (!string.IsNullOrEmpty(key.text) || key.keyCode == 0) return true;
        bool release = ev.What == Events.evKeyUp;
        if (release && key.keypadKey is >= Keys.kbKeypad0 and < Keys.kbKeypadEnter) return true;
        const uint altGr = Keys.kbCtrlShift | Keys.kbAltShift;
        if ((release || (key.controlKeyState & altGr) == altGr)
            && (key.keyCode is (>= Keys.kbCtrlA and <= Keys.kbCtrlZ) or Keys.kbAltSpace or Keys.kbAltMinus or Keys.kbAltEqual
                || KeyboardCompatibility.AltCharacter(key.keyCode) != '\0')) return true;
        if (KeyText.IsNamedSpecialKey(key.keyCode)) return false;
        return key.charScan.charCode is >= 0x20 and not 0x7F
            || (byte)key.keyCode is >= 0x20 and not 0x7F
            || key.keyCode is >= Keys.kbKeypad0 and < Keys.kbKeypadEnter;
    }

    internal static string FormatEvent(in TEvent ev, bool showText)
    {
        string whatName = ev.What switch
        {
            Events.evNothing   => "evNothing",
            Events.evMouseDown => "evMouseDown",
            Events.evMouseUp   => "evMouseUp",
            Events.evMouseMove => "evMouseMove",
            Events.evMouseAuto => "evMouseAuto",
            Events.evMouseWheel => "evMouseWheel",
            Events.evKeyDown   => "evKeyDown",
            Events.evModifierChanged => "evModifierChanged",
            Events.evKeyUp     => "evKeyUp",
            Events.evCommand   => "evCommand",
            Events.evBroadcast => "evBroadcast",
            _                  => $"0x{ev.What:X4}",
        };

        var sb = new StringBuilder();
        sb.Append($"what=0x{ev.What:X4}({whatName})");

        if ((ev.What & Events.evKeyboard) != 0
            || ev.What is Events.evKeyUp or Events.evModifierChanged)
        {
            bool show = showText || ev.What == Events.evModifierChanged || !TellsText(ev);
            if (show)
            {
                sb.Append($" kc=0x{ev.keyDown.keyCode:X4} ch=0x{ev.keyDown.charScan.charCode:X2}");
                sb.Append($" scan=0x{ev.keyDown.charScan.scanCode:X2} rawScan=0x{ev.keyDown.raw_scanCode:X2}");
            }
            else sb.Append(" key=").Append(Redacted);
            sb.Append($" control=0x{ev.keyDown.controlKeyState:X8}");
            if (show && !string.IsNullOrEmpty(ev.keyDown.text)) sb.Append($" text={Escape(ev.keyDown.text)}");
        }
        else if ((ev.What & Events.evMessage) != 0)
        {
            string cmdName = ev.message.command switch
            {
                Views.cmMenu   => "cmMenu",
                Views.cmHelp   => "cmHelp",
                Views.cmQuit   => "cmQuit",
                Views.cmClose  => "cmClose",
                Views.cmNext   => "cmNext",
                Views.cmPrev   => "cmPrev",
                Views.cmZoom   => "cmZoom",
                Views.cmResize => "cmResize",
                _              => ev.message.command.ToString(),
            };
            sb.Append($" cmd={ev.message.command}({cmdName})");
        }
        else if ((ev.What & Events.evMouse) != 0 || ev.What == Events.evMouseWheel)
        {
            sb.Append($" btn=0x{ev.mouse.buttons:X2}");
            sb.Append($" at=({ev.mouse.where.x},{ev.mouse.where.y})");
            sb.Append($" flags=0x{ev.mouse.eventFlags:X8}");
            sb.Append($" control=0x{ev.mouse.controlKeyState:X8}");
            if (ev.What == Events.evMouseWheel)
            {
                if ((ev.mouse.eventFlags & Events.meWheelUp) != 0) sb.Append(" wheel=Up");
                else if ((ev.mouse.eventFlags & Events.meWheelDown) != 0) sb.Append(" wheel=Down");
                else if ((ev.mouse.eventFlags & Events.meWheelLeft) != 0) sb.Append(" wheel=Left");
                else if ((ev.mouse.eventFlags & Events.meWheelRight) != 0) sb.Append(" wheel=Right");
            }
            if (ev.mouse.doubleClick) sb.Append(" dbl");
        }

        return sb.ToString();
    }

    private static string Escape(string text)
        => '"' + text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal) + '"';

    // ---- internal ---------------------------------------------------------

    private static readonly StreamWriter? _writer;
    private static readonly object _lock = new object();

    static InputTrace()
    {
        if (!Enabled) return;
        try
        {
            _writer = new StreamWriter(
                path: LogFileName,
                append: false,
                encoding: Encoding.UTF8)
            { AutoFlush = true };
            _writer.WriteLine(ShowsText
                ? $"[WARNING] {TextEnvironmentVariable}=1: THIS FILE CONTAINS EVERYTHING THAT IS TYPED, INCLUDING PASSWORDS. Do not enter real credentials while it is on, and delete the file afterwards."
                : $"[START] Keys that type are written as {Redacted}. {TextEnvironmentVariable}=1 shows them, passwords included.");
            _writer.WriteLine(
                $"[START] TSharpVision input trace — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            _writer.WriteLine(
                "[START] Press F10, Alt+F, F1, Alt+X, click menu bar, click status line.");
            _writer.WriteLine(
                "[START] Each line = one trace stage.  Stages 1-2 = driver, 4 = TProgram, 8 = StatusLine, 7 = MenuView/MenuBar, 9 = Execute, 10 = sample application.");
        }
        catch
        {
            // If the log file can't be opened, disable silently.
        }
    }

    private static void WriteRaw(string line)
    {
        lock (_lock)
        {
            try { _writer?.WriteLine(line); }
            catch { /* ignore I/O errors in trace */ }
        }
    }
}
