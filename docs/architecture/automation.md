# UI automation: semantic snapshots and actions

`TSharpVision.Automation` describes a running program's UI from its views' own models (titles, label links, input
text, check marks, list items, menu items) and performs user-level actions through the controls' ordinary methods.
It is meant for integration tests and for hosts that need a structured view of the UI. It does not read screen
cells or pixels, so it works the same under the console, terminal, SDL and null drivers.

This is a [preview API](../migration-1.5-to-2.0.md#preview-apis) (diagnostic `TSVAUTO001`). It is **not** an operating-system accessibility bridge, screen
reader support or a remote automation endpoint; none of those exist.

## Which call to use

| Purpose | Call |
|---|---|
| Find a control or an item | `Resolve` with a selector. It says when several match and when the snapshot is incomplete |
| Act on what was found | **`PerformVerified` / `PerformVerifiedAsync`**: that view or item, or nothing |
| Act on whatever is at a place now | `Perform` / `PerformAsync` with an `AutomationId`: an [explicit positional action](#actions), for items without provable identity and when you know that nothing moves |
| Look through a snapshot | `Find`, `FindAll`: the first match and all matches by role and displayed text, without a word about others that were left out |
| Wait for what an action led to | `WaitForSettledAsync` |

`Find`, `FindAll` and `Perform` stay part of the API. A positional action is never taken in place of a verified one: only the caller chooses it.

## Snapshots

```csharp
#pragma warning disable TSVAUTO001
var automation = new TAutomation(app);              // one per client; holds its view identities, limits and own providers
AutomationSnapshot ui = automation.Capture();       // on the UI thread; CaptureAsync() from any other thread

AutomationNode dialog = ui.Find(AutomationRole.Dialog, "Sign in")!;
AutomationNode user = dialog.Find(AutomationRole.InputLine, "User:")!;   // named by its TLabel
```

* A snapshot is immutable and holds no reference to a view: keep it, read it on any thread, compare two of them.
* `AutomationNode`: `Id`, `AssignedName` ([below](#finding-a-node-again-names-and-selectors)), `Role`, `Name`, `Value`, `TypeName`, `States` (Visible, Enabled, Focused, Current, Selected, Checked,
  Modal, Active, Default, Password, HasSubmenu, Indeterminate, Truncated, Expanded, Collapsed), `Actions`, `Bounds` (screen cells),
  `HelpContext`, `ItemCount`, `ItemIdentity`, `DataKey` ([verified actions](#verified-actions)), `Parent`, `Children`
  (subviews in tab order, then items).
* **Text controls tell their text as `Name`, not as `Value`**: static and parameter text, labels and the other `Text` nodes. `Value` is what a
  control holds or stands at: the text of an input line, the position of a scroll bar, the current item. So wait for the `Name` of a status text to change.
* `AutomationId(View, Item)`: `View` is a number a `TAutomation` gives to a live view the first time it sees it; it stays
  with that view and is never reused. Another instance gives the same view another number, and neither knows the other's. `Item` names a logical
  child: list or combo box position `"12"`, menu path `"0/2"`, outline path `"0/1/3"`, table
  `"row:42"` / `"col:1"`. Two buttons both named "OK" have different ids; search inside a dialog's node to scope.
* Hidden views are left out with their subtree; set `IncludeHidden` to list them without `Visible`. Frames and
  backgrounds, that of a `TGroupBox` too, are decoration and never appear.
* Large collections report `ItemCount` and list at most `MaxItemsPerCollection` (200) items, in the order of the control. Lists and
  tables list the items in sight and the current one, combo boxes, help pages and clusters the first ones and the current one. When the
  limit is too small for that, the current item is still listed (in a table the current row, and from a limit of 2 the current column).
  Trees and menus list their first items only; a tree tells its current one as its value.
* Items can thus have gaps: the `Item` of the id is the position in the control, the index in `Children` is not.
* `MaxDepth` (64) and `MaxNodes` (10 000) bound a capture. `MaxDepth` holds for the nesting of tree and menu items by itself, too.
* `Truncated` stands at the node where a limit cut something off, or where the control does not know how much there is.
  `IsTruncated` says that there is such a node. A list or table that shows a window of its rows is not `Truncated`: compare `ItemCount`.
* A menu is described wherever it is linked, except below itself. Many menus that all lead to each other can use up `MaxNodes`.
* `AutomationSnapshot.ModalView` is the identity of the modal view that runs on top (a dialog, an open dropdown or menu), or
  null. It is the view that makes actions outside it `Blocked`, also when only a part of the program was captured. That is why it is an
  identity while `Focused` is a node: `ui.Find(id)` gives the node, or null when the captured part does not hold the view.
* A capture cannot be started while one runs: a provider that calls `Capture` gets an `InvalidOperationException`. An exception
  thrown by a provider ends the capture and reaches the caller unchanged (except for a masked input, see below); there is no
  partial snapshot, and the next capture works. An action hands on what a provider or a handler of the application throws in the same way.

### Finding a node again: names and selectors

`Find(role, name)` returns the first match by the displayed text, which changes with the language and may exist twice. For tests and
integrations that must hit one control, name the control and resolve a selector:

```csharp
okButton.SetAutomationName("login.submit");         // in the application; no TAutomation needed

AutomationMatch match = ui.Resolve(new() { AssignedName = "login.submit" });
AutomationNode ok = match.Node ?? throw new InvalidOperationException(match.ToString());   // the status tells why
await automation.PerformVerifiedAsync(ok, AutomationActions.Invoke);
```

* An assigned name belongs to one view object. It is not displayed, translated, copied or written to a resource or stream, and keeps no
  view alive. `SetAutomationName(null)` takes it away; an empty name is an error. Call it on the UI thread or before the view is
  inserted. A view built anew needs its name again, so set it where the view is built. (The application then needs to opt in to
  `TSVAUTO001` there.)
* `AutomationNode.AssignedName` is the name at the time of the capture; a renamed view changes no snapshot. Items have none: they have
  [data keys](#data-keys). A part that is no node, such as the field inside a combo box or a frame, does not appear, named or not. A name is no identity: `PerformVerified` still compares the object.
* Names are visible in every snapshot, a masked input line's too. Never make one from user data.
* Nothing enforces unique names. Two views with one name are `Ambiguous`, not the first of them. A dialog that can be open twice, or
  uses names of its own like `"ok"`, is told apart by a scope.

| Selector property | Matches | Depends on |
|---|---|---|
| `AssignedName` | the name given by the application | nothing the user or a translator changes |
| `DataKey` | the key of an item, only `Within` its own view (within the dialog around the list: `NotFound`) | the application's data |
| `Role`, `TypeName` | the role, the class name without namespace (an item has its view's) | the program's structure |
| `Name` | the displayed name | language, data |
| `Within` | nodes below the one node another selector finds, at any depth; not that node itself | |
| `Ordinal` | one of several matches, from 0 in the order of `DescendantsAndSelf()` | every matching node before it: **the least stable** |

All properties that are set must match, texts character by character. `Resolve` reads only its snapshot and answers:

| Status | Meaning |
|---|---|
| Found | exactly one node is meant, `Node` |
| NotFound | there is none (or not as many as the ordinal asks for), and nothing relevant was left out |
| Ambiguous | several match and there is no `Ordinal`, or listed items share the data key |
| Incomplete | the snapshot leaves out something that could match: it neither claims the match is the only one nor that there is none |

* A scope that is not `Found` passes its status on. Without `Within` the whole snapshot is searched, its root included.
* `Incomplete` comes from capture limits, rows of a list or table outside its window, rows not loaded yet, tables that do not know their row count, children of a collapsed tree item, menus nested
  deeper than the capture goes or leading back to themselves, and providers that report more items than they list or `Truncated`, or stop at the item
  limit without a count. List texts are read up to 255 characters: a cut
  one is found by the text it shows, and a search for another name that begins with the same 100 characters is `Incomplete`. Only what could match counts: list
  rows have no assigned names, so a long list never disturbs a search for one. Raise the limits, capture a smaller root, bring the
  item into view, load or expand it, or name the control.
* Not described on purpose, and therefore simply not there: hidden views (unless `IncludeHidden`), frames, parts of a control that
  are no nodes, whatever lies outside the captured root (its label too: a control captured alone has no name from it), and what is withheld about a masked input.
* A found data key is `Found` also in a scrolled list: the application says that it names one item of the whole view.
* An unusable selector (no criterion, an empty assigned name, type name or key, a negative ordinal, a key without scope or together with an ordinal or an assigned name,
  more than 32 nested scopes) is an `ArgumentException`, which does not quote the selector.
* Resolving never captures again. A node can go out of date afterwards; `PerformVerified` finds that out.

### Focused, Current, Selected, Checked

| State | Meaning |
|---|---|
| Focused | A view that has the keyboard focus or holds the one that has it; an item that is `Current` in a focused control |
| Current | The item the keyboard would act on, with or without the focus: the cursor of a list, tree, check box or radio group, menu; in a table one row and one column |
| Selected | What the control's own selection model says: the chosen item of a combo box; the items a list or tree draws as selected (`IsSelected`), by default the current one. Clusters, menus and tables have no selection |
| Checked | A marked check box, the chosen radio button |

In an open dropdown the highlight of the list is `Current`; the item chosen so far is `Selected` on the combo box itself.

### Privacy

An input line that hides its text (`PasswordChar`), or did so once, reports `Password` and **never a value**, whatever
provider describes it. It stays a password while a "show password" toggle has taken the mask off. Its text can be written
with `SetText`, as typing would, and is never read back.

For such a line a registered provider decides only the role, the actions and plain states. Its name, value, items, counts,
bounds, messages and exception texts are discarded: the name is the text of the linked `TLabel`, a message becomes a fixed
text, an action on an item is refused with one and the same answer whether there is such an item or not, the open dropdown of a masked combo box has no
bounds (they tell how many items it has and how wide they are), and an exception becomes an `InvalidOperationException` that names only the type of the original one. No snapshot
tells the length of the secret, its caret, selection or scroll position, or the capacity of the line.

Editor and memo contents are not exposed, nor what a terminal or a hex view shows, nor the text of a help page beyond its heading and its links.
The file pane of a file dialog tells the name, size and time of the file but not the directory (the dialog's own input line and lists tell what they show).
A history list tells its entries only while it is open, and not when its line has been masked meanwhile. What a line recorded before it was masked stays in the history
and is told by other lines with the same history id: mask a line before it gets a text, or give it an id of its own. This holds for the parts of a list window of the application too, however deep
it nests them and whichever is captured alone. When a list was not opened by a `THistory`, because the application runs the window itself or puts a
`THistoryViewer` into a dialog, nothing says which line it is for; it then tells nothing when any masked line of the program has a `THistory` with the
same id. A masked line without a `THistory` in the program cannot be recognized that way. An error of a data source is told
as "error", without its text. Lists, combo boxes, trees, tables and
ordinary input lines are: treat a snapshot as application data. Nothing is logged.

**Results and exceptions can quote the application too.** `AutomationResult.Message` is made for a person who looks for the reason. It may contain
view numbers and item ids of this run, titles and item texts, and whatever a provider wrote into it; decide by `Status` and never compare messages.
Exceptions of providers and handlers reach the caller with the application's own text and stack. A tool that keeps snapshots, messages,
exceptions, screenshots or scenario files keeps application data: store as little as the purpose needs (roles, assigned names, statuses), treat such files as
confidential as the data the program shows, and look through them before passing them on. The text given to `SetText` is not repeated in a result of
the framework, but a scenario file that holds it does.

A provider is code of the application. It can read everything its view holds; the rules above stop a careless provider,
they are no sandbox. A provider for a control that has a secret of its own must leave the secret out itself, in `DataKey` too, and set
`Password`. A masked input line is never asked for data keys. Automation never reads the cells of an unknown control.

## Actions

```csharp
AutomationResult r = await automation.PerformAsync(user.Id, AutomationActions.SetText, "alice");
await automation.PerformAsync(ok.Id, AutomationActions.Invoke);
```

| Action | Built-in targets | Done through |
|---|---|---|
| Invoke | button; menu and status item; list item; help link | the button's window becomes active, then `TButton.Press`; the item's command queued like a click (only when enabled); `FocusItemNum` + `SelectItem` (an open history list takes the entry, as Enter does); `NavigateTo` |
| Focus | any selectable view | `TView.Focus` (a validating control can refuse) |
| Select | radio button and `TMonoSelector` option; list, combo box and tree item; help link; table row/column | the cluster's hotkey path; `FocusItemNum`, `SelectedIndex`, the tree's focus; as Tab; `TTableView.MoveTo` |
| Toggle | check box | the cluster's hotkey path |
| SetText | input line; editable combo box | focus, the validator's input check, length limit, `SetData`; `TComboBox.Text` |
| Expand | combo box; history button; outline node | `OpenDropDown` posted to the event loop; the input line takes the focus and the list is opened by the event loop; focus the node, `Adjust` + `Update` |
| Collapse | open combo box dropdown or history list; outline node | as Esc; focus the node, `Adjust` + `Update` |

Every action first checks that the target still belongs to the program (`Stale`, `NotFound`), is shown (`Hidden`)
and enabled (`Disabled`), and, while a modal view runs, lies inside it (`Blocked`; the status line stays reachable,
as it is for keys). A refused focus change or a rejected text is `Refused`; a bad argument `InvalidArgument`.
Nothing is bypassed. Moving the focus runs application code, so after it the target is checked again: when it was closed,
disabled or hidden, or its item has another text or its items became fewer meanwhile, the action ends with that status or
`Refused`. (Items with equal texts cannot be told apart, and a list whose text of an item depends on the focus is refused
the first time.) A failed action did not do what was asked, but **the focus, the active window or the cursor of the control may already
have moved**. `SetText` takes only text that can be typed
into one line: control characters, line breaks and halves of surrogate pairs are an `InvalidArgument`.

`Stale`, `Unsupported` and `Refused` ask for different things:

* **`Stale`: what was captured is no longer valid.** The view or the item could be verified, and it is gone, moved, changed or described by another provider now.
  Capture again and decide anew. Nothing else was acted on, but when moving the focus or the cursor for the action is what changed the item, that move has
  happened, a `Select` included. The built-in controls invoke and toggle nothing then.
* **`Unsupported`: it never can be done.** The control has no such action, or, for a verified action, the item was captured without proof of its identity.
  For the same node the answer stays the same, and usually for a new one: only a table row that was captured while it was loading can be `Exact` later. Give the items [data keys](#data-keys), or decide for `Perform`.
* **`Refused`: the control or the program would not do it now** (a validator, a focus veto, an unhandled command, a list that is closing).

**An item id is a position.** After the items were inserted, removed, sorted or reloaded the same id names another item, and
`Perform` is done on that one. Use a [verified action](#verified-actions), or capture and perform in one callback on the
UI thread: `app.InvokeAsync(() => { var ui = automation.Capture(); ... automation.Perform(...); })`.

**`Success` means accepted, not completed.** A button, a menu item and a status item queue a command, which the event loop handles
later. Nothing tells whether a handler took it or what it did; look at the UI. There is room for one waiting event, so an `Invoke`
while an earlier command or event has not been handled is `Refused` and does nothing: let the loop run and try again. Each
`PerformAsync` is delivered on a pass of its own, after that event, so awaiting one action after another needs no such care. While the
user holds a button or drags, commands are kept until the release, so several can be accepted before the first is handled; a
dialog that is closed by the release drops them; [waiting until the program has settled](#waiting-until-the-program-has-settled) after every action avoids both. Other actions
are not refused while an event waits. What the application puts in answer to them (`PutEvent` in a handler) does not replace the waiting event: it is handled right after it, unless the action
ended the dialog whose loop would have read both. An action whose handler opens a menu or a loop of its own keeps the waiting event back
until that has closed: Invoke is refused and the program is not settled for so long.
A list or tree item is opened inside the action: when its handler
runs a dialog, the task of `PerformAsync` completes after that dialog has closed. Other actions still reach the dialog meanwhile.

Capture and actions run on the UI thread; `CaptureAsync` and `PerformAsync` marshal there through
`TView.InvokeAsync` ([asynchronous work](async-ui.md)), so they are delivered by modal loops too, and a call made
after the program shut down ends canceled. A cancellation token cancels a call that has not been delivered yet; nothing was done then.
An action that has begun is not interrupted, and its result is reported.

**While a modal view runs**, only what lies inside it and the status line can be acted on. An open dropdown is such a view, so its combo box is
`Blocked`. A dropdown or history list that was committed or canceled is closing and refuses further actions, a second `Collapse` too.

**A tree shows its rows as of its last `Update()`.** An item beyond them is `Refused` (`Stale` when verified) until the control was
updated; a viewer that never calls `Update()` has no rows to act on.

## Verified actions

```csharp
AutomationNode order = ui.Root.DescendantsAndSelf().First(n => n.DataKey == "4711");
AutomationResult r = await automation.PerformVerifiedAsync(order, AutomationActions.Invoke);   // that order or nothing
```

`PerformVerified` and `PerformVerifiedAsync` take a **node** and act on the view or item it described, or not at all. They never look
for the item elsewhere, take a neighbour or choose between equal ones: an item that has moved is `Stale` as well.

| | `Perform(id)` | `PerformVerified(node)` |
|---|---|---|
| View | the same object | the same object, and the same provider describes it |
| Button | pressed as it is now | only with the captured title and command |
| History button | opens as it is now | only with the captured history id and input line |
| Item with `Exact` identity | the one at that position now | the captured one, else `Stale` |
| Item without it | the one at that position now | `Unsupported` |
| Changed while the focus moved | `Refused` if the text differs or items are missing | `Stale` |
| The focus, a list, tree, table or combo box moved on to something else, or a tree did not expand | not noticed | `Refused` |
| Another window became active while a button recorded its history | not noticed; that window gets the command | `Refused` |
| Menu item in a disabled submenu | performed, as its accelerator key would | `Disabled` |
| Node or id of another `TAutomation` | `NotFound` | `Stale` |

`AutomationNode.ItemIdentity` says beforehand what an item offers:

| Level | Known | Where |
|---|---|---|
| None | a view, no item; its number names one object for good | every view |
| Positional | the position only | items of a custom provider without keys; table rows not loaded |
| Checked | the position and the text; another item may have the same text | lists, check boxes, radio buttons, loaded table rows without keys, viewers other than `TOutline`, tree nodes shown twice (one that is listed only once is found out by the action) |
| Exact | the item itself | combo box items and its open dropdown (until `SetItems`), `TOutline` nodes, menu and status items, help links (while the page is shown), table columns (until the next `SetDataSource`), **every item with a data key** |

An item allows a verified action only with `Exact`. `Positional` and `Checked` items were never proven to be anything in particular, so nothing about
them can have become invalid: they are `Unsupported`, however often they are captured, unless their view is already gone, hidden, disabled or
blocked. `None` stands at views, which are verified as objects, and is not a missing proof. There is no weaker option: compare the text yourself and use
`Perform` when that is enough. `Exact` for trees, menus and the status line means the same `TNode`, `TMenuItem` or `TStatusItem` object
at the same place with the same text and command.

### Data keys

Lists, clusters and table rows show what the application computes, so only the application can tell their items apart. Give them
stable keys:

```csharp
sealed class OrderListProvider : BuiltInAutomationProvider        // describes and acts as without a provider
{
    public override string? GetDataKey(TView view, string item) =>
        int.TryParse(item, out int i) && i < ((OrderList)view).Orders.Count ? ((OrderList)view).Orders[i].Id : null;
}

automation.Register<OrderList>(new OrderListProvider());
automation.Register<TTableView>(new TableViewAutomationProvider(row => (row.Tag as Order)?.Id));
```

An application whose tools each have a `TAutomation` of their own [shares the providers](#sharing-providers-with-the-tools-of-a-program) instead.

* The key is the application's word: it names one item among **all** items of the view, listed or not, and is never given to another
  one. Automation cannot check that beyond the items it lists. A text on the screen or the index is no key.
* Items listed with the same key get no `DataKey` and fall back to what the framework knows about them, so they cannot be mixed up. In a
  truncated or scrolled list a duplicate that is not listed stays unnoticed.
* A table key belongs to its data source object, and its row must be loaded, at the capture and at the action.
* The key is part of the snapshot: use an identifier, never a secret.

### What the framework checks and what a provider must do

Before an action, whatever the provider: the node comes from this `TAutomation`; the view lives, is in the program, shown, enabled and not
behind a modal view; the item was captured with `Exact`; the same provider serves the view; the item is unchanged. The built-in controls and the TableView provider repeat this
after the focus moved and before the effect, and look whether the control went where it was sent.

A custom provider is trusted. It does its part in `Perform` by calling `CheckTarget(view)` after everything that runs application
code (moving the focus, raising events) and **before the effect**, and returning its answer unless it is success. Without that a change in between is not noticed.
Once the effect has happened, the answer is `Success`, whatever an event raised afterwards has changed: a caller may take `Stale` for a reason to try again.
The same holds for overrides of a control's own methods: `TButton.Press` that does not call the base, or presses again before it does,
sends a command unchecked.

A verified action on a tree looks at all its displayed rows, more than once. That is not noticeable in usual trees; with ten thousand
children of one parent it takes about as long as a few calls of `Update()`.

## Waiting until the program has settled

```csharp
await automation.PerformVerifiedAsync(ok, AutomationActions.Invoke);         // accepted
await automation.WaitForSettledAsync(deadline.Token);                        // handled, with everything it led to in the loop
AutomationSnapshot after = await automation.CaptureAsync();
```

`WaitForSettledAsync` completes at the end of a whole pass of the event loop that **began after the call**, found no event and no posted work, did
the idle work, and left nothing new behind. Whatever the caller had put, posted or queued before is then handled, with the commands and
posts that followed from it. It wakes a sleeping loop, does not poll, and synthesizes no input. Any number of callers can wait.

| Waited for | Not waited for |
|---|---|
| events put with `PutEvent`, commands kept while a button was held | tasks, threads, timers, files, network |
| `Post`, `InvokeAsync`, `PerformAsync`, continuations already posted | a `RunAsync` operation that is awaiting something |
| input the driver has queued | input the system has not given to the driver yet, and any later input |
| idle work: the status line, `cmCommandSetChanged` | drawing by a GPU, presentation, fences |
| what an `IEventLoopObserver` queues at the idle boundary | |

* **It is a moment, not a state.** The user can press a key right after it. To see and act on one state, capture and `PerformVerified`.
* **Commands.** Controls follow enabled and disabled commands only when the loop is idle. When the wait completes they have been told. Idle work that
  changes commands after `base.Idle()` gets up to four more passes in a row to tell them. A command that a view changes *while it handles* `cmCommandSetChanged` is
  told to nobody, as ever.
* **Modal views.** While one runs, its loop is the one that must have nothing to do. An open dialog that waits for the user is settled; what
  is kept for the views behind it does not count. A wait begun in a dialog goes on when the dialog ends.
* **Actions that run a dialog themselves**: opening a list or tree item can call `ExecView` inside the action, whose task completes only after the dialog. Do
  not await it first: start it, `WaitForSettledAsync`, drive the dialog, then await it.
* **A view that waits for something itself** (a held button, a window being dragged, `KeyEvent`, a menu while its mouse button is down) is not settled
  before it got it. The same holds for a view that runs a loop of its own: only the loops of `TGroup.Execute` (all windows, dialogs, the program) and menus count.
* **It may never complete**: a program whose events or idle work always lead to new ones, a view that waits for the user, a suspended event queue, an
  `Idle` override that does not call the base (nobody is told that
  commands have changed), a `GetEvent` override that reads again until it has an event. Use a token with a
  deadline. (`Task.WaitAsync(timeout)` leaves the waiter behind until the program settles or its loop ends.)
* What a `GetEvent` override does after the base call in answer to idle work is not waited for: the wait has completed inside that call.
* **Canceled**: by the token; when the program shuts down; when its own loop ends, also by an exception; at once after a finished `Run`, until the next one. Before the first
  `Run` it waits for the first loop, which can be that of a dialog run before; a dialog run after a finished `Run` does not count. A loop of your own
  that calls `GetEvent` does not count as one. A hosted interface that is hidden has no loop: its waits are canceled.
* The task's continuations never run inside the loop. In `RunAsync` they are posted, as after any `await`. Do not block the UI thread on it.

**One step after another.** Resolve, act, wait, look: in this order no command gets lost, because the loop has nothing else to do when an action begins.
What remains is documented, not solved, by it: a user who holds a button of a dialog and ends the dialog with it drops commands kept for that dialog
(the wait does not complete while the button is held), and a program that puts an event in answer to every event gives posted work no turn
(the wait ends with its deadline).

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

## Other controls

| Control | Node |
|---|---|
| `TGroupBox` | `Group` named by its title; its controls are its children |
| `THistory` | `Custom` named after its input line, `Expanded` or `Collapsed`; `Expand` while a click would open the list and the line can take the focus. A line that is or was masked has no history: the button is not `Enabled` and has no action |
| open history list | modal `Window` named after the input line (type `THistoryWindow`) with a `ListBox`; `Collapse` closes it without choosing. Its entries are texts, so they are `Checked`: use `Perform` with `Invoke`, or [give them keys](#data-keys) |
| `THelpViewer` | `Custom`, value = heading of the page; its links are `ListItem` children with `Select` and `Invoke`, scrolled into view or not |
| `TFileInfoPane` | `Text`, name = the file, value = size and local time (`1234, 2026-05-04 15:06`) |
| `TIndicator` | `Text`, value = line and column (`3:12`, `3:12 modified`) |
| `TMultiCheckBoxes` | as check boxes; the value of an item is the number of its state |
| `TEditor`, `TMemo` | `Editor`: focus only |
| scroll bar, progress bar | value only; an indeterminate progress bar has the state and no value |
| any other view | `Unknown`: type, bounds, states, assigned name, focus. That is the case for `TColorSelector`, `TColorDisplay`, `GView` and the terminal view: register a provider for what your program needs of them |

`Expand` on a history button or a combo box only asks for the list: it opens on a later pass of the loop, if that is still possible then.
A list that another one kept from opening, or a `THistory` subclass that creates no window, stays closed without a further answer. Wait until
the program has settled and look for `Expanded` or `ModalView`. The list is opened as the control itself does it; a `THistory` subclass
that decides in its own `HandleEvent` whether to open needs a provider of its own.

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

* Registration is explicit: no assembly scanning, nothing process-wide, nothing shared between programs or tests. `Register` is for this
  `TAutomation` alone, always; [sharing](#sharing-providers-with-the-tools-of-a-program) is a separate decision of the application.
* One provider per exact view type; registering a second throws (`Unregister` first). A view uses the provider of
  its most derived registered type, else the built-in description; a registered provider for a Core type replaces
  the built-in one.
* `Describe` receives the generic description already filled in (type name, bounds, visible/enabled/focused, the
  linked label's text as name, Focus for a selectable view). Both members run on the UI thread with the live view;
  they must not keep it or change it while describing.
* `Focus` on the view itself is done by automation when the provider answers `Unsupported` without a message; a provider
  that does not want it answers with a message.
* A provider that does not add every item sets `ItemCount` to the total or adds `Truncated` to the states. One that has added `MaxItems` items and says neither is taken for
  incomplete, so set `ItemCount` whenever the number is known. For an item whose name is not known yet it adds
  `Truncated` to the item. Otherwise `Resolve` answers `NotFound` for what is missing and takes a listed match for the only one. Item keys are unique in the view.
* `GetDataKey` gives items [stable keys](#data-keys); `CheckTarget` repeats the checks inside `Perform`.
* `BuiltInAutomationProvider` is the built-in description and behavior to derive from.
* `Invoke` does not reach a provider while an earlier event waits, whatever the item: the answer is `Refused`.
* Future members of `AutomationProvider` will be virtual with neutral defaults.

### Sharing providers with the tools of a program

A tool that runs inside the program, such as a test runner, makes a `TAutomation` of its own and does not know the application's controls. The
application can offer it the providers:

```csharp
app.RegisterSharedAutomationProvider<Gauge>(new GaugeProvider());        // every TAutomation of this program, made before or after
app.RegisterSharedAutomationProvider<TTableView>(new TableViewAutomationProvider(row => (row.Tag as Order)?.Id));

app.UnregisterSharedAutomationProvider(typeof(Gauge));                   // takes it back
```

* **An explicit decision of the application.** A shared provider tells every automation client in the program what it knows of its views, their data
  keys included. What `Register` was given is never shared.
* **Only the provider is shared.** View numbers, limits, `IncludeHidden` and own registrations stay with each `TAutomation`; a node of one is `Stale` for another.
* **Which provider describes a view**: from the view's class towards `TView`, the first type for which either is registered. At one type the instance's own
  comes before the shared one. So a shared provider for `FineGauge` comes before an own one for `Gauge`, as if both had been registered in one place. Without
  any, the built-in description. The order of registration does not matter.
* **A second shared provider for a type throws**, so two parts of a program do not replace each other's silently. To replace one, unregister it
  first. A change counts at once, so make it on the UI thread, where no capture is halfway through. A verified action on a view, or on an item with `Exact` identity, that another provider described is `Stale`.
* **A provider is trusted code of the application.** It runs on the UI thread with the live view, for every client; one that throws ends the capture of
  each. It should keep no state of a single client. The rules for masked inputs hold for it as for any provider.
* **It ends with the program.** The registrations hang on the `TProgram` object, keep neither it nor anything of it alive, and are reached from no other program.
  A program that shares nothing has nothing of this.

The members are extension methods on `TProgram` in `TSharpVision.Automation`, like `SetAutomationName` on views.

TableView ships one: `automation.Register<TTableView>(new TableViewAutomationProvider())`, or shared with `app.RegisterSharedAutomationProvider`, makes a table a `Table`
node whose columns and visible rows are items (`ItemCount` = row count), with Select on rows and columns. The current row and column are `Current`.
A row without data says why in its name: "(loading)", "(error)" or "(not supplied)". While the row count is unknown the table is
`Truncated`, `ItemCount` is the number of rows found so far, and rows in sight beyond it are listed too. They may turn out not to
exist, so a selector that also matches such a row can answer `Ambiguous`.
All columns are listed, scrolled out of sight or not. With more columns and rows than `MaxItemsPerCollection`, rows keep up to half of
the room. There is no Invoke: the control has no action that opens a row.

HexView ships one: `automation.Register<THexView>(new HexViewAutomationProvider())`, or shared in the same way, makes it a `Custom` node whose value is the offset of the first
byte in sight (decimal), with the items "Length" ("Known length" until the end was found) and "State" (`Ready`, `Loading`, `Error`). Bytes are never reported.

## A complete consumer

[tests/AotProbes/AutomationProbe](../../tests/AotProbes/AutomationProbe) is an ordinary application together with a scenario that drives it from another
thread, through the public API alone: helpers a consumer writes for itself, assigned names, own and shared providers, a second client, modal dialogs, waiting for data that is
read outside the event loop, and deadlines. `scripts/aot-automation-smoke.ps1` publishes it as Native AOT and for the JIT, from the projects and from
packages, and compares what happened; CI runs it on Windows x64.

* With a Native AOT application the driver is named with `TSharpVisionRuntime.UseDriver`, and providers are registered one by one, as always. The API needs
  no reflection and no switch.
* The status of a result is the contract. Its message is for people; it may depend, for example, on whether a closed view was already collected.
* A tree item is found by its text alone only while nothing in the tree is collapsed; otherwise the answer is `Incomplete`. Use a data key or an `Ordinal`.

## Test example

`tests/TSharpVision.Tests/Automation/AutomationWorkflowTests.cs` drives an application with names, data keys, verified actions and settled waits:
nested dialogs, commands that forward others, commands that idle work switches, and the end of the program.

`tests/TSharpVision.Tests/Automation/AutomationDialogFlowExampleTests.cs` runs a program's real loop on its own
thread, finds a dialog's controls by role and name, fills them in, confirms, and quits through the status line,
all from the test thread.
