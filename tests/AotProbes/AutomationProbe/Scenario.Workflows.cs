using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using static TSharpVision.Automation.AutomationActions;
using static TSharpVision.Automation.AutomationMatchStatus;

namespace AutomationProbe;

// Dialogs, providers of the application, extensions, the order of commands, waiting and the end of the program.
internal sealed partial class Scenario
{
    private async Task Dialogs()
    {
        log.Section("dialogs");
        await Do(Row("orders", "4712"), Select);
        await Do("main.edit", Invoke);
        log.Equal("the accepted command opened the dialog", "edit", await Modal());
        AutomationSnapshot ui = await Capture();
        log.Snapshot("with the dialog open", ui);
        await Refused("a button behind the dialog", AutomationStatus.Blocked, One(ui, Named("main.count"), "the button"), Invoke);
        AutomationNode former = One(ui, Named("edit.customer"), "the field");
        await Do("edit.customer", SetText, "Miller");
        await Do(Named("ok", "edit"), Invoke);
        log.Equal("a dialog above the closed one", "confirm", await Modal());
        await Do(Named("ok", "confirm"), Invoke);
        log.Equal("all dialogs are closed", "none", await Modal());
        string wanted = injection == Injection.Model ? "Nobody" : "Miller";
        log.Equal("the order was changed", wanted, await Read(() => app.Orders.Orders.Single(o => o.Id == "4712").Customer));
        log.Equal("the list shows it", "Miller", (await Node(Row("orders", "4712"))).Name);
        log.Equal("the forwarded command was handled too", "confirmed", await Read(() => string.Join(",", app.Log)));
        // Only the status: the message names the view's type as long as the garbage collector has not taken the closed view.
        log.Equal("a field of the closed dialog", AutomationStatus.Stale, (await Perform(former, SetText, "x")).Status);

        await Do("main.edit", Invoke);
        await Do("edit.customer", SetText, "Nobody");
        await Do(Named("ok", "edit"), Invoke);
        await Do(Named("cancel", "confirm"), Invoke);
        log.Equal("canceled in the second dialog", "none Miller", $"{await Modal()} {await Read(() => app.Orders.Current?.Customer)}");
        log.Equal("the application's record", "confirmed,left 4712", await Read(() => string.Join(",", app.Log)));

        log.Section("an action that runs its dialog itself");
        AutomationNode order = await Node(Row("orders", "4711"));
        using (var deadline = new CancellationTokenSource(Limit * 2))
        {
            Task<AutomationResult> open = automation.PerformVerifiedAsync(order, Invoke, cancellationToken: deadline.Token);
            await Settled();
            log.Equal("the dialog is open and the action is not over", "edit False", $"{await Modal()} {open.IsCompleted}");
            log.Equal("the dialog is that of the order", "Smith", (await Node("edit.customer")).Value);
            await Do(Named("cancel", "edit"), Invoke);
            AutomationResult result = await InTime(t => open.WaitAsync(t), "the end of the action");
            log.Equal("the action ends with its dialog", AutomationStatus.Success, result.Status);
        }
        log.Equal("no dialog is left", "none", await Modal());

        log.Section("a deleted order");
        AutomationNode gone = await Node(Row("orders", "4711"));
        await Do("main.delete", Invoke);
        log.Equal("the application asks", "confirm", await Modal());
        await Do(Named("ok", "confirm"), Invoke);
        ui = await Capture();
        log.Equal("the deleted one", NotFound, ui.Resolve(Row("orders", "4711")).Status);
        log.Equal("the next one took its place", "0", One(ui, Row("orders", "4712"), "the order").Id.Item);
        await Refused("the deleted one, as it was captured", AutomationStatus.Stale, gone, Select);
    }

