using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Samples.TVDemo;
using TSharpVision.Tests.Dialogs;
using Xunit;

namespace TSharpVision.Tests.Samples;

/// <summary>
/// TV20-R2d-B: TVDemo's Theme window stays reachable when the grid changes (A1), has its own Details key (A2), and keeps
/// to the active theme after a failed reload (A6). Events go through the program's real loop.
/// </summary>
[Collection("NonParallel")]
public sealed class ThemeDialogR2dBTests : IDisposable
{
    public void Dispose() => DemoPresentation.Styled = false;

    /// <summary>The driver's service as it behaves: an unreadable file is listed as invalid:folder, a removed one not at all.</summary>
    private sealed class Service : IPresentationThemeService
    {
        public enum File { Good, Unreadable, BadParent, Gone }

        public File Acme = File.Good;
        public (ushort Columns, ushort Rows)? GridOnApply;
        public int More; // further themes, for a list longer than the window
        public readonly List<string> Calls = [];
        private File _listed;

        public IReadOnlyList<PresentationThemeInfo> Themes
        {
            get
            {
                var all = new List<PresentationThemeInfo>
                {
                    new("classic", "Classic", PresentationMode.Classic, PresentationThemeSource.BuiltIn, true),
                    new("modern-light", "Modern Light", PresentationMode.Styled, PresentationThemeSource.BuiltIn, true),
                    External("zebra", "Zebra", true),
                };
                if (_listed == File.Good) all.Insert(2, External("acme", "ACME", true));
                if (_listed == File.BadParent) all.Insert(2, External("acme", "ACME", false, "baseTheme: unknown"));
                if (_listed == File.Unreadable) all.Add(External("acme", "acme", false, "not valid JSON (line 1)", "invalid:acme"));
                for (int i = 0; i < More; i++) all.Add(External($"more{i:00}", $"More {i:00}", true));
                return all;
            }
        }

        private static PresentationThemeInfo External(string folder, string name, bool valid, string error = "", string? id = null) =>
            new(id ?? folder, name, PresentationMode.Styled, PresentationThemeSource.External, valid, folderName: folder,
                errors: valid ? [] : [error]);

        public string ActiveThemeId { get; private set; } = "classic";
        public bool CanReloadActive => ActiveThemeId is "acme" or "zebra";
        public string? ThemesDirectory => "themes";
        public string Status => "";

        public PresentationThemeResult Apply(string themeId)
        {
            Calls.Add("apply " + themeId);
            if (Themes.FirstOrDefault(t => t.Id == themeId) is not { IsValid: true } theme) return new(false, $"Theme '{themeId}' is invalid.");
            ActiveThemeId = themeId;
            if (GridOnApply is { } grid) ((NullDriver)TDisplay.driver!).SimulateResize(grid.Columns, grid.Rows);
            return new(true, $"Theme: {theme.Name}.");
        }

        public PresentationThemeResult ReloadActive()
        {
            Calls.Add("reload");
            _listed = Acme;
            return Acme == File.Good ? new(true, "Reloaded: ACME.") : new(false, "Reload failed: not valid JSON; keeping the last good version.");
        }

        public PresentationThemeResult Rescan()
        {
            Calls.Add("rescan");
            _listed = Acme;
            return new(true, "Found 2 external theme(s).");
        }
    }

    private static DemoTestScope Scope(Service service, int width = 160, int height = 50)
    {
        TVDemoApp.ThemeControllerFactory = () => new PresentationThemeController(service);
        try { return new DemoTestScope(width, height); }
        finally { TVDemoApp.ThemeControllerFactory = null; }
    }

    private static ThemeDialog Dialog(DemoTestScope scope) =>
        Assert.Single(ScriptedDemoApp.Descendants(scope.App.DeskTop!).OfType<ThemeDialog>());

    private static void Resize(int columns, int rows) => ((NullDriver)TDisplay.driver!).SimulateResize((ushort)columns, (ushort)rows);

