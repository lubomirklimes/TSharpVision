using TSharpVision.Constants;
using TSharpVision.Samples.TVDemo;
using TSharpVision.Tests.Dialogs;
using Xunit;

namespace TSharpVision.Tests.Samples;

// TV20e-1: Options/Theme... and Options/Reload current theme exist only with a theme controller (the SDL GPU driver in
// TVDemo; a fake here). Applying a theme or reloading it goes through the controller only: TVDemo's windows, dialogs and
// their state are untouched, and nothing reads the disk unless Reload or Rescan is invoked.
[Collection("NonParallel")]
public sealed class ThemeMenuTests
{
    private sealed class FakeThemes : IDemoThemeController
    {
        public readonly List<string> Calls = new();
        public bool ReloadFails;
        public List<DemoThemeInfo> List = new()
        {
            new("classic", "Classic", "built-in", true, ""),
            new("modern-light", "Modern Light", "built-in", true, ""),
            new("modern-dark", "Modern Dark", "built-in", true, ""),
            new("acme", "ACME", "external: acme", true, "Extends modern-light."),
            new("invalid:broken", "broken", "external: broken", false, "colors.accent: expected \"#RRGGBB\""),
        };

        public IReadOnlyList<DemoThemeInfo> Themes => List;
        public string ActiveId { get; private set; } = "classic";
        public bool CanReload => ActiveId == "acme";
        public string Status { get; private set; } = "Theme: Classic";
        public string? Directory => "themes";

        public (bool Ok, string Message) Apply(string id)
        {
            Calls.Add("apply " + id);
            DemoThemeInfo? t = List.FirstOrDefault(x => x.Id == id);
            if (t is not { Valid: true }) return (false, Status = $"Theme '{id}' is invalid.");
            ActiveId = id;
            return (true, Status = $"Theme: {t.Name}.");
        }

        public (bool Ok, string Message) Reload()
        {
            Calls.Add("reload");
            return ReloadFails ? (false, Status = "Reload failed: bad colour; keeping the last good version.") : (true, Status = "Reloaded: ACME.");
        }

        public (bool Ok, string Message) Rescan()
        {
            Calls.Add("rescan");
            return (true, Status = "Found 2 external theme(s), 1 invalid.");
        }
    }

    private static DemoTestScope Scope(FakeThemes? themes)
    {
        TVDemoApp.ThemeControllerFactory = themes == null ? null : () => themes;
        try { return new DemoTestScope(100, 32); }
        finally { TVDemoApp.ThemeControllerFactory = null; }
    }

    private static TMenuItem[] Options(ScriptedDemoApp app) =>
        TVDemoMenuNavigationTests.Items(TVDemoMenuNavigationTests.Items(app.MenuBar!.Menu!).Single(i => i.HotChar() == 'O').SubMenu!)
            .Where(i => !string.IsNullOrEmpty(i.Name)).ToArray();

    [Fact]
    public void Without_a_controller_the_options_menu_has_no_theme_items()
    {
        using var scope = Scope(null);
        Assert.DoesNotContain(Options(scope.App), i => i.Command is ThemeCmd.Dialog or ThemeCmd.Reload);
        Assert.Null(scope.App.ThemeController);
    }

    [Fact]
    public void With_a_controller_theme_items_follow_ui_colors_and_reload_is_enabled_for_external_themes_only()
    {
        var themes = new FakeThemes();
        using var scope = Scope(themes);
        TMenuItem[] items = Options(scope.App);
        Assert.Equal(new[] { "UI colors...", "Theme...", "Reload current theme", "Framework palette" },
            items.Take(4).Select(i => i.Name!.Replace("~", "")));
        Assert.Equal(new[] { 'C', 'T', 'R', 'F' }, items.Take(4).Select(i => i.HotChar()));
        Assert.False(TView.CommandEnabled(ThemeCmd.Reload));
        Assert.Empty(themes.Calls);                                  // building the menu reads nothing
    }

    [Fact]
    public void The_theme_dialog_lists_themes_applies_the_focused_one_and_keeps_other_windows_untouched()
    {
        var themes = new FakeThemes();
        using var scope = Scope(themes);
        ScriptedDemoApp app = scope.App;
        var other = new TWindow(new TRect(2, 2, 40, 12), "Other", 1);
        var input = new TInputLine(new TRect(1, 1, 30, 2), 40) { Data = "keep me" };
        other.Insert(input);
        app.DeskTop!.Insert(other);
        var before = new List<TView>();
        app.DeskTop.ForEachView(v => before.Add(v));

        app.RunCommand(ThemeCmd.Dialog);
        ThemeDialog dialog = Assert.Single(ScriptedDemoApp.Descendants(app.DeskTop).OfType<ThemeDialog>());
        Assert.Equal(themes.List.Select(t => t.Id), dialog.Entries.Select(e => e.Id));
        Assert.Equal(0, dialog.List.focused);                      // the active theme (classic) is focused

        dialog.List.FocusItem(3);                                   // ACME
        var apply = ScriptedDemoApp.CommandEvent(ThemeCmd.Apply);
        dialog.HandleEvent(ref apply);
        Assert.Equal(Events.evNothing, apply.What);
        Assert.Equal(new[] { "apply acme" }, themes.Calls);
        Assert.Equal("acme", themes.ActiveId);
        Assert.Contains("Theme: ACME.", dialog.StatusText);
        Assert.True(TView.CommandEnabled(ThemeCmd.Reload));
        Assert.Equal(3, dialog.List.focused);                      // focus stays on the applied entry

        // An invalid entry is listed with its reason and never applied.
        dialog.List.FocusItem(4);
        apply = ScriptedDemoApp.CommandEvent(ThemeCmd.Apply);
        dialog.HandleEvent(ref apply);
        Assert.Equal("acme", themes.ActiveId);
        Assert.Contains("invalid", dialog.StatusText);

        // Opening it again selects the same instance; the other window and its value are untouched.
        app.RunCommand(ThemeCmd.Dialog);
        Assert.Same(dialog, Assert.Single(ScriptedDemoApp.Descendants(app.DeskTop).OfType<ThemeDialog>()));
        Assert.Equal("keep me", input.Data);
        Assert.Contains(other, before);
        var after = new List<TView>();
        app.DeskTop.ForEachView(v => after.Add(v));
        Assert.Equal(before.Count + 1, after.Count);
        Assert.Equal(before, after.Where(v => v is not ThemeDialog));
    }

