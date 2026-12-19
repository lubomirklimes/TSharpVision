// The Classic text-cell minimize gadget "[↓]" left of the zoom gadget "[↑]", the moved window
// number, the TFrame hit zone and its cmMinimize routing. Every layout check reads the composed screen, so the frame is
// drawn through the real view tree; mouse checks go through TFrame.HandleEvent with global coordinates.
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Semantics;
using TSharpVision.Tests.Infrastructure;
using Xunit;
using static TSharpVision.Tests.Dialogs.ComboInput;

namespace TSharpVision.Tests.Core;

[Collection("NonParallel")]
public sealed class FrameMinimizeGadgetTests : IDisposable
{
    private readonly DriverScope _driver = new(120, 30);
    private readonly RecordingApp _app;
    private readonly TCommandSet _commands = new();

    private sealed class RecordingApp : TApplication
    {
        public readonly List<TEvent> Put = new();
        public override void PutEvent(ref TEvent ev) { Put.Add(ev); base.PutEvent(ref ev); }
    }

    /// <summary>A window whose minimum size is one cell, to reach widths below the standard 16-column limit.</summary>
    private sealed class NarrowWindow(TRect bounds, string title, ushort number) : TWindow(bounds, title, number)
    {
        public bool Refuse;
        public override bool CanMinimize => !Refuse && base.CanMinimize;
        public override void SizeLimits(ref TPoint min, ref TPoint max)
        {
            base.SizeLimits(ref min, ref max);
            min = new TPoint(1, 1);
        }
    }

    public FrameMinimizeGadgetTests()
    {
        ResetQueue();
        TView.GetCommands(_commands);
        _app = new RecordingApp();
    }

    public void Dispose()
    {
        _app.ShutDown();
        TView.SetCommands(_commands);
        ResetQueue();
        _driver.Dispose();
    }

    private TDeskTop Desk => _app.DeskTop!;

    private NarrowWindow Open(int width, string title, ushort number = Views.wnNoNumber, bool minimizable = true,
        byte? flags = null)
    {
        var w = new NarrowWindow(new TRect(0, 0, width, 6), title, number);
        if (flags is byte f) w.flags = f;
        if (minimizable) w.flags |= Views.wfMinimize;
        Desk.Insert(w);
        w.Select();
        _app.Redraw();
        return w;
    }

    private static string Row(TView view, int localY = 0)
    {
        TPoint at = view.MakeGlobal(new TPoint(0, localY));
        var cells = RootScreenCopy.CopyRoot();
        var chars = new char[view.size.x];
        for (int x = 0; x < chars.Length; x++) chars[x] = cells[at.x + x, at.y].Character;
        return new string(chars);
    }

    private static TEvent Mouse(TView frame, ushort type, int localX, int localY = 0, bool twice = false)
    {
        TEvent ev = default;
        ev.What = type;
        ev.mouse.where = frame.MakeGlobal(new TPoint(localX, localY));
        ev.mouse.doubleClick = twice;
        ev.mouse.buttons = 1;
        return ev;
    }

    private List<TEvent> Commands() => _app.Put.Where(e => e.What == Events.evCommand).ToList();

    // ── layout ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(40, "Window 1", (ushort)1, "╔═[■]══════════ Window 1 ═════1═[↓][↑]═╗")]
    [InlineData(40, "Window 1", Views.wnNoNumber, "╔═[■]══════════ Window 1 ═══════[↓][↑]═╗")]
    [InlineData(40, "Window 12", (ushort)12, "╔═[■]═════════ Window 12 ════12═[↓][↑]═╗")]
    [InlineData(30, "Long window title", (ushort)3, "╔═[■]══════ ..tle  ═3═[↓][↑]═╗")]
    [InlineData(16, "Window 1", (ushort)1, "╔═[■]═1═[↓][↑]═╗")]
    [InlineData(16, "Window 10", (ushort)10, "╔═[■]═══[↓][↑]═╗")]
    public void Minimizable_title_rows_match_the_checkpoint_a_diagram(int width, string title, ushort number, string expected)
    {
        NarrowWindow w = Open(width, title, number);
        Assert.Equal(expected, Row(w));
    }

    [Theory]
    [InlineData(40, "Window 1", (ushort)1, "╔═[■]══════════ Window 1 ════════1═[↑]═╗")]
    [InlineData(40, "Window 1", Views.wnNoNumber, "╔═[■]══════════ Window 1 ══════════[↑]═╗")]
    [InlineData(30, "Long window title", (ushort)3, "╔═[■]════ ..ow title  ═3═[↑]═╗")]
    public void Legacy_windows_without_wfMinimize_keep_their_exact_row(int width, string title, ushort number, string expected)
    {
        NarrowWindow w = Open(width, title, number, minimizable: false);
        Assert.Equal(expected, Row(w));
    }

