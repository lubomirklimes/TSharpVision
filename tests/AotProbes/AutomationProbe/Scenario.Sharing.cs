using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.HexView;
using TSharpVision.TableView;
using static TSharpVision.Automation.AutomationActions;

namespace AutomationProbe;

// A second client in the same program, as a tool is one: what the application shares with it, and what each keeps for itself.
internal sealed partial class Scenario
{
    private async Task Sharing()
    {
        log.Section("sharing providers");
        var tool = new TAutomation(app);         // before anything is shared
        log.Equal("what the application registered for itself is not told", "Unknown Unknown Unknown", await Roles());

        await Change(() =>
        {
            app.RegisterSharedAutomationProvider<Gauge>(new GaugeProvider(" shared"));
            app.RegisterSharedAutomationProvider<TTableView>(new TableViewAutomationProvider(row => row.Tag as string));
            app.RegisterSharedAutomationProvider<THexView>(new HexViewAutomationProvider());
        });
        log.Equal("what it shares is", "Custom Table Custom", await Roles());
        log.Equal("an instance prefers its own provider", "50 percent, 50 shared", $"{(await Node("gauge")).Value}, {(await Theirs(Named("gauge"))).Value}");
        await Act("a mark of a custom control", Row("gauge", "low"), Invoke, AutomationStatus.Success);
        await Act("a mark of a derived control", Row("gauge.fine", "half"), Invoke, AutomationStatus.Success);
        log.Equal("both levels", "10 50", await Read(() => $"{app.Level.Level} {app.Fine.Level}"));
        await Throws<InvalidOperationException>("a type is shared once", () => { app.RegisterSharedAutomationProvider<Gauge>(new GaugeProvider()); return Task.CompletedTask; });
        await Throws<ArgumentException>("only providers for views are shared", () => { app.RegisterSharedAutomationProvider(typeof(string), new GaugeProvider()); return Task.CompletedTask; });

        log.Section("sharing: independent instances");
        AutomationNode mine = await Node(Row("gauge", "half")), theirs = await Theirs(Row("gauge", "half"));
        log.Check("each numbers the views itself", mine.Id.View != theirs.Id.View && mine.Id.Item == theirs.Id.Item);
        await Unchanged("a node of the other instance", AutomationStatus.Stale, () => tool.PerformVerified(mine, Invoke));
        await Unchanged("an identity of the other instance", AutomationStatus.NotFound, () => tool.Perform(mine.Id, Invoke));
        tool.MaxItemsPerCollection = 1;
        log.Equal("each has its own limits", "1 3", $"{(await Theirs(Named("gauge"))).Children.Count} {(await Node("gauge")).Children.Count}");
        tool.MaxItemsPerCollection = automation.MaxItemsPerCollection;

        log.Section("sharing: table");
        await Act("a row by its key", Row("table", "b3"), Select, AutomationStatus.Success);
        log.Equal("the current row", 3L, await Read(() => app.Table.CurrentRow));
        AutomationNode row = await Theirs(Row("table", "b3"));
        log.Equal("what is known of it", "b3 Exact", $"{row.DataKey} {row.ItemIdentity}");
        log.Snapshot("of the table, taken by the tool", await InTime(t => tool.CaptureAsync(app.Table, t), "a capture"));
        await Change(() => app.Table.SetDataSource(new ItemSource(5, "c", Task.CompletedTask)));
        await Until(app.Table.Changes, s => s.Resolve(Row("table", "c3")).IsFound, "reading the rows");
        await Unchanged("a row that could be verified and is gone", AutomationStatus.Stale, () => tool.PerformVerified(row, Select));
        await Act("although the row of the new data at its place can be selected", Row("table", "c3"), Select, AutomationStatus.Success);
        log.Equal("the current row", 3L, await Read(() => app.Table.CurrentRow));
        await Change(() =>
        {
            app.UnregisterSharedAutomationProvider(typeof(TTableView));
            app.RegisterSharedAutomationProvider<TTableView>(new TableViewAutomationProvider());
        });
        AutomationNode unkeyed = await Theirs(new() { Role = AutomationRole.TableRow, Name = "Row 3", Within = Named("table") });
        log.Equal("what is known of a row without a key", AutomationItemIdentity.Checked, unkeyed.ItemIdentity);
        await Unchanged("a row that never could be verified", AutomationStatus.Unsupported, () => tool.PerformVerified(unkeyed, Select));
        log.Equal("by its place, as was asked for", AutomationStatus.Success, await Read(() => tool.Perform(unkeyed.Id, Select).Status));
        log.Equal("the row", 2L, await Read(() => app.Table.CurrentRow));
        AutomationNode table = await Theirs(Named("table"));
        log.Equal("the table itself is a view and can be verified", "None Success", $"{table.ItemIdentity} {await Read(() => tool.PerformVerified(table, Focus).Status)}");

        log.Section("sharing: hex view");
        AutomationSnapshot ui = await Look();
        log.Equal("offset and items", "0 length state", $"{One(ui, Named("hex"), "the view").Value} {string.Join(' ', One(ui, Named("hex"), "the view").Children.Select(n => n.Id.Item))}");
        log.Check("the protected bytes are in sight and not told", await Read(() => app.Hex.TopOffset == 0 && app.Hex.LastError == null) && !Tells(ui));
        await Unchanged("its items have no actions", AutomationStatus.Unsupported, () => tool.PerformVerified(One(ui, Item("hex", "State"), "the state"), Focus));

        log.Section("sharing: replacing and taking back");
        tool.Register<Gauge>(new GaugeProvider(" of the tool"));
        log.Equal("the tool's own comes first, for the tool", "10 of the tool, 10 percent", $"{(await Theirs(Named("gauge"))).Value}, {(await Node("gauge")).Value}");
        await Unchanged("what the shared one described", AutomationStatus.Stale, () => tool.PerformVerified(theirs, Invoke));
        tool.Unregister(typeof(Gauge));
        tool.Register<TView>(new TroubleProvider());
        log.Equal("the more derived type decides before that", "10 shared", (await Theirs(Named("gauge"))).Value);
        tool.Unregister(typeof(TView));
        theirs = await Theirs(Row("gauge", "half"));
        await Change(() => app.UnregisterSharedAutomationProvider(typeof(Gauge)));
        log.Equal("taken back", "Unknown, 10 percent", $"{(await Theirs(Named("gauge"))).Role}, {(await Node("gauge")).Value}");
        await Unchanged("a mark nobody describes now", AutomationStatus.Stale, () => tool.PerformVerified(theirs, Invoke));
        log.Check("there is nothing more to take back", !app.UnregisterSharedAutomationProvider(typeof(Gauge)));

        log.Section("sharing: failures and masked text");
        await Change(() => app.RegisterSharedAutomationProvider<Troublemaker>(new TroubleProvider { Trouble = Trouble.Throw }));
        await Throws<NotSupportedException>("a shared provider that fails, for the tool", Look);
        log.Check("the application has its own", (await Capture()).Resolve(Named("trouble")).IsFound);
        await Change(() => app.UnregisterSharedAutomationProvider(typeof(Troublemaker)));
        var careless = new CarelessProvider();
        await Change(() => app.RegisterSharedAutomationProvider<TInputLine>(careless));
        ui = await Look();
        AutomationNode password = One(ui, Named("password"), "the field");
        log.Check("a shared provider that tells the masked text in every way", !Tells(ui) && SaysNothing(password));
        AutomationResult answer = await Read(() => tool.PerformVerified(password, SetText, "x"));
        log.Check("and in its answer", answer.Status == AutomationStatus.Refused && !Tells(answer), answer.Message);
        careless.Throws = true;
        await Quiet("and in its exception", () => tool.CaptureAsync(app.Password));
        await Change(() => app.UnregisterSharedAutomationProvider(typeof(TInputLine)));
        log.Equal("the program goes on", "none", await Modal());

        Task<AutomationSnapshot> Look() => InTime(t => tool.CaptureAsync(cancellationToken: t), "a capture");

        async Task<AutomationNode> Theirs(AutomationSelector selector) => One(await Look(), selector, Text(selector));

        async Task<string> Roles()
        {
            AutomationSnapshot now = await Look();
            return string.Join(' ', new[] { "gauge", "table", "hex" }.Select(n => One(now, Named(n), n).Role));
        }

        async Task Act(string what, AutomationSelector selector, AutomationActions action, AutomationStatus status)
        {
            AutomationNode node = await Theirs(selector);
            AutomationResult result = await InTime(t => tool.PerformVerifiedAsync(node, action, cancellationToken: t), $"{action}");
            log.Check(what, result.Status == status, Text(result));
            await Settled();
        }

        async Task Unchanged(string what, AutomationStatus status, Func<AutomationResult> act)
        {
            string before = await Read(app.State);
            AutomationResult result = await Read(act);
            await Settled();
            bool same = await Read(app.State) == before;
            // Without the message: that of an unknown identity holds a number of the run.
            log.Check(what, result.Status == status && same, same ? $"{result.Status}" : $"{result.Status}, but the application changed");
        }
    }
}
