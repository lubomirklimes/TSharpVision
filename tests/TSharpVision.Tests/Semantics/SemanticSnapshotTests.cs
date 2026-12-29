// TV20b: the semantic core builds a deterministic description of the view tree from the views themselves, on
// NullDriver, without changing what is drawn or how events are handled.
using System.Runtime.CompilerServices;
using TSharpVision.Constants;
using TSharpVision.Semantics;
using TSharpVision.Tests.Dialogs;
using TSharpVision.Tests.Infrastructure;
using Xunit;
using Xunit.Abstractions;
using static TSharpVision.Tests.Dialogs.ComboInput;
using static TSharpVision.Tests.Semantics.SemanticTestSupport;

namespace TSharpVision.Tests.Semantics;

[Collection("NonParallel")]
public sealed class SemanticSnapshotTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly DriverScope _driver = new(80, 25);
    private readonly ComboApp _app;

    public SemanticSnapshotTests(ITestOutputHelper output)
    {
        _output = output;
        ResetQueue();
        _app = new ComboApp();
    }

    public void Dispose()
    {
        _app.ShutDown();
        ResetQueue();
        _driver.Dispose();
    }

    private static char Glyph(int k) => (char)(0x0410 + k); // Cyrillic capitals and small letters: one cell each

    // ── The POC dialog ─────────────────────────────────────────────────────

    private sealed class PocDialog
    {
        public readonly TDialog Dialog = new(new TRect(10, 2, 62, 21), "Semantic POC");
        public readonly TInputLine Name = new(new TRect(12, 2, 40, 3), 64);
        public readonly TLabel NameLabel;
        public readonly TInputLine Secret = new(new TRect(12, 4, 40, 5), 64) { Data = "hunter2-secret" };
        public readonly TCheckBoxes Checks = new(new TRect(3, 6, 22, 8), new TSItem("~B~old", new TSItem("~I~talic", null)));
        public readonly TRadioButtons Radios = new(new TRect(24, 6, 44, 9), new TSItem("~L~eft", new TSItem("~C~enter", new TSItem("~R~ight", null))));
        public readonly TScrollBar Bar = new(new TRect(31, 10, 32, 15));
        public readonly TListBox List;
        public readonly TStaticText Note = new(new TRect(34, 10, 50, 12), "Static text\nline two");
        public readonly TButton Ok = new(new TRect(34, 13, 44, 15), "~O~K", Views.cmOK, ButtonConstants.bfDefault);
        public readonly TButton Cancel = new(new TRect(34, 15, 46, 17), "Cancel", Views.cmCancel, ButtonConstants.bfNormal);

        public PocDialog()
        {
            Dialog.Insert(Name);
            NameLabel = new TLabel(new TRect(2, 2, 11, 3), "~N~ame", Name);
            Dialog.Insert(NameLabel);
            Secret.PasswordChar = '*';
            Dialog.Insert(Secret);
            Dialog.Insert(new TLabel(new TRect(2, 4, 11, 5), "~P~assword", Secret));
            Dialog.Insert(Checks);
            Dialog.Insert(Radios);
            Dialog.Insert(Bar);
            List = new TListBox(new TRect(3, 10, 31, 15), 1, Bar);
            var items = new TStringCollection();
            foreach (string s in new[] { "alpha", "beta", "gamma", "delta", "epsilon", "zeta", "eta" }) items.Insert(s);
            List.NewList(items);
            Dialog.Insert(List);
            Dialog.Insert(Note);
            Dialog.Insert(Ok);
            Dialog.Insert(Cancel);
            Dialog.SelectNext(false);
        }
    }

    private PocDialog OpenDialog()
    {
        var poc = new PocDialog();
        _app.DeskTop!.Insert(poc.Dialog);
        return poc;
    }

    // 1 ────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_real_dialog_snapshot_has_roles_parentage_paint_order_and_model_text()
    {
        PocDialog poc = OpenDialog();
        poc.List.Select(); // a list shows its scroll bar only while it is selected
        SemanticSnapshot snap = Capture(_app);
        string dump = SemanticTextDump.Format(snap);
        _output.WriteLine(dump);

        Assert.Equal(80, snap.Columns);
        Assert.Equal(25, snap.Rows);
        SemanticNode root = snap.Nodes[0];
        Assert.Equal(SemanticRole.Application, root.Role);
        Assert.Equal(-1, root.Parent);

        // Parent precedes child; ids unique.
        var ids = new HashSet<SemanticId>();
        for (int i = 0; i < snap.Count; i++)
        {
            Assert.True(ids.Add(snap.Nodes[i].Id));
            if (i > 0) Assert.InRange(snap.Nodes[i].Parent, 0, i - 1);
        }

        SemanticNode dialog = Node(_app, snap, poc.Dialog);
        Assert.Equal(SemanticRole.Dialog, dialog.Role);
        Assert.Equal("Semantic POC", dialog.Content!.Text);
        Assert.Equal(new CellRect(10, 3, 52, 19), dialog.Bounds); // desktop starts below the menu bar

        // Children of the dialog in paint order: bottom-most (the frame, inserted first) first, then insertion order.
        var children = new List<SemanticNode>();
        int dialogIndex = snap.IndexOf(dialog.Id);
        foreach (SemanticNode n in snap.Nodes) if (n.Parent == dialogIndex) children.Add(n);
        Assert.Equal(SemanticRole.Frame, children[0].Role);
        Assert.Equal(
            new[] { SemanticRole.Frame, SemanticRole.InputLine, SemanticRole.Label, SemanticRole.InputLine, SemanticRole.Label,
                    SemanticRole.CheckBoxGroup, SemanticRole.RadioGroup, SemanticRole.ScrollBar, SemanticRole.ListBox,
                    SemanticRole.StaticText, SemanticRole.Button, SemanticRole.Button },
            children.Select(c => c.Role).ToArray());

        SemanticNode ok = Node(_app, snap, poc.Ok);
        Assert.Equal("OK", ok.Content!.Text);
        Assert.Equal(0, ok.Content.HotkeyOffset);
        Assert.Equal(1, ok.Content.HotkeyLength);
        Assert.Equal(Views.cmOK, ok.Content.Command);
        Assert.True((ok.State & SemanticState.Default) != 0);
        Assert.Equal(CellTreatment.Replace, ok.Treatment);

        SemanticNode label = Node(_app, snap, poc.NameLabel);
        Assert.Equal("Name", label.Content!.Text);
        Assert.Equal(Node(_app, snap, poc.Name).Id, label.Content.Link);

        SemanticNode list = Node(_app, snap, poc.List);
        string[] rows = snap.PartsOf(list).ToArray().Where(p => p.Role == SemanticRole.ListRow).Select(p => p.Text!).ToArray();
        Assert.Equal(new[] { "alpha", "beta", "gamma", "delta", "epsilon" }, rows);

        SemanticNode radios = Node(_app, snap, poc.Radios);
        Assert.Equal(new[] { "Left", "Center", "Right" },
            snap.PartsOf(radios).ToArray().Select(p => p.Text!).ToArray());

        // The dump is deterministic: a second capture of the unchanged tree formats identically.
        Assert.Equal(dump, SemanticTextDump.Format(Capture(_app)));
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "tv20b-poc-dialog-snapshot.txt"), dump);
    }

    // 2 ────────────────────────────────────────────────────────────────────

    [Fact]
    public void Ids_survive_redraw_move_resize_and_zorder_and_are_never_reused()
    {
        PocDialog poc = OpenDialog();
        poc.List.Select();
        TView[] views = Descendants(poc.Dialog).Prepend(poc.Dialog).ToArray();
        SemanticSnapshot first = Capture(_app);
        SemanticId[] before = views.Select(v => IdOf(_app, v)).ToArray();

        _app.Redraw();
        poc.Dialog.MoveTo(2, 1);
        poc.Dialog.GrowTo(60, 22);
        var other = new TWindow(new TRect(0, 0, 30, 10), "other", Views.wnNoNumber);
        _app.DeskTop!.Insert(other);
        poc.Dialog.MakeFirst();
        poc.Dialog.Select(); // active again, so the list shows its scroll bar
        SemanticSnapshot second = Capture(_app);

        Assert.Equal(before, views.Select(v => IdOf(_app, v)).ToArray());
        foreach (SemanticId id in before) Assert.True(second.IndexOf(id) >= 0);
        Assert.Equal(second.Count, second.Nodes.ToArray().Select(n => n.Id).Distinct().Count());
        Assert.Equal(new CellRect(2, 2, 60, 22), Node(_app, second, poc.Dialog).Bounds);

        // A removed view leaves the snapshot; the next view gets a fresh id.
        SemanticId cancelId = IdOf(_app, poc.Cancel);
        poc.Dialog.Remove(poc.Cancel);
        SemanticSnapshot third = Capture(_app);
        Assert.Equal(-1, third.IndexOf(cancelId));
        var fresh = new TButton(new TRect(1, 1, 10, 3), "New", Views.cmYes, ButtonConstants.bfNormal);
        poc.Dialog.Insert(fresh);
        SemanticSnapshot fourth = Capture(_app);
        SemanticId freshId = IdOf(_app, fresh);
        Assert.DoesNotContain(freshId, before);
        Assert.NotEqual(cancelId, freshId);
        Assert.True(freshId.Value > first.Nodes.ToArray().Max(n => n.Id.Value));
        Assert.True(fourth.IndexOf(freshId) >= 0);
        poc.Cancel.Dispose();
    }

    [Fact]
    public void Snapshots_and_ids_keep_no_view_alive()
    {
        (WeakReference window, SemanticSnapshot snapshot) = OpenCaptureAndClose();
        for (int i = 0; i < 5 && window.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.False(window.IsAlive, "a closed window is still reachable after capture");
        GC.KeepAlive(snapshot);
        Assert.Contains(snapshot.Nodes.ToArray(), n => n.Role == SemanticRole.Window);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private (WeakReference, SemanticSnapshot) OpenCaptureAndClose()
    {
        var window = new TWindow(new TRect(5, 5, 40, 15), "temp", Views.wnNoNumber);
        window.Insert(new TButton(new TRect(2, 2, 12, 4), "~X~", Views.cmOK, ButtonConstants.bfNormal));
        _app.DeskTop!.Insert(window);
        SemanticSnapshot snapshot = Capture(_app);
        using (var publisher = new SemanticFramePublisher(_app)) Present();
        _app.DeskTop.Remove(window);
        window.Dispose();
        _app.DeskTop.Select();
        return (new WeakReference(window), snapshot);
    }

    private void Present()
    {
        TEvent ev = default;
        _app.GetEvent(ref ev);
    }

    // 3 ────────────────────────────────────────────────────────────────────

    [Fact]
    public void Focus_check_radio_list_default_and_pressed_states_follow_scripted_input()
    {
        PocDialog poc = OpenDialog();
        using var publisher = new SemanticFramePublisher(_app);
        TPoint okFace = poc.Ok.MakeGlobal(new TPoint(2, 0));
        bool sawPressed = false;

        _app.Step(() =>
        {
            SemanticSnapshot s = Capture(_app);
            Assert.True((Node(_app, s, poc.Dialog).State & SemanticState.Modal) != 0);
            Assert.True((Node(_app, s, poc.Name).State & SemanticState.Focused) != 0);
            Send(Key(Keys.kbTab), Key(Keys.kbTab)); // Name → Secret → Checks
        });
        _app.Step(() =>
        {
            SemanticSnapshot s = Capture(_app);
            SemanticNode checks = Node(_app, s, poc.Checks);
            Assert.True((checks.State & SemanticState.Focused) != 0);
            Assert.True((Node(_app, s, poc.Name).State & SemanticState.Focused) == 0);
            Assert.True((s.PartsOf(checks)[0].State & SemanticState.Checked) == 0);
            Send(Typed(" "));
        });
        _app.Step(() =>
        {
            SemanticSnapshot s = Capture(_app);
            SemanticPart bold = s.PartsOf(Node(_app, s, poc.Checks))[0];
            Assert.True((bold.State & (SemanticState.Checked | SemanticState.Current | SemanticState.Focused))
                == (SemanticState.Checked | SemanticState.Current | SemanticState.Focused));
            Send(Key(Keys.kbTab), Key(Keys.kbDown)); // Radios, move to Center
        });
        _app.Step(() =>
        {
            SemanticSnapshot s = Capture(_app);
            SemanticPart[] radio = s.PartsOf(Node(_app, s, poc.Radios)).ToArray();
            Assert.Equal(1, Node(_app, s, poc.Radios).Content!.RangeValue);
            Assert.True((radio[1].State & SemanticState.Checked) != 0);
            Assert.True((radio[0].State & SemanticState.Checked) == 0);
            Send(Key(Keys.kbTab), Key(Keys.kbDown), Key(Keys.kbDown)); // Bar is skipped? list gets focus.
        });
        _app.Step(() =>
        {
            SemanticSnapshot s = Capture(_app);
            SemanticNode list = Node(_app, s, poc.List);
            Assert.True((list.State & SemanticState.Focused) != 0, SemanticTextDump.Format(s));
            Assert.Equal(poc.List.focused, list.Content!.CurrentItem);
            SemanticPart row = s.PartsOf(list).ToArray().Single(p => p.Role == SemanticRole.ListRow && p.Index == poc.List.focused);
            Assert.True((row.State & (SemanticState.Focused | SemanticState.Selected)) == (SemanticState.Focused | SemanticState.Selected));
            // The thumb follows the list through the shared scroll bar.
            SemanticNode bar = Node(_app, s, poc.Bar);
            Assert.Equal(poc.List.focused, bar.Content!.RangeValue);
            Send(Mouse(Events.evMouseDown, okFace));
        });
        // Runs inside TButton's mouse-tracking loop (MouseEvent → GetEvent): the button is drawn pressed.
        _app.Step(() =>
        {
            SemanticSnapshot s = Capture(_app);
            SemanticNode ok = Node(_app, s, poc.Ok);
            sawPressed = (ok.State & SemanticState.Pressed) != 0;
            Assert.True(sawPressed, SemanticTextDump.Format(s));
            Assert.True((s.PartsOf(ok)[0].State & SemanticState.Pressed) != 0);
            // The per-present publisher captured the same pressed frame before this step ran.
            SemanticSnapshot published = publisher.Latest!;
            Assert.True((Node(_app, published, poc.Ok).State & SemanticState.Pressed) != 0);
            Send(Mouse(Events.evMouseUp, okFace));
        });

        ushort result = _app.DeskTop!.ExecView(poc.Dialog);
        Assert.False(_app.TimedOut);
        Assert.Equal(Views.cmOK, result);
        Assert.True(sawPressed);
        Assert.False(poc.Ok.DrawnPressed);
        Assert.True(publisher.Published > 0);
    }

    // 4 ────────────────────────────────────────────────────────────────────

    [Fact]
    public void Cell_ownership_matches_the_writer_for_overlap_nesting_clipping_shadows_and_offscreen_views()
    {
        var probes = new List<ProbeView>();
        int k = 0;
        ProbeView Probe(TGroup owner, TRect r)
        {
            var p = new ProbeView(r, Glyph(k++));
            owner.Insert(p);
            probes.Add(p);
            return p;
        }

        var back = new TWindow(new TRect(2, 1, 40, 16), null, Views.wnNoNumber);
        Probe(back, new TRect(1, 1, 37, 14));
        _app.DeskTop!.Insert(back);

        var front = new TWindow(new TRect(20, 6, 60, 20), null, Views.wnNoNumber);
        Probe(front, new TRect(1, 1, 39, 13));
        var nested = new ProbeGroup(new TRect(3, 2, 30, 10), Glyph(k++));
        probes.Add(nested.Fill);
        Probe(nested, new TRect(-3, -1, 8, 4));     // sticks out of the group: clipped by its ChildClip
        Probe(nested, new TRect(20, 5, 40, 12));    // sticks out right and bottom
        Probe(nested, new TRect(5, 3, 12, 6));
        front.Insert(nested);
        Probe(front, new TRect(30, 9, 50, 16));     // outside the window on the right and bottom
        _app.DeskTop.Insert(front);

        var offscreen = new TWindow(new TRect(70, 15, 95, 30), null, Views.wnNoNumber);
        Probe(offscreen, new TRect(1, 1, 24, 14));
        _app.DeskTop.Insert(offscreen);

        var hidden = new TWindow(new TRect(5, 5, 30, 12), null, Views.wnNoNumber);
        ProbeView hiddenProbe = Probe(hidden, new TRect(1, 1, 24, 6));
        _app.DeskTop.Insert(hidden);
        hidden.Hide();

        SemanticSnapshot snap = Capture(_app);
        _output.WriteLine(SemanticTextDump.Format(snap));
        int cells = AssertProbeParity(_app, snap, probes);
        Assert.True(cells > 500, $"only {cells} probe cells were compared");
        Assert.False(Builder(_app).Ids.TryGet(hiddenProbe, out SemanticId hid) && snap.IndexOf(hid) >= 0,
            "a view in a hidden window is in the snapshot");

        // Shadows exist and lie outside their caster.
        SemanticNode frontNode = Node(_app, snap, front);
        Assert.True(snap.ShadowOf(frontNode).Length > 0);
        foreach (CellRect r in snap.ShadowOf(frontNode)) Assert.True(r.Intersect(frontNode.Bounds).IsEmpty);

        // No part outside its node's visible cells; visible cells inside the screen and inside the node bounds.
        foreach (SemanticNode n in snap.Nodes)
        {
            foreach (CellRect r in snap.VisibleOf(n))
            {
                Assert.Equal(r, r.Intersect(n.Bounds));
                Assert.Equal(r, r.Intersect(new CellRect(0, 0, 80, 25)));
            }
            foreach (SemanticPart p in snap.PartsOf(n))
            {
                Assert.True(snap.VisibleOf(p).Length > 0);
                foreach (CellRect r in snap.VisibleOf(p))
                    Assert.True(Covered(snap.VisibleOf(n), r), $"{p.Role} of {n.TypeName} has cells outside the node's visible region");
            }
        }
    }

    private static bool Covered(ReadOnlySpan<CellRect> region, CellRect r)
    {
        for (int y = r.Y; y < r.Bottom; y++)
            for (int x = r.X; x < r.Right; x++)
            {
                bool inside = false;
                foreach (CellRect v in region) if (v.Contains(x, y)) { inside = true; break; }
                if (!inside) return false;
            }
        return true;
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    [InlineData(6)] [InlineData(7)] [InlineData(8)] [InlineData(9)] [InlineData(10)]
    public void Cell_ownership_matches_the_writer_for_random_layouts(int seed)
    {
        var random = new Random(seed);
        var probes = new List<ProbeView>();
        var windows = new List<TWindow>();
        int k = 0;
        for (int w = 0; w < 6; w++)
        {
            int x = random.Next(-10, 75), y = random.Next(-3, 22);
            var window = new TWindow(new TRect(x, y, x + random.Next(8, 40), y + random.Next(4, 16)), null, Views.wnNoNumber);
            if (random.Next(4) == 0) window.state &= unchecked((ushort)~Views.sfShadow);
            for (int p = 0; p < 3 && k < 60; p++)
            {
                int px = random.Next(-3, window.size.x), py = random.Next(-2, window.size.y);
                var r = new TRect(px, py, px + random.Next(1, 20), py + random.Next(1, 8));
                TGroup owner = window;
                if (p == 2 && random.Next(2) == 0)
                {
                    var group = new ProbeGroup(new TRect(1, 1, Math.Max(2, window.size.x - 2), Math.Max(2, window.size.y - 2)), Glyph(k++));
                    probes.Add(group.Fill);
                    window.Insert(group);
                    owner = group;
                }
                var probe = new ProbeView(r, Glyph(k++));
                owner.Insert(probe);
                probes.Add(probe);
            }
            _app.DeskTop!.Insert(window);
            windows.Add(window);
        }
        // Reorder, move and hide some windows after they were drawn.
        windows[random.Next(windows.Count)].MakeFirst();
        windows[random.Next(windows.Count)].MoveTo(random.Next(-5, 60), random.Next(0, 18));
        windows[random.Next(windows.Count)].Hide();
        windows[random.Next(windows.Count)].MakeFirst();

        SemanticSnapshot snap = Capture(_app);
        int cells = AssertProbeParity(_app, snap, probes);
        _output.WriteLine($"seed {seed}: {cells} probe cells compared, {snap.Count} nodes");
    }

    // 5 ────────────────────────────────────────────────────────────────────

    [Fact]
    public void Children_of_a_buffered_window_are_described_while_its_cached_buffer_is_reused()
    {
        var window = new TWindow(new TRect(5, 3, 45, 18), null, Views.wnNoNumber);
        var probe = new ProbeView(new TRect(2, 2, 30, 10), Glyph(1));
        window.Insert(probe);
        _app.DeskTop!.Insert(window);
        Assert.NotNull(window.LiveBuffer);
        var cover = new TWindow(new TRect(10, 5, 30, 12), null, Views.wnNoNumber);
        _app.DeskTop.Insert(cover);

        int draws = probe.Draws;
        cover.Close();                 // the window under it is redrawn from its buffer
        window.MoveTo(15, 6);          // and moved: blitted again, children not drawn
        Assert.Equal(draws, probe.Draws);

        SemanticSnapshot snap = Capture(_app);
        SemanticNode node = Node(_app, snap, probe);
        Assert.Equal(new CellRect(17, 9, 28, 8), node.Bounds); // the desktop starts at row 1
        Assert.Equal(28 * 8, snap.VisibleArea(node));
        AssertProbeParity(_app, snap, [probe]);
    }

    // 6 ────────────────────────────────────────────────────────────────────

    private sealed class SelfDrawnButton(TRect r) : TButton(r, "~S~elf", Views.cmOK, ButtonConstants.bfNormal)
    {
        public override void Draw() => base.Draw();
    }

    private sealed class PlainButtonSubclass(TRect r) : TButton(r, "~P~lain", Views.cmOK, ButtonConstants.bfNormal);

    private sealed class CustomView(TRect r) : TView(r);

    private sealed class SelfDrawnScrollBar(TRect r) : TScrollBar(r)
    {
        public override void DrawPos(int pos) => base.DrawPos(pos);
    }

    [Fact]
    public void Unknown_views_and_subclasses_that_draw_themselves_fall_back_to_unknown_keep()
    {
        var window = new TWindow(new TRect(0, 0, 60, 20), null, Views.wnNoNumber);
        var self = new SelfDrawnButton(new TRect(2, 2, 14, 4));
        var plain = new PlainButtonSubclass(new TRect(2, 5, 14, 7));
        var custom = new CustomView(new TRect(2, 8, 14, 10));
        var bar = new SelfDrawnScrollBar(new TRect(20, 2, 21, 10));
        foreach (TView v in new TView[] { self, plain, custom, bar }) window.Insert(v);
        _app.DeskTop!.Insert(window);

        SemanticSnapshot snap = Capture(_app);
        SemanticNode s = Node(_app, snap, self), p = Node(_app, snap, plain), c = Node(_app, snap, custom), b = Node(_app, snap, bar);
        Assert.Equal((SemanticRole.Unknown, CellTreatment.Keep), (s.Role, s.Treatment));
        Assert.True((s.State & SemanticState.Fallback) != 0);
        Assert.Equal(0, snap.PartsOf(s).Length);
        Assert.Equal((SemanticRole.Button, CellTreatment.Replace), (p.Role, p.Treatment));
        Assert.Equal((SemanticRole.Unknown, CellTreatment.Keep), (c.Role, c.Treatment));
        Assert.True((c.State & SemanticState.Fallback) == 0);
        Assert.Equal((SemanticRole.Unknown, CellTreatment.Keep), (b.Role, b.Treatment));
        Assert.True((b.State & SemanticState.Fallback) != 0);
        // Their cells are kept: the map treats every visible cell of them as Keep.
        SemanticCellMap map = SemanticCellMap.Build(snap);
        foreach (CellRect r in snap.VisibleOf(s))
            for (int y = r.Y; y < r.Bottom; y++)
                for (int x = r.X; x < r.Right; x++)
                    Assert.Equal(CellTreatment.Keep, map.TreatmentAt(x, y));
    }

    // 7 ────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_password_value_never_reaches_a_snapshot_or_a_dump()
    {
        PocDialog poc = OpenDialog();
        poc.Name.Data = "visible-name";
        poc.Secret.Select();
        poc.Secret.SelectAll(true);
        SemanticSnapshot snap = Capture(_app);
        string dump = SemanticTextDump.Format(snap);
        Assert.DoesNotContain("hunter2", dump);
        Assert.Contains("value=<masked>", dump);
        Assert.Contains("visible-name", dump);

        SemanticNode secret = Node(_app, snap, poc.Secret);
        Assert.True((secret.State & SemanticState.Masked) != 0);
        Assert.Null(secret.Content!.Value);
        Assert.Null(secret.Content.Text);
        Assert.Equal(0, secret.Content.Number); // not even the maximum length
        foreach (SemanticNode n in snap.Nodes)
        {
            Assert.DoesNotContain("hunter2", n.Content?.Text ?? "");
            Assert.DoesNotContain("hunter2", n.Content?.Value ?? "");
            foreach (SemanticPart p in snap.PartsOf(n))
            {
                Assert.DoesNotContain("hunter2", p.Text ?? "");
                Assert.DoesNotContain("hunter2", p.Detail ?? "");
            }
        }
        Assert.Equal("visible-name", Node(_app, snap, poc.Name).Content!.Value);
        // Showing the password on the screen is the application's decision; what was masked once stays out of the snapshot.
        poc.Secret.PasswordChar = null;
        SemanticSnapshot shown = Capture(_app);
        Assert.Null(Node(_app, shown, poc.Secret).Content!.Value);
        Assert.DoesNotContain("hunter2", SemanticTextDump.Format(shown));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void MaskedComboBox_LeavesItsTextOut(bool disabled, bool shownAgain)
    {
        const string secret = "hunter2-secret";
        var combo = new TComboBox(new TRect(4, 4, 40, 5), new List<string> { "first", secret }, editable: true);
        TInputLine? line = null;
        combo.ForEach<object?>((v, _) => line ??= v as TInputLine, null);
        line!.PasswordChar = '*';
        combo.Text = secret;
        if (shownAgain) line.PasswordChar = null;
        if (disabled) combo.SetState(Views.sfDisabled, true);
        _app.DeskTop!.Insert(combo);

        SemanticSnapshot snap = Capture(_app);
        Assert.DoesNotContain("hunter2", SemanticTextDump.Format(snap));
        Assert.Equal(-1, Node(_app, snap, combo).Content!.CurrentItem);
        SemanticNode input = Node(_app, snap, line);
        Assert.Null(input.Content!.Value);
        Assert.Equal(0, input.Content.Number);
        Assert.Equal(!shownAgain, (input.State & SemanticState.Masked) != 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpenListOfAMaskedComboBox_IsNotTold(bool shownAgain)
    {
        const string secret = "hunter2-secret";
        var items = Enumerable.Range(0, 30).Select(i => $"hunter{i}").Append(secret).ToList();
        var combo = new TComboBox(new TRect(4, 4, 40, 5), items, editable: true);
        TInputLine? line = null;
        combo.ForEach<object?>((v, _) => line ??= v as TInputLine, null);
        line!.PasswordChar = '*';
        combo.Text = secret;
        if (shownAgain) line.PasswordChar = null;
        _app.DeskTop!.Insert(combo);
        string dump = "";
        TEventQueue.ClaimUiThread();
        _app.Post(() =>
        {
            dump = SemanticTextDump.Format(Capture(_app));
            combo.CloseDropDown();
        });
        combo.OpenDropDown();   // runs until the posted work closes it

        Assert.Contains("TComboBoxList", dump);
        Assert.DoesNotContain("hunter", dump);
        Assert.DoesNotContain("current=30", dump);
        string[] rows = dump.Split('\n').Where(l => l.Contains("- ListRow")).ToArray();
        Assert.NotEmpty(rows);
        Assert.All(rows, row => Assert.DoesNotContain("Current", row));
        Assert.All(rows, row => Assert.DoesNotContain("Selected", row));
        Assert.All(rows, row => Assert.DoesNotContain(" i=", row));   // the list is scrolled to its last item
        Assert.DoesNotContain(dump.Split('\n'), l => l.Contains("ScrollBar (") && l.Contains("range="));
    }

    [Fact]
    public void LineThatWasMasked_DoesNotTellItsLength()
    {
        var line = new TInputLine(new TRect(4, 4, 40, 5), 40) { PasswordChar = '*' };
        _app.DeskTop!.Insert(line);
        line.SetData("hunter2-secret");
        line.SelectAll(true);
        line.PasswordChar = null;

        SemanticSnapshot snap = Capture(_app);
        string row = SemanticTextDump.Format(snap).Split('\n').Single(l => l.Contains("(TInputLine)"));

        Assert.DoesNotContain("caret=", row);
        Assert.DoesNotContain("sel=", row);
        Assert.True(Node(_app, snap, line).Content!.SelectionEnd > 0);   // the renderer still has it
    }

    // 8 ────────────────────────────────────────────────────────────────────

    [Fact]
    public void Capturing_changes_neither_screen_bytes_nor_event_outcomes()
    {
        (byte[] screenOff, ushort resultOff, string dataOff) = RunScript(capture: false);
        ResetQueue();
        _app.Redraw();
        (byte[] screenOn, ushort resultOn, string dataOn) = RunScript(capture: true);
        Assert.Equal(resultOff, resultOn);
        Assert.Equal(dataOff, dataOn);
        Assert.Equal(screenOff, screenOn);
    }

    private (byte[] Screen, ushort Result, string Data) RunScript(bool capture)
    {
        PocDialog poc = OpenDialog();
        SemanticFramePublisher? publisher = capture ? new SemanticFramePublisher(_app) : null;
        void Maybe() { if (capture) Capture(_app); }
        _app.Step(() => { Maybe(); Type("Ada"); });
        _app.Step(() => { Maybe(); Send(Key(Keys.kbTab), Key(Keys.kbTab), Typed(" "), Key(Keys.kbTab), Key(Keys.kbDown)); });
        _app.Step(() => { Maybe(); Send(Key(Keys.kbTab), Key(Keys.kbDown), Key(Keys.kbDown)); });
        _app.Step(() =>
        {
            Maybe();
            TPoint p = poc.Checks.MakeGlobal(new TPoint(1, 1));
            Send(Mouse(Events.evMouseDown, p), Mouse(Events.evMouseUp, p));
        });
        _app.Step(() => { Maybe(); Send(Key(Keys.kbEnter)); });
        ushort result;
        try { result = _app.DeskTop!.ExecView(poc.Dialog); }
        finally { publisher?.Dispose(); }
        Assert.False(_app.TimedOut);
        byte[] screen = ScreenBytes();
        string data = $"{poc.Name.Data}|{poc.Checks.value}|{poc.Radios.value}|{poc.List.focused}|{poc.Bar.value}";
        poc.Dialog.ShutDown();
        return (screen, result, data);
    }

    [Fact]
    public void Capture_leaves_view_state_buffers_and_registrations_untouched()
    {
        PocDialog poc = OpenDialog();
        int synchronizers = TSharpVision.Drivers.PixelGraphicsSynchronization.Count;
        TView[] views = Descendants(_app).Prepend(_app).ToArray();
        var before = views.Select(v => (v.state, v.options, v.origin, v.size, v.cursor, (v as TGroup)?.lockFlag, (v as TGroup)?.LiveBuffer)).ToArray();
        byte[] screen = ScreenBytes();
        for (int i = 0; i < 3; i++) Capture(_app);
        Assert.Equal(before, views.Select(v => (v.state, v.options, v.origin, v.size, v.cursor, (v as TGroup)?.lockFlag, (v as TGroup)?.LiveBuffer)).ToArray());
        Assert.Equal(screen, ScreenBytes());
        Assert.Equal(synchronizers, TSharpVision.Drivers.PixelGraphicsSynchronization.Count);
        using (new SemanticFramePublisher(_app))
            Assert.Equal(synchronizers + 1, TSharpVision.Drivers.PixelGraphicsSynchronization.Count);
        Assert.Equal(synchronizers, TSharpVision.Drivers.PixelGraphicsSynchronization.Count);
    }

    // 9 ── one source of hit geometry ──────────────────────────────────────

    [Fact]
    public void Cluster_list_scrollbar_frame_and_status_parts_agree_with_the_controls_hit_functions()
    {
        PocDialog poc = OpenDialog();
        poc.List.Select();
        poc.Checks.SetButtonState(2, false); // disable Italic
        SemanticSnapshot snap = Capture(_app);

        foreach (TCluster cluster in new TCluster[] { poc.Checks, poc.Radios })
        {
            SemanticNode node = Node(_app, snap, cluster);
            TPoint origin = cluster.MakeGlobal(new TPoint(0, 0));
            for (int y = 0; y < cluster.size.y; y++)
                for (int x = 0; x < cluster.size.x; x++)
                    Assert.Equal(cluster.ItemAt(new TPoint(x, y)), ItemIndexAt(snap, node, origin.x + x, origin.y + y));
        }
        SemanticPart italic = snap.PartsOf(Node(_app, snap, poc.Checks))[1];
        Assert.True((italic.State & SemanticState.Enabled) == 0);

        SemanticNode list = Node(_app, snap, poc.List);
        TPoint lo = poc.List.MakeGlobal(new TPoint(0, 0));
        for (int y = 0; y < poc.List.size.y; y++)
            for (int x = 0; x < poc.List.size.x; x++)
            {
                int item = poc.List.ItemAtLocal(new TPoint(x, y));
                int part = ItemIndexAt(snap, list, lo.x + x, lo.y + y);
                Assert.Equal(item < poc.List.range ? item : -1, part);
            }

        foreach (int value in new[] { 0, 3, 6 })
        {
            poc.Bar.SetValue(value);
            SemanticSnapshot s = Capture(_app);
            SemanticNode bar = Node(_app, s, poc.Bar);
            TPoint bo = poc.Bar.MakeGlobal(new TPoint(0, 0));
            TRect extent = poc.Bar.GetExtent();
            extent.Grow(1, 1);
            for (int y = 0; y < poc.Bar.size.y; y++)
            {
                int code = TScrollBar.PartCodeAt(new TPoint(0, y), extent, poc.Bar.GetPos(), poc.Bar.GetSize() - 1, vertical: true);
                SemanticPart part = PartAt(s, bar, bo.x, bo.y + y);
                Assert.Equal(code, part.Index);
                Assert.Equal(code == Views.sbIndicator, part.Role == SemanticRole.ScrollThumb);
            }
            // The thumb part is where the thumb glyph is drawn.
            SemanticPart thumb = s.PartsOf(bar).ToArray().Single(p => p.Role == SemanticRole.ScrollThumb);
            Assert.Equal('■', Cell(thumb.Bounds.X, thumb.Bounds.Y).Character);
        }

        SemanticNode frame = Node(_app, snap, poc.Dialog.frame!);
        TPoint fo = poc.Dialog.frame!.MakeGlobal(new TPoint(0, 0));
        TFrame f = poc.Dialog.frame;
        for (int y = 0; y < f.size.y; y++)
            for (int x = 0; x < f.size.x; x++)
            {
                TFrame.FrameZone zone = f.ZoneAt(new TPoint(x, y));
                SemanticRole expected = zone switch
                {
                    TFrame.FrameZone.Close => SemanticRole.CloseButton,
                    TFrame.FrameZone.Zoom when (poc.Dialog.flags & Views.wfZoom) != 0 => SemanticRole.ZoomButton,
                    TFrame.FrameZone.GrowCorner when (poc.Dialog.flags & Views.wfGrow) != 0 => SemanticRole.GrowHandle,
                    TFrame.FrameZone.Title or TFrame.FrameZone.Zoom => SemanticRole.TitleBar,
                    _ => SemanticRole.Unknown,
                };
                int index = PartIndexAt(snap, frame, fo.x + x, fo.y + y);
                Assert.Equal(expected, index < 0 ? SemanticRole.Unknown : snap.PartsOf(frame)[index].Role);
            }

        TStatusLine status = _app.StatusLine!;
        SemanticNode line = Node(_app, snap, status);
        TPoint so = status.MakeGlobal(new TPoint(0, 0));
        var items = new List<TStatusItem>();
        for (TStatusItem? t = status.Items; t != null; t = t.Next) if (t.Text != null) items.Add(t);
        for (int x = 0; x < status.size.x; x++)
        {
            TStatusItem? hit = status.StatusItemAtLocal(new TPoint(x, 0));
            int part = PartIndexAt(snap, line, so.x + x, so.y);
            if (hit == null) Assert.Equal(-1, part);
            else Assert.Equal(hit.Command, snap.PartsOf(line)[part].Command);
        }
    }

    [Fact]
    public void Clicks_on_button_face_parts_press_and_clicks_on_shadow_parts_do_not()
    {
        var window = new TWindow(new TRect(0, 0, 40, 12), null, Views.wnNoNumber);
        var button = new CountingButton(new TRect(4, 3, 14, 5));
        window.Insert(button);
        _app.DeskTop!.Insert(window);
        SemanticSnapshot snap = Capture(_app);
        SemanticNode node = Node(_app, snap, button);
        foreach (SemanticPart part in snap.PartsOf(node))
            for (int y = part.Bounds.Y; y < part.Bounds.Bottom; y++)
                for (int x = part.Bounds.X; x < part.Bounds.Right; x++)
                {
                    int presses = button.Presses;
                    Send(Mouse(Events.evMouseDown, new TPoint(x, y)), Mouse(Events.evMouseUp, new TPoint(x, y)));
                    Pump(_app);
                    Assert.True((button.Presses > presses) == (part.Role == SemanticRole.ButtonFace),
                        $"{part.Role} cell {x},{y}");
                }
    }

    private sealed class CountingButton(TRect r) : TButton(r, "~C~ount", Views.cmYes, ButtonConstants.bfNormal)
    {
        public int Presses;
        public override void Press() => Presses++;
    }

    [Fact]
    public void Clicking_the_close_part_of_a_frame_closes_the_window()
    {
        var window = new TWindow(new TRect(3, 2, 40, 14), "closable", Views.wnNoNumber);
        _app.DeskTop!.Insert(window);
        SemanticSnapshot snap = Capture(_app);
        SemanticNode frame = Node(_app, snap, window.frame!);
        SemanticPart close = snap.PartsOf(frame).ToArray().Single(p => p.Role == SemanticRole.CloseButton);
        var at = new TPoint(close.Bounds.X + 1, close.Bounds.Y);
        Send(Mouse(Events.evMouseDown, at), Mouse(Events.evMouseUp, at));
        Pump(_app);
        Assert.Null(window.owner);
    }

    [Fact]
    public void Menu_bar_items_and_an_open_menu_box_come_from_GetItemRect()
    {
        var bar = new TMenuBar(new TRect(0, 0, 80, 1), new TMenu(
            new TMenuItem("~F~ile", 0, new TMenu(
                new TMenuItem("~O~pen", Views.cmOK, Keys.kbF3, Views.hcNoContext, "F3",
                new TMenuItem("~S~ave", Views.cmYes, Keys.kbF2, Views.hcNoContext, "F2",
                TMenuItem.NewLine()))), Views.hcNoContext,
            new TMenuItem("~E~dit", Views.cmNo, Keys.kbNoKey))));
        _app.Insert(bar);
        var box = new TMenuBox(new TRect(0, 1, 20, 6), bar.Menu!.Items!.SubMenu, bar);
        _app.Insert(box);

        SemanticSnapshot snap = Capture(_app);
        _output.WriteLine(SemanticTextDump.Format(snap));
        SemanticNode barNode = Node(_app, snap, bar);
        Assert.Equal(SemanticRole.MenuBar, barNode.Role);
        SemanticPart[] barItems = snap.PartsOf(barNode).ToArray();
        Assert.Equal(new[] { "File", "Edit" }, barItems.Select(p => p.Text).ToArray());
        Assert.True((barItems[0].State & SemanticState.HasSubmenu) != 0);
        TRect fileRect = bar.GetItemRect(bar.Menu.Items);
        Assert.Equal(new CellRect(fileRect.a.x, 0, fileRect.b.x - fileRect.a.x, 1), barItems[0].Bounds);

        SemanticPart[] boxItems = snap.PartsOf(Node(_app, snap, box)).ToArray();
        Assert.Equal(new[] { SemanticRole.MenuItem, SemanticRole.MenuItem, SemanticRole.MenuSeparator }, boxItems.Select(p => p.Role).ToArray());
        Assert.Equal("F3", boxItems[0].Detail);
        Assert.Equal("Open", boxItems[0].Text);
        _app.Remove(box);
        _app.Remove(bar);
    }

    // Index of the last part containing the cell (later parts override earlier ones, as in the cell map), or -1.
    private static int PartIndexAt(SemanticSnapshot snap, in SemanticNode node, int x, int y)
    {
        ReadOnlySpan<SemanticPart> parts = snap.PartsOf(node);
        int found = -1;
        for (int i = 0; i < parts.Length; i++)
            if (parts[i].Bounds.Contains(x, y)) found = i;
        return found;
    }

    // Item index carried by the part at the cell, or -1.
    private static int ItemIndexAt(SemanticSnapshot snap, in SemanticNode node, int x, int y)
    {
        int i = PartIndexAt(snap, node, x, y);
        return i < 0 ? -1 : snap.PartsOf(node)[i].Index;
    }

    private static SemanticPart PartAt(SemanticSnapshot snap, in SemanticNode node, int x, int y)
    {
        foreach (SemanticPart p in snap.PartsOf(node)) if (p.Bounds.Contains(x, y)) return p;
        throw new Xunit.Sdk.XunitException($"no part at {x},{y}");
    }
}
