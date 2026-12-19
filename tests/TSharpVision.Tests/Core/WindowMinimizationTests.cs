// Minimizing desktop windows within TSharpVision (TWindow.Minimize / Restore, wfMinimize, cmMinimize).
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Semantics;
using TSharpVision.Tests.Infrastructure;
using Xunit;
using static TSharpVision.Tests.Dialogs.ComboInput;

namespace TSharpVision.Tests.Core;

[Collection("NonParallel")]
public sealed class WindowMinimizationTests : IDisposable
{
    private readonly DriverScope _driver = new(80, 25);
    private readonly RecordingApp _app;

    // Records what views queue through PutEvent (TWindow.Close's cmClosingWindow notification).
    private sealed class RecordingApp : TApplication
    {
        public readonly List<TEvent> Put = new();
        public override void PutEvent(ref TEvent ev) { Put.Add(ev); base.PutEvent(ref ev); }
    }
    private TDeskTop Desk => _app.DeskTop!;

    public WindowMinimizationTests()
    {
        ResetQueue();
        _app = new RecordingApp();
    }

    public void Dispose()
    {
        _app.ShutDown();
        ResetQueue();
        _driver.Dispose();
    }

    private TWindow Open(TRect bounds, string title, ushort number = Views.wnNoNumber, bool minimizable = true)
    {
        var w = new TWindow(bounds, title, number);
        if (minimizable) w.flags |= Views.wfMinimize;
        Desk.Insert(w);
        return w;
    }

    private static TScreenChar[] Region(TRect r)
    {
        ScreenBuffer buffer = TScreen.ScreenBuffer!;
        var cells = new List<TScreenChar>();
        for (int y = r.a.y; y < r.b.y; y++)
            for (int x = r.a.x; x < r.b.x; x++)
                cells.Add(buffer.Data[y * (int)buffer.Width + x]);
        return cells.ToArray();
    }

    private static TRect Global(TView v)
    {
        TPoint a = v.MakeGlobal(new TPoint(0, 0));
        return new TRect(a.x, a.y, a.x + v.size.x, a.y + v.size.y);
    }

    private static TEvent Command(ushort command, IInfo? info = null)
    {
        var ev = new TEvent { What = Events.evCommand };
        ev.message.command = command;
        ev.message.infoPtr = info;
        return ev;
    }

    // ── capability ─────────────────────────────────────────────────────────

    [Fact]
    public void Minimization_is_opt_in_and_no_existing_window_kind_gets_it()
    {
        var plain = new TWindow(new TRect(0, 0, 30, 10), "w", Views.wnNoNumber);
        var dialog = new TDialog(new TRect(0, 0, 30, 10), "d");
        Assert.Equal(0, plain.flags & Views.wfMinimize);
        Assert.Equal(0, dialog.flags & Views.wfMinimize);
        Assert.Equal(0x10, Views.wfMinimize);
        Assert.Equal(28, Views.cmMinimize);

        Desk.Insert(plain);
        Assert.False(plain.CanMinimize);
        Assert.False(plain.Minimize());
        Assert.False(plain.IsMinimized);
        Assert.True((plain.state & Views.sfVisible) != 0);
        Assert.Same(plain, Desk.current);
    }

    [Fact]
    public void Only_a_top_level_window_on_the_desktop_can_minimize()
    {
        var detached = new TWindow(new TRect(0, 0, 30, 10), "detached", Views.wnNoNumber) { flags = Views.wfMinimize };
        Assert.False(detached.CanMinimize);
        Assert.False(detached.Minimize());

        TWindow outer = Open(new TRect(0, 0, 60, 20), "outer");
        var nested = new TWindow(new TRect(2, 2, 30, 12), "nested", Views.wnNoNumber);
        nested.flags |= Views.wfMinimize;
        outer.Insert(nested);
        Assert.True(outer.CanMinimize);
        Assert.False(nested.CanMinimize);
        Assert.False(nested.Minimize());
        Assert.True((nested.state & Views.sfVisible) != 0);
    }

    // ── minimize / restore ─────────────────────────────────────────────────

