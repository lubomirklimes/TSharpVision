// TV20e-4 Checkpoint D: Core's optional IPresentationThemeService capability (TDisplay.PresentationThemes) and
// TVDemo's theme menu over it. The service is a fake on a forwarding driver: TSharpVision.Tests does not reference the
// SDL driver, which is exactly what TVDemo's theme code must not need either.
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Samples.TVDemo;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Samples;

[Collection("NonParallel")]
public sealed class PresentationThemeControllerTests : IDisposable
{
    // TV20e-6b: the controller publishes the active presentation for TVDemo's showcase dialogs; never leak it.
    public void Dispose() => DemoPresentation.Styled = false;

    [Fact]
    public void The_controller_publishes_whether_the_active_presentation_is_styled()
    {
        var service = new FakeService();
        var controller = new PresentationThemeController(service);
        Assert.True(controller.Apply("macos-light").Ok);
        Assert.True(DemoPresentation.Styled);
        Assert.False(controller.Apply("invalid:broken").Ok);       // a refused switch keeps the active theme's state
        Assert.True(DemoPresentation.Styled);
        Assert.True(controller.Apply("classic").Ok);
        Assert.False(DemoPresentation.Styled);
    }

    internal sealed class FakeService : IPresentationThemeService
    {
        public readonly List<string> Calls = new();
        public string Active = "classic";
        public IReadOnlyList<PresentationThemeInfo> Themes { get; set; } =
        [
            new("classic", "Classic", PresentationMode.Classic, PresentationThemeSource.BuiltIn, true),
            new("macos-light", "macOS Light", PresentationMode.Styled, PresentationThemeSource.External, true, "macOS-inspired light.",
                baseThemeId: "modern-light", folderName: "macos-light"),
            new("acme", "ACME", PresentationMode.Styled, PresentationThemeSource.External, true, baseThemeId: "modern-light", folderName: "acme"),
            new("invalid:broken", "broken", PresentationMode.Styled, PresentationThemeSource.External, false, folderName: "broken",
                errors: ["colors.accent: expected \"#RRGGBB\""]),
        ];
        public string ActiveThemeId => Active;
        public bool CanReloadActive => Active == "acme";
        public string? ThemesDirectory => "C:\\app\\themes";
        public string Status { get; private set; } = "Theme: Classic";

        public PresentationThemeResult Apply(string themeId)
        {
            Calls.Add("apply " + themeId);
            PresentationThemeInfo? t = Themes.FirstOrDefault(x => x.Id == themeId);
            if (t is not { IsValid: true }) return new(false, Status = $"Theme '{themeId}' is not available.");
            Active = themeId;
            return new(true, Status = $"Theme: {t.Name}.");
        }

        public PresentationThemeResult ReloadActive() { Calls.Add("reload"); return new(CanReloadActive, Status = "Reloaded: ACME."); }
        public PresentationThemeResult Rescan() { Calls.Add("rescan"); return new(true, Status = "Found 2 external theme(s), 1 invalid."); }
    }

