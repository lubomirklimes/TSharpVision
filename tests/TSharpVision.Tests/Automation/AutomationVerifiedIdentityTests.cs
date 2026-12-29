// TV20-R4b.1: a verified action reaches the item that was captured, or none. Every case changes something between the
// capture and the effect and then looks at what the controls did, not only at the reported status.
#pragma warning disable TSVAUTO001
using System;
using System.Collections.Generic;
using System.Globalization;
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
public sealed class AutomationVerifiedIdentityTests : IDisposable
{
    private const ushort Save = 210, Delete = 211, Open = 212;

    private readonly DriverScope _driver = new(100, 40);
    private readonly App _app;
    private readonly TAutomation _automation;
    private readonly TWindow _window = new(new TRect(1, 1, 60, 30), "Main", Views.wnNoNumber);
    private readonly LeavingInput _first = new(new TRect(2, 1, 20, 2));

    public AutomationVerifiedIdentityTests()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        _app = new App();
        _automation = new TAutomation(_app);
        _window.Insert(_first);
        _app.DeskTop!.Insert(_window);
    }

    public void Dispose()
    {
        foreach (ushort c in new[] { Save, Delete, Open }) TView.EnableCommand(c);
        _app.ShutDown();
        TEventQueue.ClearPosted();
        _driver.Dispose();
    }

    private sealed class App : TProgram
    {
        public List<ushort> Commands { get; } = new();

        public override void HandleEvent(ref TEvent ev)
        {
            if (ev.What == Events.evCommand && ev.message.command is Save or Delete or Open)
            {
                Commands.Add(ev.message.command);
                ClearEvent(ref ev);
                return;
            }
            base.HandleEvent(ref ev);
        }

        public void Pump()
        {
            for (int i = 0; i < 8; i++)
            {
                TEvent ev = default;
                GetEvent(ref ev);
                if (ev.What != Events.evNothing) HandleEvent(ref ev);
            }
        }
    }

    // Runs application code when the focus leaves it: the window between an action's checks and its effect.
    private sealed class LeavingInput(TRect bounds) : TInputLine(bounds, 20)
    {
        public Action? Leaving;

        public override void SetState(ushort aState, bool enable)
        {
            base.SetState(aState, enable);
            if (aState != Views.sfFocused || enable) return;
            Action? run = Leaving;
            Leaving = null;
            run?.Invoke();
        }
    }

    private sealed record Order(string Id, string Text);

    private sealed class Orders : TListViewer
    {
        public List<Order> Data { get; }
        public List<string> Opened { get; } = new();

        public Orders(params Order[] data) : base(new TRect(2, 3, 30, 12), 1, null, null)
        {
            Data = data.ToList();
            SetRange(Data.Count);
        }

        public string FocusedId => Data[focused].Id;

        public void Set(params Order[] data)
        {
            Data.Clear();
            Data.AddRange(data);
            SetRange(Data.Count);
        }

        public override string GetText(int item, int maxChars) => (uint)item < (uint)Data.Count ? Data[item].Text : "";

        public override void SelectItem(int item) => Opened.Add(Data[item].Id);
    }

    private sealed class OrderKeys : BuiltInAutomationProvider
    {
        public override string? GetDataKey(TView view, string item) =>
            view is Orders list && int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out int i) && i < list.Data.Count
                ? list.Data[i].Id : null;
    }

    private static readonly Order A = new("a", "Order"), B = new("b", "Order"), C = new("c", "Invoice");

    private Exception? _failure;

    // Runs in the loop of the modal view opened next. A failure ends that loop and is thrown by Rethrow, so no test hangs.
    private void InLoop(Action run) => _app.Post(() =>
    {
        try { run(); }
        catch (Exception ex)
        {
            _failure ??= ex;
            (TView.ModalTopView as TGroup)?.EndModal(Views.cmCancel);
        }
    });

    private void Rethrow()
    {
        if (_failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(_failure);
    }

    private T Add<T>(T view) where T : TView
    {
        _window.Insert(view);
        _first.Select();
        return view;
    }

    private AutomationNode Node(TView view, string? item = null)
    {
        AutomationNode root = _automation.Capture(view).Root;
        return item == null ? root : root.DescendantsAndSelf().Single(n => n.Id.Item == item);
    }

    private void AssertStale(AutomationNode node, AutomationActions action) =>
        Assert.Equal(AutomationStatus.Stale, _automation.PerformVerified(node, action).Status);

    private void AssertUnverifiable(AutomationNode node, AutomationActions action) =>
        Assert.Equal(AutomationStatus.Unsupported, _automation.PerformVerified(node, action).Status);

    private void AssertDone(AutomationNode node, AutomationActions action) =>
        Assert.Equal(AutomationResult.Success, _automation.PerformVerified(node, action));

    // ── levels ────────────────────────────────────────────────────────────────

    [Fact]
    public void ViewsHaveNoItemIdentityAndItemsWithoutProofAreNotActedOn()
    {
        Orders list = Add(new Orders(A, B, C));
        var boxes = Add(new TCheckBoxes(new TRect(32, 3, 50, 5), new TSItem("~O~ne", new TSItem("Two", null))));

        Assert.Equal(AutomationItemIdentity.None, Node(list).ItemIdentity);
        Assert.Null(Node(list).DataKey);
        AutomationNode item = Node(list, "1"), box = Node(boxes, "1");
        Assert.Equal(AutomationItemIdentity.Checked, item.ItemIdentity);
        Assert.Equal(AutomationItemIdentity.Checked, box.ItemIdentity);
        Assert.Null(item.DataKey);

        AssertUnverifiable(item, AutomationActions.Select);
        AssertUnverifiable(item, AutomationActions.Invoke);
        AssertUnverifiable(box, AutomationActions.Toggle);
        Assert.Equal(0, list.focused);
        Assert.Empty(list.Opened);
        Assert.Equal(0, boxes.MultiMark(1));
        Assert.True((_first.state & Views.sfFocused) != 0);        // not even the focus moved

        // The positional action is what it was.
        Assert.True(_automation.Perform(item.Id, AutomationActions.Select).Succeeded);
        Assert.True(_automation.Perform(box.Id, AutomationActions.Toggle).Succeeded);
        Assert.Equal(1, list.focused);
        Assert.Equal(1, boxes.MultiMark(1));
    }

    [Fact]
    public void ViewActionsAreVerifiedByTheViewItself()
    {
        AutomationNode input = Node(_first);
        Assert.True(_automation.PerformVerified(input, AutomationActions.SetText, "typed").Succeeded);
        Assert.Equal("typed", _first.Data);
        Assert.Equal(AutomationStatus.InvalidArgument, _automation.PerformVerified(input, AutomationActions.SetText).Status);
        Assert.Equal(AutomationStatus.Unsupported, _automation.PerformVerified(input, AutomationActions.Invoke).Status);
        Assert.Equal(AutomationStatus.InvalidArgument,
            _automation.PerformVerified(input, AutomationActions.Focus | AutomationActions.Invoke).Status);
        _window.Remove(_first);
        AssertStale(input, AutomationActions.Focus);
    }

    // Stale and Unsupported tell apart what became invalid and what never could be verified (OD-R4c1-1).
    [Fact]
    public void AnItemThatNeverHadProofIsUnsupportedWhateverHappensAndOneThatHadItIsStale()
    {
        Orders plain = Add(new Orders(A, B, C));
        AutomationNode view = Node(plain), unproven = Node(plain, "1");
        AssertDone(view, AutomationActions.Focus);                  // a view has no item identity and needs none
        plain.Set(C, B, A);
        AssertDone(view, AutomationActions.Focus);
        AssertUnverifiable(unproven, AutomationActions.Select);     // its place is unchanged, moved ...
        plain.Set(A);
        AssertUnverifiable(unproven, AutomationActions.Select);     // ... or gone
        plain.Set(A, B, C);
        _automation.Register<Orders>(new OrderKeys());              // a new capture could be verified, that node still cannot
        AssertUnverifiable(unproven, AutomationActions.Select);
        AssertStale(view, AutomationActions.Focus);                 // the view's node could be, until another provider came
        AutomationNode proven = Node(plain, "1");
        AssertDone(proven, AutomationActions.Select);
        plain.Set(A);
        AssertStale(proven, AutomationActions.Select);
        _automation.Unregister(typeof(Orders));
        AssertStale(proven, AutomationActions.Select);              // it had proof; that nobody can compare it now does not change that
        Assert.True(_automation.Perform(unproven.Id with { Item = "0" }, AutomationActions.Select).Succeeded);

        // Whether the view can be reached is asked before anything about the item, as for every action.
        plain.SetState(Views.sfDisabled, true);
        Assert.Equal(AutomationStatus.Disabled, _automation.PerformVerified(unproven, AutomationActions.Select).Status);
        plain.SetState(Views.sfDisabled, false);
        plain.Hide();
        Assert.Equal(AutomationStatus.Hidden, _automation.PerformVerified(unproven, AutomationActions.Select).Status);
        plain.Show();
        _window.Remove(plain);
        AssertStale(unproven, AutomationActions.Select);            // the view was known for certain and is gone
        AssertStale(view, AutomationActions.Focus);
    }

    // ── application keys: lists and check boxes ───────────────────────────────

    private Orders KeyedList(params Order[] data)
    {
        _automation.Register<Orders>(new OrderKeys());
        return Add(new Orders(data));
    }

    [Fact]
    public void AKeyedListItemIsSelectedAndOpened()
    {
        Orders list = KeyedList(A, B, C);
        AutomationNode b = Node(list, "1");
        Assert.Equal(AutomationItemIdentity.Exact, b.ItemIdentity);
        Assert.Equal("b", b.DataKey);
        AssertDone(b, AutomationActions.Select);
        Assert.Equal("b", list.FocusedId);
        AssertDone(b, AutomationActions.Invoke);
        Assert.Equal(new[] { "b" }, list.Opened);
    }

    public static TheoryData<string, string[]> Changes => new()
    {
        { "inserted before", new[] { "x", "a", "b", "c" } },
        { "deleted before", new[] { "b", "c" } },
        { "reordered", new[] { "c", "a", "b" } },
        { "equal-looking items swapped", new[] { "b", "a", "c" } },
        { "replaced by an equal-looking item", new[] { "a", "x", "c" } },
        { "deleted, nothing there", new[] { "a" } },
        { "emptied", Array.Empty<string>() },
    };

    [Theory]
    [MemberData(nameof(Changes))]
    public void AKeyedListItemThatMovedIsStaleBeforeAndDuringTheAction(string change, string[] after)
    {
        Order[] data = after.Select(id => new Order(id, id == "c" ? "Invoice" : "Order")).ToArray();
        Orders list = KeyedList(A, B, C);
        foreach (AutomationActions action in new[] { AutomationActions.Select, AutomationActions.Invoke })
        {
            list.Set(A, B, C);
            _first.Select();
            AutomationNode b = Node(list, "1");

            _first.Leaving = () => list.Set(data);                  // while the focus moves to the list
            AssertStale(b, action);
            Assert.Equal(0, list.focused);

            _first.Select();
            AssertStale(b, action);                                 // and before the action
            Assert.True((_first.state & Views.sfFocused) != 0, change);
            Assert.Equal(0, list.focused);
            Assert.Empty(list.Opened);
        }
    }

    [Fact]
    public void ItemsWithTheSameKeyAreNotToldApart()
    {
        Orders list = KeyedList(A, B, new Order("a", "Copy"));
        foreach (string item in new[] { "0", "2" })
        {
            AutomationNode node = Node(list, item);
            Assert.Null(node.DataKey);
            Assert.Equal(AutomationItemIdentity.Checked, node.ItemIdentity);
            AssertUnverifiable(node, AutomationActions.Invoke);
        }
        AssertDone(Node(list, "1"), AutomationActions.Invoke);
        Assert.Equal(new[] { "b" }, list.Opened);
    }

    private sealed class OptionKeys : BuiltInAutomationProvider
    {
        public override string? GetDataKey(TView view, string item) => item == "0" ? "" : "option-" + item;
    }

    [Fact]
    public void AClusterCanBeGivenKeysAndAnEmptyKeyIsNone()
    {
        _automation.Register<TCheckBoxes>(new OptionKeys());
        var boxes = Add(new TCheckBoxes(new TRect(32, 3, 50, 5), new TSItem("One", new TSItem("Two", null))));
        AssertUnverifiable(Node(boxes, "0"), AutomationActions.Toggle);
        AssertDone(Node(boxes, "1"), AutomationActions.Toggle);
        Assert.Equal(0, boxes.MultiMark(0));
        Assert.Equal(1, boxes.MultiMark(1));
    }

    [Fact]
    public void ItemsAreFoundByTheirKeyOnlyAtTheirPositionAlsoInATruncatedSnapshot()
    {
        Order[] many = Enumerable.Range(0, 500).Select(i => new Order("k" + i, "Same")).ToArray();
        _automation.MaxItemsPerCollection = 3;
        Orders list = KeyedList(many);
        AutomationSnapshot snapshot = _automation.Capture(list);
        Assert.True(snapshot.IsTruncated);
        AutomationNode second = snapshot.Root.Children[1];
        AssertDone(second, AutomationActions.Select);
        Assert.Equal("k1", list.FocusedId);
        list.Set(many.Reverse().ToArray());
        AssertStale(second, AutomationActions.Select);
    }

    // ── combo box ─────────────────────────────────────────────────────────────

    [Fact]
    public void AComboBoxItemIsExactUntilTheItemsAreReplacedEvenByEqualOnes()
    {
        var combo = Add(new TComboBox(new TRect(2, 14, 20, 15), new[] { "Red", "Red", "Blue" }));
        AutomationNode second = Node(combo, "1");
        Assert.Equal(AutomationItemIdentity.Exact, second.ItemIdentity);
        AssertDone(second, AutomationActions.Select);
        Assert.Equal(1, combo.SelectedIndex);

        AutomationNode blue = Node(combo, "2");
        combo.SetItems(new[] { "Red", "Red", "Blue" });
        int selected = combo.SelectedIndex;
        AssertStale(blue, AutomationActions.Select);
        Assert.Equal(selected, combo.SelectedIndex);

        blue = Node(combo, "2");
        _first.Select();
        _first.Leaving = () => combo.SetItems(new[] { "Blue", "Red", "Blue" });
        AssertStale(blue, AutomationActions.Select);
        Assert.NotEqual(2, combo.SelectedIndex);
    }

    [Fact]
    public void AnItemOfAnOpenDropDownIsChosenAndOneOfReplacedItemsIsNot()
    {
        var combo = Add(new TComboBox(new TRect(2, 14, 20, 15), new[] { "Red", "Green", "Blue" }));
        AutomationResult? stale = null, chosen = null;
        AutomationNode Item(string key) => _automation.Capture().Root.DescendantsAndSelf()
            .Single(n => n.TypeName == nameof(TComboBoxList) && n.Id.Item == key);
        InLoop(() => chosen = _automation.PerformVerified(Item("1"), AutomationActions.Invoke));
        combo.OpenDropDown();
        Rethrow();
        Assert.Equal(AutomationStatus.Success, chosen?.Status);
        Assert.Equal("Green", combo.SelectedItem);

        InLoop(() =>
        {
            AutomationNode old = Item("2");
            Assert.Equal(AutomationItemIdentity.Exact, old.ItemIdentity);
            combo.SetItems(new[] { "Red", "Green", "Black" });
            stale = _automation.PerformVerified(old, AutomationActions.Invoke);
            _driver.Driver.EnqueueKey(new TEvent { What = Events.evKeyDown, keyDown = { keyCode = Keys.kbEsc } });
        });
        combo.OpenDropDown();
        Rethrow();
        Assert.Equal(AutomationStatus.Stale, stale?.Status);
        Assert.NotEqual("Black", combo.SelectedItem);
    }

    // ── outline ───────────────────────────────────────────────────────────────

    private sealed class Tree(TNode root) : TOutline(new TRect(2, 3, 30, 12), null, null, root)
    {
        public List<TNode> Opened { get; } = new();

        public override void Selected(int i) => Opened.Add(GetNode(i)!);
    }

    [Fact]
    public void ATreeNodeIsItsObjectNotItsPathOrText()
    {
        var one = new TNode("Same");
        var two = new TNode("Same");
        one.next = two;
        var root = new TNode("Root", one, null);
        Tree tree = Add(new Tree(root));
        AutomationNode second = Node(tree, "0/1");
        Assert.Equal(AutomationItemIdentity.Exact, second.ItemIdentity);
        AssertDone(second, AutomationActions.Invoke);
        Assert.Same(two, Assert.Single(tree.Opened));
        tree.Opened.Clear();

        // The two equal-looking nodes change places.
        root.childList = two; two.next = one; one.next = null;
        tree.Update();
        AssertStale(second, AutomationActions.Invoke);
        AssertStale(second, AutomationActions.Select);

        // While the focus moves: another node with the same text is put in its place.
        AutomationNode first = Node(tree, "0/0");
        _first.Select();
        _first.Leaving = () => { root.childList = new TNode("Same", null, one); tree.Update(); };
        AssertStale(first, AutomationActions.Invoke);

        // The same object with another text is another item to the caller.
        AutomationNode renamed = Node(tree, "0/1");
        one.text = "Other";
        AssertStale(renamed, AutomationActions.Invoke);
        Assert.Empty(tree.Opened);

        AutomationNode inside = Node(tree, "0/1");
        root.expanded = false;
        tree.Update();
        AssertStale(inside, AutomationActions.Select);
    }

    private sealed class MadeUpTree : TOutlineViewer
    {
        public MadeUpTree() : base(new TRect(2, 3, 30, 12), null, null) => Update();
        private readonly TNode _root = new("Root");
        public override void Adjust(TNode node, bool expand) { }
        public override TNode? GetChild(TNode node, int i) => null;
        public override int GetNumChildren(TNode node) => 0;
        public override TNode? GetRoot() => _root;
        public override string GetText(TNode node) => node.text;
        public override bool HasChildren(TNode node) => false;
        public override bool IsExpanded(TNode node) => true;
    }

    [Fact]
    public void TheNodesOfAnotherOutlineViewerAreNoProof()
    {
        AutomationNode root = Node(Add(new MadeUpTree()), "0");
        Assert.Equal(AutomationItemIdentity.Checked, root.ItemIdentity);
        AssertUnverifiable(root, AutomationActions.Select);
    }

    // ── menu, status line, button ─────────────────────────────────────────────

    [Fact]
    public void AMenuItemWithAnotherCommandTextOrPlaceIsStale()
    {
        var save = new TMenuItem("~S~ave", Save, Keys.kbNoKey);
        var delete = new TMenuItem("~D~elete", Delete, Keys.kbNoKey);
        save.Next = delete;
        var bar = new TMenuBar(new TRect(0, 0, 40, 1), new TMenu(new TSubMenu("~F~ile", Keys.kbNoKey) + save));
        _app.Insert(bar);
        AutomationNode item = Node(bar, "0/0");
        Assert.Equal(AutomationItemIdentity.Exact, item.ItemIdentity);
        AssertDone(item, AutomationActions.Invoke);
        _app.Pump();
        Assert.Equal(new[] { Save }, _app.Commands);

        save.Command = Delete;
        AssertStale(item, AutomationActions.Invoke);
        save.Command = Save;
        save.Name = "~S~ave all";
        AssertStale(item, AutomationActions.Invoke);
        save.Name = "~S~ave";
        bar.Menu!.Items!.SubMenu.Items = delete;
        delete.Next = save;
        save.Next = null;
        AssertStale(item, AutomationActions.Invoke);
        bar.Menu.Items.SubMenu.Items = new TMenuItem("~S~ave", Save, Keys.kbNoKey);   // looks and does the same
        AssertStale(item, AutomationActions.Invoke);
        _app.Pump();
        Assert.Single(_app.Commands);
        bar.ShutDown();
    }

    [Fact]
    public void AStatusItemIsStaleOnceTheHelpContextShowsOthers()
    {
        var status = new TStatusLine(new TRect(0, 39, 60, 40),
            new TStatusDef(0, 99, new TStatusItem("~F2~ Save", Keys.kbF2, Save),
                new TStatusDef(100, 200, new TStatusItem("~F8~ Delete", Keys.kbF8, Delete))));
        _app.Insert(status);
        AutomationNode item = Node(status, "0");
        Assert.Equal(AutomationItemIdentity.Exact, item.ItemIdentity);

        AssertDone(item, AutomationActions.Invoke);
        _app.Pump();
        _app.Commands.Clear();

        _first.helpCtx = 150;                                       // the focused field has other shortcuts
        status.Update();
        Assert.Equal("F8 Delete", Node(status, "0").Name);
        AssertStale(item, AutomationActions.Invoke);
        _app.Pump();
        Assert.Empty(_app.Commands);
        status.ShutDown();
    }

    private sealed class MutableButton(string title, ushort command)
        : TButton(new TRect(2, 20, 16, 22), title, command, ButtonConstants.bfNormal)
    {
        public void Become(string title, ushort command) { Title = title; Command = command; }
    }

    [Fact]
    public void AButtonWithAnotherTitleOrCommandIsStaleAlsoWhenItChangesWhileItsWindowBecomesActive()
    {
        var button = Add(new MutableButton("~S~ave", Save));
        AutomationNode node = Node(button);
        button.Become("~S~ave", Delete);
        AssertStale(node, AutomationActions.Invoke);
        button.Become("~D~elete", Save);
        AssertStale(node, AutomationActions.Invoke);

        button.Become("~S~ave", Save);
        var other = new TWindow(new TRect(30, 5, 70, 20), "Other", Views.wnNoNumber);
        var there = new LeavingInput(new TRect(2, 2, 20, 3));
        other.Insert(there);
        _app.DeskTop!.Insert(other);
        there.Leaving = () => button.Become("~S~ave", Delete);
        AssertStale(node, AutomationActions.Invoke);
        _app.Pump();
        Assert.Empty(_app.Commands);

        button.Become("~S~ave", Save);
        AssertDone(node, AutomationActions.Invoke);
        _app.Pump();
        Assert.Equal(new[] { Save }, _app.Commands);
    }

    // Changes itself, or something else, when the history is recorded: after the last look at it and before its command.
    [Theory]
    [InlineData("command", AutomationStatus.Stale, true)]
    [InlineData("command", AutomationStatus.Success, false)]
    [InlineData("closed", AutomationStatus.Stale, true)]
    [InlineData("closed", AutomationStatus.Stale, false)]
    [InlineData("disabled", AutomationStatus.Disabled, true)]
    [InlineData("event", AutomationStatus.Refused, true)]
    [InlineData("event", AutomationStatus.Refused, false)]
    public void AButtonIsLookedAtAgainAfterTheHistoryWasRecorded(string change, AutomationStatus expected, bool verified)
    {
        var button = Add(new MutableButton("~S~ave", Save));
        AutomationNode node = Node(button);
        _window.Insert(new OnHistory(() =>
        {
            if (change == "command") button.Become("~S~ave", Delete);
            else if (change == "closed") _window.Remove(button);
            else if (change == "disabled") TView.DisableCommand(Save);
            else
            {
                TEvent ev = new() { What = Events.evCommand };
                ev.message.command = Open;
                _app.PutEvent(ref ev);
            }
        }));
        AutomationResult r = verified ? _automation.PerformVerified(node, AutomationActions.Invoke) : _automation.Perform(node.Id, AutomationActions.Invoke);
        Assert.Equal(expected, r.Status);
        _app.Pump();
        // A positional Invoke presses the button as it is; nothing else ever sends a command, and none is lost.
        Assert.Equal(change == "event" ? new[] { Open } : expected == AutomationStatus.Success ? new[] { Delete } : Array.Empty<ushort>(), _app.Commands);

        // The check ends with the action: a press of the user goes through.
        if (change != "closed" && change != "event")
        {
            TView.EnableCommand(Save);
            _app.Commands.Clear();
            button.Press();
            _app.Pump();
            Assert.Single(_app.Commands);
        }
    }

    // The press of the handler is the application's own and is kept; the asked one is checked nevertheless.
    [Theory]
    [InlineData(true, true, AutomationStatus.Stale)]
    [InlineData(true, false, AutomationStatus.Refused)]
    [InlineData(false, true, AutomationStatus.Refused)]
    [InlineData(false, false, AutomationStatus.Refused)]
    public void AButtonPressedAgainWhileTheHistoryIsRecordedIsStillChecked(bool verified, bool changed, AutomationStatus expected)
    {
        var button = Add(new MutableButton("~S~ave", Save));
        AutomationNode node = Node(button);
        int calls = 0;
        _window.Insert(new OnHistory(() =>
        {
            if (calls++ > 0) return;
            button.Press();
            if (changed) button.Become("~D~elete", Delete);
        }));
        AutomationResult r = verified ? _automation.PerformVerified(node, AutomationActions.Invoke) : _automation.Perform(node.Id, AutomationActions.Invoke);
        Assert.Equal(expected, r.Status);
        _app.Pump();
        Assert.Equal(new[] { Save }, _app.Commands);
    }

    [Fact]
    public void AButtonWhoseWindowIsNoLongerActiveSendsNoCommandToTheOther()
    {
        var other = new TWindow(new TRect(0, 0, 20, 6), "Other", Views.wnNoNumber);
        _app.DeskTop!.Insert(other);
        var button = Add(new MutableButton("~S~ave", Save));
        AutomationNode node = Node(button);
        var record = new OnHistory(() => other.Select());
        _window.Insert(record);
        Assert.Equal(AutomationStatus.Refused, _automation.PerformVerified(node, AutomationActions.Invoke).Status);
        _app.Pump();
        Assert.Empty(_app.Commands);
        record.ShutDown();
        AssertDone(node, AutomationActions.Invoke);
        other.ShutDown();
    }

    [Fact]
    public void AButtonOfAToolWindowActsOnTheActiveWindow()
    {
        var tools = new TWindow(new TRect(50, 0, 70, 6), "Tools", Views.wnNoNumber);
        tools.options &= unchecked((ushort)~Views.ofSelectable);
        var button = new MutableButton("~S~ave", Save) { origin = new TPoint(2, 2) };
        tools.Insert(button);
        _app.DeskTop!.Insert(tools);
        AssertDone(Node(button), AutomationActions.Invoke);
        _app.Pump();
        Assert.Equal(new[] { Save }, _app.Commands);
        tools.ShutDown();
    }

    private sealed class HandingOn() : TInputLine(new TRect(2, 5, 20, 6), 20)
    {
        public Action? Focused;
        public override void SetState(ushort aState, bool enable)
        {
            base.SetState(aState, enable);
            if (aState == Views.sfFocused && enable) Focused?.Invoke();
        }
    }

    [Fact]
    public void AFocusThatMovedOnToAnotherWindowIsNotReportedAsDone()
    {
        var other = new TWindow(new TRect(0, 0, 20, 6), "Other", Views.wnNoNumber);
        _app.DeskTop!.Insert(other);
        _window.Select();
        var second = Add(new HandingOn());
        _first.Select();
        AutomationNode node = Node(second);
        second.Focused = () => other.Select();
        Assert.Equal(AutomationStatus.Refused, _automation.PerformVerified(node, AutomationActions.Focus).Status);
        Assert.Same(other, _app.DeskTop.current);
        second.Focused = null;
        AssertDone(node, AutomationActions.Focus);
        other.ShutDown();
    }

    private sealed class LazyTree() : TOutline(new TRect(2, 3, 30, 12), null, null, new TNode("Root", new TNode("a", new TNode("b"), null), null))
    {
        public bool Declines = true;
        public override void Adjust(TNode node, bool expand) { if (!Declines) base.Adjust(node, expand); }
    }

    [Fact]
    public void WhatTheControlDidNotKeepIsRefused()
    {
        var tree = Add(new LazyTree());
        AutomationNode a = Node(tree, "0/0");
        Assert.Equal(AutomationStatus.Refused, _automation.PerformVerified(a, AutomationActions.Collapse).Status);
        tree.Declines = false;
        AssertDone(a, AutomationActions.Collapse);

        var combo = Add(new TComboBox(new TRect(2, 14, 20, 15), new[] { "Red", "Green", "Blue" }));
        combo.SelectedIndex = 0;
        bool back = true;
        combo.SelectionChanged += (_, _) => { if (back && combo.SelectedIndex != 0) combo.SelectedIndex = 0; };
        AutomationNode blue = Node(combo, "2");
        Assert.Equal(AutomationStatus.Refused, _automation.PerformVerified(blue, AutomationActions.Select).Status);
        Assert.Equal("Red", combo.SelectedItem);
        back = false;
        AssertDone(blue, AutomationActions.Select);
    }

    private sealed class SwappingTree : TOutline
    {
        public Action? OnText;
        public readonly TNode A = new("Same"), B = new("Same");
        public TNode? Opened;
        public SwappingTree() : base(new TRect(2, 3, 30, 12), null, null, new TNode("Root")) => Order(A, B);
        public void Order(TNode first, TNode second) { root!.childList = first; first.next = second; second.next = null; }
        public override string GetText(TNode node) { OnText?.Invoke(); return base.GetText(node); }
        public override void Selected(int i) => Opened = GetNode(i);
    }

    [Fact]
    public void ATreeThatSortsWhileItsTextIsReadNeverOpensAnotherNode()
    {
        var tree = Add(new SwappingTree());
        tree.Update();
        int opened = 0, stale = 0;
        for (int swapAt = 0; swapAt < 120; swapAt++)
        {
            tree.OnText = null;
            tree.Order(tree.A, tree.B);
            _first.Select();
            tree.foc = 0;
            tree.Opened = null;
            AutomationNode a = Node(tree, "0/0");
            int calls = 0, at = swapAt;
            tree.OnText = () => { if (calls++ == at) tree.Order(tree.B, tree.A); };
            AutomationResult r = _automation.PerformVerified(a, AutomationActions.Invoke);
            Assert.True(tree.Opened == null || ReferenceEquals(tree.A, tree.Opened), $"swap {swapAt}");
            if (r.Succeeded) opened++; else stale++;
        }
        Assert.True(opened > 0 && stale > 0);
    }

    private sealed class OnHistory : TView
    {
        private readonly Action _run;

        public OnHistory(Action run) : base(new TRect(40, 20, 41, 21)) { _run = run; eventMask |= Events.evBroadcast; }

        public override void HandleEvent(ref TEvent ev)
        {
            if (ev.What == Events.evBroadcast && ev.message.command == Views.cmRecordHistory) _run();
        }
    }

    [Fact]
    public void AMenuItemInADisabledSubmenuIsDisabledForAVerifiedAction()
    {
        var bar = new TMenuBar(new TRect(0, 0, 40, 1), new TMenu(new TSubMenu("~F~ile", Keys.kbNoKey) + new TMenuItem("~S~ave", Save, Keys.kbNoKey)));
        _app.Insert(bar);
        AutomationNode item = Node(bar, "0/0");
        bar.Menu!.Items!.Disabled = true;
        Assert.Equal(AutomationStatus.Disabled, _automation.PerformVerified(item, AutomationActions.Invoke).Status);
        _app.Pump();
        Assert.Empty(_app.Commands);
        bar.ShutDown();
    }

    // ── controls that go elsewhere ────────────────────────────────────────────

    // Its cursor does not stay where it is put.
    private sealed class Skipping : TListViewer
    {
        public Action? OnFocus;
        public Action? OnText;
        public string[] Keys = { "a", "b", "c" };
        public List<string> Opened { get; } = new();

        public Skipping() : base(new TRect(2, 3, 30, 12), 1, null, null) => SetRange(3);

        public override string GetText(int item, int maxChars) { OnText?.Invoke(); return "Same"; }

        public override void FocusItem(int item) { base.FocusItem(item); OnFocus?.Invoke(); }

        public override void SelectItem(int item) => Opened.Add(Keys[item]);
    }

    private sealed class SkippingKeys : BuiltInAutomationProvider
    {
        public override string? GetDataKey(TView view, string item) =>
            int.TryParse(item, out int i) && i < 3 ? ((Skipping)view).Keys[i] : null;
    }

    [Theory]
    [InlineData(AutomationActions.Select)]
    [InlineData(AutomationActions.Invoke)]
    public void AListThatMovesOnOrSortsWhileItMovesIsNotReportedAsDone(AutomationActions action)
    {
        _automation.Register<Skipping>(new SkippingKeys());
        var list = Add(new Skipping());
        AutomationNode b = Node(list, "1");
        list.OnFocus = () => { list.OnFocus = null; list.FocusItemNum(2); };
        Assert.Equal(AutomationStatus.Refused, _automation.PerformVerified(b, action).Status);
        list.OnFocus = () => { list.OnFocus = null; list.Keys = new[] { "b", "a", "c" }; };
        AssertStale(b, action);
        Assert.Empty(list.Opened);
    }

    [Fact]
    public void AListThatSortsWhileItsTextIsReadNeverOpensAnotherItem()
    {
        _automation.Register<Skipping>(new SkippingKeys());
        var list = Add(new Skipping());
        AutomationNode b = Node(list, "1");
        for (int swapAt = 0; swapAt < 60; swapAt++)
        {
            list.Keys = new[] { "a", "b", "c" };
            _first.Select();
            int calls = 0, at = swapAt;
            list.OnText = () => { if (calls++ == at) list.Keys = new[] { "b", "a", "c" }; };
            _automation.PerformVerified(b, AutomationActions.Invoke);
        }
        Assert.All(list.Opened, opened => Assert.Equal("b", opened));
    }

    private sealed class RedirectingTree(TNode root) : TOutline(new TRect(2, 3, 30, 12), null, null, root)
    {
        public int Opened = -1;
        public int? To;
        public override void Focused(int i) => base.Focused(To ?? i);
        public override void Selected(int i) => Opened = i;
    }

    [Fact]
    public void ATreeThatGoesElsewhereOrWasNotUpdatedIsNotActedOn()
    {
        var a = new TNode("a");
        var tree = Add(new RedirectingTree(new TNode("Root", a, null)));
        AutomationNode node = Node(tree, "0/0");
        tree.To = 0;
        tree.foc = 0;
        Assert.Equal(AutomationStatus.Refused, _automation.PerformVerified(node, AutomationActions.Select).Status);
        Assert.Equal(AutomationStatus.Refused, _automation.PerformVerified(node, AutomationActions.Invoke).Status);
        tree.To = null;

        a.next = new TNode("b", null, new TNode("c"));              // no Update: the control still has two rows
        foreach (AutomationActions action in new[] { AutomationActions.Select, AutomationActions.Invoke })
        {
            AssertStale(Node(tree, "0/2"), action);
            Assert.Equal(AutomationStatus.Refused, _automation.Perform(node.Id with { Item = "0/2" }, action).Status);
        }
        Assert.Equal((0, -1), (tree.foc, tree.Opened));
        tree.Update();
        AssertDone(Node(tree, "0/2"), AutomationActions.Invoke);
        Assert.Equal((3, 3), (tree.foc, tree.Opened));
    }

    private sealed class OneNodeTree : TOutline
    {
        private readonly TNode _any = new("Any");
        public OneNodeTree() : base(new TRect(2, 3, 30, 12), null, null, new TNode("Root", new TNode("x", null, new TNode("y")), null)) { }
        public override TNode? GetChild(TNode node, int i) => _any;
        public override bool HasChildren(TNode node) => !ReferenceEquals(node, _any);
    }

    [Fact]
    public void ATreeNodeObjectShownTwiceOrMadeUpByASubclassIsNoProofAndRowsAreCountedByPath()
    {
        var shared = new TNode("Leaf");
        var tree = Add(new RedirectingTree(new TNode("Root", new TNode("P", shared, new TNode("Q", shared, null)), null)));
        AutomationNode second = Node(tree, "0/1/0");
        Assert.Equal(AutomationItemIdentity.Checked, second.ItemIdentity);
        Assert.Equal(AutomationItemIdentity.Checked, Node(tree, "0/0/0").ItemIdentity);
        Assert.Equal(AutomationItemIdentity.Exact, Node(tree, "0/1").ItemIdentity);
        AssertUnverifiable(second, AutomationActions.Invoke);
        Assert.True(_automation.Perform(second.Id, AutomationActions.Invoke).Succeeded);
        Assert.Equal((4, 4), (tree.foc, tree.Opened));

        // Shared since the capture.
        AutomationNode q = Node(tree, "0/1");
        q = Node(tree, "0/1");
        tree.root!.childList!.childList = tree.root.childList.next;
        tree.Update();
        AssertStale(q, AutomationActions.Select);

        AssertUnverifiable(Node(Add(new OneNodeTree()), "0/0"), AutomationActions.Select);
    }

    [Theory]
    [InlineData(AutomationActions.Invoke, AutomationActions.Select)]
    [InlineData(AutomationActions.Invoke, AutomationActions.Collapse)]
    [InlineData(AutomationActions.Collapse, AutomationActions.Invoke)]
    public void ADropDownThatWasCommittedOrCanceledTakesNoMore(AutomationActions first, AutomationActions second)
    {
        var combo = Add(new TComboBox(new TRect(2, 14, 20, 15), new[] { "Red", "Green", "Blue" }));
        AutomationResult? one = null, two = null;
        InLoop(() =>
        {
            AutomationSnapshot ui = _automation.Capture();
            AutomationNode popup = ui.Find(ui.ModalView!.Value)!, list = popup.Find(AutomationRole.ListBox)!;
            one = Do(first, "1");
            two = Do(second, "2");
            AutomationResult Do(AutomationActions a, string item) =>
                _automation.PerformVerified(a == AutomationActions.Collapse ? popup : list.Children.Single(c => c.Id.Item == item), a);
        });
        combo.OpenDropDown();
        Rethrow();
        Assert.Equal(AutomationStatus.Success, one?.Status);
        Assert.Equal(AutomationStatus.Refused, two?.Status);
        Assert.Equal(first == AutomationActions.Invoke ? "Green" : null, combo.SelectedItem);
    }

    [Fact]
    public void FocusAndTextAreCheckedAgainAfterTheFocusMoved()
    {
        var second = Add(new TInputLine(new TRect(2, 5, 20, 6), 20));
        AutomationNode node = Node(second);
        _first.Leaving = () => second.MaxLen = 2;
        Assert.Equal(AutomationStatus.InvalidArgument, _automation.PerformVerified(node, AutomationActions.SetText, "abcdef").Status);
        Assert.Equal("", second.Data);
        _first.Select();
        _first.Leaving = () => second.SetState(Views.sfDisabled, true);
        Assert.Equal(AutomationStatus.Disabled, _automation.PerformVerified(node, AutomationActions.Focus).Status);
    }

    // ── context, provider, lifetime ───────────────────────────────────────────

    [Fact]
    public void ANodeOfAnotherInstanceIsStale()
    {
        var combo = Add(new TComboBox(new TRect(2, 14, 20, 15), new[] { "Red", "Blue" }));
        var other = new TAutomation(_app);
        AutomationNode foreign = other.Capture(combo).Root.Children[1];
        Node(combo);
        AssertStale(foreign, AutomationActions.Select);
        AssertStale(other.Capture(_first).Root, AutomationActions.Focus);
        // Whether it could be verified is a question for the instance it belongs to.
        Orders list = Add(new Orders(A, B, C));
        AutomationNode unproven = other.Capture(list).Root.Children[1];
        Node(list);
        AssertStale(unproven, AutomationActions.Select);
        Assert.Contains("exact identity", other.PerformVerified(unproven, AutomationActions.Select).Message);
        Assert.Equal(-1, combo.SelectedIndex);
        Assert.True(other.PerformVerified(foreign, AutomationActions.Select).Succeeded);
    }

    [Fact]
    public void AnotherProviderMakesTheNodesStaleAlsoDuringTheAction()
    {
        Orders list = KeyedList(A, B, C);
        AutomationNode b = Node(list, "1"), view = Node(list);
        _automation.Unregister(typeof(Orders));
        AssertStale(b, AutomationActions.Invoke);
        AssertStale(view, AutomationActions.Focus);

        _automation.Register<Orders>(new OrderKeys());              // an equal one is still another one
        AssertStale(b, AutomationActions.Invoke);
        b = Node(list, "1");
        _first.Leaving = () => _automation.Unregister(typeof(Orders));
        AssertStale(b, AutomationActions.Invoke);
        Assert.Empty(list.Opened);
    }

    // Focuses the view itself and trusts only what the framework tells it afterwards.
    private sealed class CustomProvider(bool asks) : AutomationProvider
    {
        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            node.Role = AutomationRole.Custom;
            foreach (int i in Enumerable.Range(0, ((Orders)view).Data.Count))
                node.AddItem(i.ToString(CultureInfo.InvariantCulture), AutomationRole.Text, "Item")!.Actions = AutomationActions.Invoke;
        }

        public override string? GetDataKey(TView view, string item) => new OrderKeys().GetDataKey(view, item);

        public override AutomationResult Perform(TView view, string? item, AutomationActions action, string? text)
        {
            if (item == null || action != AutomationActions.Invoke) return AutomationResult.Unsupported();
            view.Focus();
            if (asks && CheckTarget(view) is { Succeeded: false } changed) return changed;
            ((Orders)view).SelectItem(int.Parse(item, CultureInfo.InvariantCulture));
            return AutomationResult.Success;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACustomProviderIsCheckedBeforeItIsCalledAndCanAskAgain(bool asks)
    {
        _automation.Register<Orders>(new CustomProvider(asks));
        Orders list = Add(new Orders(A, B, C));
        AutomationNode b = Node(list, "1");
        Assert.Equal(AutomationItemIdentity.Exact, b.ItemIdentity);
        AssertDone(b, AutomationActions.Invoke);
        Assert.Equal(new[] { "b" }, list.Opened);

        list.Set(B, A, C);
        AssertStale(b, AutomationActions.Invoke);                   // the framework's part
        Assert.Single(list.Opened);

        list.Set(A, B, C);
        _first.Select();
        _first.Leaving = () => list.Set(B, A, C);
        AutomationResult r = _automation.PerformVerified(b, AutomationActions.Invoke);
        // The provider's part, documented: one that does not ask acts on what is there now.
        Assert.Equal(asks ? AutomationStatus.Stale : AutomationStatus.Success, r.Status);
        Assert.Equal(asks ? 1 : 2, list.Opened.Count);
    }

    private sealed class Holder : TGroup
    {
        public Orders List { get; } = new(A, B, C);
        public Holder() : base(new TRect(2, 3, 40, 15)) { options |= Views.ofSelectable; Insert(List); }
    }

    // Describes a group as one control and acts on the list inside it.
    private sealed class HolderProvider : AutomationProvider
    {
        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            node.IncludeSubviews = false;
            for (int i = 0; i < 3; i++) node.AddItem(i.ToString(CultureInfo.InvariantCulture), AutomationRole.ListItem, "Item");
        }

        public override string? GetDataKey(TView view, string item) => new OrderKeys().GetDataKey(((Holder)view).List, item);

        public override AutomationResult Perform(TView view, string? item, AutomationActions action, string? text)
        {
            Orders list = ((Holder)view).List;
            list.Focus();
            if (CheckTarget(list) is { Succeeded: false } changed) return changed;
            list.SelectItem(int.Parse(item!, CultureInfo.InvariantCulture));
            return AutomationResult.Success;
        }
    }

    [Fact]
    public void ACheckOfAPartOfTheControlChecksTheCapturedItemToo()
    {
        _automation.Register<Holder>(new HolderProvider());
        var holder = Add(new Holder());
        AutomationNode b = Node(holder, "1");
        _first.Leaving = () => holder.List.Set(A, C, B);
        AssertStale(b, AutomationActions.Invoke);
        Assert.Empty(holder.List.Opened);
        AssertDone(Node(holder, "1"), AutomationActions.Invoke);
        Assert.Equal(new[] { "c" }, holder.List.Opened);
    }

    private sealed class ExtraItem : BuiltInAutomationProvider
    {
        public string? Done;

        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            base.Describe(view, node);
            node.AddItem("extra", AutomationRole.Text, "Extra");
        }

        public override string? GetDataKey(TView view, string item) => item == "extra" ? "x" : null;

        public override AutomationResult Perform(TView view, string? item, AutomationActions action, string? text)
        {
            if (item != "extra") return base.Perform(view, item, action, text);
            Done = item;
            return AutomationResult.Success;
        }
    }

    [Fact]
    public void AnItemAddedToTheBuiltInDescriptionCanBeVerifiedByItsKey()
    {
        var provider = new ExtraItem();
        _automation.Register<Orders>(provider);
        AssertDone(Node(Add(new Orders(A)), "extra"), AutomationActions.Invoke);
        Assert.Equal("extra", provider.Done);
    }

    [Fact]
    public void AClosedHiddenDisabledOrBlockedViewIsNotActedOn()
    {
        Orders list = KeyedList(A, B, C);
        AutomationNode b = Node(list, "1");
        list.SetState(Views.sfDisabled, true);
        Assert.Equal(AutomationStatus.Disabled, _automation.PerformVerified(b, AutomationActions.Invoke).Status);
        list.SetState(Views.sfDisabled, false);
        list.Hide();
        Assert.Equal(AutomationStatus.Hidden, _automation.PerformVerified(b, AutomationActions.Invoke).Status);
        list.Show();

        AutomationStatus? behind = null;
        var dialog = new TDialog(new TRect(10, 10, 40, 20), "Modal");
        InLoop(() =>
        {
            behind = _automation.PerformVerified(b, AutomationActions.Invoke).Status;
            dialog.EndModal(Views.cmCancel);
        });
        _app.DeskTop!.ExecView(dialog);
        Rethrow();
        Assert.Equal(AutomationStatus.Blocked, behind);

        _first.Select();
        _first.Leaving = () => _window.Remove(list);
        AssertStale(b, AutomationActions.Invoke);
        AssertStale(b, AutomationActions.Invoke);
        Assert.Empty(list.Opened);
    }

    [Fact]
    public void AnActionInsideAVerifiedActionHasItsOwnTarget()
    {
        Orders list = KeyedList(A, B, C);
        AutomationNode b = Node(list, "1");
        AutomationId c = b.Id with { Item = "2" };
        AutomationStatus? inner = null;
        // While the outer action moves the focus, the application performs a positional one on the same view, then sorts.
        _first.Leaving = () => { inner = _automation.Perform(c, AutomationActions.Select).Status; list.Set(C, A, B); };
        AssertStale(b, AutomationActions.Invoke);
        Assert.Equal(AutomationStatus.Success, inner);
        Assert.Empty(list.Opened);
        Assert.True(_automation.Perform(c, AutomationActions.Invoke).Succeeded);   // no trace of the verified one
        Assert.Equal(new[] { "b" }, list.Opened);
    }

    [Fact]
    public void AnUnhandledCommandIsRefusedButAnOutdatedItemIsStaleFirst()
    {
        Orders list = KeyedList(A, B, C);
        AutomationNode b = Node(list, "1");
        TEvent ev = new() { What = Events.evCommand };
        ev.message.command = Save;
        _app.PutEvent(ref ev);
        Assert.Equal(AutomationStatus.Refused, _automation.PerformVerified(b, AutomationActions.Invoke).Status);
        list.Set(B, A);
        AssertStale(b, AutomationActions.Invoke);
        Assert.Empty(list.Opened);
    }

    // Everything the snapshot can reach is numbers, texts and nodes.
    [Fact]
    public void SnapshotsAndTheRegistryKeepNoObjectOfTheUiAlive()
    {
        (AutomationSnapshot snapshot, WeakReference[] objects) = Abandoned();
        for (int i = 0; i < 5 && objects.Any(o => o.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.All(objects, o => Assert.False(o.IsAlive));
        AssertStale(snapshot.Root, AutomationActions.Focus);
        AssertStale(snapshot.Root.Children[0], AutomationActions.Select);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private (AutomationSnapshot, WeakReference[]) Abandoned()
    {
        var node = new TNode("Root");
        var tree = new Tree(node);
        var window = new TWindow(new TRect(1, 1, 40, 20), "Gone", Views.wnNoNumber);
        window.Insert(tree);
        _app.DeskTop!.Insert(window);
        AutomationSnapshot snapshot = _automation.Capture(tree);
        _app.DeskTop.Remove(window);
        return (snapshot, new[] { new WeakReference(node), new WeakReference(tree) });
    }

    // ── privacy ───────────────────────────────────────────────────────────────

    private sealed class SecretKeys : BuiltInAutomationProvider
    {
        public int Asked;

        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            base.Describe(view, node);
            node.AddItem("0", AutomationRole.Text, "x");
        }

        public override string? GetDataKey(TView view, string item) { Asked++; return ((TInputLine)view).Data; }
    }

    [Fact]
    public void AMaskedInputIsNeverAskedForKeys()
    {
        var provider = new SecretKeys();
        _automation.Register<TInputLine>(provider);
        AutomationNode shown = Node(_first, "0");
        Assert.Equal(AutomationItemIdentity.Positional, shown.ItemIdentity);   // an empty key is none
        int asked = provider.Asked;
        Assert.NotEqual(0, asked);
        _first.PasswordChar = '*';
        Assert.All(Node(_first).DescendantsAndSelf(), n => Assert.True(n.DataKey == null && n.Evidence == null));
        AssertUnverifiable(shown, AutomationActions.Focus);
        Assert.Equal(asked, provider.Asked);
    }

    // ── from another thread ───────────────────────────────────────────────────

    [Fact]
    public async Task TheChecksAreMadeWhenTheLoopDeliversTheAction()
    {
        Orders list = KeyedList(A, B, C);
        AutomationNode b = Node(list, "1");
        Task<AutomationResult> done = _automation.PerformVerifiedAsync(b, AutomationActions.Invoke);
        list.Set(B, A, C);
        _app.Pump();
        AutomationNode now = Node(list, "1");                       // everything on this thread before the first await
        using var stop = new CancellationTokenSource();
        Task<AutomationResult> canceled = _automation.PerformVerifiedAsync(now, AutomationActions.Invoke, null, stop.Token);
        stop.Cancel();
        _app.Pump();

        Assert.Equal(AutomationStatus.Stale, (await done.WaitAsync(TimeSpan.FromSeconds(10))).Status);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Empty(list.Opened);
        await Assert.ThrowsAsync<ArgumentNullException>(() => _automation.PerformVerifiedAsync(null!, AutomationActions.Focus));
    }
}
