// TV20-R3c (R2d-GM, AD-14): what a sequence of owner resizes does to the views inside. A smaller screen or cell grid used
// to destroy the layout for good: a size limit was applied to the already limited bounds of the step before, so dialogs
// stayed small, squeezed controls came back in the wrong place and windows were left outside the desktop.
using TSharpVision.Constants;
using TSharpVision.Tests.Dialogs;
using TSharpVision.Tests.Infrastructure;
using Xunit;
using static TSharpVision.Tests.Dialogs.ComboInput;

namespace TSharpVision.Tests.Core;

[Collection("NonParallel")]
public sealed class OwnerResizeLayoutTests : IDisposable
{
    private readonly DriverScope _driver = new(80, 25);
    private readonly ComboApp _app;
    private TDeskTop Desk => _app.DeskTop!;

    public OwnerResizeLayoutTests()
    {
        ResetQueue();
        _app = new ComboApp();
    }

    public void Dispose()
    {
        _app.ShutDown();
        ResetQueue();
        _driver.Dispose();
    }

    public static TheoryData<int> GrowModes
    {
        get
        {
            var modes = new TheoryData<int>();
            for (int mode = 0; mode < 32; mode++) modes.Add(mode);
            return modes;
        }
    }

    // Screen sizes: the desktop is two rows less.
    private void Screen(int columns, int rows) => _app.ChangeBounds(new TRect(0, 0, columns, rows));

    private static TView Child(TGroup owner, TRect bounds, int growMode)
    {
        var view = new TView(bounds) { growMode = (byte)growMode };
        owner.Insert(view);
        return view;
    }

    private static TGroup Group(TRect bounds) => new(bounds);

    private static void Resize(TView view, int width, int height)
    {
        TRect r = view.GetBounds();
        view.ChangeBounds(new TRect(r.a.x, r.a.y, r.a.x + width, r.a.y + height));
    }

    // The historical calculation, for one step.
    private static int Grow(int at, int mode, int flag, int from, int to) =>
        (mode & flag) == 0 ? at
        : (mode & Views.gfGrowRel) == 0 ? at + to - from
        : (at * to + (from >> 1)) / from;

    [Theory]
    [MemberData(nameof(GrowModes))]
    public void One_resize_gives_the_classic_result(int mode)
    {
        TGroup group = Group(new TRect(0, 0, 40, 20));
        TView view = Child(group, new TRect(10, 5, 25, 12), mode);
        Resize(group, 60, 30);
        Assert.Equal(new TRect(
            Grow(10, mode, Views.gfGrowLoX, 40, 60), Grow(5, mode, Views.gfGrowLoY, 20, 30),
            Math.Max(Grow(10, mode, Views.gfGrowLoX, 40, 60), Grow(25, mode, Views.gfGrowHiX, 40, 60)),
            Math.Max(Grow(5, mode, Views.gfGrowLoY, 20, 30), Grow(12, mode, Views.gfGrowHiY, 20, 30))), view.GetBounds());
    }

    [Theory]
    [MemberData(nameof(GrowModes))]
    public void Repeated_round_trips_come_back_to_the_same_bounds_in_nested_groups(int mode)
    {
        TGroup outer = Group(new TRect(0, 0, 60, 24));
        TGroup inner = Group(new TRect(5, 3, 50, 20));
        inner.growMode = (byte)mode;
        outer.Insert(inner);
        TView[] views =
        [
            Child(inner, new TRect(2, 2, 40, 14), mode),
            Child(inner, new TRect(30, 14, 42, 16), Views.gfGrowLoX | Views.gfGrowLoY | Views.gfGrowHiX | Views.gfGrowHiY),
            Child(inner, new TRect(1, 1, 44, 2), Views.gfGrowHiX),
            Child(inner, new TRect(7, 5, 23, 11), Views.gfGrowAll | Views.gfGrowRel),
        ];
        TRect group = inner.GetBounds();
        TRect[] before = [.. views.Select(v => v.GetBounds())];
        foreach ((int width, int height) in new[] { (20, 8), (7, 4), (133, 51), (3, 3), (41, 17), (200, 70), (59, 23) })
            Resize(outer, width, height);
        for (int i = 0; i < 20; i++) Resize(outer, 13 + 3 * i, 5 + i);
        Resize(outer, 60, 24);
        Assert.Equal(group, inner.GetBounds());
        Assert.Equal(before, views.Select(v => v.GetBounds()));
    }

    [Theory]
    [MemberData(nameof(GrowModes))]
    public void The_way_to_a_size_does_not_matter(int mode)
    {
        TGroup direct = Group(new TRect(0, 0, 40, 20)), detour = Group(new TRect(0, 0, 40, 20));
        TView a = Child(direct, new TRect(3, 2, 31, 17), mode), b = Child(detour, new TRect(3, 2, 31, 17), mode);
        Resize(direct, 55, 26);
        foreach ((int width, int height) in new[] { (9, 5), (90, 44), (17, 11), (55, 26) }) Resize(detour, width, height);
        Assert.Equal(a.GetBounds(), b.GetBounds());
    }