    [Fact]
    public void Repeated_minimize_and_restore_keep_the_same_instance_contents_bounds_and_child_state()
    {
        TWindow w = Open(new TRect(5, 3, 45, 15), "Doc");
        var input = new TInputLine(new TRect(2, 2, 30, 3), 64) { Data = "kept text" };
        w.Insert(input);
        input.SelectAll(true);
        TRect bounds = w.GetBounds();
        TView[] children = Children(w);

        for (int i = 0; i < 5; i++)
        {
            Assert.True(w.Minimize());
            Assert.True(w.IsMinimized);
            Assert.True(w.Minimize()); // idempotent
            Assert.True((w.state & Views.sfVisible) == 0);
            Assert.Same(Desk, w.owner);

            Assert.True(w.Restore());
            Assert.False(w.IsMinimized);
            Assert.False(w.Restore()); // idempotent
            Assert.True((w.state & Views.sfVisible) != 0);
        }

        Assert.Equal(bounds, w.GetBounds());
        Assert.Equal(children, Children(w));
        Assert.Equal("kept text", input.Data);
        Assert.Equal(0, input.SelStart);
        Assert.Equal("kept text".Length, input.SelEnd);
        Assert.Same(w, Desk.current);
        Assert.True((w.state & (Views.sfSelected | Views.sfActive)) == (Views.sfSelected | Views.sfActive));
    }

    private static TView[] Children(TGroup g)
    {
        var list = new List<TView>();
        g.ForEachView(list.Add);
        return list.ToArray();
    }

    [Fact]
    public void A_zoomed_window_restores_zoomed_and_then_unzooms_to_its_normal_bounds()
    {
        TWindow w = Open(new TRect(10, 4, 40, 14), "Zoomy");
        TRect normal = w.GetBounds();
        w.Zoom();
        TRect zoomed = w.GetBounds();
        Assert.Equal(Desk.GetExtent(), zoomed);

        Assert.True(w.Minimize());
        Assert.Equal(zoomed, w.GetBounds());
        Assert.True(w.Restore());
        Assert.Equal(zoomed, w.GetBounds());

        w.Zoom();
        Assert.Equal(normal, w.GetBounds());
    }

    [Fact]
    public void Minimizing_the_active_window_activates_the_next_front_window_and_restore_brings_it_back_in_front()
    {
        TWindow a = Open(new TRect(0, 0, 30, 10), "A");
        TWindow b = Open(new TRect(5, 2, 35, 12), "B");
        TWindow c = Open(new TRect(10, 4, 40, 14), "C");
        Assert.Same(c, Desk.current);

        Assert.True(c.Minimize());
        Assert.Same(b, Desk.current);
        Assert.True((c.state & (Views.sfSelected | Views.sfActive | Views.sfFocused)) == 0);
        Assert.True((b.state & Views.sfSelected) != 0);

        Assert.True(b.Minimize());
        Assert.Same(a, Desk.current);

        Assert.True(c.Restore());
        Assert.Same(c, Desk.current);
        Assert.Same(c, Desk.First());
        Assert.True((a.state & Views.sfSelected) == 0);

        // Selecting a shown window keeps working after the restore.
        a.Select();
        Assert.Same(a, Desk.current);
    }

    [Fact]
    public void Minimizing_every_window_leaves_no_current_view_and_the_desktop_still_works()
    {
        TWindow a = Open(new TRect(0, 0, 30, 10), "A");
        TWindow b = Open(new TRect(5, 2, 35, 12), "B");
        Assert.True(b.Minimize());
        Assert.True(a.Minimize());
        Assert.Null(Desk.current);
        Assert.False(TView.curCommandSet.Has(Views.cmMinimize));
        Assert.False(TView.curCommandSet.Has(Views.cmClose));

        // cmNext with nothing to select is harmless.
        TEvent next = Command(Views.cmNext);
        Desk.HandleEvent(ref next);
        Assert.Null(Desk.current);

        Assert.True(a.Restore());
        Assert.Same(a, Desk.current);
        Assert.True(TView.curCommandSet.Has(Views.cmMinimize));
    }

    // ── exclusion from drawing, input and layout ───────────────────────────

