// TV20-R4b.2: AutomationSnapshot.Resolve finds the one node that is meant, or says why it cannot; it never guesses.
#pragma warning disable TSVAUTO001
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;
using Match = TSharpVision.Automation.AutomationMatchStatus;

namespace TSharpVision.Tests.Automation;

[Collection("NonParallel")]
public sealed class AutomationSelectorTests : IDisposable
{
    private readonly DriverScope _driver = new(100, 40);
    private readonly TProgram _app;
    private readonly TAutomation _automation;
    private readonly TWindow _window;

    public AutomationSelectorTests()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        _app = new TProgram();
        _automation = new TAutomation(_app);
        _window = Window("Main", "main");
    }

    public void Dispose()
    {
        _app.ShutDown();
        TEventQueue.ClearPosted();
        _driver.Dispose();
    }

    private TWindow Window(string title, string? name = null)
    {
        var window = new TWindow(new TRect(1, 1, 70, 30), title, 0);
        window.SetAutomationName(name);
        _app.DeskTop!.Insert(window);
        return window;
    }

    private static T Add<T>(TGroup owner, T view, string? name = null) where T : TView
    {
        view.SetAutomationName(name);
        owner.Insert(view);
        return view;
    }

    private static TButton Button(string title) => new(new TRect(2, 2, 16, 4), title, 200, 0);

    private sealed class Relabeled(string title) : TButton(new TRect(2, 2, 16, 4), title, 200, 0)
    {
        public void Relabel(string text) => Title = text;
    }

    private AutomationMatch Resolve(AutomationSelector selector) => _automation.Capture().Resolve(selector);

    private void Expect(Match status, AutomationSelector selector)
    {
        AutomationMatch match = Resolve(selector);
        Assert.Equal(status, match.Status);
        Assert.Equal(status == Match.Found, match.IsFound);
        Assert.Equal(status == Match.Found, match.Node != null);
    }

    private void Finds(TView view, AutomationSelector selector)
    {
        AutomationMatch match = Resolve(selector);
        Assert.Equal(Match.Found, match.Status);
        Assert.Equal(_automation.Capture(view).Root.Id, match.Node!.Id);
    }

    private static AutomationSelector Named(string name, AutomationSelector? within = null) => new() { AssignedName = name, Within = within };

    // ── one level ─────────────────────────────────────────────────────────────

    [Fact]
    public void AnAssignedNameIsFoundWhenItIsUniqueAndNeverGuessedWhenItIsNot()
    {
        TButton ok = Add(_window, Button("OK"), "ok"), other = Add(_window, Button("OK"), "other");
        Finds(ok, Named("ok"));
        Expect(Match.NotFound, Named("OK"));                       // ordinal comparison
        Expect(Match.NotFound, Named("missing"));
        other.SetAutomationName("ok");
        Expect(Match.Ambiguous, Named("ok"));
        other.SetAutomationName(null);
        Finds(ok, Named("ok"));
        Assert.False(default(AutomationMatch).IsFound);
        Assert.Equal(Match.Incomplete, default(AutomationMatch).Status);   // claims nothing
        Assert.Equal("Incomplete", default(AutomationMatch).ToString());
        Assert.StartsWith("Found: ", Resolve(Named("ok")).ToString());
    }

    [Fact]
    public void MatchingDoesNotDependOnTheLanguageOfTheProgramOrTheCulture()
    {
        var button = Add(_window, new Relabeled("File"), "file.id");
        CultureInfo culture = CultureInfo.CurrentCulture;
        try
        {
            foreach ((string language, string title) in new[] { ("cs-CZ", "Soubor"), ("tr-TR", "Dosya"), ("de-DE", "Datei") })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language);
                button.Relabel(title);
                Finds(button, Named("file.id"));
                Finds(button, new() { Name = title });
                Expect(Match.NotFound, Named("FILE.ID"));
                Expect(Match.NotFound, Named("file.ıd"));
                Expect(Match.NotFound, Named("file.id\u200d"));      // a culture would ignore the joiner
            }
        }
        finally { CultureInfo.CurrentCulture = culture; }
    }

    [Fact]
    public void EveryCriterionMustMatch()
    {
        TButton save = Add(_window, Button("Save"), "save"), close = Add(_window, Button("Close"), "close");
        var input = Add(_window, new TInputLine(new TRect(2, 6, 20, 7), 20), "field");
        Finds(save, new() { AssignedName = "save", Role = AutomationRole.Button, Name = "Save", TypeName = nameof(TButton) });
        Finds(close, new() { Role = AutomationRole.Button, Name = "Close" });
        Finds(input, new() { TypeName = nameof(TInputLine) });
        Finds(input, new() { Role = AutomationRole.InputLine, Within = Named("main") });
        foreach (AutomationSelector wrong in new AutomationSelector[]
        {
            new() { AssignedName = "save", Role = AutomationRole.InputLine }, new() { AssignedName = "save", Name = "Close" },
            new() { AssignedName = "save", TypeName = nameof(TInputLine) }, new() { AssignedName = "close", Name = "Save" },
        }) Expect(Match.NotFound, wrong);
        Expect(Match.Ambiguous, new() { Role = AutomationRole.Button, TypeName = nameof(TButton) });
    }

    // ── scopes ────────────────────────────────────────────────────────────────

    [Fact]
    public void EqualLabelsInSeveralWindowsAreToldApartByTheirScope()
    {
        TWindow second = Window("Second", "second");
        TButton a = Add(_window, Button("OK")), b = Add(second, Button("OK"));
        var ok = new AutomationSelector { Role = AutomationRole.Button, Name = "OK" };
        Expect(Match.Ambiguous, ok);
        Finds(a, new() { Role = AutomationRole.Button, Name = "OK", Within = Named("main") });
        Finds(b, new() { Role = AutomationRole.Button, Name = "OK", Within = Named("second") });
        Finds(b, new() { Name = "OK", Within = new() { Role = AutomationRole.Window, Name = "Second" } });
    }

    [Fact]
    public void AScopeIsNotItsOwnMatchAndReachesAnyDepth()
    {
        TWindow window = Window("Outer", "outer");
        var group = Add(window, new TGroup(new TRect(1, 1, 50, 20)), "part");
        var inner = Add(group, new TGroup(new TRect(1, 1, 40, 18)), "part.inner");
        TButton button = Add(inner, Button("OK"), "ok");
        Finds(button, Named("ok", Named("outer")));
        Finds(button, Named("ok", Named("part.inner", Named("part", Named("outer")))));
        Expect(Match.NotFound, Named("outer", Named("outer")));
        Expect(Match.NotFound, Named("part", Named("part.inner")));  // not above it either
        Expect(Match.NotFound, Named("ok", Named("main")));          // it is in the other window

        // Without a scope the root itself counts.
        AutomationSnapshot snapshot = _automation.Capture(window);
        Assert.Same(snapshot.Root, snapshot.Resolve(Named("outer")).Node);
    }

    [Fact]
    public void TheOutcomeOfAScopeThatIsNotFoundIsPassedOn()
    {
        Window("Twin", "twin");
        Add(Window("Twin", "twin"), Button("OK"), "ok");
        Expect(Match.Ambiguous, Named("ok", Named("twin")));
        Expect(Match.NotFound, Named("ok", Named("missing")));
        Expect(Match.Ambiguous, Named("ok", new() { AssignedName = "missing", Within = Named("twin") }));
        // An ordinal on the scope is an explicit choice.
        Assert.Single(new[] { 0, 1 }, i => Resolve(Named("ok", new() { AssignedName = "twin", Ordinal = i })).IsFound);
    }

    [Fact]
    public void AnOrdinalCountsTheMatchesInSnapshotOrder()
    {
        TButton[] all = { Add(_window, Button("Go")), Add(_window, Button("Stop")), Add(_window, Button("Go")), Add(_window, Button("Go")) };
        AutomationSnapshot snapshot = _automation.Capture();
        AutomationNode[] expected = snapshot.Root.DescendantsAndSelf().Where(n => n.Name == "Go").ToArray();
        Assert.Equal(3, expected.Length);
        for (int i = 0; i < 3; i++)
            Assert.Same(expected[i], snapshot.Resolve(new() { Name = "Go", Ordinal = i }).Node);
        Finds(all[2], new() { Name = "Go", Ordinal = 1 });
        Expect(Match.NotFound, new() { Name = "Go", Ordinal = 3 });
        Expect(Match.NotFound, new() { Name = "Go", Ordinal = int.MaxValue });
        _window.Remove(all[0]);
        Finds(all[3], new() { Name = "Go", Ordinal = 1 });          // which is why it is the least stable choice
    }

    // ── invalid selectors ─────────────────────────────────────────────────────

    public static TheoryData<string, AutomationSelector> Invalid => new()
    {
        { "nothing", new() },
        { "only an ordinal", new() { Ordinal = 0 } },
        { "only a scope", new() { Within = Named("main") } },
        { "empty name", Named("") },
        { "blank name", Named("  ") },
        { "empty type", new() { TypeName = "" } },
        { "empty key", new() { DataKey = "", Within = Named("main") } },
        { "negative ordinal", new() { AssignedName = "main", Ordinal = -1 } },
        { "key without scope", new() { DataKey = "secret-key" } },
        { "key with ordinal", new() { DataKey = "secret-key", Ordinal = 0, Within = Named("main") } },
        { "key with assigned name", new() { DataKey = "secret-key", AssignedName = "x", Within = Named("main") } },
        { "invalid scope", Named("main", new() { Ordinal = -5, AssignedName = "secret-key" }) },
        { "invalid scope of a missing one", Named("x", Named("missing", new())) },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public void AnInvalidSelectorIsAnErrorThatDoesNotQuoteIt(string what, AutomationSelector selector)
    {
        ArgumentException error = Assert.Throws<ArgumentException>(() => Resolve(selector));
        Assert.Equal("selector", error.ParamName);
        Assert.False(error.ToString().Contains("secret-key"), what);
    }

    [Fact]
    public void NestingIsLimitedWithoutRecursion()
    {
        Assert.Throws<ArgumentNullException>(() => Resolve(null!));
        AutomationSelector Nest(int count)
        {
            AutomationSelector selector = Named("main");
            for (int i = 1; i < count; i++) selector = Named("x", selector);
            return selector;
        }
        Expect(Match.NotFound, Nest(32));
        Assert.Throws<ArgumentException>(() => Resolve(Nest(33)));
        Assert.Throws<ArgumentException>(() => Resolve(Nest(200_000)));
    }

    [Fact]
    public void AnEmptyDisplayedNameCanBeAskedFor()
    {
        TButton blank = Add(_window, Button(""));
        Finds(blank, new() { Role = AutomationRole.Button, Name = "" });
    }

    // ── truncated snapshots ───────────────────────────────────────────────────

    [Fact]
    public void WithNodesMissingNothingIsUniqueAndNothingIsAbsent()
    {
        TButton ok = Add(_window, Button("OK"), "ok");
        for (int i = 0; i < 20; i++) Add(_window, Button("B" + i));
        int all = _automation.Capture().Root.DescendantsAndSelf().Count();
        var statuses = new List<Match>();
        for (int limit = 1; limit <= all; limit++)
        {
            _automation.MaxNodes = limit;
            AutomationSnapshot snapshot = _automation.Capture();
            Match status = snapshot.Resolve(Named("ok")).Status;
            Assert.Equal(limit < all ? Match.Incomplete : Match.Found, status);
            Assert.Equal(limit < all, snapshot.IsTruncated);
            Assert.Equal(limit < all ? Match.Incomplete : Match.NotFound, snapshot.Resolve(Named("missing")).Status);
            Assert.NotEqual(Match.NotFound, snapshot.Resolve(new() { AssignedName = "ok", Ordinal = 0 }).Status);
        }
        Finds(ok, Named("ok"));
    }

    [Fact]
    public void AnOrdinalIsFoundOnlyWhenNothingBeforeItIsMissing()
    {
        // The nested group is cut off by the depth limit. What stands before it is certain, what follows is not.
        TWindow window = Window("W", "w");
        Add(window, Button("Go"));
        Add(Add(window, new TGroup(new TRect(1, 1, 40, 10))), Button("Go"));
        Add(window, Button("Go"));
        _automation.MaxDepth = 1;
        AutomationSnapshot snapshot = _automation.Capture(window);
        Assert.Equal(Match.Found, snapshot.Resolve(new() { Name = "Go", Ordinal = 0 }).Status);
        Assert.Equal(Match.Incomplete, snapshot.Resolve(new() { Name = "Go", Ordinal = 1 }).Status);
        Assert.Equal(Match.Ambiguous, snapshot.Resolve(new() { Name = "Go" }).Status);      // two are enough to know
        Assert.Equal(Match.Incomplete, snapshot.Resolve(new() { TypeName = "TFoo" }).Status);
        _automation.MaxDepth = 64;
        Assert.Equal(Match.Found, _automation.Capture(window).Resolve(new() { Name = "Go", Ordinal = 2 }).Status);
    }

    [Fact]
    public void WhatIsMissingElsewhereDoesNotMatterToAScope()
    {
        TWindow small = Window("Small", "small");
        TButton button = Add(small, Button("OK"), "ok");
        Add(Add(_window, new TGroup(new TRect(1, 1, 40, 10))), Button("OK"), "ok");
        _automation.MaxDepth = 3;                                  // the program, its desktop, a window, its controls
        Expect(Match.Incomplete, Named("ok"));
        Expect(Match.Incomplete, Named("ok", Named("small")));     // even the scope's name may exist twice
        AutomationSnapshot window = _automation.Capture(small);
        Assert.Equal(_automation.Capture(button).Root.Id, window.Resolve(Named("ok")).Node!.Id);
    }

    [Fact]
    public void ListsBeyondTheirLimitHideOnlyWhatTheyCanContain()
    {
        var box = Add(_window, new TCheckBoxes(new TRect(2, 6, 30, 12), new TSItem("One", new TSItem("Two", new TSItem("Three", null)))), "boxes");
        TButton ok = Add(_window, Button("OK"), "ok");
        _automation.MaxItemsPerCollection = 2;
        Assert.True(_automation.Capture().IsTruncated);
        Finds(box, Named("boxes"));                                // items have no assigned names
        Finds(ok, new() { Role = AutomationRole.Button, Name = "OK", Within = Named("main") });
        Finds(ok, new() { TypeName = nameof(TButton), Name = "OK" });
        Expect(Match.Incomplete, new() { Name = "Three", Within = Named("main") });
        Expect(Match.Incomplete, new() { Name = "Two", Within = Named("main") });
        Expect(Match.Incomplete, new() { Role = AutomationRole.CheckBox, Name = "Two", Within = Named("boxes") });
        Expect(Match.NotFound, new() { Role = AutomationRole.Button, Name = "Two", Within = Named("main") });
    }

    // ── items: keys and windows of long lists ─────────────────────────────────

    private sealed record Order(string? Id, string Text);

    private sealed class Orders : TListViewer
    {
        public List<Order> Data { get; }

        public Orders(IEnumerable<Order> data) : base(new TRect(2, 8, 30, 13), 1, null, null)
        {
            Data = data.ToList();
            SetRange(Data.Count);
        }

        public override string GetText(int item, int maxChars) => (uint)item < (uint)Data.Count ? Data[item].Text[..Math.Min(maxChars, Data[item].Text.Length)] : "";
    }

    private sealed class OrderKeys : BuiltInAutomationProvider
    {
        public override string? GetDataKey(TView view, string item) =>
            view is Orders list && int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out int i) && i < list.Data.Count
                ? list.Data[i].Id : null;
    }

    private Orders List(string name, params Order[] data)
    {
        _automation.Unregister(typeof(Orders));
        _automation.Register<Orders>(new OrderKeys());
        return Add(_window, new Orders(data), name);
    }

    private static AutomationSelector Key(string key, string list) => new() { DataKey = key, Within = Named(list) };

    [Fact]
    public void ADataKeyIsFoundOnlyInTheViewItBelongsTo()
    {
        List("orders", new("1", "Same"), new("2", "Same"), new(null, "No key"));
        List("invoices", new("1", "Same"), new("3", "Same"));
        AutomationMatch match = Resolve(Key("2", "orders"));
        Assert.Equal("1", match.Node!.Id.Item);
        Assert.Equal("2", match.Node.DataKey);
        Assert.NotEqual(Resolve(Key("1", "orders")).Node!.Id, Resolve(Key("1", "invoices")).Node!.Id);
        Expect(Match.NotFound, Key("1", "main"));                  // the window has no items of its own
        Expect(Match.NotFound, Key("2", "invoices"));
        FindsSame(new() { DataKey = "2", Role = AutomationRole.ListItem, Name = "Same", TypeName = nameof(Orders), Within = Named("orders") });
        Expect(Match.NotFound, new() { DataKey = "2", Name = "Other", Within = Named("orders") });
        Expect(Match.Ambiguous, new() { Name = "Same", Within = Named("orders") });

        void FindsSame(AutomationSelector s) => Assert.Equal(match.Node!.Id, Resolve(s).Node!.Id);
    }

    [Fact]
    public void ASharedKeyIsAmbiguousAndAnItemWithoutKeyIsNotTakenForOne()
    {
        List("orders", new("1", "A"), new("2", "B"), new("1", "C"));
        Expect(Match.Ambiguous, Key("1", "orders"));
        Assert.Equal("B", Resolve(Key("2", "orders")).Node!.Name);
        Expect(Match.NotFound, Key("missing", "orders"));
        Expect(Match.Ambiguous, new() { DataKey = "1", Name = "C", Within = Named("orders") });    // the key names neither
    }

    [Fact]
    public void AKeyOutsideTheListedPartOfALongListIsNotAbsent()
    {
        Orders list = List("orders", Enumerable.Range(0, 5000).Select(i => new Order("k" + i, "Order " + i)).ToArray());
        TButton ok = Add(_window, Button("OK"), "ok");
        Assert.True(Resolve(Key("k1", "orders")).IsFound);
        Expect(Match.Incomplete, Key("k4000", "orders"));
        Expect(Match.Incomplete, new() { Name = "Order 4000", Within = Named("orders") });
        Expect(Match.Incomplete, new() { Name = "Order 1", Within = Named("orders") });       // a later one may be called so too
        Finds(ok, new() { Role = AutomationRole.Button, Within = Named("main") });
        Finds(list, Named("orders"));
        list.FocusItem(4000);
        AutomationMatch match = Resolve(Key("k4000", "orders"));
        Assert.Equal("4000", match.Node!.Id.Item);
        Assert.True(_automation.PerformVerified(match.Node, AutomationActions.Select).Succeeded);
    }

    private sealed class Partial : AutomationProvider
    {
        public bool ByState;

        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            node.Role = AutomationRole.ListBox;
            node.AddItem("0", AutomationRole.ListItem, "First");
            if (ByState) node.States |= AutomationStates.Truncated;
            else node.ItemCount = 2;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AProviderThatListsOnlyAPartIsBelieved(bool byState)
    {
        _automation.Register<TStaticText>(new Partial { ByState = byState });
        Add(_window, new TStaticText(new TRect(2, 2, 20, 3), "x"), "part");
        Expect(Match.Incomplete, new() { Name = "Second", Within = Named("part") });
        Expect(Match.Incomplete, new() { Name = "First", Within = Named("part") });
        // The one it left out may stand before it.
        Expect(Match.Incomplete, new() { Name = "First", Ordinal = 0, Within = Named("part") });
        Expect(Match.Found, Named("part"));
        // Not known which roles its other items have.
        Expect(Match.Incomplete, new() { Role = AutomationRole.Button, Within = Named("part") });
    }

    // Sets its count before the built-in description runs, which has none to add.
    private sealed class CountsFirst(long count = 50) : BuiltInAutomationProvider
    {
        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            node.ItemCount = count;
            node.AddItem("0", AutomationRole.ListItem, "First");
            base.Describe(view, node);
        }
    }

    [Fact]
    public void ACountSetBeforeTheBuiltInDescriptionIsTheProvidersToo()
    {
        _automation.Register<TStaticText>(new CountsFirst());
        Add(_window, new TStaticText(new TRect(2, 2, 20, 3), "x"), "part");
        Assert.Equal(50, Resolve(Named("part")).Node!.ItemCount);
        Expect(Match.Incomplete, new() { Name = "First", Within = Named("part") });
        Expect(Match.Incomplete, new() { Name = "Second", Within = Named("part") });
    }

    [Theory]
    [InlineData(50)]
    [InlineData(2)]    // as many as the control has
    public void ProviderItemsBesideThoseOfTheControlMayNotAllBeListed(long count)
    {
        List("orders", new("1", "A"), new("2", "B"));
        _automation.Unregister(typeof(Orders));
        _automation.Register<Orders>(new CountsFirst(count));
        Expect(Match.Incomplete, new() { Name = "Second", Within = Named("orders") });
        Expect(Match.Incomplete, new() { Name = "A", Within = Named("orders") });
    }

    [Fact]
    public void ATextThatMayHaveBeenCutIsNotTakenForTheWholeName()
    {
        string text = new string('x', 300);
        List("orders", new("1", text), new("2", "B"));
        Expect(Match.Incomplete, new() { Name = text, Within = Named("orders") });
        Expect(Match.Incomplete, new() { DataKey = "1", Name = text, Within = Named("orders") });
        Expect(Match.Found, new() { DataKey = "1", Within = Named("orders") });
        Expect(Match.Found, new() { DataKey = "2", Name = "B", Within = Named("orders") });
    }

    [Fact]
    public void ASharedKeyWithTheWholeNameOfACutTextIsNotAbsent()
    {
        string text = new string('x', 300);
        List("orders", new("1", text), new("1", text + "y"));
        Expect(Match.Ambiguous, new() { DataKey = "1", Within = Named("orders") });
        Expect(Match.Incomplete, new() { DataKey = "1", Name = text, Within = Named("orders") });
        Expect(Match.NotFound, new() { DataKey = "2", Name = text, Within = Named("orders") });
    }

    private sealed class HidesParts : AutomationProvider
    {
        public bool Tells;

        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            node.IncludeSubviews = false;
            if (Tells) node.States |= AutomationStates.Truncated;
        }
    }

    [Theory]
    [InlineData(false, Match.NotFound)]                             // parts of a control
    [InlineData(true, Match.Incomplete)]
    public void SubviewsAProviderLeavesOutAreAbsentUnlessItSaysOtherwise(bool tells, Match expected)
    {
        _automation.Register<TGroup>(new HidesParts { Tells = tells });
        _automation.Register<TWindow>(new BuiltInAutomationProvider());
        _automation.Register<TDeskTop>(new BuiltInAutomationProvider());
        _automation.Register<TProgram>(new BuiltInAutomationProvider());
        Add(Add(_window, new TGroup(new TRect(1, 1, 40, 10)), "part"), Button("OK"), "ok");
        Expect(expected, Named("ok", Named("part")));
        Expect(expected, Named("ok"));
    }

    [Fact]
    public void AnOpenDropdownListsWholeTextsAlthoughItDrawsThemCut()
    {
        string one = new string('x', 90) + "1", two = new string('x', 90) + "2";
        var combo = Add(_window, new TComboBox(new TRect(2, 6, 30, 7), new[] { one, two }), "combo");
        AutomationSnapshot? open = null;
        combo.Select();
        _app.Post(() =>
        {
            open = _automation.Capture();
            (TView.ModalTopView as TGroup)!.EndModal(Views.cmCancel);
        });
        combo.OpenDropDown();
        AutomationMatch match = open!.Resolve(new() { Name = two, Within = new() { Role = AutomationRole.ListBox } });
        Assert.Equal("1", match.Node!.Id.Item);
    }

    // ── trees and menus ───────────────────────────────────────────────────────

    [Fact]
    public void TheChildrenOfACollapsedTreeItemAreNotAbsent()
    {
        var root = new TNode("Root", new TNode("Child", null, null), null, false);
        var tree = Add(_window, new TOutline(new TRect(2, 8, 30, 13), null, null, root), "tree");
        AutomationSelector child = new() { Role = AutomationRole.TreeItem, Name = "Child", Within = Named("tree") };
        Expect(Match.Incomplete, child);
        Expect(Match.NotFound, new() { Role = AutomationRole.Button, Within = Named("tree") });
        root.expanded = true;
        tree.Update();
        Expect(Match.Found, child);
        Expect(Match.NotFound, new() { Role = AutomationRole.TreeItem, Name = "Nephew", Within = Named("tree") });
    }

    // ── time ──────────────────────────────────────────────────────────────────

    [Fact]
    public void AResolvedNodeGoesStaleAndTheNextCaptureFindsTheNameAgain()
    {
        TButton first = Add(_window, Button("OK"), "ok");
        AutomationSnapshot before = _automation.Capture();
        AutomationNode old = before.Resolve(Named("ok")).Node!;
        _window.Remove(first);
        TButton second = Add(_window, Button("OK"), "ok");         // the dialog was built anew

        Assert.Same(old, before.Resolve(Named("ok")).Node);        // the old snapshot is not refreshed
        Assert.Equal(AutomationStatus.Stale, _automation.PerformVerified(old, AutomationActions.Focus).Status);
        AutomationNode now = _automation.Capture().Resolve(Named("ok")).Node!;
        Assert.NotEqual(old.Id, now.Id);
        Assert.True(_automation.PerformVerified(now, AutomationActions.Focus).Succeeded);
        Assert.True((second.state & Views.sfFocused) != 0);
    }

    [Fact]
    public void ANameIsNoProofOfAnItemAndAKeyIsVerifiedAgain()
    {
        Orders list = List("orders", new("1", "A"), new("2", "B"));
        AutomationNode b = Resolve(Key("2", "orders")).Node!;
        list.Data.Reverse();
        Assert.Equal(AutomationStatus.Stale, _automation.PerformVerified(b, AutomationActions.Select).Status);
        Assert.Equal("0", Resolve(Key("2", "orders")).Node!.Id.Item);

        AutomationNode byText = _automation.Capture().Resolve(new() { Name = "A", Within = Named("orders") }).Node!;
        Assert.Equal("1", byText.DataKey);
        _automation.Unregister(typeof(Orders));
        AutomationNode unkeyed = Resolve(new() { Name = "A", Within = Named("orders") }).Node!;
        Assert.Equal(AutomationStatus.Unsupported, _automation.PerformVerified(unkeyed, AutomationActions.Select).Status);
    }

    [Fact]
    public void AHiddenViewCountsAsAbsentUnlessHiddenViewsAreCaptured()
    {
        TButton button = Add(_window, Button("OK"), "ok");
        button.Hide();
        Expect(Match.NotFound, Named("ok"));
        _automation.IncludeHidden = true;
        Finds(button, Named("ok"));
    }

    // ── privacy ───────────────────────────────────────────────────────────────

    [Fact]
    public void AMaskedInputIsFoundByItsNameAndNothingTellsItsText()
    {
        const string secret = "hunter2";
        var password = Add(_window, new TInputLine(new TRect(2, 6, 20, 7), 30) { PasswordChar = '*' }, "login.password");
        password.SetData(secret);
        Finds(password, Named("login.password"));
        foreach (AutomationSelector probe in new AutomationSelector[]
        {
            new() { Name = secret }, Named(secret), new() { TypeName = secret },
            new() { DataKey = secret, Within = Named("login.password") }, new() { Name = secret, Within = Named("login.password") },
        }) Expect(Match.NotFound, probe);
        AutomationSnapshot snapshot = _automation.Capture();
        AutomationNode node = snapshot.Resolve(Named("login.password")).Node!;
        Assert.Null(node.Value);
        Assert.DoesNotContain(secret, string.Join("|", snapshot.Root.DescendantsAndSelf()
            .Select(n => $"{n}{n.AssignedName}{n.Name}{n.Value}{n.DataKey}")));
    }

    private static TView FieldOf(TGroup combo)
    {
        TView view = combo.First()!;
        while (view is not TInputLine) view = view.Next!;
        return view;
    }

    [Fact]
    public void AMaskedComboBoxDoesNotTellThatItWithholdsItems()
    {
        var combo = Add(_window, new TComboBox(new TRect(2, 6, 30, 7), new[] { "red", "blue" }, editable: true), "combo");
        Expect(Match.Found, new() { Name = "red", Within = Named("combo") });
        Assert.IsType<TInputLine>(FieldOf(combo), exactMatch: false).PasswordChar = '*';
        Expect(Match.NotFound, new() { Name = "red", Within = Named("combo") });
        Finds(combo, Named("combo"));
    }
}