    private async Task Histories()
    {
        log.Section("history");
        await Do("person.name", SetText, "Dvorak");
        await Do("person.name.history", Expand);
        log.Equal("the list is modal", "THistoryWindow", await Modal());
        AutomationSnapshot ui = await Capture();
        log.Snapshot("with the history open", ui);
        var earlier = new AutomationSelector { Role = AutomationRole.ListItem, Name = "Earlier", TypeName = "THistoryViewer" };
        AutomationResult taken = await Read(() =>
        {
            AutomationMatch match = automation.Capture().Resolve(earlier);
            return match.IsFound ? automation.Perform(match.Node.Id, Invoke) : new(AutomationStatus.NotFound, $"{match.Status}");
        });
        await Settled();
        log.Equal("an entry is taken", "Success none Earlier", $"{taken.Status} {await Modal()} {await Read(() => app.FullName.Data)}");
        await Do("person.name.history", Expand);
        await Do(new AutomationSelector { TypeName = "THistoryWindow" }, Collapse);
        log.Equal("closed without a choice", "none Earlier", $"{await Modal()} {await Read(() => app.FullName.Data)}");
    }

    private async Task CustomProviders()
    {
        log.Section("providers of the application");
        AutomationNode half = await Node(Row("gauge", "half"));
        await Do(Row("gauge", "half"), Invoke);
        log.Equal("the level", "50 50%", $"{await Read(() => app.Level.Level)} {(await Node("gauge")).Value}");
        await Do(Row("gauge.fine", "full"), Invoke);
        log.Equal("a derived view gets the provider of its base", "100 100%", $"{await Read(() => app.Fine.Level)} {(await Node("gauge.fine")).Value}");
        await Refused("what the provider does not know", AutomationStatus.Unsupported, await Node("gauge"), Expand);
        await Change(app.Level.ReverseMarks);
        await Do(Row("gauge", "low"), Invoke);
        log.Equal("a key after the marks changed places", 10, await Read(() => app.Level.Level));
        await Change(() => app.Level.SetState(Views.sfVisible, false));
        log.Equal("a hidden view is not listed", NotFound, (await Capture()).Resolve(Named("gauge")).Status);
        await Refused("nor used", AutomationStatus.Hidden, half, Invoke);
        await Change(() => app.Level.SetState(Views.sfVisible, true));
        log.Equal("the middle mark kept its place", AutomationStatus.Success, (await Perform(half, Invoke)).Status);

        await Throws<InvalidOperationException>("a second provider for the same type", () => { automation.Register<Gauge>(new GaugeProvider()); return Task.CompletedTask; });
        await Throws<ArgumentException>("a provider for what is not a view", () => { automation.Register(typeof(string), new GaugeProvider()); return Task.CompletedTask; });
        log.Check("the provider is replaced", automation.Unregister(typeof(Gauge)));
        automation.Register<Gauge>(new GaugeProvider(" percent"));
        log.Equal("the new one describes", "50 percent", (await Node("gauge")).Value);
        await Refused("a mark the former one described", AutomationStatus.Stale, half, Invoke);

        var trouble = new TroubleProvider { Automation = automation };
        automation.Register<Troublemaker>(trouble);
        log.Equal("a provider that says nothing", 0, (await Node("trouble")).Children.Count);
        if (injection == Injection.Provider) trouble.Trouble = Trouble.Throw;
        await Settled();
        await Capture();
        trouble.Trouble = Trouble.Throw;
        await Throws<NotSupportedException>("a provider that fails", Capture);
        trouble.Trouble = Trouble.CaptureAgain;
        await Throws<InvalidOperationException>("a provider that captures", Capture);
        trouble.Trouble = Trouble.SameKeys;
        AutomationSnapshot ui = await Capture();
        log.Equal("one key on two items", "Ambiguous Positional", $"{ui.Resolve(Row("trouble", "same")).Status} {One(ui, Item("trouble", "first"), "the item").ItemIdentity}");
        trouble.Trouble = Trouble.ListPart;
        ui = await Capture();
        // Another item could have the same name, so even the one that is there is not certain to be the only one.
        log.Equal("two of five items are listed", "Incomplete Incomplete", $"{ui.Resolve(Item("trouble", "first")).Status} {ui.Resolve(Item("trouble", "fourth")).Status}");
        log.Equal("it says how many there are", "5 2", $"{One(ui, Named("trouble"), "the view").ItemCount} {One(ui, Named("trouble"), "the view").Children.Count}");
        trouble.Trouble = Trouble.None;
        log.Equal("the program goes on", "none", await Modal());
    }