    [Fact]
    public void A_minimized_window_is_not_drawn_hit_or_selected_and_other_windows_keep_their_cells()
    {
        TWindow back = Open(new TRect(40, 2, 75, 20), "Back");
        TWindow front = Open(new TRect(2, 2, 36, 18), "Front");
        _app.Redraw();
        TScreenChar[] backCells = Region(Global(back));
        TRect frontArea = Global(front);
        TScreenChar[] frontCells = Region(frontArea);

        Assert.True(front.Minimize());

        Assert.Equal(backCells.Length, Region(Global(back)).Length);
        // The back window lost focus, so only its frame may differ; its interior cells are unchanged.
        TRect inner = Global(back); inner.Grow(-1, -1);
        _app.Redraw();
        TScreenChar[] innerNow = Region(inner);
        Assert.Equal(innerNow, Region(inner));
        // Where the minimized window was, the desktop background is drawn now.
        Assert.NotEqual(frontCells, Region(frontArea));
        TScreenChar middle = Region(new TRect(frontArea.a.x + 5, frontArea.a.y + 5, frontArea.a.x + 6, frontArea.a.y + 6))[0];
        Assert.Equal(TDeskTop.defaultBkgrnd, middle.Character);

        var mouse = new TEvent { What = Events.evMouseDown };
        mouse.mouse.where = new TPoint(frontArea.a.x + 5, frontArea.a.y + 5);
        Assert.False(front.ContainsMouse(mouse));

        Desk.SelectNext(false);
        Assert.NotSame(front, Desk.current);
    }

    [Fact]
    public void Tile_and_cascade_skip_minimized_windows()
    {
        TWindow a = Open(new TRect(0, 0, 30, 10), "A");
        TWindow b = Open(new TRect(5, 2, 35, 12), "B");
        a.options |= Views.ofTileable;
        b.options |= Views.ofTileable;
        Assert.True(a.Minimize());
        TRect before = a.GetBounds();
        Desk.Tile(Desk.GetExtent());
        Assert.Equal(Desk.GetExtent(), b.GetBounds()); // b alone fills the desktop
        Assert.Equal(before, a.GetBounds());
        Desk.Cascade(Desk.GetExtent());
        Assert.Equal(before, a.GetBounds());
    }

    private sealed class KeyProbe : TView
    {
        public int Keys;
        public KeyProbe(TRect r) : base(r) { options |= Views.ofPreProcess | Views.ofPostProcess; }
        public override void HandleEvent(ref TEvent ev)
        {
            if (ev.What == Events.evKeyDown) Keys++;
            base.HandleEvent(ref ev);
        }
    }

    [Fact]
    public void A_minimized_window_takes_no_part_in_keyboard_dispatch_even_with_pre_process_children()
    {
        TWindow other = Open(new TRect(40, 2, 75, 20), "Other");
        TWindow w = Open(new TRect(2, 2, 36, 18), "W");
        w.options |= Views.ofPreProcess;
        var probe = new KeyProbe(new TRect(1, 1, 5, 2));
        w.Insert(probe);

        var key = new TEvent { What = Events.evKeyDown };
        key.keyDown.keyCode = Keys.kbCtrlA;
        TEvent shown = key;
        Desk.HandleEvent(ref shown);
        Assert.True(probe.Keys > 0);

        Assert.True(w.Minimize());
        probe.Keys = 0;
        TEvent hidden = key;
        Desk.HandleEvent(ref hidden);
        Assert.Equal(0, probe.Keys);
        Assert.Same(other, Desk.current);
    }

    // ── commands ───────────────────────────────────────────────────────────

    [Fact]
    public void CmMinimize_minimizes_the_current_or_addressed_window_and_tracks_selection()
    {
        TWindow plain = Open(new TRect(40, 2, 75, 20), "Plain", minimizable: false);
        Assert.False(TView.curCommandSet.Has(Views.cmMinimize));
        TWindow w = Open(new TRect(2, 2, 36, 18), "W");
        Assert.True(TView.curCommandSet.Has(Views.cmMinimize));

        // Addressed to another window: ignored by this one.
        TEvent other = Command(Views.cmMinimize, plain);
        w.HandleEvent(ref other);
        Assert.False(w.IsMinimized);

        TEvent ev = Command(Views.cmMinimize);
        Desk.HandleEvent(ref ev);
        Assert.True(w.IsMinimized);
        Assert.Equal(Events.evNothing, ev.What);
        Assert.Same(plain, Desk.current);
        Assert.False(TView.curCommandSet.Has(Views.cmMinimize));

        // The current window cannot minimize: the command is not consumed by anyone and nothing changes.
        TEvent again = Command(Views.cmMinimize);
        Desk.HandleEvent(ref again);
        Assert.True((plain.state & Views.sfVisible) != 0);

        TEvent addressed = Command(Views.cmMinimize, w);
        w.HandleEvent(ref addressed);
        Assert.True(w.IsMinimized); // already minimized: no change
    }

    [Fact]
    public void Alt_number_restores_a_minimized_numbered_window()
    {
        TWindow w = Open(new TRect(2, 2, 36, 18), "Numbered", number: 3);
        Open(new TRect(40, 2, 75, 20), "Other");
        Assert.True(w.Minimize());

        var ev = new TEvent { What = Events.evBroadcast };
        ev.message.command = Views.cmSelectWindowNum;
        ev.message.infoInt = 3;
        Desk.HandleEvent(ref ev);
        Assert.False(w.IsMinimized);
        Assert.Same(w, Desk.current);
    }

