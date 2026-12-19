// TV20f follow-up: built-in automation of TComboBox (logical items, editable text, dropdown) and TOutlineViewer
// (displayed tree, expand/collapse). Headless (NullDriver); the dropdown flow runs the real event loop on its own
// thread and is driven from the test thread through CaptureAsync/PerformAsync.
#pragma warning disable TSVAUTO001
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Automation;

[Collection("NonParallel")]
public sealed class ComboBoxOutlineAutomationTests : IDisposable
{
    private static readonly string[] Colors = { "Red", "Green", "Blue" };
    private readonly DriverScope _driver = new(100, 40);
    private TProgram? _app;
    private TAutomation? _automation;

    public ComboBoxOutlineAutomationTests()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
    }

    public void Dispose()
    {
        _app?.ShutDown();
        TEventQueue.ClearPosted();
        _driver.Dispose();
    }

    private TAutomation Automation => _automation!;

    private TDialog OpenDialog(Action<TDialog> fill)
    {
        _app ??= new TProgram();
        _automation ??= new TAutomation(_app);
        var dialog = new TDialog(new TRect(2, 2, 70, 34), "Form");
        fill(dialog);
        dialog.SelectNext(false);
        _app.DeskTop!.Insert(dialog);
        return dialog;
    }

    private static AutomationNode Single(AutomationSnapshot s, AutomationRole role) => Assert.Single(s.FindAll(role));

    private static AutomationNode ById(AutomationNode root, AutomationId id) => Assert.Single(root.DescendantsAndSelf(), n => n.Id == id);

    // ── combo box ─────────────────────────────────────────────────────────────

    private TComboBox AddCombo(TDialog d, IEnumerable<string> items, bool editable = false, int maxLength = TComboBox.DefaultMaxLength)
    {
        var combo = new TComboBox(new TRect(12, 2, 40, 3), items, editable, maxLength);
        d.Insert(combo);
        d.Insert(new TLabel(new TRect(2, 2, 11, 3), "~C~olor:", combo));
        return combo;
    }

    [Fact]
    public void ANonEditableComboBoxIsOneNodeWithItsItemsAndNoParts()
    {
        TComboBox combo = null!;
        OpenDialog(d =>
        {
            d.Insert(new TInputLine(new TRect(12, 4, 40, 5), 20));
            combo = AddCombo(d, Colors);
        });
        combo.SelectedIndex = 1;

        AutomationSnapshot s = Automation.Capture();
        AutomationNode node = Single(s, AutomationRole.ComboBox);
        Assert.Equal("Color:", node.Name);
        Assert.Equal("Green", node.Value);
        Assert.Equal("TComboBox", node.TypeName);
        Assert.Equal(3, node.ItemCount);
        Assert.True(node.Has(AutomationStates.Collapsed));
        Assert.False(node.Has(AutomationStates.Expanded));
        Assert.Equal(AutomationActions.Focus | AutomationActions.Expand, node.Actions);   // no SetText: not editable

        // Logical children only: the items. The field and the arrow are not nodes.
        Assert.Equal(new[] { "Red", "Green", "Blue" }, node.Children.Select(c => c.Name));
        Assert.All(node.Children, c => Assert.Equal(AutomationRole.ListItem, c.Role));
        Assert.Equal(new[] { "0", "1", "2" }, node.Children.Select(c => c.Id.Item));
        Assert.True(node.Children[1].Has(AutomationStates.Selected));
        Assert.False(node.Children[0].Has(AutomationStates.Selected));
        Assert.All(node.Children, c => Assert.Equal(AutomationActions.Select, c.Actions));
        Assert.Single(s.FindAll(AutomationRole.InputLine));                          // the dialog's own input line
        Assert.Empty(s.FindAll(AutomationRole.Unknown));
    }

    [Fact]
    public void AnEditableComboBoxTakesTextLikeTypingAndHidesItsInnerInputLine()
    {
        TComboBox combo = null!;
        OpenDialog(d => combo = AddCombo(d, Colors, editable: true, maxLength: 10));
        int textChanges = 0, selectionChanges = 0;
        combo.TextChanged += (_, _) => textChanges++;
        combo.SelectionChanged += (_, _) => selectionChanges++;

        AutomationSnapshot s = Automation.Capture();
        AutomationNode node = Single(s, AutomationRole.ComboBox);
        Assert.Empty(s.FindAll(AutomationRole.InputLine));            // the inner TInputLine is a part, not a control
        Assert.True(node.Actions.HasFlag(AutomationActions.SetText));
        Assert.Equal("", node.Value);

        Assert.True(Automation.Perform(node.Id, AutomationActions.SetText, "Blue").Succeeded);
        Assert.Equal(2, combo.SelectedIndex);                          // the selection follows the text
        Assert.Equal((1, 1), (textChanges, selectionChanges));

        Assert.True(Automation.Perform(node.Id, AutomationActions.SetText, "Purple").Succeeded);
        Assert.Equal(-1, combo.SelectedIndex);
        AutomationNode after = Automation.Capture().Find(node.Id)!;
        Assert.Equal("Purple", after.Value);
        Assert.All(after.Children, c => Assert.False(c.Has(AutomationStates.Selected)));
        Assert.True(after.Has(AutomationStates.Focused));

        AutomationResult tooLong = Automation.Perform(node.Id, AutomationActions.SetText, "Ultramarine!");
        Assert.Equal(AutomationStatus.InvalidArgument, tooLong.Status);
        Assert.Equal(AutomationStatus.InvalidArgument, Automation.Perform(node.Id, AutomationActions.SetText, null).Status);
        Assert.Equal("Purple", combo.Text);
        Assert.Equal((2, 2), (textChanges, selectionChanges));
    }

    [Fact]
    public void ANonEditableComboBoxRefusesTextAndSelectsItems()
    {
        TComboBox combo = null!;
        TInputLine first = null!;
        OpenDialog(d =>
        {
            first = new TInputLine(new TRect(12, 4, 40, 5), 20);
            d.Insert(first);
            combo = AddCombo(d, Colors);
        });
        int selectionChanges = 0;
        combo.SelectionChanged += (_, _) => selectionChanges++;
        AutomationNode node = Single(Automation.Capture(), AutomationRole.ComboBox);

        Assert.Equal(AutomationStatus.Unsupported, Automation.Perform(node.Id, AutomationActions.SetText, "Red").Status);
        Assert.True(first.GetState(Views.sfFocused));

        Assert.True(Automation.Perform(node.Children[2].Id, AutomationActions.Select).Succeeded);
        Assert.Equal(2, combo.SelectedIndex);
        Assert.Equal(1, selectionChanges);
        Assert.True(combo.GetState(Views.sfFocused));                  // the focus moved, as a key press needs it
        Assert.Equal("Blue", Automation.Capture().Find(node.Id)!.Value);

        Assert.Equal(AutomationStatus.Unsupported, Automation.Perform(node.Children[0].Id, AutomationActions.Invoke).Status);
        Assert.Equal(AutomationStatus.NotFound, Automation.Perform(new AutomationId(node.Id.View, "7"), AutomationActions.Select).Status);
        Assert.Equal(AutomationStatus.NotFound, Automation.Perform(new AutomationId(node.Id.View, "x"), AutomationActions.Select).Status);

        // An item id is positional: after SetItems it names whatever is at that index now, or nothing.
        combo.SetItems(new[] { "Cyan" });
        Assert.Equal(AutomationStatus.NotFound, Automation.Perform(node.Children[2].Id, AutomationActions.Select).Status);
        Assert.True(Automation.Perform(node.Children[0].Id, AutomationActions.Select).Succeeded);
        Assert.Equal("Cyan", combo.SelectedItem);
    }

    [Fact]
    public void DisabledAndHiddenComboBoxesRefuseActions()
    {
        TComboBox combo = null!;
        OpenDialog(d => combo = AddCombo(d, Colors));
        AutomationNode node = Single(Automation.Capture(), AutomationRole.ComboBox);

        combo.SetState(Views.sfDisabled, true);
        Assert.False(Automation.Capture().Find(node.Id)!.Has(AutomationStates.Enabled));
        Assert.False(Automation.Capture().Find(node.Children[0].Id)!.Has(AutomationStates.Enabled));
        Assert.Equal(AutomationStatus.Disabled, Automation.Perform(node.Children[0].Id, AutomationActions.Select).Status);
        Assert.Equal(AutomationStatus.Disabled, Automation.Perform(node.Id, AutomationActions.Expand).Status);
        combo.SetState(Views.sfDisabled, false);

        combo.Hide();
        Assert.Null(Automation.Capture().Find(node.Id));
        Assert.Equal(AutomationStatus.Hidden, Automation.Perform(node.Children[0].Id, AutomationActions.Select).Status);
        Assert.Equal(-1, combo.SelectedIndex);
        Assert.False(combo.IsDropDownOpen);
    }

    [Fact]
    public void ALargeComboBoxListIsBoundedAndKeepsTheSelectedItem()
    {
        TComboBox combo = null!;
        OpenDialog(d => combo = AddCombo(d, Enumerable.Range(0, 10_000).Select(i => "Item " + i)));
        combo.SelectedIndex = 5000;
        Automation.MaxItemsPerCollection = 50;

        AutomationSnapshot s = Automation.Capture();
        AutomationNode node = Single(s, AutomationRole.ComboBox);
        Assert.Equal(10_000, node.ItemCount);
        Assert.Equal(50, node.Children.Count);
        Assert.Equal("5000", node.Children[^1].Id.Item);
        Assert.True(node.Children[^1].Has(AutomationStates.Selected));
        Assert.Equal("48", node.Children[^2].Id.Item);
        Assert.True(node.Has(AutomationStates.Truncated));
        Assert.True(s.IsTruncated);

        // Items beyond the listed ones can still be selected by index.
        Assert.True(Automation.Perform(new AutomationId(node.Id.View, "9999"), AutomationActions.Select).Succeeded);
        Assert.Equal("Item 9999", combo.SelectedItem);
    }

    [Fact]
    public void AnEmptyComboBoxIsNotTruncated()
    {
        OpenDialog(d => AddCombo(d, Array.Empty<string>()));
        AutomationSnapshot s = Automation.Capture();
        AutomationNode node = Single(s, AutomationRole.ComboBox);
        Assert.Equal(0, node.ItemCount);
        Assert.Empty(node.Children);
        Assert.False(node.Has(AutomationStates.Truncated));
        Assert.False(s.IsTruncated);
    }

    // ── combo box dropdown through the real event loop ────────────────────────

    private sealed class ComboApp : TProgram
    {
        public TComboBox Combo { get; private set; } = null!;
        public ushort DialogResult { get; private set; }
        public string? Chosen { get; private set; }

        public void AskForColor()
        {
            var dialog = new TDialog(new TRect(5, 2, 60, 16), "Paint");
            Combo = new TComboBox(new TRect(12, 2, 40, 3), Colors);
            dialog.Insert(Combo);
            dialog.Insert(new TLabel(new TRect(2, 2, 11, 3), "~C~olor:", Combo));
            dialog.Insert(new TButton(new TRect(2, 8, 12, 10), "~O~K", Views.cmOK, ButtonConstants.bfDefault));
            dialog.SelectNext(false);
            DialogResult = DeskTop!.ExecView(dialog);
            Chosen = Combo.SelectedItem;
            dialog.ShutDown();
        }
    }

    private static async Task<AutomationSnapshot> WaitFor(TAutomation automation, Func<AutomationSnapshot, bool> ready)
    {
        for (int i = 0; i < 400; i++)
        {
            AutomationSnapshot snapshot = await automation.CaptureAsync();
            if (ready(snapshot)) return snapshot;
            await Task.Delay(5);
        }
        throw new TimeoutException("The UI never reached the expected state.");
    }

    private static AutomationNode? OpenDropDown(AutomationSnapshot s) =>
        s.FindAll(AutomationRole.Window, "Color:").FirstOrDefault(w => w.TypeName == "TComboBoxDropDown");

    [Fact]
    public async Task TheDropDownIsOpenedChosenFromAndClosedThroughTheEventLoop()
    {
        ComboApp? app = null;
        TAutomation? automation = null;
        Exception? loopFailure = null;
        using var started = new ManualResetEventSlim();
        var loop = new Thread(() =>
        {
            try
            {
                app = new ComboApp();
                automation = new TAutomation(app);
                app.Post(app.AskForColor);
                started.Set();
                app.Run();
            }
            catch (Exception ex) { loopFailure = ex; started.Set(); }
            finally { app?.ShutDown(); }
        }) { IsBackground = true, Name = "UI" };
        loop.Start();
        Assert.True(started.Wait(5000));

        AutomationSnapshot s = await WaitFor(automation!, x => x.Find(AutomationRole.ComboBox, "Color:") != null);
        AutomationNode combo = s.Find(AutomationRole.ComboBox, "Color:")!;
        AutomationNode ok = s.Find(AutomationRole.Button, "OK")!;
        Assert.True(combo.Has(AutomationStates.Collapsed));

        // 1. Open: the action returns at once; the modal dropdown opens on the loop's next pass.
        Assert.True((await automation!.PerformAsync(combo.Id, AutomationActions.Expand)).Succeeded);
        s = await WaitFor(automation, x => OpenDropDown(x) != null);
        AutomationNode popup = OpenDropDown(s)!;
        Assert.True(popup.Has(AutomationStates.Modal));
        Assert.True(popup.Actions.HasFlag(AutomationActions.Collapse));
        Assert.True(s.Find(combo.Id)!.Has(AutomationStates.Expanded));
        AutomationNode list = popup.Find(AutomationRole.ListBox)!;
        Assert.Equal(new[] { "Red", "Green", "Blue" }, list.Children.Select(c => c.Name));

        // While it runs, input cannot reach the combo box or the dialog.
        Assert.Equal(AutomationStatus.Blocked, (await automation.PerformAsync(combo.Children[0].Id, AutomationActions.Select)).Status);
        Assert.Equal(AutomationStatus.Blocked, (await automation.PerformAsync(ok.Id, AutomationActions.Invoke)).Status);

        // 2. Highlight and commit "Blue" (Invoke = Enter on the highlighted item).
        Assert.True((await automation.PerformAsync(list.Children[2].Id, AutomationActions.Select)).Succeeded);
        Assert.Equal("", (await automation.CaptureAsync()).Find(combo.Id)!.Value);   // a highlight commits nothing
        Assert.True((await automation.PerformAsync(list.Children[2].Id, AutomationActions.Invoke)).Succeeded);
        s = await WaitFor(automation, x => OpenDropDown(x) == null);
        Assert.Equal("Blue", s.Find(combo.Id)!.Value);
        Assert.True(s.Find(combo.Id)!.Has(AutomationStates.Collapsed));
        Assert.Equal(AutomationStatus.Stale, (await automation.PerformAsync(popup.Id, AutomationActions.Collapse)).Status);

        // 3. Open again, move the highlight, and close without choosing (Esc): nothing changes.
        Assert.True((await automation.PerformAsync(combo.Id, AutomationActions.Expand)).Succeeded);
        s = await WaitFor(automation, x => OpenDropDown(x) != null);
        popup = OpenDropDown(s)!;
        Assert.True((await automation.PerformAsync(popup.Find(AutomationRole.ListBox)!.Children[0].Id, AutomationActions.Select)).Succeeded);
        Assert.True((await automation.PerformAsync(popup.Id, AutomationActions.Collapse)).Succeeded);
        s = await WaitFor(automation, x => OpenDropDown(x) == null);
        Assert.Equal("Blue", s.Find(combo.Id)!.Value);

        // 4. Confirm the dialog and quit.
        Assert.True((await automation.PerformAsync(ok.Id, AutomationActions.Invoke)).Succeeded);
        await WaitFor(automation, x => x.Find(AutomationRole.Dialog, "Paint") == null);
        AutomationNode exit = (await automation.CaptureAsync()).Find(AutomationRole.StatusItem, "Alt-X Exit")!;
        Assert.True((await automation.PerformAsync(exit.Id, AutomationActions.Invoke)).Succeeded);
        Assert.True(loop.Join(5000), "the application did not quit");

        Assert.Null(loopFailure);
        Assert.Equal(Views.cmOK, app!.DialogResult);
        Assert.Equal("Blue", app.Chosen);
    }

    // ── outline ───────────────────────────────────────────────────────────────

    /// <summary>An outline that records which nodes the automation asked for children, and what was activated.</summary>
    private sealed class RecordingOutline : TOutline
    {
        public RecordingOutline(TRect bounds, TNode root) : base(bounds, null, null, root) { }
        public List<string> ChildQueries { get; } = new();
        public List<int> Activated { get; } = new();
        public override TNode? GetChild(TNode node, int i) { ChildQueries.Add(node.text); return base.GetChild(node, i); }
        public override int GetNumChildren(TNode node) { ChildQueries.Add(node.text); return base.GetNumChildren(node); }
        public override void Selected(int i) => Activated.Add(i);
    }

    // Root ─┬─ Alpha ─┬─ Same
    //       │         └─ Leaf
    //       ├─ Beta (collapsed) ── Hidden
    //       └─ Same
    private static TNode SampleTree() =>
        new TNode("Root",
            new TNode("Alpha", new TNode("Same", null, new TNode("Leaf")),
            new TNode("Beta", new TNode("Hidden"),
            new TNode("Same"), false)), null);

    private RecordingOutline AddOutline(TDialog d, TNode root, int height = 12)
    {
        var outline = new RecordingOutline(new TRect(12, 6, 60, 6 + height), root);
        outline.Update();
        d.Insert(outline);
        d.Insert(new TLabel(new TRect(2, 6, 11, 7), "~T~ree:", outline));
        return outline;
    }

    [Fact]
    public void AnOutlineIsATreeOfItsDisplayedNodes()
    {
        RecordingOutline outline = null!;
        OpenDialog(d => outline = AddOutline(d, SampleTree()));
        outline.ChildQueries.Clear();

        AutomationSnapshot s = Automation.Capture();
        AutomationNode tree = Single(s, AutomationRole.Tree);
        Assert.Equal("Tree:", tree.Name);
        Assert.Equal(6, tree.ItemCount);                              // displayed rows: Root Alpha Same Leaf Beta Same
        Assert.Equal("Root", tree.Value);                             // the focused node
        Assert.True(tree.Has(AutomationStates.Focused));

        AutomationNode root = Assert.Single(tree.Children);
        Assert.Equal(("0", AutomationRole.TreeItem, "Root"), (root.Id.Item, root.Role, root.Name));
        Assert.True(root.Has(AutomationStates.Expanded | AutomationStates.Selected | AutomationStates.Focused));
        Assert.Equal(AutomationActions.Select | AutomationActions.Invoke | AutomationActions.Collapse, root.Actions);
        Assert.Equal(3, root.ItemCount);
        Assert.Equal(new[] { "Alpha", "Beta", "Same" }, root.Children.Select(c => c.Name));

        AutomationNode alpha = root.Children[0];
        Assert.Equal(new[] { "0/0/0", "0/0/1" }, alpha.Children.Select(c => c.Id.Item));
        AutomationNode leaf = alpha.Children[1];
        Assert.Equal(AutomationActions.Select | AutomationActions.Invoke, leaf.Actions);
        Assert.False(leaf.Has(AutomationStates.Expanded) || leaf.Has(AutomationStates.Collapsed));

        AutomationNode beta = root.Children[1];
        Assert.True(beta.Has(AutomationStates.Collapsed));
        Assert.Equal(AutomationActions.Select | AutomationActions.Invoke | AutomationActions.Expand, beta.Actions);
        Assert.Empty(beta.Children);
        Assert.Null(beta.ItemCount);
        Assert.DoesNotContain("Beta", outline.ChildQueries);        // a collapsed subtree is never entered

        // Identical labels stay distinct by their path.
        IReadOnlyList<AutomationNode> same = tree.FindAll(AutomationRole.TreeItem, "Same");
        Assert.Equal(new[] { "0/0/0", "0/2" }, same.Select(n => n.Id.Item));
        Assert.Null(tree.Find(AutomationRole.TreeItem, "Hidden"));
        Assert.False(s.IsTruncated);
    }

    [Fact]
    public void OutlineNodesAreSelectedActivatedExpandedAndCollapsedThroughTheControl()
    {
        RecordingOutline outline = null!;
        TInputLine first = null!;
        OpenDialog(d =>
        {
            first = new TInputLine(new TRect(12, 2, 40, 3), 20);
            d.Insert(first);
            outline = AddOutline(d, SampleTree());
        });
        AutomationNode tree = Single(Automation.Capture(), AutomationRole.Tree);
        AutomationNode beta = tree.Find(AutomationRole.TreeItem, "Beta")!;
        AutomationNode leaf = tree.Find(AutomationRole.TreeItem, "Leaf")!;
        Assert.True(first.GetState(Views.sfFocused));

        Assert.True(Automation.Perform(leaf.Id, AutomationActions.Select).Succeeded);
        Assert.True(outline.GetState(Views.sfFocused));
        Assert.Equal(3, outline.foc);
        Assert.Empty(outline.Activated);
        AutomationNode now = Single(Automation.Capture(), AutomationRole.Tree);
        Assert.Equal("Leaf", now.Value);
        Assert.True(ById(now, leaf.Id).Has(AutomationStates.Focused | AutomationStates.Selected));

        Assert.True(Automation.Perform(leaf.Id, AutomationActions.Invoke).Succeeded);
        Assert.Equal(new[] { 3 }, outline.Activated);
        Assert.Equal(AutomationStatus.Unsupported, Automation.Perform(leaf.Id, AutomationActions.Expand).Status);
        Assert.Equal(AutomationStatus.Unsupported, Automation.Perform(leaf.Id, AutomationActions.Toggle).Status);

        // Expand Beta: it becomes focused (as a click on its graph) and its child is displayed.
        Assert.Equal(AutomationStatus.Hidden, Automation.Perform(new AutomationId(tree.Id.View, "0/1/0"), AutomationActions.Select).Status);
        Assert.True(Automation.Perform(beta.Id, AutomationActions.Expand).Succeeded);
        Assert.True(outline.root!.childList!.next!.expanded);
        Assert.Equal(4, outline.foc);
        now = Single(Automation.Capture(), AutomationRole.Tree);
        Assert.Equal(7, now.ItemCount);
        Assert.True(ById(now, beta.Id).Has(AutomationStates.Expanded));
        Assert.Equal("0/1/0", now.Find(AutomationRole.TreeItem, "Hidden")!.Id.Item);
        Assert.True(Automation.Perform(beta.Id, AutomationActions.Expand).Succeeded);   // already expanded: no change
        Assert.Equal(7, outline.limit.y);

        // Collapse the root: everything below is no longer displayed.
        Assert.True(Automation.Perform(tree.Children[0].Id, AutomationActions.Collapse).Succeeded);
        Assert.Equal(0, outline.foc);
        now = Single(Automation.Capture(), AutomationRole.Tree);
        Assert.Equal(1, now.ItemCount);
        Assert.Empty(Assert.Single(now.Children).Children);
        Assert.Equal(AutomationStatus.Hidden, Automation.Perform(leaf.Id, AutomationActions.Select).Status);
        Assert.Equal(AutomationStatus.NotFound, Automation.Perform(new AutomationId(tree.Id.View, "1"), AutomationActions.Select).Status);
        Assert.Equal(AutomationStatus.NotFound, Automation.Perform(new AutomationId(tree.Id.View, "0/x"), AutomationActions.Select).Status);
    }

    [Fact]
    public void OutlinePathsArePositionalAfterTheModelChanges()
    {
        RecordingOutline outline = null!;
        OpenDialog(d => outline = AddOutline(d, SampleTree()));
        AutomationNode tree = Single(Automation.Capture(), AutomationRole.Tree);
        AutomationNode lastSame = tree.FindAll(AutomationRole.TreeItem, "Same")[1];   // "0/2"
        AutomationNode beta = tree.Find(AutomationRole.TreeItem, "Beta")!;            // "0/1"

        // Remove Beta: "0/2" no longer exists, "0/1" now names the node that was "0/2".
        TNode root = outline.root!;
        root.childList!.next = root.childList.next!.next;
        outline.Update();
        Assert.Equal(AutomationStatus.NotFound, Automation.Perform(lastSame.Id, AutomationActions.Select).Status);
        Assert.True(Automation.Perform(beta.Id, AutomationActions.Select).Succeeded);
        Assert.Equal("Same", Single(Automation.Capture(), AutomationRole.Tree).Value);

        // An empty outline has no items.
        outline.root = null;
        outline.Update();
        AutomationNode empty = Single(Automation.Capture(), AutomationRole.Tree);
        Assert.Empty(empty.Children);
        Assert.Equal(0, empty.ItemCount);
        Assert.Null(empty.Value);
        Assert.Equal(AutomationStatus.NotFound, Automation.Perform(beta.Id, AutomationActions.Select).Status);
    }

    [Fact]
    public void DeepAndLargeOutlinesAreBounded()
    {
        TNode deep = new("Level 0");
        TNode tip = deep;
        for (int i = 1; i < 500; i++) { tip.childList = new TNode("Level " + i); tip = tip.childList; }
        TNode wide = new("Wide", null, null);
        TNode? children = null;
        for (int i = 9_999; i >= 0; i--) children = new TNode("Child " + i, null, children);
        wide.childList = children;

        RecordingOutline deepOutline = null!, wideOutline = null!;
        OpenDialog(d =>
        {
            deepOutline = AddOutline(d, deep, 4);
            wideOutline = new RecordingOutline(new TRect(12, 12, 60, 20), wide);
            wideOutline.Update();
            d.Insert(wideOutline);
        });
        Automation.MaxItemsPerCollection = 100;
        Automation.MaxDepth = 64;
        wideOutline.ChildQueries.Clear();

        AutomationSnapshot s = Automation.Capture();
        Assert.True(s.IsTruncated);
        IReadOnlyList<AutomationNode> trees = s.FindAll(AutomationRole.Tree);
        Assert.Equal(2, trees.Count);

        AutomationNode deepTree = trees[0];
        Assert.Equal(500, deepTree.ItemCount);
        int depth = 0;
        for (AutomationNode n = deepTree; n.Children.Count > 0; n = n.Children[0]) depth++;
        Assert.Equal(64, depth);
        Assert.True(deepTree.Has(AutomationStates.Truncated));

        AutomationNode wideTree = trees[1];
        Assert.Equal(10_001, wideTree.ItemCount);
        Assert.Equal(100, wideTree.DescendantsAndSelf().Count(n => n.Role == AutomationRole.TreeItem));
        Assert.Equal("Child 98", wideTree.Children[0].Children[^1].Name);
        Assert.Equal(10_000, wideTree.Children[0].ItemCount);
        Assert.True(wideTree.Has(AutomationStates.Truncated));
        // The walk stopped at the limit: about a hundred child lookups, not ten thousand.
        Assert.InRange(wideOutline.ChildQueries.Count, 1, 300);

        // Nodes beyond the limit stay reachable by path.
        Assert.True(Automation.Perform(new AutomationId(wideTree.Id.View, "0/9999"), AutomationActions.Select).Succeeded);
        Assert.Equal(10_000, wideOutline.foc);
        Assert.Equal("Child 9999", Automation.Capture().FindAll(AutomationRole.Tree)[1].Value);
    }

    [Fact]
    public void ARegisteredProviderStillReplacesTheBuiltInOutlineDescription()
    {
        OpenDialog(d => AddOutline(d, SampleTree()));
        Automation.Register<TOutline>(new FlatProvider());
        AutomationNode node = Assert.Single(Automation.Capture().FindAll(AutomationRole.Custom));
        Assert.Equal("flat", node.Name);
        Assert.Empty(Automation.Capture().FindAll(AutomationRole.Tree));
        Automation.Unregister(typeof(TOutline));
        Assert.Single(Automation.Capture().FindAll(AutomationRole.Tree));
    }

    private sealed class FlatProvider : AutomationProvider
    {
        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            node.Role = AutomationRole.Custom;
            node.Name = "flat";
        }
    }
}
