// TVDemo's Window menu Minimize item and Window List (Alt+0), on the Core minimization API.
// The list is Core's TWindowListDialog; these tests check TVDemo's binding and the end-to-end behaviour.
using TSharpVision.Constants;
using TSharpVision.Samples.TVDemo;
using TSharpVision.Tests.Dialogs;
using Xunit;

namespace TSharpVision.Tests.Samples;

[Collection("NonParallel")]
public sealed class TVDemoWindowListTests
{
    private static TMenu WindowMenu(TVDemoApp app) =>
        TVDemoMenuNavigationTests.Items(app.MenuBar!.Menu!).Single(i => i.KeyCode == Keys.kbAltW).SubMenu;

    private static TWindow[] DesktopWindows(TVDemoApp app)
    {
        var list = new List<TWindow>();
        app.DeskTop!.ForEachView(v => { if (v is TWindow w) list.Add(w); });
        return list.ToArray();
    }

    // TVDemo opens its welcome window at startup; these tests start from an empty desktop.
    private static ScriptedDemoApp Empty(DemoTestScope scope)
    {
        foreach (TWindow w in DesktopWindows(scope.App)) w.Close();
        Assert.Empty(DesktopWindows(scope.App));
        return scope.App;
    }

    private static TWindow OpenNew(ScriptedDemoApp app)
    {
        var before = DesktopWindows(app);
        app.RunCommand(ShowcaseCmd.NewWindow);
        return Assert.Single(DesktopWindows(app).Except(before));
    }

    [Fact]
    public void Window_menu_offers_minimize_and_the_window_list_on_alt_0_without_collisions()
    {
        using var scope = new DemoTestScope();
        var items = TVDemoMenuNavigationTests.Items(WindowMenu(scope.App)).Where(i => !string.IsNullOrEmpty(i.Name)).ToArray();
        var minimize = Assert.Single(items, i => i.Command == Views.cmMinimize);
        Assert.Equal("~M~inimize", minimize.Name);
        Assert.Equal(Keys.kbNoKey, minimize.KeyCode);
        var list = Assert.Single(items, i => i.Command == WindowListCmd.WindowList);
        Assert.Equal(Keys.kbAlt0, list.KeyCode);
        Assert.Equal("Alt+0", list.Param);
        Assert.Equal(items.Length, items.Select(i => i.HotChar()).Distinct().Count());
        // No other TVDemo menu item uses Alt+0.
        static IEnumerable<TMenuItem> All(TMenu m) => TVDemoMenuNavigationTests.Items(m)
            .SelectMany(i => i.IsSubMenu ? All(i.SubMenu) : new[] { i });
        Assert.Single(All(scope.App.MenuBar!.Menu!), i => i.KeyCode == Keys.kbAlt0);
    }

    [Fact]
    public void Demo_windows_opt_in_and_cm_minimize_minimizes_the_active_one()
    {
        using var scope = new DemoTestScope();
        var app = Empty(scope);
        TWindow first = OpenNew(app);
        TWindow second = OpenNew(app);
        Assert.NotEqual(0, second.flags & Views.wfMinimize);
        Assert.True(second.CanMinimize);
        Assert.Same(second, app.DeskTop!.current);

        app.RunCommand(Views.cmMinimize);
        Assert.True(second.IsMinimized);
        Assert.Same(first, app.DeskTop.current);
    }

    [Fact]
    public void Window_list_lists_shown_and_minimized_windows_with_states_and_distinct_titles()
    {
        using var scope = new DemoTestScope();
        var app = Empty(scope);
        var a = DemoWindows.AllowMinimize(new TWindow(new TRect(0, 0, 30, 10), "Notes", Views.wnNoNumber));
        var b = DemoWindows.AllowMinimize(new TWindow(new TRect(5, 2, 35, 12), "Notes", Views.wnNoNumber));
        var c = DemoWindows.AllowMinimize(new TWindow(new TRect(8, 3, 38, 13), "Numbered", 2));
        var hidden = new TWindow(new TRect(8, 3, 38, 13), "App hidden", Views.wnNoNumber);
        foreach (var w in new[] { a, b, c, hidden }) app.DeskTop!.Insert(w);
        hidden.Hide();
        b.Zoom();
        Assert.True(a.Minimize());

        var entries = TWindowListDialog.Enumerate(app.DeskTop);
        Assert.Equal(new[] { c, b, a }, entries.Select(e => e.Window));
        Assert.Equal(new[] { "2 Numbered - Normal", "Notes - Zoomed", "Notes (2) - Minimized" }, entries.Select(e => e.Text));
        Assert.DoesNotContain(entries, e => ReferenceEquals(e.Window, hidden));
    }

