// Lists and shows the themes of the SDL GPU driver through the public API of the packages.
//
//   ThemeConsumer                      shows a dialog in the configured theme; Options > the theme names switch at run time
//   ThemeConsumer --theme <id>         the same, but starts in that theme, chosen in code
//   ThemeConsumer --check <id> ...     applies each theme in turn, shows some frames of it, and ends
//
// Exit codes: 0 passed, 1 a check failed, 2 any other error.
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL;
using TSharpVision.Drivers.SDL.Gpu;

int theme = Array.IndexOf(args, "--theme"), check = Array.IndexOf(args, "--check");
ThemeApp? app = null;
try
{
    TSharpVisionRuntime.UseDriver(() => new SDLGpuDriver());
    int exit = TSharpVisionRuntime.Run(() => app = new ThemeApp(theme >= 0 ? args[theme + 1] : null, check >= 0 ? args[(check + 1)..] : null),
        "Theme consumer");
    return exit != 0 ? exit : app!.Failed ? 1 : 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"error: {ex}");
    return 2;
}

internal sealed class ThemeApp : TApplication
{
    private const ushort CmFirstTheme = 2000;
    private readonly Queue<string>? _toCheck;
    private readonly string[] _expected = [];
    private DateTime _next = DateTime.UtcNow.AddSeconds(0.5);
    private bool _listed;

    public bool Failed { get; private set; }

    public ThemeApp(string? startTheme, string[]? check)
    {
        // The driver runs here, so a theme can be applied before the first frame.
        if (startTheme != null) Apply(startTheme);
        if (check != null) { _expected = check; _toCheck = new Queue<string>(check); }
        var dialog = new TDialog(new TRect(8, 3, 64, 17), "Theme consumer");
        dialog.Insert(new TStaticText(new TRect(3, 2, 52, 4), "The quick brown fox jumps over the lazy dog 0123456789"));
        dialog.Insert(new TInputLine(new TRect(3, 5, 40, 6), 80));
        dialog.Insert(new TCheckBoxes(new TRect(3, 7, 30, 9), new TSItem("~F~irst", new TSItem("~S~econd", null))));
        dialog.Insert(new TButton(new TRect(3, 11, 15, 13), "~O~K", Views.cmOK, ButtonConstants.bfDefault));
        DeskTop!.Insert(dialog);
    }

    public override TMenuBar InitMenuBar(TRect r)
    {
        r.b.y = r.a.y + 1;
        TMenuItem? items = null;
        IReadOnlyList<PresentationThemeInfo> themes = TDisplay.PresentationThemes?.Themes ?? [];
        for (int i = themes.Count - 1; i >= 0; i--)
            items = new TMenuItem(themes[i].Name, (ushort)(CmFirstTheme + i), Keys.kbNoKey, Views.hcNoContext, "", items);
        return new TMenuBar(r, new TMenu(new TMenuItem("~T~heme", Keys.kbNoKey, new TMenu(items!))));
    }

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        if (ev.What == Events.evCommand && ev.message.command >= CmFirstTheme && TDisplay.PresentationThemes is { } service
            && ev.message.command - CmFirstTheme < service.Themes.Count)
        {
            Apply(service.Themes[ev.message.command - CmFirstTheme].Id);
            ClearEvent(ref ev);
        }
    }

    public override void Idle()
    {
        base.Idle();
        if (_toCheck == null || DateTime.UtcNow < _next) return;
        _next = DateTime.UtcNow.AddSeconds(0.6);
        if (!_listed)
        {
            _listed = true;
            IPresentationThemeService? service = TDisplay.PresentationThemes;
            Console.WriteLine($"framework={System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription} driver={TDisplay.driver?.GetType().Name}");
            Console.WriteLine($"directory={service?.ThemesDirectory} active={service?.ActiveThemeId}");
            foreach (PresentationThemeInfo t in service?.Themes ?? [])
            {
                Console.WriteLine($"listed={t.Id} source={t.Source} valid={t.IsValid} base={t.BaseThemeId} name={t.Name}");
                foreach (string error in t.Errors) Console.WriteLine($"  error: {error}");
                foreach (string warning in t.Warnings) Console.WriteLine($"  warning: {warning}");
            }
        }
        if (_toCheck.TryDequeue(out string? id)) { Console.Error.WriteLine($"applying={id}"); Apply(id); return; }
        Console.Error.WriteLine("applying=none");
        Message(this, Events.evCommand, Views.cmQuit, null);
    }

    private void Apply(string id)
    {
        PresentationThemeResult result = TDisplay.PresentationThemes?.Apply(id) ?? new(false, "this driver has no themes");
        if (!result.Success) Failed = true;
        Console.WriteLine($"apply={id} success={result.Success} active={TDisplay.PresentationThemes?.ActiveThemeId} message={result.Message}");
    }
}