    private sealed class ThemedDriver(IDriver inner, IPresentationThemeService themes) : IDriver, IPresentationThemeService
    {
        public void Initialize() => inner.Initialize();
        public void Suspend() => inner.Suspend();
        public void Resume() => inner.Resume();
        public void Shutdown() => inner.Shutdown();
        public ushort GetCols() => inner.GetCols();
        public ushort GetRows() => inner.GetRows();
        public TDisplay.SM GetScreenMode() => inner.GetScreenMode();
        public void SetScreenMode(TDisplay.SM mode) => inner.SetScreenMode(mode);
        public ScreenBuffer AllocateScreenBuffer() => inner.AllocateScreenBuffer();
        public void ClearScreen(ushort cols, ushort rows) => inner.ClearScreen(cols, rows);
        public ushort GetCursorType() => inner.GetCursorType();
        public void SetCursorType(ushort cursorType) => inner.SetCursorType(cursorType);
        public void SetCaretPosition(int x, int y) => inner.SetCaretPosition(x, y);
        public void WriteBuf(int x, int y, int w, int h, Span<TScreenChar> buf) => inner.WriteBuf(x, y, w, h, buf);
        public void MakeBeep() => inner.MakeBeep();
        public void PumpMessages() => inner.PumpMessages();
        public bool ReadKeyEvent(out TEvent ev) => inner.ReadKeyEvent(out ev);
        public bool SupportsMouse => inner.SupportsMouse;
        public bool SupportsTrueColor => inner.SupportsTrueColor;
        public bool SupportsGraphics => inner.SupportsGraphics;
        public KeyboardCapabilities KeyboardCapabilities => inner.KeyboardCapabilities;
        public IReadOnlyList<PresentationThemeInfo> Themes => themes.Themes;
        public string ActiveThemeId => themes.ActiveThemeId;
        public bool CanReloadActive => themes.CanReloadActive;
        public string? ThemesDirectory => themes.ThemesDirectory;
        public string Status => themes.Status;
        public PresentationThemeResult Apply(string themeId) => themes.Apply(themeId);
        public PresentationThemeResult ReloadActive() => themes.ReloadActive();
        public PresentationThemeResult Rescan() => themes.Rescan();
    }

    [Fact]
    public void An_unsupported_driver_reports_no_capability_and_TVDemo_shows_no_theme_items()
    {
        using var driver = new DriverScope();
        Assert.Null(TDisplay.PresentationThemes);
        Assert.Null(PresentationThemeController.TryCreate());
        IDriver? saved = TDisplay.driver;
        try
        {
            TDisplay.driver = null;
            Assert.Null(TDisplay.PresentationThemes);
        }
        finally { TDisplay.driver = saved; }

        TVDemoApp.ThemeControllerFactory = PresentationThemeController.TryCreate;
        try
        {
            using var scope = new DemoTestScope(100, 32);
            Assert.Null(scope.App.ThemeController);
        }
        finally { TVDemoApp.ThemeControllerFactory = null; }
    }

    [Fact]
    public void A_supporting_driver_is_found_per_call_and_dispatches_to_its_service()
    {
        using var driver = new DriverScope();
        var fake = new FakeService();
        IDriver? saved = TDisplay.driver;
        try
        {
            TDisplay.driver = new ThemedDriver(driver.Driver, fake);
            IPresentationThemeService service = Assert.IsAssignableFrom<IPresentationThemeService>(TDisplay.PresentationThemes);
            Assert.Equal(4, service.Themes.Count);
            Assert.True(service.Apply("acme").Success);
            Assert.Equal("acme", service.ActiveThemeId);
            Assert.True(service.CanReloadActive);
            Assert.False(service.Apply("invalid:broken").Success);
            Assert.Equal("acme", service.ActiveThemeId);                 // a failed apply changes nothing
            Assert.Equal(new[] { "apply acme", "apply invalid:broken" }, fake.Calls);
            TDisplay.driver = driver.Driver;                              // driver switch: the capability goes with it
            Assert.Null(TDisplay.PresentationThemes);
        }
        finally { TDisplay.driver = saved; }
        Assert.Equal("", default(PresentationThemeResult).Message);
        Assert.Throws<ArgumentNullException>(() => new PresentationThemeInfo(null!, "x", PresentationMode.Styled, PresentationThemeSource.BuiltIn, true));
    }

    // docs/styled-themes.md "Using themes in your application": the sample, verbatim, compiles and behaves as described.
    static string SwitchTheme(string id)
    {
        if (TDisplay.PresentationThemes is not { } themes)
            return "This display driver has no themes.";
        foreach (PresentationThemeInfo t in themes.Themes)
            Console.Error.WriteLine($"{t.Id}: {t.Name} ({t.Presentation}, {t.Source}{(t.IsValid ? "" : ", invalid")})");
        PresentationThemeResult result = themes.Apply(id);   // e.g. "macos-dark", an external id, or "classic"
        return result.Message;                               // on failure the last good theme stays active
    }