    [Fact]
    public void Switch_to_in_the_real_modal_window_list_restores_a_minimized_window()
    {
        using var scope = new DemoTestScope();
        var app = Empty(scope);
        TWindow first = OpenNew(app);
        TWindow second = OpenNew(app);
        app.RunCommand(Views.cmMinimize);
        Assert.True(second.IsMinimized);

        app.Step(() =>
        {
            var dialog = app.Modal<TWindowListDialog>();
            Assert.Equal(2, dialog.Entries.Count);
            // Opens on the current window; move down to the minimized one and switch to it with Enter.
            Assert.Same(first, dialog.Selected!.Window);
            ComboInput.Send(ComboInput.Key(Keys.kbDown), ComboInput.Key(Keys.kbEnter));
        });
        app.RunCommand(WindowListCmd.WindowList);

        Assert.Equal((Views.cmOK, (TWindow?)second), app.LastWindowListAction);
        Assert.False(second.IsMinimized);
        Assert.Same(second, app.DeskTop!.current);
        Assert.Same(second, app.DeskTop.First());
    }

    [Fact]
    public void With_every_window_minimized_alt_0_still_recovers_one_without_a_mouse()
    {
        using var scope = new DemoTestScope();
        var app = Empty(scope);
        TWindow first = OpenNew(app);
        TWindow second = OpenNew(app);
        app.RunCommand(Views.cmMinimize);
        app.RunCommand(Views.cmMinimize);
        Assert.True(first.IsMinimized && second.IsMinimized);
        Assert.Null(app.DeskTop!.current);

        app.Step(() =>
        {
            var dialog = app.Modal<TWindowListDialog>();
            Assert.All(dialog.Entries, e => Assert.Equal(TWindowListState.Minimized, e.State));
            ComboInput.Send(ComboInput.Key(Keys.kbEnter));
        });
        // The menu bar turns the Alt+0 accelerator into the queued Window List command; the program loop runs it.
        var key = ComboInput.Key(Keys.kbAlt0);
        app.HandleEvent(ref key);
        Assert.Equal(Events.evNothing, key.What);
        TEvent queued = default;
        app.GetEvent(ref queued);
        Assert.Equal(WindowListCmd.WindowList, queued.message.command);
        app.HandleEvent(ref queued);
        Assert.Null(TView.ModalTopView);

        Assert.Single(new[] { first, second }, w => !w.IsMinimized);
        Assert.NotNull(app.DeskTop.current);
    }

    [Fact]
    public void Minimize_from_the_list_and_refusal_for_a_window_that_cannot_minimize()
    {
        using var scope = new DemoTestScope();
        var app = Empty(scope);
        TWindow doc = OpenNew(app);
        var plain = new TWindow(new TRect(10, 4, 40, 14), "Plain", Views.wnNoNumber); // not opted in
        app.DeskTop!.Insert(plain);

        app.WindowListRunner = d => { d.SelectIndex(d.Entries.ToList().FindIndex(e => ReferenceEquals(e.Window, doc))); return Views.cmWindowListMinimize; };
        app.RunCommand(WindowListCmd.WindowList);
        Assert.True(doc.IsMinimized);
        Assert.Null(app.LastWindowListMessage);

        app.WindowListRunner = d => { d.SelectIndex(0); return Views.cmWindowListMinimize; };
        app.RunCommand(WindowListCmd.WindowList);
        Assert.False(plain.IsMinimized);
        Assert.True((plain.state & Views.sfVisible) != 0);
        Assert.Equal("\"Plain\" cannot be minimized.", app.LastWindowListMessage);

        // A window closed after the list was read is reported, not touched.
        plain.Close();
        app.ApplyWindowListAction(Views.cmOK, plain);
        Assert.Equal("The window is no longer open.", app.LastWindowListMessage);
    }

    [Fact]
    public void The_window_list_never_lists_itself_or_a_modal_dialog()
    {
        using var scope = new DemoTestScope();
        var app = Empty(scope);
        OpenNew(app);
        app.Step(() =>
        {
            var dialog = app.Modal<TWindowListDialog>();
            Assert.Single(dialog.Entries);
            Assert.DoesNotContain(TWindowListDialog.Enumerate(app.DeskTop), e => e.Window is TWindowListDialog);
            Assert.False(dialog.CanMinimize);
            ComboInput.Send(ComboInput.Key(Keys.kbEsc));
        });
        app.RunCommand(WindowListCmd.WindowList);
        Assert.DoesNotContain(DesktopWindows(app), w => w is TWindowListDialog);
    }

    [Fact]
    public void Window_list_dialog_fits_80_by_25()
    {
        using var scope = new DemoTestScope();
        var dialog = new TWindowListDialog(scope.App.DeskTop!);
        try
        {
            Assert.True(dialog.size.x <= 80 && dialog.size.y <= scope.App.DeskTop!.size.y);
            dialog.ForEachView(v => Assert.True(v.origin.x >= 1 && v.origin.y >= 1
                && v.origin.x + v.size.x <= dialog.size.x - 1 && v.origin.y + v.size.y <= dialog.size.y - 1
                || v is TFrame));
        }
        finally { dialog.ShutDown(); }
    }
}