    private static string Row(ThemeDialog dialog, int index) => dialog.List.GetText(index, 80);

    private static int IndexOf(ThemeDialog dialog, string id) => dialog.Entries.ToList().FindIndex(e => e.Id == id);

    private static void AssertReachable(DemoTestScope scope)
    {
        ThemeDialog dialog = Dialog(scope);
        TPoint desk = scope.App.DeskTop!.size;
        TRect at = dialog.GetBounds();
        Assert.True(at.a.x >= 0 && at.a.y >= 0 && at.b.x <= desk.x && at.b.y <= desk.y,
            $"{at.a.x},{at.a.y}-{at.b.x},{at.b.y} leaves {desk.x}x{desk.y}");
        var views = new List<TView>();
        dialog.ForEachView(v => { if (v is not TFrame) views.Add(v); });
        foreach (TView view in views)
        {
            TRect a = view.GetBounds();
            Assert.True(a.a.x >= 1 && a.a.y >= 1 && a.b.x <= dialog.size.x - 1 && a.b.y <= dialog.size.y - 1 && a.b.x > a.a.x && a.b.y > a.a.y,
                $"{view.GetType().Name} {a.a.x},{a.a.y}-{a.b.x},{a.b.y} leaves {dialog.size.x}x{dialog.size.y}");
            foreach (TView other in views.Where(o => !ReferenceEquals(o, view)))
            {
                TRect b = other.GetBounds();
                Assert.True(a.b.x <= b.a.x || b.b.x <= a.a.x || a.b.y <= b.a.y || b.b.y <= a.a.y,
                    $"{view.GetType().Name} overlaps {other.GetType().Name} in {dialog.size.x}x{dialog.size.y}");
            }
        }
    }

    // ── A1 ───────────────────────────────────────────────────────────────────

    [Fact]
    public void A_theme_with_a_coarser_grid_moves_the_window_into_the_desktop_and_keeps_focus_and_selection()
    {
        var service = new Service { GridOnApply = (85, 40) };
        using var scope = Scope(service);
        ScriptedDemoApp app = scope.App;
        ComboInput.Send(ScriptedDemoApp.CommandEvent(ThemeCmd.Dialog));
        app.Step(() =>
        {
            Assert.Equal(new TPoint(ThemeDialog.W, ThemeDialog.H), Dialog(scope).size);
            Dialog(scope).MoveTo(90, 25); // on the desktop now, outside of it after the switch
            Dialog(scope).List.FocusItem(2);
            ComboInput.Send(ComboInput.Key(Keys.kbEnter));
        });
        app.Step(() =>
        {
            Assert.Equal("acme", service.ActiveThemeId);
            Assert.Equal(85, app.DeskTop!.size.x);
            AssertReachable(scope);
            ThemeDialog dialog = Dialog(scope);
            Assert.Equal(new TPoint(ThemeDialog.W, ThemeDialog.H), dialog.size);
            Assert.Equal(new TPoint(85 - ThemeDialog.W, app.DeskTop.size.y - ThemeDialog.H), dialog.origin); // no further than it must
            Assert.Equal(2, dialog.List.focused);
            Assert.True(dialog.List.GetState(Views.sfFocused));
            Assert.Contains("Theme: ACME.", dialog.StatusText);
            Assert.Equal(["apply acme"], service.Calls); // once: the resize applied nothing
            Resize(160, 50);
        });
        app.Step(() =>
        {
            Assert.Equal(new TPoint(90, 25), Dialog(scope).origin); // back where the user had it (R3c-10, TV20-R3d)
            Assert.Equal(["apply acme"], service.Calls);
            Resize(85, 40);
        });
        app.Step(() =>
        {
            Dialog(scope).MoveTo(3, 2); // moved by the user on the small desktop: that is its place now
            Resize(160, 50);
        });
        app.Step(() =>
        {
            Assert.Equal(new TPoint(3, 2), Dialog(scope).origin);
            ComboInput.Send(ScriptedDemoApp.CommandEvent(Views.cmQuit));
        });
        app.Execute();
    }