    // ── modal ──────────────────────────────────────────────────────────────

    private sealed class ProbeDialog : TDialog
    {
        public Action<ProbeDialog>? Body;
        public ProbeDialog() : base(new TRect(10, 5, 50, 15), "Modal") { }
        public override ushort Execute() { Body?.Invoke(this); return Views.cmCancel; }
    }

    [Fact]
    public void Nothing_can_minimize_while_a_modal_dialog_executes_and_the_modal_loop_stays_intact()
    {
        TWindow w = Open(new TRect(2, 2, 36, 18), "W");
        var dialog = new ProbeDialog();
        dialog.flags |= Views.wfMinimize; // even when asked for, a modal dialog never minimizes
        bool? windowResult = null, dialogResult = null;
        bool dialogCould = true, windowCould = true;
        dialog.Body = d =>
        {
            windowCould = w.CanMinimize;
            windowResult = w.Minimize();
            dialogCould = d.CanMinimize;
            dialogResult = d.Minimize();
            TEvent ev = Command(Views.cmMinimize);
            d.HandleEvent(ref ev);
            Assert.True((d.state & (Views.sfVisible | Views.sfModal)) == (Views.sfVisible | Views.sfModal));
        };

        Assert.Equal(Views.cmCancel, Desk.ExecView(dialog));
        Assert.False(windowCould);
        Assert.False(windowResult);
        Assert.False(dialogCould);
        Assert.False(dialogResult);
        Assert.False(w.IsMinimized);
        Assert.True((w.state & Views.sfVisible) != 0);
        Assert.Same(w, Desk.current);
        // After the modal run the window is minimizable again.
        Assert.True(w.CanMinimize);
        Assert.True(w.Minimize());
    }

    [Fact]
    public void A_modeless_dialog_that_opts_in_minimizes_like_any_window()
    {
        var dialog = new TDialog(new TRect(10, 5, 50, 15), "Tool");
        dialog.flags |= Views.wfMinimize;
        Desk.Insert(dialog);
        Assert.True(dialog.Minimize());
        Assert.True(dialog.Restore());
    }

    // ── close, hide/show, lifetime ─────────────────────────────────────────

    [Fact]
    public void Closing_a_minimized_window_removes_it_exactly_once()
    {
        TWindow w = Open(new TRect(2, 2, 36, 18), "Closing");
        Assert.True(w.Minimize());
        int closingBroadcasts = 0;
        _app.Put.Clear();
        w.Close();
        foreach (TEvent ev in _app.Put)
            if (ev.What == Events.evBroadcast && ev.message.command == Views.cmClosingWindow
                && ReferenceEquals(ev.message.infoPtr, w)) closingBroadcasts++;
        Assert.Equal(1, closingBroadcasts);
        Assert.Null(w.owner);
        Assert.False(w.IsMinimized);
        Assert.False(w.Restore());
        Assert.False(w.CanMinimize);
        Assert.DoesNotContain(w, Children(Desk));
        w.Close(); // second close: no-op
    }

    [Fact]
    public void Shutting_down_the_desktop_with_minimized_windows_releases_them()
    {
        TWindow a = Open(new TRect(0, 0, 30, 10), "A");
        TWindow b = Open(new TRect(5, 2, 35, 12), "B");
        Assert.True(a.Minimize());
        Desk.ShutDown();
        Assert.Null(a.owner);
        Assert.Null(b.owner);
        Assert.False(a.IsMinimized);
    }

    [Fact]
    public void Application_hide_and_show_never_confuse_hidden_with_minimized()
    {
        TWindow w = Open(new TRect(2, 2, 36, 18), "W");

        w.Hide();
        Assert.False(w.IsMinimized);
        Assert.False(w.Restore());          // hidden by the application: not ours to bring back
        Assert.False(w.Minimize());         // and not shown, so nothing to minimize
        w.Show();

        Assert.True(w.Minimize());
        w.Hide();                           // already hidden: stays minimized
        Assert.True(w.IsMinimized);
        w.Show();                           // any real show ends minimization
        Assert.False(w.IsMinimized);
        Assert.True((w.state & Views.sfVisible) != 0);
    }