    [Fact]
    public void Minimize_only_window_puts_the_gadget_in_the_zoom_columns()
    {
        NarrowWindow w = Open(40, "Window", flags: (byte)(Views.wfMove | Views.wfGrow | Views.wfClose));
        string top = Row(w);
        Assert.Equal("[↓]", top.Substring(35, 3));
        Assert.Equal("[■]", top.Substring(2, 3));
        Assert.DoesNotContain("↑", top);
    }

    [Fact]
    public void Inactive_frame_draws_no_gadgets_but_keeps_the_number_column()
    {
        NarrowWindow back = Open(40, "Window 1", 1);
        Open(40, "Front", 2).MoveTo(60, 10);
        _app.Redraw();
        Assert.Equal(0, back.state & Views.sfActive);
        Assert.Equal("╔══════════════ Window 1 ═════1════════╗".Replace('═', '─').Replace('╔', '┌').Replace('╗', '┐'), Row(back));
    }

    // Exhaustive sweep: gadget cells are exact, the number never touches a gadget or the title, and no title cell
    // reaches into the close gadget, the number or the right-hand gadgets.
    [Fact]
    public void Sweep_widths_numbers_and_flags_never_overlap()
    {
        ushort[] numbers = [Views.wnNoNumber, 1, 9, 10, 12, 99, 100, 1000];
        byte[] flagSets =
        [
            (byte)(Views.wfMove | Views.wfGrow | Views.wfClose | Views.wfZoom),
            (byte)(Views.wfMove | Views.wfGrow | Views.wfZoom),
            (byte)(Views.wfMove | Views.wfGrow | Views.wfClose),
            (byte)(Views.wfMove | Views.wfGrow),
        ];
        string[] titles = ["A", "Window", "A rather long window title that never fits"];
        int checkedRows = 0;
        foreach (byte flags in flagSets)
        foreach (ushort number in numbers)
        foreach (string title in titles)
        for (int width = 10; width <= 90; width++)
        {
            NarrowWindow w = Open(width, title, number, flags: flags);
            string top = Row(w);
            bool zoom = (flags & Views.wfZoom) != 0, close = (flags & Views.wfClose) != 0;
            int slot = zoom ? width - 8 : width - 5;
            bool fits = slot >= 6;
            var reserved = new bool[width];
            reserved[0] = reserved[width - 1] = true;
            if (close) { Assert.Equal("[■]", top.Substring(2, 3)); for (int x = 2; x < 5; x++) reserved[x] = true; }
            if (zoom) { Assert.Equal("[↑]", top.Substring(width - 5, 3)); for (int x = width - 5; x < width - 2; x++) reserved[x] = true; }
            if (fits)
            {
                Assert.Equal("[↓]", top.Substring(slot, 3));
                for (int x = slot; x < slot + 3; x++) reserved[x] = true;
            }
            else Assert.DoesNotContain('↓', top);
            Assert.Equal(fits ? slot : -1, w.frame!.MinimizeZoneX());

            int right = fits ? slot : zoom ? width - 5 : width - 1;
            int limit = right - 2;
            if (number != Views.wnNoNumber)
            {
                string digits = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
                int nx = right - 1 - digits.Length;
                if (nx >= 6)
                {
                    Assert.Equal(digits, top.Substring(nx, digits.Length));
                    Assert.False(char.IsDigit(top[nx - 1]));
                    Assert.Equal('═', top[nx + digits.Length]);
                    for (int x = nx; x < nx + digits.Length; x++) Assert.False(reserved[x]);
                    limit = nx - 2;
                }
                else Assert.DoesNotContain(digits, top.Substring(5));
            }
            for (int x = 0; x < width; x++)
            {
                if (!char.IsLetter(top[x]) && top[x] != '.') continue;
                Assert.True(x >= 6 && x <= limit, $"title cell {x} out of [6,{limit}] at width {width}, #{number}, flags {flags:X}: {top}");
            }
            w.Close();
            checkedRows++;
        }
        Assert.Equal(flagSets.Length * numbers.Length * titles.Length * 81, checkedRows);
    }

    [Fact]
    public void Ineligible_windows_draw_no_gadget_and_have_no_zone()
    {
        // Nested in another window: wfMinimize is set, but it is not on a desktop.
        TWindow outer = Open(60, "Outer");
        var nested = new TWindow(new TRect(2, 1, 40, 5), "Nested", 1) { };
        nested.flags |= Views.wfMinimize;
        outer.Insert(nested);
        nested.Select();
        _app.Redraw();
        Assert.Equal(-1, nested.frame!.MinimizeZoneX());
        Assert.DoesNotContain('↓', Row(nested));
        Assert.Equal(TFrame.FrameZone.Title, nested.frame.ZoneAt(new TPoint(38 - 8, 0)));
    }