    [Theory]
    [MemberData(nameof(GrowModes))]
    public void Bounds_set_at_run_time_are_the_new_starting_point(int mode)
    {
        TGroup group = Group(new TRect(0, 0, 40, 20));
        TView view = Child(group, new TRect(3, 2, 31, 17), mode);
        Resize(group, 30, 15);
        view.ChangeBounds(new TRect(1, 1, 12, 6)); // the application lays it out for the size it has now
        Resize(group, 50, 25);
        Resize(group, 30, 15);
        Assert.Equal(new TRect(1, 1, 12, 6), view.GetBounds());
    }

    [Fact]
    public void A_changed_grow_mode_starts_from_the_current_bounds()
    {
        TGroup group = Group(new TRect(0, 0, 40, 20));
        TView view = Child(group, new TRect(2, 2, 10, 4), Views.gfGrowHiX);
        Resize(group, 50, 20);
        view.growMode = Views.gfGrowLoX | Views.gfGrowHiX;
        Resize(group, 60, 20);
        Assert.Equal(new TRect(12, 2, 30, 4), view.GetBounds());
    }

    private TDialog Dialog(TRect bounds)
    {
        var dialog = new TDialog(bounds, "Layout");
        dialog.Insert(new TInputLine(new TRect(2, 2, 46, 3), 60));
        dialog.Insert(new TButton(new TRect(24, 14, 34, 16), "O~K~", Views.cmOK, ButtonConstants.bfDefault));
        dialog.Insert(new TButton(new TRect(36, 14, 46, 16), "Cancel", Views.cmCancel, ButtonConstants.bfNormal));
        return dialog;
    }

    private static (TView View, TRect Bounds)[] Layout(TGroup group)
    {
        var all = new List<(TView, TRect)> { (group, group.GetBounds()) };
        group.ForEachView(v => all.Add((v, v.GetBounds())));
        return [.. all];
    }

    [Fact]
    public void A_dialog_and_its_controls_survive_a_small_screen()
    {
        TDialog dialog = Dialog(new TRect(16, 3, 64, 21));
        Desk.Insert(dialog);
        (TView, TRect)[] before = Layout(dialog);
        for (int cycle = 0; cycle < 3; cycle++)
        {
            Screen(40, 14);
            Assert.Equal(new TRect(0, 0, 40, 12), dialog.GetBounds());
            Screen(160, 50);
            Screen(30, 10);
            Screen(80, 25);
            Assert.Equal(before, Layout(dialog));
        }
    }

    [Fact]
    public void A_modal_dialog_survives_grid_changes_while_it_runs()
    {
        TDialog dialog = Dialog(new TRect(16, 3, 64, 21));
        (TView, TRect)[] before = [];
        _app.Step(() => before = Layout(dialog));
        foreach ((ushort columns, ushort rows) in new (ushort, ushort)[] { (45, 16), (120, 40), (38, 12), (80, 25) })
            _app.Step(() => _driver.Driver.SimulateResize(columns, rows));
        _app.Step(() => Assert.Equal(before, Layout(dialog)));
        _app.Step(() => Send(Key(Keys.kbEsc)));
        Assert.Equal(Views.cmCancel, Desk.ExecView(dialog));
        Assert.False(_app.TimedOut);
        Assert.Equal(0, _app.StepsLeft);
    }

    [Theory]
    [InlineData(100, 34)]
    [InlineData(80, 25)]
    [InlineData(64, 24)]
    [InlineData(52, 22)]
    public void Every_control_of_a_dialog_that_fits_stays_in_reach(int columns, int rows)
    {
        Screen(120, 40);
        TDialog dialog = Dialog(new TRect(70, 18, 118, 36));
        Desk.Insert(dialog);
        Screen(columns, rows);
        TRect desk = Desk.GetExtent(), extent = dialog.GetExtent(), bounds = dialog.GetBounds();
        Assert.Equal((48, 18), (dialog.size.x, dialog.size.y));
        Assert.True(desk.Contains(bounds.a) && desk.Contains(new TPoint(bounds.b.x - 1, bounds.b.y - 1)), bounds.ToString());
        dialog.ForEachView(v => Assert.True(extent.Contains(v.origin) && extent.Contains(new TPoint(v.origin.x + v.size.x - 1, v.origin.y + v.size.y - 1))));
        Screen(120, 40);
        Assert.Equal(new TRect(70, 18, 118, 36), dialog.GetBounds());
    }