    [Theory]
    [InlineData(49, 26)]
    [InlineData(66, 22)]
    [InlineData(65, 20)]
    [InlineData(40, 17)]
    [InlineData(36, 15)]
    public void On_a_small_desktop_it_gets_smaller_and_grows_back(int columns, int rows)
    {
        var service = new Service();
        using var scope = Scope(service);
        ScriptedDemoApp app = scope.App;
        List<TRect> usual = [];
        ComboInput.Send(ScriptedDemoApp.CommandEvent(ThemeCmd.Dialog));
        app.Step(() =>
        {
            Dialog(scope).ForEachView(v => usual.Add(v.GetBounds()));
            Dialog(scope).List.FocusItem(3);
            Resize(columns, rows);
        });
        app.Step(() =>
        {
            AssertReachable(scope);
            Assert.Equal(3, Dialog(scope).List.focused);
            Assert.InRange(3, Dialog(scope).List.topItem, Dialog(scope).List.topItem + Dialog(scope).List.size.y - 1);
            Resize(160, 50);
        });
        app.Step(() =>
        {
            AssertReachable(scope);
            List<TRect> again = [];
            Dialog(scope).ForEachView(v => again.Add(v.GetBounds()));
            Assert.Equal(usual, again); // the usual layout, to the cell
            Resize(columns, rows);
        });
        app.Step(() => ComboInput.Send(ComboInput.Key(Keys.kbEsc)));
        app.Step(() => ComboInput.Send(ScriptedDemoApp.CommandEvent(ThemeCmd.Dialog))); // opened there
        app.Step(() =>
        {
            AssertReachable(scope);
            ComboInput.Send(ScriptedDemoApp.CommandEvent(Views.cmQuit));
        });
        app.Execute();
        Assert.Empty(service.Calls);
    }

    // TV20-R3b.3 (R3b-5): on the larger screen the list starts at another theme with the focus where it was, and nothing drew it.
    [Theory]
    [InlineData(8)]
    [InlineData(11)]
    public void After_maximize_and_restore_every_row_of_the_list_is_drawn(int focused)
    {
        using var scope = Scope(new Service { More = 8 }, 80, 17);
        ScriptedDemoApp app = scope.App;
        void ShowsTheList()
        {
            ThemeDialog.ThemeList list = Dialog(scope).List;
            TPoint at = list.MakeGlobal(new TPoint(0, 0));
            for (int y = 0; y < list.size.y; y++)
            {
                string drawn = string.Concat(Enumerable.Range(1, 12).Select(x =>
                    TScreen.ScreenBuffer!.GetChar((uint)(at.x + x), (uint)(at.y + y)).Character));
                string expected = list.topItem + y < list.range ? Row(Dialog(scope), list.topItem + y) : "";
                Assert.Equal(expected.PadRight(12)[..12], drawn);
            }
        }
        ComboInput.Send(ScriptedDemoApp.CommandEvent(ThemeCmd.Dialog));
        app.Step(() => Dialog(scope).List.FocusItem(focused));
        for (int round = 0; round < 2; round++)
        {
            app.Step(ShowsTheList);
            app.Step(() => Resize(160, 50));
            app.Step(ShowsTheList);
            app.Step(() => Resize(80, 17));
        }
        app.Step(ShowsTheList);
        app.Step(() => Resize(80, 21));
        app.Step(ShowsTheList);
        app.Step(() => ComboInput.Send(ScriptedDemoApp.CommandEvent(Views.cmQuit)));
        app.Execute();
    }