    [Fact]
    public void Zone_cells_are_exactly_the_three_gadget_cells()
    {
        NarrowWindow w = Open(40, "Window", 1);
        TFrame frame = w.frame!;
        for (int x = 0; x < 40; x++)
        {
            TFrame.FrameZone expected = x is >= 2 and < 5 ? TFrame.FrameZone.Close
                : x is >= 32 and < 35 ? TFrame.FrameZone.Minimize
                : x is >= 35 and < 38 ? TFrame.FrameZone.Zoom : TFrame.FrameZone.Title;
            Assert.Equal(expected, frame.ZoneAt(new TPoint(x, 0)));
        }
        Assert.NotEqual(TFrame.FrameZone.Minimize, frame.ZoneAt(new TPoint(33, 1)));
    }

    // ── routing ────────────────────────────────────────────────────────────

    [Fact]
    public void Press_is_consumed_and_release_sends_cmMinimize_exactly_once()
    {
        NarrowWindow w = Open(40, "Window", 1);
        TFrame frame = w.frame!;
        TPoint origin = w.origin;
        _app.Put.Clear();
        TEvent down = Mouse(frame, Events.evMouseDown, 33);
        frame.HandleEvent(ref down);
        Assert.Equal(Events.evNothing, down.What);
        Assert.Empty(Commands());
        Assert.Equal(origin, w.origin);   // no drag
        TEvent up = Mouse(frame, Events.evMouseUp, 33);
        frame.HandleEvent(ref up);
        Assert.Equal(Events.evNothing, up.What);
        TEvent command = Assert.Single(Commands());
        Assert.Equal(Views.cmMinimize, command.message.command);
        Assert.Same(w, command.message.infoPtr);

        // The window is the authority: dispatching the queued command minimizes it.
        w.HandleEvent(ref command);
        Assert.True(w.IsMinimized);
    }

    [Fact]
    public void Double_click_on_the_gadget_never_zooms()
    {
        NarrowWindow w = Open(40, "Window", 1);
        TFrame frame = w.frame!;
        _app.Put.Clear();
        TEvent down = Mouse(frame, Events.evMouseDown, 32, twice: true);
        frame.HandleEvent(ref down);
        Assert.Empty(Commands());
        TEvent up = Mouse(frame, Events.evMouseUp, 32);
        frame.HandleEvent(ref up);
        Assert.Equal(Views.cmMinimize, Assert.Single(Commands()).message.command);
    }

    [Fact]
    public void Zoom_and_close_cells_keep_their_commands()
    {
        NarrowWindow w = Open(40, "Window", 1);
        TFrame frame = w.frame!;
        _app.Put.Clear();
        foreach ((int x, ushort cmd) in new[] { (36, Views.cmZoom), (3, Views.cmClose) })
        {
            TEvent up = Mouse(frame, Events.evMouseUp, x);
            frame.HandleEvent(ref up);
            Assert.Equal(cmd, Commands()[^1].message.command);
        }
        Assert.DoesNotContain(Commands(), e => e.message.command == Views.cmMinimize);
    }

    [Fact]
    public void Disabled_command_or_refused_capability_sends_nothing()
    {
        NarrowWindow w = Open(40, "Window", 1, flags: (byte)(Views.wfClose | Views.wfZoom));   // no wfMove: title presses do nothing
        TFrame frame = w.frame!;
        _app.Put.Clear();
        TView.DisableCommand(Views.cmMinimize);
        TEvent up = Mouse(frame, Events.evMouseUp, 33);
        frame.HandleEvent(ref up);
        Assert.Empty(Commands());
        TView.EnableCommand(Views.cmMinimize);

        w.Refuse = true;   // CanMinimize false now: the cells act as title, never as an invisible minimize
        up = Mouse(frame, Events.evMouseUp, 33);
        frame.HandleEvent(ref up);
        Assert.Empty(Commands());
    }

    [Fact]
    public void Inactive_frame_ignores_the_gadget_cells()
    {
        NarrowWindow back = Open(40, "Back", 1);
        Open(40, "Front", 2).MoveTo(60, 10);
        _app.Put.Clear();
        TEvent up = Mouse(back.frame!, Events.evMouseUp, 33);
        back.frame!.HandleEvent(ref up);
        Assert.Empty(Commands());
    }

    [Fact]
    public void Gadget_minimize_then_alt_number_restores()
    {
        NarrowWindow w = Open(40, "Window", 3);
        TFrame frame = w.frame!;
        _app.Put.Clear();
        TEvent up = Mouse(frame, Events.evMouseUp, 33);
        frame.HandleEvent(ref up);
        TEvent command = Commands().Single();
        _app.HandleEvent(ref command);
        Assert.True(w.IsMinimized);
        var select = new TEvent { What = Events.evBroadcast };
        select.message.command = Views.cmSelectWindowNum;
        select.message.infoInt = 3;
        Desk.HandleEvent(ref select);
        Assert.False(w.IsMinimized);
        Assert.Same(w, Desk.current);
    }

