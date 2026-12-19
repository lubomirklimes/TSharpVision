// TV20-R4b.3: contracts of the public API that no other test holds: limits, counts, roles, states, registration,
// unsupported actions, immutability, and that no limit ever turns "not known" into "not there" or "the only one".
#pragma warning disable TSVAUTO001
using System;
using System.Collections.Generic;
using System.Linq;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;
using Match = TSharpVision.Automation.AutomationMatchStatus;

namespace TSharpVision.Tests.Automation;

[Collection("NonParallel")]
public sealed class AutomationContractTests : IDisposable
{
    private readonly DriverScope _driver = new(100, 40);
    private readonly TProgram _app;
    private readonly TAutomation _automation;
    private readonly TWindow _window = new(new TRect(1, 1, 90, 36), "Main", Views.wnNoNumber);

    public AutomationContractTests()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        _app = new TProgram();
        _automation = new TAutomation(_app);
        _app.DeskTop!.Insert(_window);
    }

    public void Dispose()
    {
        _app.ShutDown();
        TEventQueue.ClearPosted();
        _driver.Dispose();
    }

    private T Add<T>(T view, string? name = null, TGroup? owner = null) where T : TView
    {
        view.SetAutomationName(name);
        (owner ?? _window).Insert(view);
        return view;
    }

    private AutomationNode Node(TView view) => _automation.Capture(view).Root;

    private static TButton Button(string title, int y = 2) => new(new TRect(2, y, 16, y + 2), title, 200, 0);

    // ── snapshots ─────────────────────────────────────────────────────────────

    [Fact]
    public void TheCountIsThatOfAllNodesAndEachIsFoundByItsIdentity()
    {
        Add(new TRadioButtons(new TRect(2, 5, 20, 7), new TSItem("A", new TSItem("B", null))));
        AutomationSnapshot snapshot = _automation.Capture();
        AutomationNode[] nodes = snapshot.Root.DescendantsAndSelf().ToArray();
        Assert.Equal(nodes.Length, snapshot.Count);
        Assert.All(nodes, n => Assert.Same(n, snapshot.Find(n.Id)));
        Assert.All(nodes.Skip(1), n => Assert.Contains(n, n.Parent!.Children));
        Assert.Null(snapshot.Root.Parent);
        Assert.Null(snapshot.Find(new AutomationId(long.MaxValue)));
        Assert.Null(snapshot.Find(new AutomationId(snapshot.Root.Id.View, "none")));
    }

    [Fact]
    public void ASnapshotDoesNotFollowTheProgramAndCannotBeChanged()
    {
        TInputLine line = Add(new TInputLine(new TRect(2, 5, 20, 6), 20), "line");
        var radio = Add(new TRadioButtons(new TRect(2, 7, 20, 9), new TSItem("A", new TSItem("B", null))));
        line.SetData("before");
        AutomationSnapshot snapshot = _automation.Capture();
        string text = Text(snapshot);
        line.SetData("after");
        line.SetAutomationName("other");
        radio.Press(1);
        _window.Remove(radio);
        _automation.MaxDepth = 1;
        _automation.Capture();
        Assert.Equal(text, Text(snapshot));
        Assert.All(snapshot.Root.DescendantsAndSelf(), n =>
            Assert.False(n.Children is IList<AutomationNode> { IsReadOnly: false } and not AutomationNode[]));

        static string Text(AutomationSnapshot s) => string.Join("\n", s.Root.DescendantsAndSelf().Select(n =>
            $"{n}|{n.Value}|{n.AssignedName}|{n.States}|{n.Actions}|{n.ItemCount}|{n.HelpContext}|{n.Children.Count}|{n.Parent}"));
    }

    [Fact]
    public void ABuilderKeptByAProviderChangesNoSnapshot()
    {
        var provider = new Keeps();
        _automation.Register<TStaticText>(provider);
        TStaticText view = Add(new TStaticText(new TRect(2, 2, 20, 3), "x"));
        AutomationNode node = Node(view);
        Assert.Equal((null, "1"), (provider.Node!.ItemKey, provider.Item!.ItemKey));
        Assert.Equal((node.Id, "1"), (node.Children[0].Id.Owner, node.Children[0].Id.Item));
        provider.Node.Name = "changed";
        provider.Item.Value = "changed";
        provider.Item.AddItem("2", AutomationRole.Text, "late");
        provider.Node.AddItem("3", AutomationRole.Text, "late");
        Assert.Equal(("name", 1), (node.Name, node.Children.Count));
        Assert.Null(node.Children[0].Value);
        Assert.Empty(node.Children[0].Children);
    }

    private sealed class Keeps : AutomationProvider
    {
        public AutomationNodeBuilder? Node, Item;
        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            node.Name = "name";
            Node = node;
            Item = node.AddItem("1", AutomationRole.Text, "one");
        }
    }

    // ── limits ────────────────────────────────────────────────────────────────

    [Fact]
    public void TheDefaultsAreAsDocumentedAndEachLimitIsSaid()
    {
        Assert.Equal((200, 64, 10_000, false), (_automation.MaxItemsPerCollection, _automation.MaxDepth, _automation.MaxNodes, _automation.IncludeHidden));
        for (int i = 0; i < 5; i++) Add(Button("B" + i, 2 + (i * 2)), "b" + i);
        AutomationSnapshot all = _automation.Capture();
        Assert.False(all.IsTruncated);
        for (int nodes = 1; nodes <= all.Count + 1; nodes++)
        {
            _automation.MaxNodes = nodes;
            AutomationSnapshot some = _automation.Capture();
            Assert.Equal(Math.Min(nodes, all.Count), some.Count);
            Assert.Equal(nodes < all.Count, some.IsTruncated);
            Assert.Equal(nodes < all.Count, some.Root.DescendantsAndSelf().Any(n => n.Has(AutomationStates.Truncated)));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void ALimitBelowOneLeavesOneAndTheDepthOnlyTheRootWithItsItems(int limit)
    {
        Add(Button("OK"));
        _automation.MaxNodes = limit;
        Assert.Equal(1, _automation.Capture().Count);
        _automation.MaxNodes = 100;
        _automation.MaxItemsPerCollection = limit;
        TRadioButtons radio = Add(new TRadioButtons(new TRect(2, 5, 20, 7), new TSItem("A", new TSItem("B", null))));
        Assert.Equal("A", Assert.Single(Node(radio).Children).Name);
        _automation.MaxDepth = limit;
        AutomationSnapshot snapshot = _automation.Capture(_window);
        Assert.Empty(snapshot.Root.Children);
        Assert.True(snapshot.IsTruncated);
        Assert.Single(Node(radio).Children);
    }

    [Fact]
    public void AnItemWithSomethingMissingBelowItMakesTheSnapshotTruncated()
    {
        _automation.Register<TStaticText>(new Nested());
        TStaticText view = Add(new TStaticText(new TRect(2, 2, 20, 3), "x"), "part");
        AutomationSnapshot snapshot = _automation.Capture(view);
        Assert.True(snapshot.IsTruncated);
        Assert.False(snapshot.Root.Has(AutomationStates.Truncated));          // said where it is
        Assert.True(snapshot.Root.Children[0].Children[0].Has(AutomationStates.Truncated));
        Assert.Equal(Match.Incomplete, snapshot.Resolve(new() { Name = "c" }).Status);
    }

    private sealed class Nested : AutomationProvider
    {
        public override void Describe(TView view, AutomationNodeBuilder node) =>
            node.AddItem("a", AutomationRole.TreeItem, "a")!.AddItem("b", AutomationRole.TreeItem, "b")!.States |= AutomationStates.Truncated;
    }

    [Theory]
    [InlineData(2, null, Match.NotFound)]
    [InlineData(3, null, Match.Incomplete)]       // it stopped at the limit and does not say whether there are more
    [InlineData(3, 3L, Match.NotFound)]
    [InlineData(3, 4L, Match.Incomplete)]
    [InlineData(4, null, Match.Incomplete)]
    public void AProviderThatStopsAtTheLimitWithoutACountMayHaveMore(int items, long? count, Match expected)
    {
        _automation.Register<TStaticText>(new Some(items, count));
        Add(new TStaticText(new TRect(2, 2, 20, 3), "x"), "part");
        _automation.MaxItemsPerCollection = 3;
        Assert.Equal(expected, _automation.Capture().Resolve(new() { Name = "none", Within = new() { AssignedName = "part" } }).Status);
    }

    [Theory]
    [InlineData(true, null, Match.Incomplete)]
    [InlineData(false, null, Match.Incomplete)]
    [InlineData(true, 6L, Match.Incomplete)]
    [InlineData(true, -1L, Match.Incomplete)]     // it takes the count of the control away
    [InlineData(false, 3L, Match.NotFound)]
    public void TheCountOfTheControlIsNotThatOfAProviderThatAddsItems(bool baseFirst, long? count, Match expected)
    {
        _automation.Register<TRadioButtons>(new Adding(baseFirst, count));
        Add(new TRadioButtons(new TRect(2, 5, 20, 7), new TSItem("A", null)), "radio");
        _automation.MaxItemsPerCollection = 3;
        AutomationSnapshot ui = _automation.Capture();
        Assert.Equal(expected, ui.Resolve(new() { Role = AutomationRole.Text, Name = "none", Within = new() { AssignedName = "radio" } }).Status);
    }

    // Adds up to five items of its own to those of the control, as many as there is room for.
    private sealed class Adding(bool baseFirst, long? count) : BuiltInAutomationProvider
    {
        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            if (baseFirst) base.Describe(view, node);
            for (int i = 0; i < (baseFirst ? 5 : 2); i++)
                if (node.AddItem("own" + i, AutomationRole.Text, "Same") == null) break;
            if (!baseFirst) base.Describe(view, node);
            if (count != null) node.ItemCount = count < 0 ? null : count;
        }
    }

    // A list whose texts are cut at a number of cells, as those of the framework are.
    private sealed class LongTexts(string text) : TListViewer(new TRect(2, 5, 20, 9), 1, null!, null!)
    {
        public override string GetText(int item, int maxLen) => CellText.Truncate(text, maxLen);
    }

    [Theory]
    [InlineData("ab\t", 60)]                                       // cut long before 255 characters
    [InlineData("\u65e5", 130)]
    [InlineData("\t", 40)]
    public void AListTextCutByItsWidthMayBeTheOneSearchedFor(string part, int times)
    {
        string text = string.Concat(Enumerable.Repeat(part, times));
        var list = new LongTexts(text);
        Add(list, "list");
        list.SetRange(1);
        AutomationNode item = _automation.Capture(list).Root.Children.Single();
        Assert.True(item.Name!.Length < text.Length);
        Match Find(string name) => _automation.Capture().Resolve(new() { Name = name, Role = AutomationRole.ListItem, Within = new() { AssignedName = "list" } }).Status;
        Assert.Equal(Match.Incomplete, Find(text));
        Assert.Equal(Match.NotFound, Find("x" + text));
    }

    private sealed class Some(int items, long? count) : AutomationProvider
    {
        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            Assert.Equal(3, node.MaxItems);
            for (int i = 0; i < items; i++)
                if (node.AddItem(i.ToString(), AutomationRole.ListItem, "i" + i) == null) break;
            node.ItemCount = count;
        }
    }

    [Fact]
    public void AControlOfTheFrameworkAtTheLimitKnowsThatItIsComplete()
    {
        _automation.Register<TRadioButtons>(new BuiltInAutomationProvider());
        _automation.Register<TMenuBar>(new BuiltInAutomationProvider());
        Add(new TRadioButtons(new TRect(2, 5, 20, 7), new TSItem("A", new TSItem("B", null))), "radio");
        Add(new TMenuBar(new TRect(0, 0, 40, 1), new TMenu(new TMenuItem("A", 201, 0, 0, null, new TMenuItem("B", 202, 0)))), "menu");
        _automation.MaxItemsPerCollection = 2;
        foreach (string name in new[] { "radio", "menu" })
            Assert.Equal(Match.NotFound, _automation.Capture().Resolve(new() { Name = "C", Within = new() { AssignedName = name } }).Status);
    }

    // ── properties, roles and states ──────────────────────────────────────────

    [Fact]
    public void TheHelpContextIsThatOfTheViewOrTheMenuEntry()
    {
        TButton button = Add(Button("OK"));
        button.helpCtx = 4711;
        TMenuBar menu = Add(new TMenuBar(new TRect(0, 0, 40, 1), new TMenu(new TMenuItem("A", 201, 0, 42))));
        Assert.Equal(4711, Node(button).HelpContext);
        Assert.Equal(42, Node(menu).Children.Single().HelpContext);
        Assert.Equal(Views.hcNoContext, Node(Add(Button("B", 5))).HelpContext);
    }

    [Fact]
    public void BarsAndTextsHaveTheirRolesAndValuesAndOnlyTheActionsTheyCanDo()
    {
        var bar = Add(new TScrollBar(new TRect(60, 2, 61, 12)));
        bar.SetParams(30, 0, 100, 10, 1);
        Assert.Equal((AutomationRole.ScrollBar, "30"), (Node(bar).Role, Node(bar).Value));
        var progress = Add(new TProgressBar(new TRect(2, 20, 30, 21), 0, 200) { Value = 50 });
        Assert.Equal((AutomationRole.ProgressBar, "25%"), (Node(progress).Role, Node(progress).Value));
        Assert.False(Node(progress).Has(AutomationStates.Indeterminate));
        progress.IsIndeterminate = true;
        Assert.True(Node(progress).Has(AutomationStates.Indeterminate));
        Assert.Null(Node(progress).Value);
        var group = Add(new TGroup(new TRect(30, 2, 50, 8)));
        Assert.Equal(AutomationRole.Group, Node(group).Role);
        var editor = Add(new TEditor(new TRect(30, 10, 50, 15), null, null, null, 100));
        Assert.Equal(AutomationRole.Editor, Node(editor).Role);

        foreach (TView view in new TView[] { bar, progress, group, editor })
        {
            AutomationNode node = Node(view);
            Assert.Equal(AutomationActions.None, node.Actions & ~AutomationActions.Focus);
            foreach (AutomationActions action in Enum.GetValues<AutomationActions>().Where(a => a is not (AutomationActions.None or AutomationActions.Focus)))
                foreach (AutomationResult result in new[] { _automation.Perform(node.Id, action, "x"), _automation.PerformVerified(node, action, "x") })
                    Assert.Equal(AutomationStatus.Unsupported, result.Status);
        }
        Assert.Equal(30, bar.value);
    }

    [Fact]
    public void ACheckBoxWithSeveralStatesTellsItsStateAndTogglesThroughThem()
    {
        var boxes = Add(new TMultiCheckBoxes(new TRect(2, 5, 20, 7), new TSItem("A", new TSItem("B", null)), 3, TMultiCheckBoxes.cfTwoBits, " x?"));
        boxes.value = 0b10_00;
        AutomationNode node = Node(boxes);
        Assert.Equal(AutomationRole.CheckBoxGroup, node.Role);
        Assert.Equal(new[] { "0", "2" }, node.Children.Select(n => n.Value));
        Assert.Equal(new[] { false, true }, node.Children.Select(n => n.Has(AutomationStates.Checked)));
        var seen = new HashSet<string>();
        for (int i = 0; i < 3; i++)
        {
            Assert.True(_automation.Perform(node.Children[0].Id, AutomationActions.Toggle).Succeeded);
            seen.Add(Node(boxes).Children[0].Value!);
        }
        Assert.Equal(new[] { "0", "1", "2" }, seen.Order());
        Assert.Equal("2", Node(boxes).Children[1].Value);          // the other one is left alone
        Assert.Equal(AutomationStatus.Unsupported, _automation.Perform(node.Children[0].Id, AutomationActions.Select).Status);
    }

    // ── registration ──────────────────────────────────────────────────────────

    [Fact]
    public void AProviderIsRegisteredOnceForAViewTypeAndCanBeTakenAway()
    {
        var provider = new Keeps();
        TStaticText view = Add(new TStaticText(new TRect(2, 2, 20, 3), "x"));
        _automation.Register(typeof(TStaticText), provider);
        Assert.Throws<InvalidOperationException>(() => _automation.Register<TStaticText>(new Keeps()));
        Assert.Throws<ArgumentException>(() => _automation.Register(typeof(string), provider));
        Assert.Throws<ArgumentNullException>(() => _automation.Register(null!, provider));
        Assert.Throws<ArgumentNullException>(() => _automation.Register<TView>(null!));
        AutomationNode mine = Node(view);
        Assert.Equal("name", mine.Name);
        Assert.False(_automation.Unregister(typeof(TView)));       // exactly the type
        Assert.True(_automation.Unregister(typeof(TStaticText)));
        Assert.False(_automation.Unregister(typeof(TStaticText)));
        Assert.Equal("x", Node(view).Name);
        // The item belonged to the description that is gone, and had no key that could be compared.
        Assert.Equal(AutomationStatus.Unsupported, _automation.PerformVerified(mine.Children[0], AutomationActions.Select).Status);
    }

    // ── limits and selectors ──────────────────────────────────────────────────

    /// <summary>
    /// The one rule of Resolve: with any limits it answers as without them, or says that it cannot tell. Every selector that
    /// can be made of the nodes there are, and some for nodes there are not, is asked under many limits.
    /// </summary>
    [Fact]
    public void NoLimitTurnsNotKnownIntoAbsentOrIntoTheOnlyOne()
    {
        static TMenuItem Entry(string name, TMenuItem? next = null) => new(name, 2100, 0, 0, null, next);
        var inner = new TMenu(Entry("Same", Entry("Deep")));
        Add(new TMenuBar(new TRect(0, 0, 40, 1), new TMenu(new TMenuItem("File", 0, new TMenu(new TMenuItem("More", 0, inner, 0, Entry("Same"))), 0, Entry("Last")))), "menu");
        var box = Add(new TGroupBox(new TRect(2, 2, 40, 12), "Box"), "box");
        Add(Button("Same"), "ok", box);
        Add(new TGroup(new TRect(2, 5, 30, 9)), "empty", box);
        Add(new TRadioButtons(new TRect(2, 13, 20, 16), new TSItem("A", new TSItem("Same", new TSItem("C", null)))), "radio");
        Add(new TCheckBoxes(new TRect(22, 13, 40, 16), new TSItem("A", new TSItem("Same", null))), "check");
        Add(new TComboBox(new TRect(2, 18, 30, 19), new[] { "One", "Same", "Three", "Four" }), "combo").SelectedIndex = 3;
        var root = new TNode("Root", new TNode("Same", new TNode("Leaf", null, null), new TNode("Second", null, null)), null);
        Add(new TOutline(new TRect(42, 2, 80, 12), null, null, root), "tree");
        Add(Button("Same", 20), "ok");
        Add(new TStaticText(new TRect(42, 14, 60, 15), "Same"), "text");

        AutomationSnapshot full = _automation.Capture();
        Assert.False(full.IsTruncated);
        var selectors = new List<AutomationSelector>();
        string?[] names = full.Root.DescendantsAndSelf().Select(n => n.Name).Append("Missing").Append(null).Distinct().ToArray();
        AutomationRole?[] roles = full.Root.DescendantsAndSelf().Select(n => (AutomationRole?)n.Role).Append(AutomationRole.Table).Append(null).Distinct().ToArray();
        string?[] scopes = { null, "menu", "box", "radio", "check", "combo", "tree", "empty", "missing" };
        foreach (string? scope in scopes)
        {
            AutomationSelector? within = scope == null ? null : new() { AssignedName = scope };
            foreach (int? ordinal in new int?[] { null, 0, 1, 2 })
            {
                foreach (string? name in names)
                    foreach (AutomationRole? role in roles)
                        if (name != null || role != null) selectors.Add(new() { Name = name, Role = role, Within = within, Ordinal = ordinal });
                foreach (string assigned in new[] { "ok", "text", "missing" }) selectors.Add(new() { AssignedName = assigned, Within = within, Ordinal = ordinal });
                foreach (string type in new[] { nameof(TButton), nameof(TMenuBar), "Missing" }) selectors.Add(new() { TypeName = type, Within = within, Ordinal = ordinal });
            }
        }
        AutomationMatch[] truth = selectors.Select(full.Resolve).ToArray();
        Assert.DoesNotContain(truth, m => m.Status == Match.Incomplete);

        int certain = 0, wrong = 0;
        string first = "";
        foreach ((int items, int depth, int nodes) in Limits(full.Count))
        {
            (_automation.MaxItemsPerCollection, _automation.MaxDepth, _automation.MaxNodes) = (items, depth, nodes);
            AutomationSnapshot some = _automation.Capture();
            Assert.Equal(some.Count < full.Count, some.IsTruncated);
            for (int i = 0; i < selectors.Count; i++)
            {
                AutomationMatch match = some.Resolve(selectors[i]);
                if (match.Status == Match.Incomplete) continue;
                certain++;
                // The first of several matches is not listed twice: Ambiguous is certain as soon as two are seen.
                if (match.Status == truth[i].Status && match.Node?.Id == truth[i].Node?.Id) continue;
                if (wrong++ == 0) first = $"items {items}, depth {depth}, nodes {nodes}: {selectors[i].Name}/{selectors[i].Role}/{selectors[i].AssignedName}/{selectors[i].TypeName} #{selectors[i].Ordinal} in {selectors[i].Within?.AssignedName}: {match}, not {truth[i]}";
            }
        }
        Assert.True(wrong == 0, $"{wrong} of {certain}: {first}");
        Assert.True(certain > 10_000, $"only {certain} answers");

        static IEnumerable<(int Items, int Depth, int Nodes)> Limits(int count)
        {
            for (int items = 1; items <= 5; items++)
                for (int depth = 1; depth <= 6; depth++) yield return (items, depth, 1000);
            for (int nodes = 1; nodes < count; nodes++) yield return (200, 64, nodes);
        }
    }
}