    private async Task Extensions()
    {
        log.Section("table");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new ItemSource(100_000, "a", gate.Task);
        await Change(() => app.Table.SetDataSource(source));
        await Settled();       // the event loop has nothing to do, and the rows are not there all the same
        AutomationSnapshot ui = await Capture();
        log.Snapshot("while the rows are read", await InTime(t => automation.CaptureAsync(app.Table, t), "a capture"));
        log.Equal("a row that is not read yet", Incomplete, ui.Resolve(Row("table", "a3")).Status);
        gate.SetResult();
        ui = await Until(app.Table.Changes, s => s.Resolve(Row("table", "a3")).IsFound, "reading the rows");
        await Settled();
        log.Snapshot("with its rows", await InTime(t => automation.CaptureAsync(app.Table, t), "a capture"));
        log.Equal("all rows are counted, those in sight are listed", "100000 True", $"{One(ui, Named("table"), "the table").ItemCount} {One(ui, Named("table"), "the table").Children.Count < 20}");
        AutomationNode third = One(ui, Row("table", "a3"), "the row");
        await Do(Row("table", "a3"), Select);
        log.Equal("the current row", 3L, await Read(() => app.Table.CurrentRow));
        await Do(new AutomationSelector { Role = AutomationRole.TableColumn, Name = "Title", Within = Named("table") }, Select);
        log.Equal("the current cell", "3 1", await Read(() => $"{app.Table.CurrentRow} {app.Table.CurrentColumn}"));
        await Refused("opening a row", AutomationStatus.Unsupported, third, Invoke);
        log.Equal("a row far away", Incomplete, (await Capture()).Resolve(Row("table", "a70000")).Status);
        await Change(() => app.Table.MoveTo(70_000, 0));      // the application brings it into sight
        ui = await Until(app.Table.Changes, s => s.Resolve(Row("table", "a70000")).IsFound, "reading the rows");
        await Do(Row("table", "a70000"), Select);
        log.Equal("it is the current one", 70_000L, await Read(() => app.Table.CurrentRow));
        log.Check("only a small part was read", source.RowsRead < 1000);
        await Change(() => app.Table.SetDataSource(new ItemSource(50, "b", Task.CompletedTask)));
        await Until(app.Table.Changes, s => s.Resolve(Row("table", "b3")).IsFound, "reading the rows");
        await Refused("a row of the former data", AutomationStatus.Stale, third, Select);

        log.Section("hex view");
        var bytes = new byte[4096];
        System.Text.Encoding.ASCII.GetBytes(secrets.Bytes).CopyTo(bytes, 0);
        gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await Change(() => app.Hex.SetDataSource(new ByteSource(bytes, gate.Task)));
        await Settled();
        log.Equal("while it reads", "Loading", (await Node(Item("hex", "State"))).Value);
        gate.SetResult();
        ui = await Until(app.Hex.Changes, s => s.Resolve(Item("hex", "State")) is { IsFound: true } m && m.Node.Value == "Ready", "reading the bytes");
        log.Equal("offset and length", "0 4096", $"{One(ui, Named("hex"), "the view").Value} {One(ui, Item("hex", "Length"), "the length").Value}");
        await Change(() => app.Hex.ScrollToOffset(0x200));
        ui = await Until(app.Hex.Changes, s => s.Resolve(Item("hex", "State")) is { IsFound: true } m && m.Node.Value == "Ready", "reading the bytes");
        log.Equal("after scrolling", "512", One(ui, Named("hex"), "the view").Value);
        await Change(() => app.Hex.ScrollToOffset(0));
        await Until(app.Hex.Changes, s => s.Resolve(Item("hex", "State")) is { IsFound: true } m && m.Node.Value == "Ready", "reading the bytes");
        ui = await Capture();
        log.Check("the protected bytes are in sight and in no snapshot", await Read(() => app.Hex.TopOffset == 0 && app.Hex.LastError == null) && !Tells(ui));
        log.Equal("all that the view tells", "length state", string.Join(' ', One(ui, Named("hex"), "the view").Children.Select(n => n.Id.Item)));
        await Do("gauge", Focus);
        log.Equal("the focus", "gauge", await Focused());
        await Do("hex", Focus);
        log.Equal("the focus after another window had it", "hex", await Focused());
        log.Snapshot("the hex view", await InTime(t => automation.CaptureAsync(app.Hex, t), "a capture"));
    }