    [Fact]
    public void The_documented_sample_detects_the_capability_and_applies()
    {
        using var driver = new DriverScope();
        Assert.Equal("This display driver has no themes.", SwitchTheme("acme"));
        IDriver? saved = TDisplay.driver;
        try
        {
            var fake = new FakeService();
            TDisplay.driver = new ThemedDriver(driver.Driver, fake);
            Assert.Equal("Theme: ACME.", SwitchTheme("acme"));
            Assert.Equal("acme", fake.ActiveThemeId);
        }
        finally { TDisplay.driver = saved; }
    }

    [Fact]
    public void TVDemo_describes_public_theme_metadata()
    {
        DemoThemeInfo[] items = new PresentationThemeController(new FakeService()).Themes.ToArray();
        Assert.Equal(("built-in (cell renderer)", "Classic Turbo Vision cells."), (items[0].Source, items[0].Detail));
        // TV20e-7: macOS Light is external data; its description still wins over "Extends modern-light.".
        Assert.Equal(("external: macos-light", "macOS-inspired light."), (items[1].Source, items[1].Detail));
        Assert.Equal(("external: acme", "Extends modern-light."), (items[2].Source, items[2].Detail));
        Assert.False(items[3].Valid);
        Assert.Contains("expected", items[3].Detail);
    }

    [Fact]
    public void TVDemo_theme_menu_and_dialog_work_through_the_public_capability_only()
    {
        var fake = new FakeService();
        IDriver? saved = TDisplay.driver;
        TVDemoApp.ThemeControllerFactory = () =>
        {
            // The menu bar is built in the app's constructor: the capability is read from the driver at that moment.
            TDisplay.driver = new ThemedDriver(TDisplay.driver!, fake);
            return PresentationThemeController.TryCreate();
        };
        try
        {
            using var scope = new DemoTestScope(100, 32);
            ScriptedDemoApp app = scope.App;
            Assert.IsType<PresentationThemeController>(app.ThemeController);
            Assert.False(TView.CommandEnabled(ThemeCmd.Reload));
            Assert.Empty(fake.Calls);

            app.RunCommand(ThemeCmd.Dialog);
            ThemeDialog dialog = Assert.Single(ScriptedDemoApp.Descendants(app.DeskTop!).OfType<ThemeDialog>());
            Assert.Equal(fake.Themes.Select(t => t.Id), dialog.Entries.Select(e => e.Id));
            dialog.List.FocusItem(2);
            var apply = ScriptedDemoApp.CommandEvent(ThemeCmd.Apply);
            dialog.HandleEvent(ref apply);
            Assert.Equal("acme", fake.ActiveThemeId);
            Assert.Contains("Theme: ACME.", dialog.StatusText);
            Assert.True(TView.CommandEnabled(ThemeCmd.Reload));

            dialog.List.FocusItem(3);                                     // invalid: refused, reported
            apply = ScriptedDemoApp.CommandEvent(ThemeCmd.Apply);
            dialog.HandleEvent(ref apply);
            Assert.Equal("acme", fake.ActiveThemeId);
            Assert.Contains("not available", dialog.StatusText);

            var rescan = ScriptedDemoApp.CommandEvent(ThemeCmd.Rescan);
            dialog.HandleEvent(ref rescan);
            var reload = ScriptedDemoApp.CommandEvent(ThemeCmd.Reload);
            dialog.HandleEvent(ref reload);
            Assert.Equal(new[] { "apply acme", "apply invalid:broken", "rescan", "reload" }, fake.Calls);
        }
        finally
        {
            TVDemoApp.ThemeControllerFactory = null;
            TDisplay.driver = saved;
        }
    }
}