    [Fact]
    public void Below_the_minimum_the_top_left_corner_stays_in_sight()
    {
        using var scope = Scope(new Service());
        ScriptedDemoApp app = scope.App;
        ComboInput.Send(ScriptedDemoApp.CommandEvent(ThemeCmd.Dialog));
        app.Step(() => Resize(30, 12));
        app.Step(() =>
        {
            Assert.Equal(new TPoint(0, 0), Dialog(scope).origin);
            Assert.Equal(new TPoint(ThemeDialog.MinW, ThemeDialog.MinH), Dialog(scope).size);
            Dialog(scope).MoveTo(-2, 0);
            Assert.Equal(new TPoint(ThemeDialog.MinW, ThemeDialog.MinH), Dialog(scope).size); // moving does not shrink it
            ComboInput.Send(ComboInput.Key(Keys.kbEsc)); // the keys still work
        });
        app.Step(() =>
        {
            Assert.DoesNotContain(ScriptedDemoApp.Descendants(app.DeskTop!), v => v is ThemeDialog);
            ComboInput.Send(ScriptedDemoApp.CommandEvent(Views.cmQuit));
        });
        app.Execute();
    }

    // ── A2 ───────────────────────────────────────────────────────────────────

    [Fact]
    public void Alt_L_reaches_the_details_through_the_menu_bar_and_Alt_D_is_the_Demo_menu()
    {
        using var scope = Scope(new Service());
        ScriptedDemoApp app = scope.App;
        ComboInput.Send(ScriptedDemoApp.CommandEvent(ThemeCmd.Dialog));
        app.Step(() =>
        {
            Assert.True(Dialog(scope).List.GetState(Views.sfFocused));
            ComboInput.Send(ComboInput.Key(Keys.kbAltL, Keys.kbLeftAlt));
        });
        app.Step(() =>
        {
            Assert.True(Dialog(scope).Details.GetState(Views.sfFocused));
            ComboInput.Send(ComboInput.Key(Keys.kbAltT, Keys.kbLeftAlt));
        });
        app.Step(() =>
        {
            Assert.True(Dialog(scope).List.GetState(Views.sfFocused));
            ComboInput.Send(ComboInput.Key(Keys.kbTab));
        });
        app.Step(() =>
        {
            Assert.True(Dialog(scope).Details.GetState(Views.sfFocused));
            ComboInput.Send(ScriptedDemoApp.CommandEvent(Views.cmQuit));
        });
        app.Execute();

        // No letter of the window is one of the menu bar's, which sees the keys first.
        char[] menus = [.. TVDemoMenuNavigationTests.Items(app.MenuBar!.Menu!).Select(i => char.ToUpperInvariant(i.HotChar()))];
        foreach (string label in new[] { "~T~hemes", "Detai~l~s", "~A~pply", "~R~eload current", "Re~s~can folder", "~C~lose" })
            Assert.DoesNotContain(char.ToUpperInvariant(label[label.IndexOf('~') + 1]), menus);
        Assert.Contains('D', menus);
    }