    /// <summary>
    /// Command after command, each one looked up, performed and waited for. Four kinds are mixed; each has its own counter, so a lost
    /// command and one that went to the wrong target both show.
    /// </summary>
    private async Task Ordering()
    {
        log.Section("order of commands");
        const int Rounds = 600;
        var expected = new Dictionary<ushort, int>();
        await Change(app.Handled.Clear);
        (AutomationSelector Selector, ushort[] Commands)[] steps =
        [
            (Named("main.count"), [ProbeApp.Count]),
            (Named("main.forward"), [ProbeApp.Forward, ProbeApp.Forwarded]),
            (Named("main.other"), [ProbeApp.Other]),
            (new() { Role = AutomationRole.StatusItem, Name = "F5 Count" }, [ProbeApp.Count]),
            (new() { Role = AutomationRole.MenuItem, Name = "Forward it" }, [ProbeApp.Forward, ProbeApp.Forwarded]),
        ];
        int wrong = 0, refused = 0;
        for (int i = 0; i < Rounds; i++)
        {
            (AutomationSelector selector, ushort[] commands) = steps[i * 7 % steps.Length];
            AutomationResult result = await Perform(await Node(selector), Invoke);
            if (!result.Succeeded) { refused++; continue; }
            await Settled();
            foreach (ushort command in commands) expected[command] = expected.GetValueOrDefault(command) + 1;
            if (await Read(() => expected.Any(e => HandledOf(e.Key) != e.Value))) wrong++;
            log.Progress();
        }
        log.Equal($"{Rounds} rounds of look, find, act and wait: refused, wrong", "0 0", $"{refused} {wrong}");
        log.Equal("handled in all", string.Join(" ", expected.OrderBy(e => e.Key).Select(e => $"{e.Key}={e.Value}")),
            await Read(() => string.Join(" ", app.Handled.OrderBy(e => e.Key).Select(e => $"{e.Key}={e.Value}"))));

        // Without waiting: an action may be refused because the one before is not handled yet, but none that was accepted is lost.
        await Change(app.Handled.Clear);
        AutomationNode forward = await Node("main.forward");
        Task<AutomationResult>[] burst = Enumerable.Range(0, 200).Select(_ => Perform(forward, Invoke)).ToArray();
        int accepted = (await Task.WhenAll(burst)).Count(r => r.Succeeded);
        await Settled();
        log.Check("200 actions at once: every accepted one is handled, the forwarded command too",
            accepted > 0 && await Read(() => HandledOf(ProbeApp.Forward) == accepted && HandledOf(ProbeApp.Forwarded) == accepted));
        log.Check("each was accepted or refused", burst.All(b => b.Result.Status is AutomationStatus.Success or AutomationStatus.Refused));
    }

