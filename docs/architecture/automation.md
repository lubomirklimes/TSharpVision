# UI automation: semantic snapshots and actions

`TSharpVision.Automation` describes a running program's UI from its views' own models (titles, label links, input
text, check marks, list items, menu items) and performs user-level actions through the controls' ordinary methods.
It is meant for integration tests and for hosts that need a structured view of the UI. It does not read screen
cells or pixels, so it works the same under the console, terminal, SDL and null drivers.

The API is experimental (diagnostic `TSVAUTO001`). It is **not** an operating-system accessibility bridge, screen
reader support or a remote automation endpoint; none of those exist.

## Snapshots

```csharp
#pragma warning disable TSVAUTO001
var automation = new TAutomation(app);              // one per program; holds its providers and view identities
AutomationSnapshot ui = automation.Capture();       // on the UI thread; CaptureAsync() from any other thread

AutomationNode dialog = ui.Find(AutomationRole.Dialog, "Sign in")!;
AutomationNode user = dialog.Find(AutomationRole.InputLine, "User:")!;   // named by its TLabel
```

* A snapshot is immutable and holds no reference to a view: keep it, read it on any thread, compare two of them.
* `AutomationNode`: `Id`, `Role`, `Name`, `Value`, `TypeName`, `States` (Visible, Enabled, Focused, Selected, Checked,
  Modal, Active, Default, Password, HasSubmenu, Indeterminate, Truncated, Expanded, Collapsed), `Actions`, `Bounds` (screen cells),
  `HelpContext`, `ItemCount`, `Parent`, `Children` (subviews in tab order, then items).
* `AutomationId(View, Item)`: `View` is a number given to a live view the first time any `TAutomation` sees it; it stays
  with that view and is never reused. `Item` names a logical child: list or combo box position `"12"`, menu path `"0/2"`, outline path `"0/1/3"`, table
  `"row:42"` / `"col:1"`. Two buttons both named "OK" have different ids; search inside a dialog's node to scope.
* Hidden views are left out with their subtree; set `IncludeHidden` to list them without `Visible`. Frames and
  backgrounds are decoration and never appear.
* Large collections report `ItemCount` and list only the visible items plus the current one, at most
  `MaxItemsPerCollection` (200). `MaxDepth` (64) and `MaxNodes` (10 000) bound a capture; a cut sets `Truncated`.

### Privacy

An input line with `PasswordChar` set reports `Password` and **never a value**, whatever provider describes it.
Its text can be written with `SetText`, as typing would, and is never read back. Editor and memo contents are not
exposed. Nothing is logged.

## Actions

```csharp
AutomationResult r = await automation.PerformAsync(user.Id, AutomationActions.SetText, "alice");
await automation.PerformAsync(ok.Id, AutomationActions.Invoke);
```

| Action | Built-in targets | Done through |
|---|---|---|
| Invoke | button; menu and status item; list item | `TButton.Press`; the item's command queued like a click (only when enabled); `FocusItemNum` + `SelectItem` |
| Focus | any selectable view | `TView.Focus` (a validating control can refuse) |
| Select | radio button; list item; table row/column | the cluster's hotkey path; `FocusItemNum`; `TTableView.MoveTo` |
| Toggle | check box | the cluster's hotkey path |
| SetText | input line; editable combo box | focus, the validator's input check, length limit, `SetData`; `TComboBox.Text` |
| Expand | combo box; outline node | `OpenDropDown` posted to the event loop; focus the node, `Adjust` + `Update` |
| Collapse | open combo box dropdown; outline node | `CloseDropDown` (as Esc); focus the node, `Adjust` + `Update` |

Every action first checks that the target still belongs to the program (`Stale`, `NotFound`), is shown (`Hidden`)
and enabled (`Disabled`), and, while a modal view runs, lies inside it (`Blocked`; the status line stays reachable,
as it is for keys). A refused focus change or a rejected text is `Refused`; a bad argument `InvalidArgument`.
Nothing is bypassed and a failed action changes nothing.

Capture and actions run on the UI thread; `CaptureAsync` and `PerformAsync` marshal there through
`TView.InvokeAsync` ([asynchronous work](async-ui.md)), so they are delivered by modal loops too, and a call made
after the program shut down ends canceled.

## Combo boxes and outlines

A `TComboBox` is one `ComboBox` node: name from its label, value = `Text`, `Expanded` while its dropdown is open,
else `Collapsed`; its items are `ListItem` children (the first `MaxItemsPerCollection`, plus the selected one) with
`Select` (= `SelectedIndex`). Its field, inner input line and arrow are parts, not nodes. `SetText` exists only for
an editable combo box. `Expand` returns at once and the dropdown opens on the loop's next pass: it is a modal
`Window` named after the combo box (type `TComboBoxDropDown`) holding a `ListBox`; `Select` moves the highlight,
`Invoke` commits it, `Collapse` closes without choosing. While it is open, the combo box itself is `Blocked`.

A `TOutlineViewer` (`TOutline`) is a `Tree` whose `TreeItem` children nest as the tree does. Only displayed nodes
(below expanded nodes) are listed, in order, up to `MaxItemsPerCollection` per tree and `MaxDepth` levels; collapsed
subtrees are never read. `ItemCount` = displayed rows, value = focused node's text. Item ids are child-index paths
(`"0"` = root, `"0/2"` its third child): positional, so capture again after changing the tree. A node inside a
collapsed one answers `Hidden`.

## Providers for other controls

```csharp
public sealed class GaugeProvider : AutomationProvider
{
    public override void Describe(TView view, AutomationNodeBuilder node)
    {
        node.Role = AutomationRole.Custom;
        node.Value = ((Gauge)view).Level.ToString();
        node.AddItem("peak", AutomationRole.Text, "Peak");     // logical children, bounded by node.MaxItems
    }

    public override AutomationResult Perform(TView view, string? item, AutomationActions action, string? text) =>
        action == AutomationActions.Invoke ? Reset((Gauge)view) : AutomationResult.Unsupported();
}

automation.Register<Gauge>(new GaugeProvider());
```

* Registration is explicit and per `TAutomation` instance: no assembly scanning, nothing global, nothing shared
  between programs or tests.
* One provider per exact view type; registering a second throws (`Unregister` first). A view uses the provider of
  its most derived registered type, else the built-in description; a registered provider for a Core type replaces
  the built-in one.
* `Describe` receives the generic description already filled in (type name, bounds, visible/enabled/focused, the
  linked label's text as name, Focus for a selectable view). Both members run on the UI thread with the live view;
  they must not keep it or change it while describing.
* Future members of `AutomationProvider` will be virtual with neutral defaults.

TableView ships one: `automation.Register<TTableView>(new TableViewAutomationProvider())` makes a table a `Table`
node whose columns and visible rows are items (`ItemCount` = row count; unread rows are named "... (loading)"),
with Select on rows and columns.

## Test example

`tests/TSharpVision.Tests/Automation/AutomationDialogFlowExampleTests.cs` runs a program's real loop on its own
thread, finds a dialog's controls by role and name, fills them in, confirms, and quits through the status line,
all from the test thread.