    [Fact]
    public void Ordinary_windows_keep_their_proportions_over_many_grid_changes()
    {
        TWindow[] windows = [new(new TRect(0, 0, 40, 12), "a", 1), new(new TRect(40, 0, 80, 12), "b", 2), new(new TRect(13, 7, 71, 23), "c", 3)];
        foreach (TWindow window in windows)
        {
            window.StandardScrollBar(Views.sbVertical);
            window.StandardScrollBar(Views.sbHorizontal);
            Desk.Insert(window);
        }
        (TView, TRect)[][] before = [.. windows.Select(Layout)];
        for (int i = 0; i < 12; i++)
        {
            Screen(20 + 11 * i, 9 + 3 * i);
            foreach (TWindow window in windows)
            {
                TRect r = window.GetBounds();
                Assert.True(r.a.x >= 0 && r.a.y >= 0 && r.a.x < Desk.size.x && r.a.y < Desk.size.y, r.ToString());
            }
        }
        Screen(80, 25);
        Assert.Equal(before, windows.Select(Layout));
    }

    [Fact]
    public void A_window_the_user_put_partly_outside_is_not_pulled_in()
    {
        var window = new TWindow(new TRect(60, 10, 90, 20), "out", 1) { growMode = 0 };
        Desk.Insert(window);
        window.MoveTo(65, 15);
        TRect before = window.GetBounds();
        Assert.Equal((95, 25), (before.b.x, before.b.y));
        Screen(100, 25);
        Assert.Equal(before, window.GetBounds());
        Screen(80, 25);
        Assert.Equal(before, window.GetBounds());
    }

    [Fact]
    public void A_larger_screen_moves_a_partly_outside_window_as_its_grow_mode_says()
    {
        var window = new TWindow(new TRect(60, 10, 90, 20), "out", 1); // gfGrowAll | gfGrowRel
        Desk.Insert(window);
        Screen(160, 25);
        Assert.Equal((120, 180), (window.GetBounds().a.x, window.GetBounds().b.x));
    }

    [Fact]
    public void Layout_history_ends_with_the_owner_but_not_with_a_new_place_among_the_siblings()
    {
        var a = new TGroup(new TRect(0, 0, 40, 5));
        var b = new TGroup(new TRect(0, 0, 10, 5));
        var view = new TView(new TRect(2, 0, 30, 1)) { growMode = Views.gfGrowHiX };
        a.Insert(view);
        a.Insert(new TView(new TRect(0, 1, 5, 2)));
        Resize(a, 10, 5);
        view.PutInFrontOf(a.First());
        Resize(a, 40, 5);
        Assert.Equal(new TRect(2, 0, 30, 1), view.GetBounds());

        Resize(a, 10, 5);
        a.Remove(view); // a page that is taken out and put back
        a.Insert(view);
        Resize(a, 40, 5);
        Assert.Equal(new TRect(2, 0, 30, 1), view.GetBounds());

        Resize(a, 10, 5);
        TRect small = view.GetBounds();
        a.Remove(view);
        b.Insert(view);
        Resize(b, 20, 5);
        Assert.Equal((small.a.x, small.b.x + 10), (view.GetBounds().a.x, view.GetBounds().b.x));
    }

    [Fact]
    public void A_zoomed_window_that_does_not_know_its_old_owner_size_is_restored_in_reach()
    {
        var window = new TWindow(new TRect(0, 0, 80, 23), "read from a stream", 1) { zoomRect = new TRect(85, 12, 119, 22) };
        Desk.Insert(window);
        window.Zoom();
        Assert.Equal(new TRect(46, 12, 80, 22), window.GetBounds());
        window.Zoom();
        window.zoomRect = new TRect(60, 12, 94, 22); // partly outside, as the user left it
        window.Zoom();
        Assert.Equal(new TRect(60, 12, 94, 22), window.GetBounds());
    }

    [Fact]
    public void A_window_moved_on_the_small_screen_stays_where_it_was_put()
    {
        TDialog dialog = Dialog(new TRect(30, 4, 78, 22));
        Desk.Insert(dialog);
        Screen(60, 25);
        Assert.Equal(new TRect(12, 4, 60, 22), dialog.GetBounds());
        dialog.MoveTo(3, 2);
        Screen(80, 25);
        Assert.Equal(new TRect(3, 2, 51, 20), dialog.GetBounds());
    }

    [Fact]
    public void A_zoomed_window_is_restored_into_a_smaller_desktop()
    {
        var window = new TWindow(new TRect(45, 12, 79, 22), "zoom", 1);
        Desk.Insert(window);
        window.Zoom();
        Screen(50, 16);
        Assert.Equal(Desk.GetExtent(), window.GetBounds());
        window.Zoom();
        Assert.Equal(new TRect(16, 4, 50, 14), window.GetBounds());
    }

    [Fact]
    public void A_zoomed_window_is_restored_exactly_when_the_desktop_has_its_old_size()
    {
        var window = new TWindow(new TRect(45, 12, 79, 22), "zoom", 1);
        Desk.Insert(window);
        window.Zoom();
        Screen(50, 16);
        Screen(80, 25);
        Assert.Equal(Desk.GetExtent(), window.GetBounds());
        window.Zoom();
        Assert.Equal(new TRect(45, 12, 79, 22), window.GetBounds());
    }
}