    // ── frame hit zones (TFrame.ZoneAt) ──────

    [Fact]
    public void Frame_zone_is_minimize_exactly_on_the_drawn_gadget()
    {
        NarrowWindow w = Open(40, "Window", 1);
        TFrame frame = w.frame!;
        Assert.Equal(32, frame.MinimizeZoneX());
        for (int x = 0; x < 40; x++)
        {
            bool gadget = x >= 32 && x < 35;
            Assert.Equal(gadget, frame.ZoneAt(new TPoint(x, 0)) == TFrame.FrameZone.Minimize);
        }
        Assert.Equal("[↓]", Row(w).Substring(32, 3));

        w.Refuse = true;
        Assert.Equal(TFrame.FrameZone.Minimize, frame.ZoneAt(new TPoint(32, 0))); // geometry only; CanMinimize decides on click
    }

    [Fact]
    public void Frame_has_no_minimize_zone_for_legacy_windows_or_windows_off_the_desktop()
    {
        NarrowWindow legacy = Open(40, "Legacy", 1, minimizable: false);
        Assert.Equal(-1, legacy.frame!.MinimizeZoneX());
        for (int x = 0; x < 40; x++)
            Assert.NotEqual(TFrame.FrameZone.Minimize, legacy.frame.ZoneAt(new TPoint(x, 0)));
        Assert.Equal(TFrame.FrameZone.Close, legacy.frame.ZoneAt(new TPoint(3, 0)));
        Assert.Equal(TFrame.FrameZone.Zoom, legacy.frame.ZoneAt(new TPoint(36, 0)));
        Assert.Equal(TFrame.FrameZone.GrowCorner, legacy.frame.ZoneAt(new TPoint(39, 5)));
        Assert.Equal(TFrame.FrameZone.Border, legacy.frame.ZoneAt(new TPoint(0, 3)));
        Assert.Equal(TFrame.FrameZone.None, legacy.frame.ZoneAt(new TPoint(40, 0)));

        var inner = new TWindow(new TRect(1, 1, 30, 5), "Inner", Views.wnNoNumber);
        inner.flags |= Views.wfMinimize;
        legacy.Insert(inner);
        Assert.Equal(-1, inner.frame!.MinimizeZoneX());
    }

    // ── semantic snapshot ──────────────────────────────────────────────────

    [Fact]
    public void Snapshot_has_a_minimize_part_exactly_on_the_drawn_gadget()
    {
        NarrowWindow w = Open(40, "Window", 1);
        SemanticSnapshot snap = SemanticCapture.Capture(_app);
        SemanticNode frameNode = FrameNode(snap, w);
        SemanticPart part = Assert.Single(snap.PartsOf(frameNode).ToArray(), p => p.Role == SemanticRole.MinimizeButton);
        TPoint g = w.frame!.MakeGlobal(new TPoint(32, 0));
        Assert.Equal(new CellRect(g.x, g.y, 3, 1), part.Bounds);
        Assert.Equal(Views.cmMinimize, part.Command);

        w.Refuse = true;
        snap = SemanticCapture.Capture(_app);
        Assert.DoesNotContain(snap.PartsOf(FrameNode(snap, w)).ToArray(), p => p.Role == SemanticRole.MinimizeButton);
    }

    [Fact]
    public void Snapshot_has_no_minimize_part_for_legacy_or_inactive_windows()
    {
        NarrowWindow legacy = Open(40, "Legacy", 1, minimizable: false);
        SemanticSnapshot snap = SemanticCapture.Capture(_app);
        Assert.DoesNotContain(snap.PartsOf(FrameNode(snap, legacy)).ToArray(), p => p.Role == SemanticRole.MinimizeButton);
        NarrowWindow back = Open(40, "Back", 2);
        Open(40, "Front", 3).MoveTo(60, 10);
        snap = SemanticCapture.Capture(_app);
        Assert.DoesNotContain(snap.PartsOf(FrameNode(snap, back)).ToArray(), p => p.Role == SemanticRole.MinimizeButton);
    }

    private static SemanticNode FrameNode(SemanticSnapshot snap, TWindow w)
    {
        TPoint g = w.MakeGlobal(new TPoint(0, 0));
        foreach (SemanticNode n in snap.Nodes)
            if (n.Role == SemanticRole.Frame && n.Bounds.X == g.x && n.Bounds.Y == g.y && n.Bounds.Width == w.size.x) return n;
        throw new InvalidOperationException("frame node not found");
    }
}