    [Fact]
    public void Reload_and_rescan_are_explicit_commands_with_a_visible_result()
    {
        var themes = new FakeThemes();
        using var scope = Scope(themes);
        ScriptedDemoApp app = scope.App;
        themes.Apply("acme");
        themes.Calls.Clear();
        app.RunCommand(ThemeCmd.Dialog);
        ThemeDialog dialog = ScriptedDemoApp.Descendants(app.DeskTop!).OfType<ThemeDialog>().Single();
        Assert.Empty(themes.Calls);                                 // opening the dialog reads nothing

        var rescan = ScriptedDemoApp.CommandEvent(ThemeCmd.Rescan);
        dialog.HandleEvent(ref rescan);
        Assert.Contains("Found 2 external theme(s)", dialog.StatusText);

        // Reload from the menu with the dialog closed: the error is shown, the active theme stays.
        var close = ScriptedDemoApp.CommandEvent(Views.cmClose);
        dialog.HandleEvent(ref close);
        themes.ReloadFails = true;
        app.DismissResult("keeping the last good version");
        app.RunCommand(ThemeCmd.Reload);
        Assert.Equal(new[] { "rescan", "reload" }, themes.Calls);
        Assert.Equal("acme", themes.ActiveId);
    }

    // TV20e-6b: the title is exactly "Theme", and Close closes the modeless dialog through the program's real event loop
    // (TProgram.Execute with queued input, no direct HandleEvent calls): a mouse click on the drawn button, Esc, the
    // Alt+C mnemonic and Enter on the focused Close button, each followed by a reopen. Closing never applies or reverts.
    [Fact]
    public void The_theme_dialog_is_titled_theme_and_close_works_by_mouse_and_keyboard_in_the_real_event_loop()
    {
        var themes = new FakeThemes();
        using var scope = Scope(themes);
        ScriptedDemoApp app = scope.App;
        TDeskTop desk = app.DeskTop!;
        ThemeDialog? Open() => ScriptedDemoApp.Descendants(desk).OfType<ThemeDialog>().SingleOrDefault();
        var opened = new List<ThemeDialog>();
        void Reopen() => ComboInput.Send(ScriptedDemoApp.CommandEvent(ThemeCmd.Dialog));
        void ExpectOpen(Action next) => app.Step(() =>
        {
            ThemeDialog d = Assert.IsType<ThemeDialog>(Open());
            Assert.Equal("Theme", d.GetTitle(short.MaxValue));
            Assert.DoesNotContain(opened, o => ReferenceEquals(o, d));     // a fresh instance after every close
            opened.Add(d);
            next();
        });
        void ExpectClosed(Action next) => app.Step(() =>
        {
            Assert.Null(Open());
            Assert.Null(TView.ModalTopView == app ? null : TView.ModalTopView);
            next();
        });

        Reopen();
        // 1. Mouse: press and release on the Close button's face.
        ExpectOpen(() =>
        {
            TButton close = ScriptedDemoApp.Button(Open()!, Views.cmCancel);
            Assert.Equal("~C~lose", close.Title);
            ComboInput.Click(close.MakeGlobal(new TPoint(3, 0)));
        });
        ExpectClosed(Reopen);
        // 2. Esc (the theme list has the focus).
        ExpectOpen(() => ComboInput.Send(ComboInput.Key(Keys.kbEsc)));
        ExpectClosed(Reopen);
        // 3. The mnemonic.
        ExpectOpen(() => ComboInput.Send(ComboInput.Key(Keys.kbAltC, Keys.kbLeftAlt)));
        ExpectClosed(Reopen);
        // 4. Apply a theme, then Enter on the focused Close button: the applied theme stays applied.
        ExpectOpen(() =>
        {
            ThemeDialog d = Open()!;
            d.List.FocusItem(2);                                         // Modern Dark
            ScriptedDemoApp.Button(d, ThemeCmd.Apply).Press();
        });
        app.Step(() =>
        {
            Assert.Equal("modern-dark", themes.ActiveId);
            TButton close = ScriptedDemoApp.Button(Open()!, Views.cmCancel);
            close.Select();
            Assert.True(close.GetState(Views.sfFocused));
            ComboInput.Send(ComboInput.Key(Keys.kbEnter));
        });
        ExpectClosed(() => ComboInput.Send(ScriptedDemoApp.CommandEvent(Views.cmQuit)));

        app.Execute();

        Assert.Equal(4, opened.Count);
        Assert.Null(Open());
        Assert.Equal(new[] { "apply modern-dark" }, themes.Calls);       // closing applied, reloaded or reverted nothing
        Assert.Equal("modern-dark", themes.ActiveId);
        Assert.All(opened, d => Assert.Null(d.owner));
    }
}