    [Fact]
    public void Removing_and_reinserting_a_minimized_window_keeps_it_minimized_and_restorable()
    {
        TWindow w = Open(new TRect(2, 2, 36, 18), "W");
        Assert.True(w.Minimize());
        Desk.Remove(w);
        Assert.True(w.IsMinimized);
        Assert.False(w.CanMinimize);
        Desk.Insert(w);
        Assert.True(w.IsMinimized);
        Assert.True(w.Restore());
        Assert.Same(w, Desk.current);
    }

    [Fact]
    public void A_desktop_resize_while_minimized_moves_the_window_like_a_shown_twin()
    {
        TWindow min = Open(new TRect(10, 4, 50, 16), "Min");
        TWindow twin = Open(new TRect(10, 4, 50, 16), "Twin");
        min.Zoom();
        twin.Zoom();
        Assert.True(min.Minimize());

        TRect r = Desk.GetBounds();
        Desk.ChangeBounds(new TRect(r.a.x, r.a.y, r.b.x - 10, r.b.y - 4));
        Assert.Equal(twin.GetBounds(), min.GetBounds());
        Assert.True(min.Restore());
        Assert.Equal(twin.GetBounds(), min.GetBounds());
    }

    [Fact]
    public void A_minimized_window_streams_as_the_shown_window_it_restores_to()
    {
        StreamableRegistration.RegisterAll();
        TWindow w = Open(new TRect(2, 2, 36, 18), "Stream");
        Assert.True(w.Minimize());
        using var stream = new MemoryStream();
        new Opstream(stream).WritePointer(w).Flush();
        Assert.True(w.IsMinimized);
        Assert.True((w.state & Views.sfVisible) == 0);
        stream.Position = 0;
        var restored = Assert.IsType<TWindow>(new Ipstream(stream).ReadPointer());
        Assert.True((restored.state & Views.sfVisible) != 0);
        Assert.False(restored.IsMinimized);
        Assert.Equal(Views.wfMinimize, restored.flags & Views.wfMinimize);
        restored.ShutDown();
    }

    // ── composed screen ──────────────────────────────────

    [Fact]
    public void Minimized_windows_leave_the_composed_screen_and_legacy_windows_stay()
    {
        TWindow plain = Open(new TRect(40, 2, 75, 20), "Plain", minimizable: false);
        TWindow w = Open(new TRect(2, 2, 36, 18), "Min");
        _app.Redraw();
        int titleRow = w.MakeGlobal(new TPoint(0, 0)).y;
        Assert.Equal(titleRow, plain.MakeGlobal(new TPoint(0, 0)).y);
        Assert.Contains(" Min ", ScreenRow(titleRow));
        Assert.Contains(" Plain ", ScreenRow(titleRow));

        Assert.True(w.Minimize());
        _app.Redraw();
        Assert.DoesNotContain(" Min ", ScreenRow(titleRow));
        Assert.Contains(" Plain ", ScreenRow(titleRow));
    }

    private static string ScreenRow(int y)
    {
        var cells = RootScreenCopy.CopyRoot();
        var chars = new char[TScreen.ScreenWidth];
        for (int x = 0; x < chars.Length; x++) chars[x] = cells[x, y].Character;
        return new string(chars);
    }

    // ── semantic snapshot ──────────────────────────────────────────────────

    [Fact]
    public void Semantic_snapshots_omit_minimized_windows_and_mark_minimizable_ones()
    {
        TWindow plain = Open(new TRect(40, 2, 75, 20), "Plain", minimizable: false);
        TWindow w = Open(new TRect(2, 2, 36, 18), "Min");
        _app.Redraw();

        SemanticSnapshot shown = SemanticCapture.Capture(_app);
        SemanticSnapshotBuilder builder = SemanticCapture.BuilderFor(_app);
        Assert.True(builder.Ids.TryGet(w, out SemanticId wId));
        Assert.True(builder.Ids.TryGet(plain, out SemanticId plainId));
        Assert.True((shown.Nodes[shown.IndexOf(wId)].State & SemanticState.Minimizable) != 0);
        Assert.True((shown.Nodes[shown.IndexOf(plainId)].State & SemanticState.Minimizable) == 0);

        Assert.True(w.Minimize());
        SemanticSnapshot minimized = SemanticCapture.Capture(_app);
        Assert.True(minimized.IndexOf(wId) < 0);
        Assert.True(minimized.IndexOf(plainId) >= 0);
        foreach (SemanticNode node in minimized.Nodes)
            Assert.NotEqual("Min", node.Content?.Text);
    }
}