    private async Task WaitingAndCanceling()
    {
        log.Section("waiting and canceling");
        if (injection == Injection.Unsettled)
        {
            app.Busy = true;
            await Settled();
        }
        if (injection == Injection.Hang)
        {
            app.Post(static () => Thread.Sleep(Timeout.Infinite));
            await automation.WaitForSettledAsync();
        }
        AutomationNode count = await Node("main.count");
        int before = await Read(() => HandledOf(ProbeApp.Count));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Throws<OperationCanceledException>("a capture that is canceled before", () => automation.CaptureAsync(cancellationToken: canceled.Token));
        await Throws<OperationCanceledException>("an action that is canceled before", () => automation.PerformVerifiedAsync(count, Invoke, cancellationToken: canceled.Token));
        await Throws<OperationCanceledException>("a wait that is canceled before", () => automation.WaitForSettledAsync(canceled.Token));
        await Settled();
        log.Equal("the canceled action was not done", before, await Read(() => HandledOf(ProbeApp.Count)));

        // Canceled while it waits for its turn. The event loop is held only until the action stands in its queue.
        using (var queued = new ManualResetEventSlim())
        using (var later = new CancellationTokenSource())
        {
            Task held = app.InvokeAsync(() => { queued.Wait(Limit); later.Cancel(); });
            Task<AutomationResult> waiting = automation.PerformVerifiedAsync(count, Invoke, cancellationToken: later.Token);
            queued.Set();
            await held;
            await Throws<OperationCanceledException>("an action that is canceled while it waits", () => waiting);
            await Settled();
            log.Equal("it was not done either", before, await Read(() => HandledOf(ProbeApp.Count)));
        }

        // What has begun is not interrupted.
        using (var later = new CancellationTokenSource())
        {
            Task<AutomationResult> open = automation.PerformVerifiedAsync(await Node(Row("orders", "4712")), Invoke, cancellationToken: later.Token);
            await Settled();
            later.Cancel();
            await Settled();
            log.Equal("canceled after it opened its dialog: still open, not over", "edit False", $"{await Modal()} {open.IsCompleted}");
            await Do(Named("cancel", "edit"), Invoke);
            log.Equal("it ends with its dialog all the same", AutomationStatus.Success, (await InTime(t => open.WaitAsync(t), "the end of the action")).Status);
        }

        // A program that never runs out of work.
        app.Busy = true;
        await Settling();
        app.Busy = false;
        await Settled();
        log.Check("it settles when the work has ended", true);

        async Task Settling()
        {
            await app.InvokeAsync(static () => { });
            using var short_ = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
            await Throws<OperationCanceledException>("a program that is always busy does not settle", () => automation.WaitForSettledAsync(short_.Token));
            log.Equal("but it answers", "none", await Modal());
        }
    }

    private async Task<string?> Focused()
    {
        AutomationSnapshot ui = await Capture();
        return ui.Focused is { } node ? ui.Find(node.Id.Owner)?.AssignedName : null;
    }

    private async Task Termination()
    {
        log.Section("end");
        if (injection == Injection.Leak) log.Write("  ", "the password is " + secrets.Password);
        AutomationNode count = await Node("main.count");
        await Do("main.edit", Invoke);
        log.Equal("a dialog is open", "edit", await Modal());
        AutomationNode leave = await Node(new AutomationSelector { Role = AutomationRole.StatusItem, Name = "Alt-X Exit" });
        AutomationNode inside = await Node("edit.customer");
        AutomationResult exit = default;
        using var queued = new ManualResetEventSlim();
        Task last = app.InvokeAsync(() => { queued.Wait(Limit); exit = automation.PerformVerified(leave, Invoke); });
        Task<AutomationResult> pending = automation.PerformVerifiedAsync(inside, SetText, "too late");
        queued.Set();
        await last;
        log.Equal("the status line is reached from the dialog", AutomationStatus.Success, exit.Status);
        await Throws<OperationCanceledException>("an action that waited when the program ended", () => pending);
        await Throws<OperationCanceledException>("the wait ends with the program", () => automation.WaitForSettledAsync());
        await ended.WaitAsync(Limit);
        await Throws<OperationCanceledException>("a capture after the end", () => automation.CaptureAsync());
        await Throws<OperationCanceledException>("an action after the end", () => automation.PerformVerifiedAsync(count, Invoke));
        await Throws<OperationCanceledException>("a wait after the end", () => automation.WaitForSettledAsync());
    }
}
