using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using static TSharpVision.Automation.AutomationActions;
using static TSharpVision.Automation.AutomationMatchStatus;

namespace AutomationProbe;

// Finding things, and one verified action after another on every kind of control.
internal sealed partial class Scenario
{
    private int HandledOf(ushort command) => app.Handled.GetValueOrDefault(command);

    private async Task Startup()
    {
        log.Section("startup");
        AutomationSnapshot ui = await Capture();
        log.Snapshot("at the start", ui);
        log.Equal("the root is the application", AutomationRole.Application, ui.Root.Role);
        log.Equal("no dialog is open", "none", await Modal());
        string[] windows = ["main", "person", "custom", "data", "vault"];
        log.Check("every window has the name the application gave it", windows.All(w => ui.Resolve(Named(w)).IsFound));
        log.Equal("the first list has the focus", "orders", ui.Focused?.Id.Item == null ? ui.Focused?.AssignedName : ui.Find(ui.Focused.Id.Owner)?.AssignedName);
        log.Equal("the name can be read back", "orders", await Read(() => app.Orders.GetAutomationName()));
        log.Check("no limit cut the snapshot", !ui.IsTruncated);

        log.Section("threads");
        AutomationNode count = One(ui, Named("main.count"), "the button");
        await Throws<InvalidOperationException>("Capture from this thread is refused", () => { automation.Capture(); return Task.CompletedTask; });
        await Throws<InvalidOperationException>("Perform from this thread is refused", () => { automation.Perform(count.Id, Invoke); return Task.CompletedTask; });
        await Throws<InvalidOperationException>("PerformVerified from this thread is refused", () => { automation.PerformVerified(count, Invoke); return Task.CompletedTask; });
        log.Equal("nothing was done", 0, await Read(() => HandledOf(ProbeApp.Count)));
        log.Equal("on the UI thread they work", AutomationStatus.Success, await Read(() => automation.PerformVerified(automation.Capture().Resolve(Named("orders")).Node ?? count, Focus).Status));
        AutomationSnapshot[] many = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(Capture)));
        log.Check("eight threads capture at the same time", many.All(s => s.Count == many[0].Count));
        await Settled();
    }

    private async Task Selectors()
    {
        log.Section("selectors");
        AutomationSnapshot ui = await Capture();
        Match("assigned name", Named("main.edit"), Found);
        Match("name in a scope", Named("person.name", "person"), Found);
        Match("name in another scope", Named("person.name", "main"), NotFound);
        Match("scope that does not exist", Named("person.name", "nowhere"), NotFound);
        Match("role and displayed name", new() { Role = AutomationRole.Button, Name = "Edit" }, Found);
        Match("name of a labeled field", new() { Role = AutomationRole.InputLine, Name = "Name" }, Found);
        Match("type name of a custom view", new() { TypeName = nameof(FineGauge), Role = AutomationRole.Custom }, Found);
        Match("one name on two views", Named("twin"), Ambiguous);
        Match("the second of them", new() { AssignedName = "twin", Ordinal = 1 }, Found);
        Match("a third of them", new() { AssignedName = "twin", Ordinal = 2 }, NotFound);
        Match("one text on two orders", Item("orders", "Smith"), Ambiguous);
        Match("data key", Row("orders", "4712"), Found);
        Match("data key of no order", Row("orders", "9999"), NotFound);
        Match("data key looked for in the window around the list", Row("main", "4712"), NotFound);
        Match("nothing of the kind anywhere", Named("missing"), NotFound);
        Match("a text that a collapsed branch may hold", Item("tree", "leaf"), Incomplete);
        await Throws<ArgumentException>("a data key without a scope", () => { ui.Resolve(new() { DataKey = "4712" }); return Task.CompletedTask; });

        // Fewer nodes than there are: the selector does not take what is missing for absent.
        AutomationSnapshot part = await Read(() =>
        {
            int all = automation.MaxItemsPerCollection;
            automation.MaxItemsPerCollection = 1;
            try { return automation.Capture(app.Plain); }
            finally { automation.MaxItemsPerCollection = all; }
        });
        log.Snapshot("of a list, limited to one item", part);
        log.Equal("an item beyond the limit", Incomplete, part.Resolve(new() { Name = "gamma", Role = AutomationRole.ListItem }).Status);
        log.Equal("a dialog is not an item, but is not there", NotFound, part.Resolve(new() { AssignedName = "missing" }).Status);
        log.Equal("in the whole list", Found, (await InTime(t => automation.CaptureAsync(app.Plain, t), "a capture")).Resolve(new() { Name = "gamma", Role = AutomationRole.ListItem }).Status);

        void Match(string what, AutomationSelector selector, AutomationMatchStatus status) => log.Equal(what, status, ui.Resolve(selector).Status);
    }

    private async Task Buttons()
    {
        log.Section("buttons");
        await Do("main.count", Invoke);
        log.Equal("the command was handled once", 1, await Read(() => HandledOf(ProbeApp.Count)));
        AutomationNode never = await Node("main.never");
        log.Check("the disabled button says so", !never.Has(AutomationStates.Enabled));
        await Refused("a disabled button", AutomationStatus.Disabled, never, Invoke);
        await Refused("what a button cannot do", AutomationStatus.Unsupported, await Node("main.count"), SetText, "x");
        await Refused("two actions at once", AutomationStatus.InvalidArgument, await Node("main.count"), Invoke | Focus);

        // The application gives the button another meaning after it was looked at.
        AutomationNode count = await Node("main.count");
        await Change(() => app.CountButton.SwitchTo(ProbeApp.Other));
        await Refused("a button with another command", AutomationStatus.Stale, count, Invoke);
        await Change(() => app.CountButton.SwitchTo(ProbeApp.Count));
        log.Equal("neither command was handled", "1 0", await Read(() => $"{HandledOf(ProbeApp.Count)} {HandledOf(ProbeApp.Other)}"));

        // A command is accepted first and handled later.
        AutomationResult accepted = default;
        int before = -1;
        await Change(() =>
        {
            accepted = automation.PerformVerified(count, Invoke);
            before = HandledOf(ProbeApp.Count);
        });
        await Settled();
        log.Equal("accepted, not yet handled, then handled", "Success 1 2", $"{accepted.Status} {before} {await Read(() => HandledOf(ProbeApp.Count))}");
        AutomationResult second = default;
        await Change(() =>
        {
            accepted = automation.PerformVerified(count, Invoke);
            second = automation.PerformVerified(count, Invoke);
        });
        await Settled();
        log.Equal("a second command before the first is handled", "Success Refused 3", $"{accepted.Status} {second.Status} {await Read(() => HandledOf(ProbeApp.Count))}");
    }

    private async Task Fields()
    {
        log.Section("fields");
        await Do("person.name", SetText, "Novak");
        log.Equal("the line holds the text", "Novak", await Read(() => app.FullName.Data));
        log.Equal("the snapshot tells it", "Novak", (await Node("person.name")).Value);
        await Refused("a text that is too long", AutomationStatus.InvalidArgument, await Node("person.name"), SetText, "a name of far too many characters");
        await Refused("a text with a line break", AutomationStatus.InvalidArgument, await Node("person.name"), SetText, "a\nb");
        await Refused("no text", AutomationStatus.InvalidArgument, await Node("person.name"), SetText);
        await Refused("what the validator rejects", AutomationStatus.Refused, await Node("person.age"), SetText, "xy");
        await Do("person.age", SetText, "42");
        log.Equal("both lines", "Novak 42", await Read(() => $"{app.FullName.Data} {app.Age.Data}"));

        // Boxes have no key of the application: they are known by place and text, which no verified action supports.
        AutomationNode gift = await Node(Item("options", "Gift"));
        log.Equal("what is known of a check box", AutomationItemIdentity.Checked, gift.ItemIdentity);
        await Refused("a check box without a key, verified", AutomationStatus.Unsupported, gift, Toggle);
        await Positional("options", "Gift", Toggle, AutomationStatus.Success);
        await Positional("options", "Insured", Toggle, AutomationStatus.Disabled);
        await Positional("size", "Large", Select, AutomationStatus.Success);
        await Positional("size", "Large", Toggle, AutomationStatus.Unsupported);
        log.Equal("the values of both groups", "2 2", await Read(() => $"{app.Options.value} {app.Size.value}"));
        log.Check("the snapshot shows both", (await Node(Item("options", "Gift"))).Has(AutomationStates.Checked) && (await Node(Item("size", "Large"))).Has(AutomationStates.Checked));

        AutomationNode green = await Node(Item("color", "Green"));
        await Do(Item("color", "Green"), Select);
        log.Equal("the choice", "Green", await Read(() => app.Color.SelectedItem));
        await Refused("a text for a list of fixed choices", AutomationStatus.Unsupported, await Node("color"), SetText, "Pink");
        await Do("city", SetText, "Ostrava");
        log.Equal("the typed city", "Ostrava -1", await Read(() => $"{app.City.Text} {app.City.SelectedIndex}"));
        await Change(() => app.Color.SetItems(["Cyan", "Magenta", "Yellow"]));
        await Refused("a choice of the former list", AutomationStatus.Stale, green, Select);

        await Do("color", Expand);
        log.Equal("the dropdown is modal", "TComboBoxDropDown", await Modal());
        log.Snapshot("with the dropdown open", await Capture());
        await Refused("a button behind the dropdown", AutomationStatus.Blocked, await Node("main.count"), Invoke);
        await Do(new AutomationSelector { TypeName = "TComboBoxDropDown" }, Collapse);
        log.Equal("it is closed and nothing was chosen", "none -1", $"{await Modal()} {await Read(() => app.Color.SelectedIndex)}");
    }

    /// <summary>
    /// For what has no exact identity: the consumer looks, compares the text itself, and acts on the place at once, on the UI thread,
    /// so that nothing can come in between.
    /// </summary>
    private async Task Positional(string owner, string name, AutomationActions action, AutomationStatus status)
    {
        AutomationResult result = await Read(() =>
        {
            AutomationMatch match = automation.Capture().Resolve(Item(owner, name));
            return match.IsFound ? automation.Perform(match.Node.Id, action) : new(AutomationStatus.NotFound, $"{match.Status}");
        });
        log.Check($"{action} {name} in {owner} by its place", result.Status == status, Text(result));
        await Settled();
    }

    private async Task Lists()
    {
        log.Section("lists");
        await Do(Row("orders", "4713"), Select);
        log.Equal("the order", "4713", await Read(() => app.Orders.Current?.Id));
        AutomationNode delete = await Node("main.delete");
        log.Check("what the application disables when it is idle is seen", !delete.Has(AutomationStates.Enabled));
        await Refused("and refused", AutomationStatus.Disabled, delete, Invoke);

        AutomationNode first = await Node(Row("orders", "4711"));
        await Change(() => { app.Orders.Orders.Reverse(); app.Orders.Changed(); });
        await Refused("an order that moved", AutomationStatus.Stale, first, Select);
        await Do(Row("orders", "4711"), Select);
        log.Equal("the key finds it at its new place", "4711 2", await Read(() => $"{app.Orders.Current?.Id} {app.Orders.focused}"));
        AutomationNode last = await Node(Row("orders", "4711"));
        await Change(() => { app.Orders.Orders.Reverse(); app.Orders.Changed(); });
        await Refused("the place holds another order now", AutomationStatus.Stale, last, Select);
        log.Equal("the lookup after the change", Found, (await Capture()).Resolve(Row("orders", "4711")).Status);

        AutomationNode beta = await Node(Item("plain", "beta"));
        log.Equal("what is known of a row without a key", AutomationItemIdentity.Checked, beta.ItemIdentity);
        await Refused("a row without a key, verified", AutomationStatus.Unsupported, beta, Select);
        await Positional("plain", "beta", Select, AutomationStatus.Success);
        log.Equal("the row", 1, await Read(() => app.Plain.focused));

        log.Section("tree");
        // A closed branch may hold a second node of that name, so the text alone does not name one. The first in order is certain.
        var branch = new AutomationSelector { Name = "branch", Within = Named("tree"), Ordinal = 0 };
        log.Equal("a node by its text while a branch is closed", Incomplete, (await Capture()).Resolve(Item("tree", "branch")).Status);
        await Do(branch, Expand);
        log.Check("the branch is open", await Read(() => app.Tree.root!.childList!.expanded));
        AutomationNode twig = await Node(Item("tree", "twig"));
        await Do(Item("tree", "twig"), Select);
        log.Equal("the focused node", "twig", (await Node("tree")).Value);
        await Refused("what a leaf cannot do", AutomationStatus.Unsupported, twig, Expand);
        await Do(branch, Collapse);
        await Refused("a node in a closed branch", AutomationStatus.Stale, twig, Select);
    }

    private async Task MenusAndHelp()
    {
        log.Section("menu and status line");
        int count = await Read(() => HandledOf(ProbeApp.Count));
        await Do(new AutomationSelector { Role = AutomationRole.MenuItem, Name = "Count" }, Invoke);
        await Do(new AutomationSelector { Role = AutomationRole.StatusItem, Name = "F5 Count" }, Invoke);
        log.Equal("both commands were handled", count + 2, await Read(() => HandledOf(ProbeApp.Count)));
        await Do(new AutomationSelector { Role = AutomationRole.MenuItem, Name = "Forward it" }, Invoke);
        log.Equal("the command and the one it forwards", "1 1", await Read(() => $"{HandledOf(ProbeApp.Forward)} {HandledOf(ProbeApp.Forwarded)}"));
        await Refused("a menu item of a disabled command", AutomationStatus.Disabled, await Node(new AutomationSelector { Role = AutomationRole.MenuItem, Name = "Never" }), Invoke);
        await Refused("an item in a disabled submenu", AutomationStatus.Disabled, await Node(new AutomationSelector { Role = AutomationRole.MenuItem, Name = "Inside" }), Invoke);
        await Refused("a submenu", AutomationStatus.Unsupported, await Node(new AutomationSelector { Role = AutomationRole.MenuItem, Name = "Recent" }), Invoke);
        await Refused("a status item of a disabled command", AutomationStatus.Disabled, await Node(new AutomationSelector { Role = AutomationRole.StatusItem, Name = "F6 Never" }), Invoke);

        log.Section("help");
        AutomationNode more = await Node(Item("help", "more"));
        log.Equal("the page", "Contents", (await Node("help")).Value);
        await Do(Item("help", "more"), Invoke);
        log.Equal("the link was followed", "Second page", (await Node("help")).Value);
        await Refused("a link of the page before", AutomationStatus.Stale, more, Invoke);
        await Do(Item("help", "back"), Invoke);
        log.Equal("and back", "Contents", (await Node("help")).Value);
    }
}
