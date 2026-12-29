// A portable TSharpVision application: configuration only from code, the driver named in code.
//
//   PortableApp                   code-only configuration, NullDriver; runs a dialog and exits 0 when every check passes
//   PortableApp --console         the same with the Windows console driver (interactive host required)
//   PortableApp --legacy-config   reads the .cfg files as an application without UseConfiguration does
//   PortableApp --discover        names no driver (Native AOT and trimmed builds must refuse to discover one)
//
// Exit codes: 0 passed, 1 a check failed, 4 driver discovery refused, 6 a configuration file was rejected,
// 2 any other error.
using TSharpVision;
using TSharpVision.Config;
using TSharpVision.Constants;
using TSharpVision.Drivers;

const string DiscoverySwitch = "TSharpVision.Drivers.ScreenDriverFactory.IsDiscoverySupported";

bool legacy = args.Contains("--legacy-config");
bool discover = args.Contains("--discover");
bool console = args.Contains("--console");

var configuration = new TSharpVisionConfiguration();
if (!legacy)
    TSharpVisionRuntime.UseConfiguration(configuration);

IDriver? constructed = null;
if (!discover)
{
    if (console)
        TSharpVisionRuntime.UseDriver(() => constructed = new TSharpVision.Drivers.Console.Win32ConsoleDriver());
    else
        TSharpVisionRuntime.UseDriver(() => constructed = new NullDriver(80, 25));
}

string switchValue = AppContext.TryGetSwitch(DiscoverySwitch, out bool enabled) ? (enabled ? "true" : "false") : "unset";
Console.Out.WriteLine($"framework={System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
Console.Out.WriteLine($"discovery switch: {switchValue}");
Console.Out.WriteLine($"dynamic code: {System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported}");

PortableApp? app = null;
int exitCode;
try
{
    exitCode = TSharpVisionRuntime.Run(() => app = new PortableApp(), "Portable consumer");
}
catch (InvalidOperationException ex) when (ex.Message.Contains("fontFit", StringComparison.Ordinal))
{
    Console.Error.WriteLine($"configuration rejected: {ex.Message}");
    return 6;
}
catch (InvalidOperationException ex) when (app is null && ex.Message.Contains("UseDriver", StringComparison.Ordinal))
{
    Console.Error.WriteLine($"driver discovery refused: {ex.Message}");
    return 4;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"error: {ex.GetType().Name}: {ex.Message}");
    return 2;
}

var failures = new List<string>();
void Check(bool condition, string what)
{
    Console.Out.WriteLine($"{(condition ? "ok  " : "FAIL")} {what}");
    if (!condition) failures.Add(what);
}

Check(exitCode == 0, "TSharpVisionRuntime.Run returned 0");
Check(constructed is not null, "the UseDriver factory constructed the driver");
Check(app?.DriverAtStart is not null && ReferenceEquals(app.DriverAtStart, constructed),
    "the active driver is the one the factory constructed");
if (!legacy)
    Check(ReferenceEquals(ScreenDriverFactory.Configuration, configuration),
        "the active configuration is the code configuration");
Check(ScreenDriverFactory.WindowTitle == "Portable consumer", "the window title is the one passed to Run");
Check(app?.DialogScreen?.Contains("Portable check", StringComparison.Ordinal) == true, "the dialog was drawn");
Check(app?.DialogScreen?.Contains("Cancel", StringComparison.Ordinal) == true, "the dialog is in English");
Check(app?.DialogResult == Views.cmOK, "Enter closed the dialog with its default button (OK)");

if (failures.Count > 0)
{
    Console.Out.WriteLine($"PORTABLE CHECK FAILED ({failures.Count} of the checks)");
    return 1;
}
Console.Out.WriteLine("PORTABLE CHECK PASSED");
return 0;

/// <summary>Opens a modal dialog, accepts it with Enter, then quits.</summary>
internal sealed class PortableApp : TApplication
{
    private const ushort CmRunDialog = 1000;
    private int _idleCalls;
    private bool _dialogOpen;

    public IDriver? DriverAtStart { get; private set; }
    public string? DialogScreen { get; private set; }
    public ushort DialogResult { get; private set; }

    public override void Idle()
    {
        base.Idle();
        _idleCalls++;
        if (_idleCalls == 1)
        {
            DriverAtStart = TDisplay.driver;
            Post(Command(CmRunDialog));
        }
        else if (_dialogOpen && DialogScreen is null)
        {
            Redraw();
            DialogScreen = ScreenText();
            var enter = new TEvent { What = Events.evKeyDown };
            enter.keyDown.keyCode = Keys.kbEnter;
            enter.keyDown.charScan.charCode = (byte)'\r';
            TEventQueue.Enqueue(enter);
        }
        else if (_idleCalls > 1000)
        {
            Post(Command(Views.cmQuit));   // never reached when the dialog works; keeps a failure from hanging
        }
    }

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        if (ev.What == Events.evCommand && ev.message.command == CmRunDialog)
        {
            ClearEvent(ref ev);
            RunDialog();
            Post(Command(Views.cmQuit));
        }
    }

    private void RunDialog()
    {
        var dialog = new TDialog(new TRect(15, 6, 65, 15), "Portable check");
        dialog.Insert(new TStaticText(new TRect(3, 2, 47, 3), "One executable, configured from code."));
        dialog.Insert(new TButton(new TRect(10, 5, 22, 7), TSharpVisionIntl.Get("Btn_OK", "~O~K"),
            Views.cmOK, ButtonConstants.bfDefault));
        dialog.Insert(new TButton(new TRect(26, 5, 38, 7), TSharpVisionIntl.Get("Btn_Cancel", "~C~ancel"),
            Views.cmCancel, ButtonConstants.bfNormal));
        dialog.SelectNext(false);
        _dialogOpen = true;
        try
        {
            DialogResult = DeskTop!.ExecView(dialog);
        }
        finally
        {
            _dialogOpen = false;
            dialog.ShutDown();
        }
    }

    private static TEvent Command(ushort command)
    {
        var ev = new TEvent { What = Events.evCommand };
        ev.message.command = command;
        return ev;
    }

    private static void Post(TEvent ev) => TEventQueue.Enqueue(ev);

    private string ScreenText()
    {
        var text = new System.Text.StringBuilder();
        for (int y = 0; y < size.y; y++)
        {
            foreach (TScreenChar cell in buffer!.Data.Slice(y * size.x, size.x))
                if (cell.Kind != TScreenCellKind.Trail) text.Append(cell.GetText());
            text.Append('\n');
        }
        return text.ToString();
    }
}
