// TV20c-1: the opted-in semantic publisher describes exactly the frames core presents, once per changed frame, never
// for a repeated pass over an unchanged one; snapshots stay immutable while later ones are built; caches follow
// changed text and never keep views or secrets. NullDriver only; no timing assertions.
using System.Runtime.CompilerServices;
using System.Text;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Semantics;
using TSharpVision.Tests.Dialogs;
using TSharpVision.Tests.Infrastructure;
using Xunit;
using Xunit.Abstractions;
using static TSharpVision.Tests.Dialogs.ComboInput;
using static TSharpVision.Tests.Semantics.SemanticTestSupport;

namespace TSharpVision.Tests.Semantics;

[Collection("NonParallel")]
public sealed class SemanticFrameSyncTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly DriverScope _driver = new(80, 25);
    private readonly ComboApp _app;

    public SemanticFrameSyncTests(ITestOutputHelper output)
    {
        _output = output;
        ResetQueue();
        _app = new ComboApp();
    }

    public void Dispose()
    {
        TDisplay.driver = _driver.Driver;
        _app.ShutDown();
        ResetQueue();
        _driver.Dispose();
    }

    private void Present() => PixelGraphicsSynchronization.BeforePresent(_app);

    private sealed class Sample
    {
        public readonly TDialog Dialog = new(new TRect(4, 2, 60, 20), "Sync");
        public readonly TInputLine Name = new(new TRect(14, 2, 40, 3), 40) { Data = "Ada" };
        public readonly TCheckBoxes Checks = new(new TRect(3, 4, 22, 6), new TSItem("~B~old", new TSItem("~I~talic", null)));
        public readonly TListBox List;
        public readonly TButton Ok = new(new TRect(40, 13, 50, 15), "~O~K", Views.cmOK, ButtonConstants.bfDefault);

        public Sample()
        {
            Dialog.Insert(Name);
            Dialog.Insert(new TLabel(new TRect(2, 2, 13, 3), "~N~ame", Name));
            Dialog.Insert(Checks);
            var bar = new TScrollBar(new TRect(31, 7, 32, 12));
            Dialog.Insert(bar);
            List = new TListBox(new TRect(3, 7, 31, 12), 1, bar);
            var items = new TStringCollection();
            foreach (string s in new[] { "alpha", "beta", "gamma", "delta", "epsilon", "zeta", "eta" }) items.Insert(s);
            List.NewList(items);
            Dialog.Insert(List);
            Dialog.Insert(Ok);
            Dialog.SelectNext(false);
        }
    }

    private Sample Open()
    {
        var s = new Sample();
        _app.DeskTop!.Insert(s.Dialog);
        _app.Redraw();
        return s;
    }

    // Every observable value of a snapshot, rectangles and real ids included: equal strings mean equal snapshots.
    private static string Fingerprint(SemanticSnapshot s)
    {
        var sb = new StringBuilder();
        sb.Append(s.Columns).Append('x').Append(s.Rows).Append('\n');
        foreach (SemanticNode n in s.Nodes)
        {
            sb.Append($"{n.Id}|{n.Parent}|{n.Depth}|{n.Role}|{n.State}|{n.Treatment}|{n.Bounds}|{n.TypeName}|");
            if (n.Content is SemanticContent c)
                sb.Append($"{c.Text}|{c.HotkeyOffset}|{c.HotkeyLength}|{c.Value}|{c.Command}|{c.CaretColumn}|{c.SelectionStart}|" +
                          $"{c.SelectionEnd}|{c.RangeValue}|{c.RangeMin}|{c.RangeMax}|{c.PageStep}|{c.ItemCount}|{c.CurrentItem}|" +
                          $"{c.TopItem}|{c.Number}|{c.Link}");
            sb.Append("\n v:");
            foreach (CellRect r in s.VisibleOf(n)) sb.Append(r).Append(';');
            sb.Append(" s:");
            foreach (CellRect r in s.ShadowOf(n)) sb.Append(r).Append(';');
            sb.Append('\n');
            foreach (SemanticPart p in s.PartsOf(n))
            {
                sb.Append($"  {p.Role}|{p.State}|{p.Treatment}|{p.Bounds}|{p.Index}|{p.Text}|{p.HotkeyOffset}|{p.HotkeyLength}|" +
                          $"{p.Detail}|{p.Command}|{p.Value}|");
                foreach (CellRect r in s.VisibleOf(p)) sb.Append(r).Append(';');
                sb.Append('\n');
            }
        }
        return sb.ToString();
    }

    /// <summary>A driver that runs a callback at the present point (its <see cref="PumpMessages"/>).</summary>
    private sealed class PresentProbeDriver(IDriver inner) : IDriver
    {
        public Action? OnPresent;
        public int Presents { get; private set; }
        public void PumpMessages() { Presents++; OnPresent?.Invoke(); inner.PumpMessages(); }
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
        public bool ReadKeyEvent(out TEvent ev) => inner.ReadKeyEvent(out ev);
        public bool SupportsMouse => inner.SupportsMouse;
        public bool SupportsTrueColor => inner.SupportsTrueColor;
        public bool SupportsGraphics => inner.SupportsGraphics;
    }

    private sealed class RecordingConsumer : ISemanticSceneConsumer
    {
        public bool Wants = true;
        public readonly List<SemanticSnapshot> Scenes = new();
        public bool WantsScene => Wants;
        public void OnScene(SemanticSnapshot snapshot) => Scenes.Add(snapshot);
    }

    // 1 ── idle passes capture nothing; a redraw publishes exactly once ─────

    [Fact]
    public void Idle_pre_present_passes_do_not_recapture_and_each_redraw_publishes_exactly_once()
    {
        Sample s = Open();
        using var publisher = new SemanticFramePublisher(_app);
        SemanticSnapshotBuilder builder = Builder(_app);

        long generation = ScreenGeneration.Current;
        Present();
        Assert.Equal(1, publisher.Published);
        SemanticSnapshot first = publisher.Latest!;
        Assert.Equal(generation, first.FrameGeneration);
        Assert.Equal(generation, ScreenGeneration.Current); // capturing sends nothing to the driver
        Assert.True(SemanticFramePublisher.IsCurrent(first));

        // Repeated passes over the unchanged frame, both present points: nothing captured, nothing allocated.
        for (int i = 0; i < 50; i++) Present();
        PixelGraphicsSynchronization.BeforePresent();
        Assert.Equal(1, publisher.Published);
        Assert.Equal(51, publisher.Skipped);
        long built = builder.ScenesBuilt;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) Present();
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Assert.Equal(0, allocated);
        Assert.Equal(built, builder.ScenesBuilt);
        Assert.Same(first, publisher.Latest);

        // The real loop: idle GetEvent passes (both presents inside) publish nothing once settled.
        for (int i = 0; i < 3; i++) { TEvent ev = default; _app.GetEvent(ref ev); }
        long settled = publisher.Published;
        for (int i = 0; i < 10; i++) { TEvent ev = default; _app.GetEvent(ref ev); }
        Assert.Equal(settled, publisher.Published);

        // A real change: exactly one publication, then quiet again.
        s.List.FocusItem(2);
        Present();
        Present();
        Assert.Equal(settled + 1, publisher.Published);
        SemanticSnapshot changed = publisher.Latest!;
        Assert.False(changed.SharesSceneWith(first));
        Assert.Equal(2, Node(_app, changed, s.List).Content!.CurrentItem);
        Assert.True(SemanticFramePublisher.IsCurrent(changed));

        // A redraw that writes the same cells: one publication, but no new scene arrays (no churn).
        long reused = builder.ScenesReused;
        s.Ok.DrawView();
        Present();
        Assert.Equal(settled + 2, publisher.Published);
        Assert.True(publisher.Latest!.SharesSceneWith(changed));
        Assert.Equal(reused + 1, builder.ScenesReused);
        Assert.True(publisher.Latest.FrameGeneration > changed.FrameGeneration);

        // A scene-only change (future hover/theme) asks for one recapture without any cell write.
        long before = ScreenGeneration.Current;
        publisher.Invalidate();
        Present();
        Present();
        Assert.Equal(settled + 3, publisher.Published);
        Assert.Equal(before, ScreenGeneration.Current);
    }

    // 2 + 8 ── every present gets the scene of the frame it presents ───────

    [Fact]
    public void Each_present_in_nested_tracking_modal_and_popup_loops_has_the_scene_of_its_frame()
    {
        var d = new ComboDialog();
        var probe = new PresentProbeDriver(_driver.Driver);
        TDisplay.driver = probe;
        var consumer = new RecordingConsumer();
        using var publisher = new SemanticFramePublisher(_app, consumer);
        int presents = 0, mismatches = 0;
        bool sawPopup = false, sawPressed = false, sawLineFocused = false, sawReleased = false;
        var failures = new List<string>();

        probe.OnPresent = () =>
        {
            presents++;
            SemanticSnapshot? latest = publisher.Latest;
            if (latest == null || latest.FrameGeneration != ScreenGeneration.Current)
            {
                mismatches++;
                return;
            }
            if (!ReferenceEquals(consumer.Scenes[^1], latest)) failures.Add("consumer and publisher disagree");
            // The published scene equals the tree right now (a fresh capture of the same state).
            SemanticSnapshot fresh = SemanticCapture.Capture(_app);
            if (Fingerprint(fresh) != Fingerprint(latest)) failures.Add($"stale scene at present {presents}");
            if (d.Case.DropDown is TView popup && Builder(_app).Ids.TryGet(popup, out SemanticId pid) && latest.IndexOf(pid) >= 0)
                sawPopup = true;
            if (Builder(_app).Ids.TryGet(d.Ok, out SemanticId ok) && latest.IndexOf(ok) is int i && i >= 0)
            {
                if ((latest.Nodes[i].State & SemanticState.Pressed) != 0) sawPressed = true;
                else if (sawPressed) sawReleased = true;
            }
            if (Builder(_app).Ids.TryGet(d.Line, out SemanticId line) && latest.IndexOf(line) is int j && j >= 0
                && (latest.Nodes[j].State & SemanticState.Focused) != 0)
                sawLineFocused = true;
        };

        TPoint okFace = default;
        _app.Step(() => Send(AltDown));                  // open the Case popup (a nested modal loop)
        _app.Step(() =>
        {
            Assert.True(d.Case.IsDropDownOpen);
            Send(Key(Keys.kbEsc));                          // close it
        });
        _app.Step(() => Send(Key(Keys.kbTab), Key(Keys.kbTab), Key(Keys.kbTab), Key(Keys.kbTab))); // … to the input line
        _app.Step(() =>
        {
            okFace = d.Ok.MakeGlobal(new TPoint(2, 0)); // the dialog is on the desktop now
            Send(Mouse(Events.evMouseDown, okFace));
        });
        _app.Step(() =>
        {
            Assert.True(d.Ok.DrawnPressed);                 // inside TButton's tracking loop
            Send(Mouse(Events.evMouseUp, okFace));
        });

        ushort result = _app.DeskTop!.ExecView(d.Dialog);
        TDisplay.driver = _driver.Driver;
        Assert.False(_app.TimedOut);
        Assert.Equal(Views.cmOK, result);
        Assert.Empty(failures);
        Assert.Equal(0, mismatches);
        Assert.True(sawPopup, "no present showed the popup");
        Assert.True(sawLineFocused, "no present showed the input line focused");
        Assert.True(sawPressed, "no present showed the button pressed");
        Assert.True(presents > publisher.Published, "every present captured: the gate did nothing");
        Assert.Equal(publisher.Published, consumer.Scenes.Count);
        Assert.True(publisher.Skipped > 0);
        _output.WriteLine($"presents={presents} published={publisher.Published} skipped={publisher.Skipped} released={sawReleased}");
        d.Dialog.Dispose();
    }

    [Fact]
    public void A_consumer_that_wants_no_scene_costs_no_capture_and_gets_one_as_soon_as_it_wants_it()
    {
        Open();
        var consumer = new RecordingConsumer { Wants = false };
        using var publisher = new SemanticFramePublisher(_app, consumer);
        for (int i = 0; i < 5; i++) Present();
        Assert.Equal(0, publisher.Published);
        Assert.Empty(consumer.Scenes);

        consumer.Wants = true;
        Present();
        Present();
        Assert.Single(consumer.Scenes);
        Assert.True(SemanticFramePublisher.IsCurrent(consumer.Scenes[0]));

        // Off and on again without any change: the consumer may have dropped its scene, so it gets one again.
        consumer.Wants = false;
        Present();
        consumer.Wants = true;
        Present();
        Assert.Equal(2, consumer.Scenes.Count);
        Assert.True(consumer.Scenes[1].SharesSceneWith(consumer.Scenes[0]));
    }

    // 3 ── geometry changes publish correct snapshots; identical states do not churn ──

    [Fact]
    public void Resize_move_overlap_occlusion_and_shadow_changes_publish_correct_snapshots()
    {
        var probes = new List<ProbeView>();
        ProbeGroup Window(TRect r, char fill)
        {
            var g = new ProbeGroup(r, fill);
            g.state |= Views.sfShadow;
            probes.Add(g.Fill);
            return g;
        }
        ProbeGroup a = Window(new TRect(2, 2, 30, 12), 'Ж');
        ProbeGroup b = Window(new TRect(50, 4, 70, 14), 'Щ');
        _app.DeskTop!.Insert(a);
        _app.DeskTop.Insert(b);
        _app.Redraw();
        using var publisher = new SemanticFramePublisher(_app);

        SemanticSnapshot Next(string what)
        {
            long before = publisher.Published;
            Present();
            Assert.True(publisher.Published == before + 1, $"{what}: expected one publication");
            Present();
            Assert.True(publisher.Published == before + 1, $"{what}: an unchanged frame was captured again");
            SemanticSnapshot s = publisher.Latest!;
            Assert.True(AssertProbeParity(_app, s, probes) > 0, what);
            return s;
        }

        SemanticSnapshot s0 = Next("initial");
        b.MoveTo(20, 6);                                  // overlap a
        SemanticSnapshot s1 = Next("move into overlap");
        Assert.Equal(new CellRect(20, 7, 20, 10), Node(_app, s1, b).Bounds);
        Assert.True(Node(_app, s1, a.Fill).State.HasFlag(SemanticState.Obscured) == false);
        Assert.True(s1.VisibleArea(Node(_app, s1, a.Fill)) < s0.VisibleArea(Node(_app, s0, a.Fill)));

        a.MakeFirst();                                    // reorder: a on top
        SemanticSnapshot s2 = Next("reorder");
        Assert.True(s2.VisibleArea(Node(_app, s2, b.Fill)) < s1.VisibleArea(Node(_app, s1, b.Fill)));

        b.SetState(Views.sfShadow, false);                // shadow change
        _app.DeskTop.Redraw();
        SemanticSnapshot s3 = Next("shadow off");
        Assert.True(s3.ShadowOf(Node(_app, s3, b)).IsEmpty);

        var cover = Window(new TRect(0, 0, 80, 23), 'Ф');  // full occlusion of both
        _app.DeskTop.Insert(cover);
        SemanticSnapshot s4 = Next("occluded");
        Assert.True((Node(_app, s4, a.Fill).State & SemanticState.Obscured) != 0);
        _app.DeskTop.Remove(cover);
        probes.Remove(cover.Fill);
        cover.Dispose();
        SemanticSnapshot s5 = Next("uncovered");
        Assert.True((Node(_app, s5, a.Fill).State & SemanticState.Obscured) == 0);

        _driver.Driver.SimulateResize(100, 30);           // screen resize through the normal command path
        Pump(_app);
        SemanticSnapshot s6 = Next("resize");
        Assert.Equal(100, s6.Columns);
        Assert.Equal(30, s6.Rows);

        // A full redraw of the identical state: one publication, the same scene arrays.
        long reused = Builder(_app).ScenesReused;
        _app.Redraw();
        SemanticSnapshot s7 = Next("identical redraw");
        Assert.True(s7.SharesSceneWith(s6));
        Assert.Equal(reused + 1, Builder(_app).ScenesReused);
    }

    // 4 ── retained snapshots never change; concurrent readers ─────────────

    [Fact]
    public async Task Snapshots_retained_across_later_captures_never_change_and_read_the_same_on_other_threads()
    {
        Sample s = Open();
        using var publisher = new SemanticFramePublisher(_app);
        var kept = new List<(SemanticSnapshot Snap, string Print)>();
        using var stop = new CancellationTokenSource();
        var readerErrors = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var published = new System.Collections.Concurrent.ConcurrentQueue<(SemanticSnapshot, string)>();
        long reads = 0;

        // Readers only read immutable snapshots handed over through the queue; they never touch a view.
        Task[] readers = Enumerable.Range(0, 3).Select(_ => Task.Run(() =>
        {
            var mine = new List<(SemanticSnapshot, string)>();
            while (!stop.IsCancellationRequested || !published.IsEmpty)
            {
                while (published.TryDequeue(out var item)) { mine.Add(item); published.Enqueue(item); break; }
                foreach ((SemanticSnapshot snap, string print) in mine)
                {
                    if (Fingerprint(snap) != print) readerErrors.Enqueue($"snapshot {snap.Sequence} changed under a reader");
                    Interlocked.Increment(ref reads);
                }
                if (mine.Count > 40) break;
            }
        })).ToArray();

        try
        {
            // All view work stays on the test thread, before the first await.
            for (int i = 0; i < 40; i++)
            {
                switch (i % 4)
                {
                    case 0: s.List.FocusItem(i % 7); break;
                    case 1: s.Dialog.MoveTo(4 + i % 5, 2); break;
                    case 2: s.Name.Data = $"value {i}"; s.Name.DrawView(); break;
                    case 3: s.Ok.DrawView(); break; // identical cells: shared scene
                }
                Present();
                SemanticSnapshot latest = publisher.Latest!;
                string print = Fingerprint(latest);
                kept.Add((latest, print));
                published.Enqueue((latest, print));
                // Every retained snapshot is unchanged by the captures that came after it.
                foreach ((SemanticSnapshot snap, string p) in kept) Assert.Equal(p, Fingerprint(snap));
            }
        }
        finally
        {
            // Readers always get the stop signal, also when an assertion above failed, so none keeps spinning.
            stop.Cancel();
        }
        // Await every reader (a reader exception fails the test); the timeout turns a hung reader into a failure
        // instead of a hung test run.
        await Task.WhenAll(readers).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Empty(readerErrors);
        Assert.True(Interlocked.Read(ref reads) > 0);
        // Distinct scenes for real changes, shared ones only for identical redraws.
        Assert.True(kept.Select(k => k.Snap).Distinct().Count() == kept.Count);
    }

    // 5 ── text caches follow source changes; secrets never cached ─────────

    private sealed class MutableButton(TRect r, string title, ushort command) : TButton(r, title, command, ButtonConstants.bfNormal)
    {
        public void Retitle(string title) { Title = title; DrawView(); }
    }

    private sealed class MutableLabel(TRect r, string text, TView link) : TLabel(r, text, link)
    {
        public void Relabel(string text) { Text = text; DrawView(); }
    }

    [Fact]
    public void Text_and_hotkey_caches_follow_changed_labels_lists_status_items_and_never_hold_secrets()
    {
        var dialog = new TDialog(new TRect(2, 1, 70, 22), "Cache");
        var secret = new TInputLine(new TRect(14, 2, 40, 3), 40) { Data = "s3cr3t-~pw~-value" };
        secret.PasswordChar = '*';
        dialog.Insert(secret);
        var label = new MutableLabel(new TRect(2, 2, 13, 3), "~P~assword", secret);
        dialog.Insert(label);
        var button = new MutableButton(new TRect(40, 16, 52, 18), "~S~ave", Views.cmYes);
        dialog.Insert(button);
        var param = new TParamText(new TRect(2, 5, 40, 6), "", 0);
        param.SetText("Count: {0}", 1);
        dialog.Insert(param);
        var list = new TListBox(new TRect(2, 7, 30, 12), 1, null);
        var items = new TStringCollection();
        foreach (string t in new[] { "one", "two" }) items.Insert(t);
        list.NewList(items);
        dialog.Insert(list);
        _app.DeskTop!.Insert(dialog);
        _app.Redraw();
        using var publisher = new SemanticFramePublisher(_app);
        SemanticSnapshotBuilder builder = Builder(_app);

        SemanticSnapshot Next()
        {
            Present();
            return publisher.Latest!;
        }

        SemanticSnapshot s = Next();
        Assert.Equal("Password", Node(_app, s, label).Content!.Text);
        Assert.Equal("Save", Node(_app, s, button).Content!.Text);
        Assert.Equal("Count: 1", Node(_app, s, param).Content!.Text);

        label.Relabel("~K~ennwort");                       // localization switch
        button.Retitle("~U~ložit");
        param.SetText("Count: {0}", 2);
        param.DrawView();
        var fresh = new TStringCollection();
        foreach (string t in new[] { "eins", "zwei", "drei" }) fresh.Insert(t);
        list.NewList(fresh);
        _app.StatusLine!.Items = new TStatusItem("~F9~ Neu", Keys.kbF9, Views.cmNo, null);
        _app.StatusLine.DrawView();
        s = Next();
        SemanticNode l = Node(_app, s, label);
        Assert.Equal("Kennwort", l.Content!.Text);
        Assert.Equal((0, 1), (l.Content.HotkeyOffset, l.Content.HotkeyLength));
        Assert.Equal("Uložit", Node(_app, s, button).Content!.Text);
        Assert.Equal("Uložit", s.PartsOf(Node(_app, s, button))[0].Text);
        Assert.Equal("Count: 2", Node(_app, s, param).Content!.Text);
        Assert.Equal(new[] { "eins", "zwei", "drei" },
            s.PartsOf(Node(_app, s, list)).ToArray().Where(p => p.Role == SemanticRole.ListRow).Select(p => p.Text!).ToArray());
        Assert.Equal("F9 Neu", s.PartsOf(Node(_app, s, _app.StatusLine)).ToArray().Single().Text);

        // Back to the first label text: correct again (a cached value of a changed key is never reused for another key).
        label.Relabel("~P~assword");
        s = Next();
        Assert.Equal("Password", Node(_app, s, label).Content!.Text);

        // Bounded: strings that left the screen are gone after one more capture.
        dialog.Remove(button);
        button.Dispose();
        _app.Redraw();
        Next();
        _app.Redraw();
        Next();
        Assert.DoesNotContain(builder.Text.HeldStrings(), t => t.Contains("Uložit", StringComparison.Ordinal) || t.Contains("Save", StringComparison.Ordinal));
        Assert.DoesNotContain("~K~ennwort", builder.Text.HeldStrings());

        // The secret is in no snapshot, no text cache entry and no cached content.
        foreach (string held in builder.Text.HeldStrings()) Assert.DoesNotContain("s3cr3t", held);
        foreach (SemanticContent c in builder.CachedContent())
        {
            Assert.DoesNotContain("s3cr3t", c.Text ?? "");
            Assert.DoesNotContain("s3cr3t", c.Value ?? "");
        }
        Assert.DoesNotContain("s3cr3t", Fingerprint(s));
        Assert.Null(Node(_app, s, secret).Content!.Value);
    }

    // 6 ── programs are isolated; disposal unregisters and keeps nothing alive ──

    [Fact]
    public void Publishers_of_coexisting_programs_are_isolated_and_disposal_drops_registrations_and_views()
    {
        int baseline = PixelGraphicsSynchronization.SceneObserverCount;
        using var mine = new SemanticFramePublisher(_app);
        (WeakReference other, WeakReference otherWindow, SemanticFramePublisher otherPublisher) = RunOtherProgram(mine);
        Assert.True(otherPublisher.IsDisposed);
        Assert.Null(otherPublisher.Latest);
        Assert.Equal(baseline + 1, PixelGraphicsSynchronization.SceneObserverCount);
        for (int i = 0; i < 5 && (other.IsAlive || otherWindow.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.False(other.IsAlive, "a finished program is kept alive by its disposed publisher");
        Assert.False(otherWindow.IsAlive, "a window of a finished program is kept alive");
        GC.KeepAlive(otherPublisher);
        mine.Dispose();
        Assert.Equal(baseline, PixelGraphicsSynchronization.SceneObserverCount);

        // An undisposed publisher keeps no program alive either (weak reference), and stops working when it is gone.
        WeakReference leaked = LeakPublisher(out SemanticFramePublisher orphan);
        for (int i = 0; i < 5 && leaked.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.False(leaked.IsAlive);
        orphan.Dispose();
        Assert.Equal(baseline, PixelGraphicsSynchronization.SceneObserverCount);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private (WeakReference, WeakReference, SemanticFramePublisher) RunOtherProgram(SemanticFramePublisher mine)
    {
        Present();
        long minePublished = mine.Published;
        var second = new ComboApp();
        var window = new TWindow(new TRect(5, 5, 40, 15), "other", Views.wnNoNumber);
        second.DeskTop!.Insert(window);
        var publisher = new SemanticFramePublisher(second);
        PixelGraphicsSynchronization.BeforePresent(second);
        Assert.Equal(1, publisher.Published);
        Assert.Equal(minePublished, mine.Published);          // the other program's present is not ours
        Assert.True(Builder(second).Ids.TryGet(window, out _));
        Assert.False(Builder(_app).Ids.TryGet(window, out _)); // ids are per program
        Present();                                            // ours: the other publisher does nothing
        Assert.Equal(1, publisher.Published);
        second.ShutDown();
        publisher.Dispose();
        return (new WeakReference(second), new WeakReference(window), publisher);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LeakPublisher(out SemanticFramePublisher publisher)
    {
        var app = new ComboApp();
        publisher = new SemanticFramePublisher(app);
        PixelGraphicsSynchronization.BeforePresent(app);
        app.ShutDown();
        return new WeakReference(app);
    }

    // 7 ── classic output and parity unchanged by the gated publisher ──────

    [Fact]
    public void The_gated_publisher_changes_no_screen_byte_and_its_snapshots_keep_writer_parity()
    {
        var probes = new List<ProbeView>();
        var g = new ProbeGroup(new TRect(5, 3, 45, 15), 'Ю') { state = (ushort)(Views.sfVisible | Views.sfShadow) };
        probes.Add(g.Fill);
        var inner = new ProbeView(new TRect(3, 2, 20, 6), 'Я');
        g.Insert(inner);
        probes.Add(inner);
        _app.DeskTop!.Insert(g);
        _app.Redraw();
        byte[] without = ScreenBytes();
        long generation = ScreenGeneration.Current;

        using var publisher = new SemanticFramePublisher(_app);
        for (int i = 0; i < 5; i++) Present();
        Assert.Equal(without, ScreenBytes());
        Assert.Equal(generation, ScreenGeneration.Current);
        Assert.True(AssertProbeParity(_app, publisher.Latest!, probes) > 0);

        // A snapshot from the publisher equals a direct TV20b-style capture of the same tree.
        Assert.Equal(Fingerprint(SemanticCapture.Capture(_app)), Fingerprint(publisher.Latest!));
        Assert.Equal(SemanticTextDump.Format(SemanticCapture.Capture(_app)), SemanticTextDump.Format(publisher.Latest!));
    }
}