    // ── A6 ───────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Unreadable", "invalid:acme", "not valid JSON")]
    [InlineData("BadParent", "acme", "baseTheme: unknown")]
    [InlineData("Gone", "acme", "no longer in the themes folder")]
    public void After_a_failed_reload_the_failed_theme_is_selected_and_Enter_does_not_apply_Classic(string file, string entry, string reason)
    {
        var service = new Service();
        using var scope = Scope(service);
        ScriptedDemoApp app = scope.App;
        ComboInput.Send(ScriptedDemoApp.CommandEvent(ThemeCmd.Dialog));
        app.Step(() =>
        {
            Dialog(scope).List.FocusItem(2);
            ComboInput.Send(ComboInput.Key(Keys.kbEnter));
        });
        app.Step(() =>
        {
            Assert.StartsWith($"({TSharpVisionGlyphs.RadioChecked}) ACME", Row(Dialog(scope), 2));
            service.Acme = Enum.Parse<Service.File>(file);
            ComboInput.Send(ComboInput.Key(Keys.kbAltR, Keys.kbLeftAlt));
        });
        app.Step(() =>
        {
            ThemeDialog dialog = Dialog(scope);
            Assert.Equal(entry, dialog.Entries[dialog.List.focused].Id);
            Assert.StartsWith("(!) ", Row(dialog, dialog.List.focused));
            Assert.Equal(1, Enumerable.Range(0, dialog.Entries.Count).Count(i => !Row(dialog, i).StartsWith("( )", StringComparison.Ordinal)));
            Assert.Contains("Reload failed", dialog.StatusText);
            string details = string.Join(' ', dialog.Details.Rows);
            Assert.Contains("last good version", details);
            Assert.Contains(reason, details);
            dialog.List.Select();
            ComboInput.Send(ComboInput.Key(Keys.kbEnter));
        });
        app.Step(() =>
        {
            Assert.Equal("acme", service.ActiveThemeId); // refused, not Classic
            Assert.Equal(["apply acme", "reload", $"apply {entry}"], service.Calls);
            Assert.True(DemoPresentation.Styled); // the demos keep the look of the theme that is on screen
            ThemeDialog dialog = Dialog(scope);
            Assert.Equal(entry, dialog.Entries[dialog.List.focused].Id);
            service.Acme = Service.File.Good; // repaired
            ComboInput.Send(ComboInput.Key(Keys.kbAltR, Keys.kbLeftAlt));
        });
        app.Step(() =>
        {
            ThemeDialog dialog = Dialog(scope);
            Assert.Equal("acme", dialog.Entries[dialog.List.focused].Id);
            Assert.StartsWith($"({TSharpVisionGlyphs.RadioChecked}) ACME", Row(dialog, dialog.List.focused));
            Assert.Equal(4, dialog.Entries.Count);
            Assert.DoesNotContain("last good", string.Join(' ', dialog.Details.Rows));
            ComboInput.Send(ScriptedDemoApp.CommandEvent(Views.cmQuit));
        });
        app.Execute();
    }

    [Fact]
    public void A_rescan_keeps_the_selection_by_folder_and_marks_the_active_theme()
    {
        var service = new Service();
        using var scope = Scope(service);
        scope.App.RunCommand(ThemeCmd.Dialog);
        ThemeDialog dialog = Dialog(scope);
        void Command(ushort command)
        {
            TEvent ev = ScriptedDemoApp.CommandEvent(command);
            dialog.HandleEvent(ref ev);
        }

        dialog.List.FocusItem(2);
        Command(ThemeCmd.Apply);
        dialog.List.FocusItem(IndexOf(dialog, "zebra"));
        service.Acme = Service.File.Unreadable;
        Command(ThemeCmd.Rescan);
        Assert.Equal("zebra", dialog.Entries[dialog.List.focused].Id); // another choice is left alone
        Assert.StartsWith("(!) ", Row(dialog, IndexOf(dialog, "invalid:acme")));

        dialog.List.FocusItem(IndexOf(dialog, "invalid:acme"));
        service.Acme = Service.File.Good;
        Command(ThemeCmd.Rescan);
        Assert.Equal("acme", dialog.Entries[dialog.List.focused].Id); // the same folder under its id again
        Assert.StartsWith($"({TSharpVisionGlyphs.RadioChecked})", Row(dialog, dialog.List.focused));

        // From the menu without the window, which is opened after the failure.
        Command(Views.cmCancel);
        service.Acme = Service.File.Unreadable;
        scope.App.DismissResult("Reload failed");
        scope.App.RunCommand(ThemeCmd.Reload);
        scope.App.RunCommand(ThemeCmd.Dialog);
        dialog = Dialog(scope);
        Assert.Equal("invalid:acme", dialog.Entries[dialog.List.focused].Id);

        // Another theme ends it.
        dialog.List.FocusItem(1);
        Command(ThemeCmd.Apply);
        Assert.StartsWith("( ) ", Row(dialog, IndexOf(dialog, "invalid:acme")));
        Assert.DoesNotContain("last good", dialog.Entries[IndexOf(dialog, "invalid:acme")].Detail);
    }
}
