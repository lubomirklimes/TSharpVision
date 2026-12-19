// TV20-R4b.3: the controls that had no description of their own, or an incomplete one: group boxes, input histories, the
// file pane, the editor's indicator, help pages, deep menus and the current item of long lists.
#pragma warning disable TSVAUTO001
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;
using Match = TSharpVision.Automation.AutomationMatchStatus;

namespace TSharpVision.Tests.Automation;

[Collection("NonParallel")]
public sealed class AutomationProviderCoverageTests : IDisposable
{
    private readonly DriverScope _driver = new(100, 40);
    private readonly TProgram _app;
    private readonly TAutomation _automation;
    private readonly TWindow _window = new(new TRect(1, 1, 70, 30), "Main", Views.wnNoNumber);

    public AutomationProviderCoverageTests()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        THistoryList.Clear();
        _app = new TProgram();
        _automation = new TAutomation(_app);
        _app.DeskTop!.Insert(_window);
    }

    public void Dispose()
    {
        THistoryList.Clear();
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

    private static AutomationSelector Named(string name, AutomationSelector? within = null) => new() { AssignedName = name, Within = within };

    private AutomationMatch Resolve(AutomationSelector selector) => _automation.Capture().Resolve(selector);

    private AutomationResult Act(AutomationNode node, AutomationActions action, bool verified = true) =>
        verified ? _automation.PerformVerified(node, action) : _automation.Perform(node.Id, action);

    private static string Everything(AutomationSnapshot snapshot) => string.Join("\n", snapshot.Root.DescendantsAndSelf()
        .Select(n => $"{n}|{n.Name}|{n.Value}|{n.AssignedName}|{n.DataKey}|{n.TypeName}|{n.ItemCount}"));

    // ── group boxes ───────────────────────────────────────────────────────────

    [Fact]
    public void AGroupBoxIsNamedByItsTitleAndShowsOnlyWhatIsInIt()
    {
        var box = Add(new TGroupBox(new TRect(2, 2, 40, 12), "Ship ~to"), "ship");
        var city = Add(new TInputLine(new TRect(10, 2, 30, 3), 20), "city", box);
        Add(new TLabel(new TRect(2, 2, 9, 3), "~C~ity", city), null, box);
        AutomationNode node = Resolve(Named("ship")).Node!;
        Assert.Equal((AutomationRole.Group, "Ship ~to"), (node.Role, node.Name));    // drawn as it is
        Assert.Equal(new[] { AutomationRole.Label, AutomationRole.InputLine }, node.Children.Select(c => c.Role).Order());
        Assert.DoesNotContain(node.DescendantsAndSelf(), n => n.TypeName == nameof(TGroupBox.Background));
        AutomationNode line = Resolve(Named("city", new() { Role = AutomationRole.Group, Name = "Ship ~to" })).Node!;
        Assert.Equal("City", line.Name);
        Assert.True(Act(line, AutomationActions.Focus).Succeeded);
        Assert.True((city.state & Views.sfFocused) != 0);
        Assert.True(Resolve(Named("city")).Node!.Has(AutomationStates.Focused));
    }

    [Fact]
    public void AGroupBoxWithoutTitleKeepsTheNameOfItsLabelAndABackgroundOfTheApplicationIsNotHidden()
    {
        var box = Add(new TGroupBox(new TRect(2, 2, 40, 12), ""), "box");
        Add(new TLabel(new TRect(2, 1, 12, 2), "Options", box));
        Add(new Background(new TRect(1, 1, 4, 2)), "mine", box);
        Assert.Equal("Options", Resolve(Named("box")).Node!.Name);
        Assert.True(Resolve(Named("mine")).IsFound);
    }

    // The same class name as the internal part.
    private sealed class Background(TRect bounds) : TView(bounds);

    // ── input histories ───────────────────────────────────────────────────────

    private (TInputLine Line, THistory Button) History(ushort id, string label = "File", int y = 2)
    {
        var line = Add(new TInputLine(new TRect(12, y, 40, y + 1), 60), label + ".line");
        Add(new TLabel(new TRect(2, y, 11, y + 1), label, line));
        return (line, Add(new THistory(new TRect(40, y, 43, y + 1), line, id), label + ".history"));
    }

    // Opens the list by automation and looks at it from inside its modal loop. Whatever happens, the loop ends.
    private void WhileOpen(THistory history, Action<AutomationNode> look)
    {
        Exception? failure = null;
        bool looked = false;
        Assert.Equal(AutomationResult.Success, Act(Node(history), AutomationActions.Expand));
        Assert.Null(TView.ModalTopView);                           // never inside the action
        _app.Post(() =>
        {
            looked = true;
            try { look(_automation.Capture().FindAll(AutomationRole.Window).Single(n => n.TypeName == nameof(THistoryWindow))); }
            catch (Exception ex) { failure = ex; }
            if (TView.ModalTopView is THistoryWindow { endState: 0 } open) open.EndModal(Views.cmCancel);
        });
        while (TEventQueue.DeliverPostedEvent()) { }
        if (failure != null) throw new InvalidOperationException("inside the list: " + failure.Message, failure);
        Assert.True(looked);
        Assert.Null(TView.ModalTopView);
    }

    [Fact]
    public void AHistoryIsAButtonOfItsLineThatTellsNoEntryWhileClosed()
    {
        THistoryList.Add(7, "older");
        (_, THistory button) = History(7);
        AutomationNode node = Node(_window).DescendantsAndSelf().Single(n => n.TypeName == nameof(THistory));
        Assert.Equal((AutomationRole.Custom, "File"), (node.Role, node.Name));
        Assert.Equal(AutomationActions.Expand, node.Actions & AutomationActions.Expand);
        Assert.True(node.Has(AutomationStates.Collapsed | AutomationStates.Enabled));
        Assert.Null(node.Value);
        Assert.Null(node.ItemCount);
        Assert.DoesNotContain("older", Everything(_automation.Capture()), StringComparison.Ordinal);
        foreach (AutomationActions other in new[] { AutomationActions.Invoke, AutomationActions.Collapse, AutomationActions.SetText })
            Assert.Equal(AutomationStatus.Unsupported, _automation.Perform(Node(button).Id, other, "x").Status);
    }

    [Fact]
    public void TheListOpensNamedAfterTheLineAndAnEntryIsTaken()
    {
        THistoryList.Add(7, "older");
        THistoryList.Add(7, "newer");
        (TInputLine line, THistory button) = History(7);
        WhileOpen(button, window =>
        {
            Assert.Equal("File", window.Name);
            Assert.True(window.Has(AutomationStates.Modal));
            Assert.True(Node(button).Has(AutomationStates.Expanded));
            Assert.False(Node(button).Actions.HasFlag(AutomationActions.Expand));
            AutomationNode list = window.Children.Single(n => n.Role == AutomationRole.ListBox);
            AutomationNode entry = list.Children.Single(n => n.Name == "older");
            // A text is no proof of an entry, so it is not called exact.
            Assert.Equal(AutomationItemIdentity.Checked, entry.ItemIdentity);
            Assert.False(Act(entry, AutomationActions.Invoke).Succeeded);
            Assert.True(Act(entry, AutomationActions.Invoke, verified: false).Succeeded);
            Assert.Equal(AutomationStatus.Refused, Act(entry, AutomationActions.Invoke, verified: false).Status);   // it is closing
        });
        Assert.Equal("older", line.Data);
        Assert.True(Node(button).Has(AutomationStates.Collapsed));
    }

    [Fact]
    public void CollapseClosesTheListAsEscDoes()
    {
        THistoryList.Add(7, "older");
        (TInputLine line, THistory button) = History(7);
        line.SetData("typed");
        AutomationNode? closed = null;
        WhileOpen(button, window =>
        {
            closed = window;
            Assert.True(window.Actions.HasFlag(AutomationActions.Collapse));
            Assert.Equal(AutomationResult.Success, Act(window, AutomationActions.Collapse));
            Assert.Equal(AutomationStatus.Refused, Act(window, AutomationActions.Collapse).Status);
        });
        Assert.Equal("typed", line.Data);
        Assert.Equal(AutomationStatus.Stale, Act(closed!, AutomationActions.Collapse).Status);
    }

    [Fact]
    public void HistoriesWithTheSameIdShowTheSameEntriesAndStayApart()
    {
        THistoryList.Add(7, "shared");
        (TInputLine first, THistory one) = History(7, "From");
        (TInputLine second, THistory two) = History(7, "To", 4);
        AutomationNode before = Node(two);
        WhileOpen(two, window =>
        {
            Assert.Equal("To", window.Name);
            Assert.True(Node(one).Has(AutomationStates.Collapsed));
            AutomationNode entry = window.DescendantsAndSelf().Single(n => n.Name == "shared");
            Assert.True(Act(entry, AutomationActions.Invoke, verified: false).Succeeded);
        });
        Assert.Equal(("", "shared"), (first.Data, second.Data));
        two.HistoryId = 8;                                         // it became the history of something else
        Assert.Equal(AutomationStatus.Stale, Act(before, AutomationActions.Expand).Status);
        AutomationNode now = Node(two);
        two.Link = first;
        Assert.Equal(AutomationStatus.Stale, Act(now, AutomationActions.Expand).Status);
    }

    [Theory]
    [InlineData("masked")]
    [InlineData("once masked")]
    [InlineData("disabled line")]
    [InlineData("disabled button")]
    [InlineData("no line")]
    [InlineData("hidden button")]
    public void AHistoryThatAClickWouldNotOpenOffersNoActionAndNeverSaysSuccess(string why)
    {
        THistoryList.Add(7, "ordinary");
        (TInputLine line, THistory button) = History(7);
        AutomationNode before = Node(button);
        switch (why)
        {
            case "masked": line.PasswordChar = '*'; line.SetData("s3cret"); break;
            case "once masked": line.PasswordChar = '*'; line.SetData("s3cret"); line.PasswordChar = '\0'; break;   // "show password"
            case "disabled line": line.SetState(Views.sfDisabled, true); break;
            case "disabled button": button.SetState(Views.sfDisabled, true); break;
            case "no line": button.Link = null; break;
            case "hidden button": button.Hide(); break;
        }
        _automation.IncludeHidden = true;
        AutomationNode node = Node(button);
        Assert.False(node.Actions.HasFlag(AutomationActions.Expand));
        if (why is not ("no line" or "hidden button")) Assert.False(node.Has(AutomationStates.Enabled));
        foreach (AutomationNode n in new[] { before, node })
            foreach (bool verified in new[] { true, false })
                Assert.False(Act(n, AutomationActions.Expand, verified).Succeeded);
        Assert.False(TEventQueue.DeliverPostedEvent());            // nothing was queued
        Assert.DoesNotContain("s3cret", Everything(_automation.Capture()), StringComparison.Ordinal);
        Assert.Equal(new[] { "ordinary" }, Enumerable.Range(0, THistoryList.Count(7)).Select(i => THistoryList.Str(7, i)));
    }

    [Fact]
    public void AListThatCannotOpenAnyMoreWhenItsTurnComesStaysClosed()
    {
        THistoryList.Add(7, "older");
        (TInputLine line, THistory button) = History(7);
        Assert.True(Act(Node(button), AutomationActions.Expand).Succeeded);
        line.PasswordChar = '*';                                   // before the event loop came to it
        while (TEventQueue.DeliverPostedEvent()) { }
        Assert.False(button.IsOpen);
        Assert.Null(TView.ModalTopView);
    }

    [Fact]
    public void AListWhoseButtonWasHiddenBeforeItsTurnStaysClosed()
    {
        (_, THistory button) = History(7);
        Assert.True(Act(Node(button), AutomationActions.Expand).Succeeded);
        _window.Hide();                                            // the button itself is still "visible"
        while (TEventQueue.DeliverPostedEvent()) { }
        Assert.False(button.IsOpen);
    }

    [Fact]
    public void AWindowMayGoAwayWhileTheListOfOneOfItsLinesIsOpen()
    {
        THistoryList.Add(7, "older");
        (_, THistory button) = History(7);
        Assert.True(Act(Node(button), AutomationActions.Expand).Succeeded);
        _app.Post(() =>
        {
            ((TGroup)TView.ModalTopView!).EndModal(Views.cmOK);    // an entry was chosen, for a line that is gone
            _window.ShutDown();
        });
        while (TEventQueue.DeliverPostedEvent()) { }
        Assert.False(button.IsOpen);
        Assert.Null(button.Link);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AVerifiedExpandOpensTheCapturedHistoryOrNone(bool otherId)
    {
        THistoryList.Add(7, "seven");
        (_, THistory button) = History(7);
        (TInputLine other, _) = History(8, "Other", 4);
        Assert.True(Act(Node(button), AutomationActions.Expand).Succeeded);
        if (otherId) button.HistoryId = 8;                         // before the event loop came to it
        else button.Link = other;
        bool opened = false;
        _app.Post(() => { if (TView.ModalTopView is TGroup list) { opened = true; list.EndModal(Views.cmCancel); } });
        while (TEventQueue.DeliverPostedEvent()) { }
        Assert.False(opened);
    }

    [Fact]
    public void AHistoryCapturedWithoutALineIsNotTheOneThatGotOne()
    {
        (TInputLine line, THistory button) = History(7);
        button.Link = null;
        AutomationNode before = Node(button);
        button.Link = line;
        Assert.Equal(AutomationStatus.Stale, Act(before, AutomationActions.Expand).Status);
    }

    [Fact]
    public void ExpandIsNotOfferedWhileTheLineCannotTakeTheFocus()
    {
        (TInputLine line, THistory button) = History(7);
        line.Hide();
        Assert.False(Node(button).Actions.HasFlag(AutomationActions.Expand));
        Assert.Equal(AutomationStatus.Hidden, Act(Node(button), AutomationActions.Expand).Status);
        line.Show();
        line.options &= unchecked((ushort)~Views.ofSelectable);
        Assert.False(Node(button).Actions.HasFlag(AutomationActions.Expand));
        Assert.False(Act(Node(button), AutomationActions.Expand).Succeeded);
        Assert.False(TEventQueue.DeliverPostedEvent());
    }

    [Fact]
    public void TheCurrentOptionOfAClusterIsAmongThoseListed()
    {
        var boxes = Add(new TCheckBoxes(new TRect(2, 5, 20, 9), new TSItem("A", new TSItem("B", new TSItem("C", null)))), "boxes");
        boxes.sel = 2;
        _automation.MaxItemsPerCollection = 2;
        AutomationNode node = Node(boxes);
        Assert.Equal(new[] { "A", "C" }, node.Children.Select(n => n.Name));
        Assert.True(node.Children[1].Has(AutomationStates.Current));
        Assert.Equal(Match.Incomplete, Resolve(new() { Name = "B", Within = Named("boxes") }).Status);
        Assert.Equal(Match.NotFound, Resolve(new() { Role = AutomationRole.RadioButton, Within = Named("boxes") }).Status);
        Assert.Equal(Match.Incomplete, Resolve(new() { Role = AutomationRole.CheckBox, Ordinal = 1, Within = Named("boxes") }).Status);
    }

    // ── the file pane and the indicator ───────────────────────────────────────

    private sealed class FileDialog() : TDialog(new TRect(5, 5, 60, 25), "Open"), IFileDialogContext
    {
        public string Directory => @"C:\Users\someone\private\";
        public string WildCard => "*.txt";
    }

    [Fact]
    public void TheFilePaneTellsTheFileItShowsAndNotWhereItIs()
    {
        var dialog = new FileDialog();
        var pane = Add(new TFileInfoPane(new TRect(1, 10, 50, 16)), "pane", dialog);
        _app.DeskTop!.Insert(dialog);
        Assert.Equal((AutomationRole.Text, null, null), (Node(pane).Role, Node(pane).Name, Node(pane).Value));
        pane.FileBlock = new TSearchRec { name = "BACKUP~1.TXT", size = 1234, time = new DateTimeOffset(new DateTime(2026, 5, 4, 15, 6, 0, DateTimeKind.Local)).ToUnixTimeSeconds() };
        Assert.Equal(("BACKUP~1.TXT", "1234, 2026-05-04 15:06"), (Node(pane).Name, Node(pane).Value));
        pane.FileBlock = new TSearchRec { name = "..", size = 0, time = 0 };
        Assert.Equal(("..", "0"), (Node(pane).Name, Node(pane).Value));
        Assert.DoesNotContain("private", Everything(_automation.Capture()), StringComparison.Ordinal);
        Assert.Equal(AutomationStatus.Unsupported, _automation.Perform(Node(pane).Id, AutomationActions.Invoke).Status);
        pane.ChangeBounds(new TRect(1, 10, 50, 12));               // the size is not shown
        Assert.Equal(("..", null), (Node(pane).Name, Node(pane).Value));
        pane.ChangeBounds(new TRect(1, 10, 50, 11));               // nor the name
        Assert.Null(Node(pane).Name);
    }

    [Fact]
    public void TheIndicatorTellsThePlaceOfTheCursorAndTheEditorKeepsItsText()
    {
        var indicator = Add(new TIndicator(new TRect(1, 20, 18, 21)), "at");
        var editor = Add(new TEditor(new TRect(1, 1, 60, 20), null, null, indicator, 1000), "editor");
        Assert.True(editor.InsertText(Encoding.Latin1.GetBytes("confidential"), 12, false));
        indicator.SetValue(new TPoint { x = 11, y = 2 }, true);
        Assert.Equal((AutomationRole.Text, "3:12 modified"), (Node(indicator).Role, Node(indicator).Value));
        indicator.SetValue(new TPoint { x = 0, y = 0 }, false);
        Assert.Equal("1:1", Node(indicator).Value);
        AutomationNode node = Node(editor);
        Assert.Equal((AutomationRole.Editor, null, null), (node.Role, node.Value, node.ItemCount));
        Assert.DoesNotContain("confidential", Everything(_automation.Capture()), StringComparison.Ordinal);
        Assert.Equal(AutomationStatus.Unsupported, _automation.Perform(node.Id, AutomationActions.SetText, "x").Status);
    }

    // ── menus ─────────────────────────────────────────────────────────────────

    private static TMenuItem Entry(string name, ushort command, TMenuItem? next = null) => new(name, command, 0, 0, null, next);

    private static TMenuItem Sub(string name, TMenu menu, TMenuItem? next = null) => new(name, 0, menu, 0, next);

    // "Level 1" in "Level 0" ... each with an entry "Leaf".
    private static TMenu Nested(int levels)
    {
        TMenu menu = new(Entry("Leaf", 2100));
        for (int i = levels - 1; i > 0; i--) menu = new TMenu(Entry("Leaf", 2100, Sub("Level " + i, menu)));
        return menu;
    }

    private TMenuBar Bar(TMenu menu) => Add(new TMenuBar(new TRect(0, 20, 60, 21), menu), "menu");

    [Fact]
    public void AMenuIsListedAtEveryLevelAndTheDeepestEntryWorks()
    {
        TMenuBar bar = Bar(Nested(6));
        AutomationNode deepest = Node(bar).DescendantsAndSelf().Single(n => n.Id.Item == "1/1/1/1/1/0");
        Assert.Equal("Leaf", deepest.Name);
        Assert.False(_automation.Capture(bar).IsTruncated);
        AutomationSelector scope = Named("menu");
        for (int i = 1; i < 6; i++) scope = new() { Name = "Level " + i, Role = AutomationRole.MenuItem, Within = scope };
        AutomationMatch match = Resolve(new() { Name = "Leaf", Within = scope });
        Assert.Equal(deepest.Id, match.Node!.Id);
        Assert.True(Act(match.Node, AutomationActions.Invoke).Succeeded);
        Assert.Equal(Match.Ambiguous, Resolve(new() { Name = "Leaf", Within = Named("menu") }).Status);
        Assert.Equal("1/0", Resolve(new() { Name = "Leaf", Ordinal = 1, Within = Named("menu") }).Node!.Id.Item);
        Assert.Equal(Match.NotFound, Resolve(new() { Name = "Twig", Within = Named("menu") }).Status);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, true)]
    public void AMenuDeeperThanTheLimitSaysSo(int levels, bool cut)
    {
        TMenuBar bar = Bar(Nested(levels));
        _automation.MaxDepth = 3;
        AutomationSnapshot snapshot = _automation.Capture(bar);
        Assert.Equal(cut, snapshot.IsTruncated);
        Assert.Equal(cut, snapshot.Root.DescendantsAndSelf().Any(n => n.Has(AutomationStates.Truncated)));
        Assert.Equal(cut ? Match.Incomplete : Match.NotFound, snapshot.Resolve(new() { Name = "Twig" }).Status);
        Assert.Equal(Match.NotFound, snapshot.Resolve(new() { Role = AutomationRole.Button }).Status);
        // Above the cut nothing is missing, so what stands first is certain.
        Assert.Equal("0", snapshot.Resolve(new() { Name = "Leaf", Ordinal = 0 }).Node!.Id.Item);
    }

    [Fact]
    public void ASubmenuCutAtTheLimitWithNothingToShowIsNotIncomplete()
    {
        TMenuBar bar = Bar(new TMenu(Sub("Empty", new TMenu(), Sub("Lines", new TMenu(new TMenuItem(null, 0, 0))))));
        _automation.MaxDepth = 1;
        Assert.False(_automation.Capture(bar).IsTruncated);
    }

    [Fact]
    public void AMenuThatLeadsToItselfEndsAndSaysThatThereIsMore()
    {
        var menu = new TMenu();
        menu.Items = Entry("Leaf", 2100, Sub("Again", menu));
        AutomationSnapshot snapshot = _automation.Capture(Bar(menu));
        Assert.Equal(new[] { null, "0", "1" }, snapshot.Root.DescendantsAndSelf().Select(n => n.Id.Item));
        Assert.True(snapshot.IsTruncated);
        Assert.Equal(Match.Incomplete, snapshot.Resolve(new() { Name = "Leaf" }).Status);
    }

    [Fact]
    public void AMenuSharedByTwoEntriesIsListedUnderBoth()
    {
        var shared = new TMenu(Entry("Leaf", 2100));
        AutomationSnapshot snapshot = _automation.Capture(Bar(new TMenu(Sub("One", shared, Sub("Two", shared)))));
        Assert.Equal(new[] { null, "0", "0/0", "1", "1/0" }, snapshot.Root.DescendantsAndSelf().Select(n => n.Id.Item));
        Assert.False(snapshot.IsTruncated);
        Assert.Equal("1/0", snapshot.Resolve(new() { Name = "Leaf", Within = new() { Name = "Two" } }).Node!.Id.Item);
    }

    [Fact]
    public void AMenuCutByTheItemLimitIsIncompleteOnlyWhereItIsCut()
    {
        var three = new TMenu(Entry("A", 2101, Entry("B", 2102, Entry("C", 2103))));
        TMenuBar bar = Bar(new TMenu(Sub("Short", new TMenu(Entry("D", 2104)), Sub("Long", three))));
        _automation.MaxItemsPerCollection = 2;
        AutomationSnapshot snapshot = _automation.Capture(bar);
        Assert.Equal(Match.Incomplete, snapshot.Resolve(new() { Name = "C", Within = new() { Name = "Long", Ordinal = 0 } }).Status);
        Assert.Equal(Match.NotFound, snapshot.Resolve(new() { Name = "C", Within = new() { Name = "Short", Ordinal = 0 } }).Status);
        // One of those left out may be called so too.
        Assert.Equal(Match.Incomplete, snapshot.Resolve(new() { Name = "Short" }).Status);
        Assert.True(snapshot.IsTruncated);
    }

    [Fact]
    public void APopupMenuIsAMenu()
    {
        var popup = Add(new TMenuPopup(new TRect(5, 5, 20, 9), new TMenu(Entry("~C~opy", 2100))), "popup");
        AutomationNode node = Node(popup);
        Assert.Equal(AutomationRole.Menu, node.Role);
        Assert.Equal(("Copy", AutomationActions.Invoke), (node.Children.Single().Name, node.Children.Single().Actions));
    }

    // ── the current item of a long list ───────────────────────────────────────

    private sealed class Numbers : TListViewer
    {
        public Numbers(int count, int height = 5) : base(new TRect(2, 2, 30, 2 + height), 1, null, null)
        {
            options |= Views.ofSelectable;
            SetRange(count);
        }

        public Func<int, string> Text = i => "Item " + i;
        public override string GetText(int item, int maxChars) { string s = Text(item); return s.Length > maxChars ? s[..maxChars] : s; }
    }

    private static int[] Positions(AutomationNode node) =>
        node.Children.Where(n => n.Role == AutomationRole.ListItem).Select(n => int.Parse(n.Id.Item!)).ToArray();

    [Theory]
    [InlineData(0, 0, 200, new[] { 0, 1, 2, 3, 4 }, false)]
    [InlineData(10, 3, 200, new[] { 3, 10, 11, 12, 13, 14 }, false)]       // the current one above the window
    [InlineData(10, 40, 200, new[] { 10, 11, 12, 13, 14, 40 }, false)]     // and below it
    [InlineData(10, 40, 6, new[] { 10, 11, 12, 13, 14, 40 }, false)]       // exactly at the limit
    [InlineData(10, 40, 5, new[] { 10, 11, 12, 13, 40 }, true)]
    [InlineData(10, 3, 5, new[] { 3, 10, 11, 12, 13 }, true)]
    [InlineData(10, 14, 3, new[] { 10, 11, 14 }, true)]                    // inside the window, behind the limit
    [InlineData(10, 11, 3, new[] { 10, 11, 12 }, true)]
    [InlineData(10, 40, 1, new[] { 40 }, true)]
    public void TheCurrentItemIsListedWithinTheLimitInTheOrderOfTheList(int top, int current, int limit, int[] expected, bool cut)
    {
        Numbers list = Add(new Numbers(50), "list");
        list.topItem = top;
        list.focused = current;
        _automation.MaxItemsPerCollection = limit;
        AutomationNode node = Node(list);
        Assert.Equal(expected, Positions(node));
        Assert.Equal(cut, node.Has(AutomationStates.Truncated));
        Assert.Equal(50, node.ItemCount);
        AutomationNode focused = node.Children.Single(n => n.Has(AutomationStates.Current));
        Assert.Equal((current.ToString(), "Item " + current), (focused.Id.Item, focused.Name));
        Assert.Equal("Item " + current, node.Value);
    }

    [Fact]
    public void AnOrdinalDoesNotCountOverAGapInAList()
    {
        Numbers list = Add(new Numbers(50), "list");
        list.topItem = 0;
        list.focused = 40;
        for (int i = 0; i < 8; i++)
            Assert.Equal(Match.Incomplete, Resolve(new() { Role = AutomationRole.ListItem, Ordinal = i, Within = Named("list") }).Status);
        // All are listed: the ordinal is the position.
        list.SetRange(5);
        list.FocusItem(3);
        Assert.Equal("3", Resolve(new() { Role = AutomationRole.ListItem, Ordinal = 3, Within = Named("list") }).Node!.Id.Item);
        Assert.Equal(Match.NotFound, Resolve(new() { Role = AutomationRole.ListItem, Ordinal = 5, Within = Named("list") }).Status);
    }

    [Theory]
    [InlineData(7, 3, new[] { 0, 1, 7 })]
    [InlineData(1, 3, new[] { 0, 1, 2 })]
    [InlineData(-1, 3, new[] { 0, 1, 2 })]
    [InlineData(7, 1, new[] { 7 })]
    public void TheSelectedItemOfAComboBoxIsAmongThoseListed(int selected, int limit, int[] expected)
    {
        var combo = Add(new TComboBox(new TRect(2, 6, 30, 7), Enumerable.Range(0, 8).Select(i => "Item " + i).ToArray()), "combo");
        combo.SelectedIndex = selected;
        _automation.MaxItemsPerCollection = limit;
        AutomationNode node = Node(combo);
        Assert.Equal(expected, Positions(node));
        Assert.True(node.Has(AutomationStates.Truncated));
        Assert.Equal(Match.Incomplete, Resolve(new() { Name = "Item 6", Within = Named("combo") }).Status);
        Assert.Equal(Match.Incomplete, Resolve(new() { Role = AutomationRole.ListItem, Ordinal = 2, Within = Named("combo") }).Status);
        Assert.Equal(AutomationResult.Success, Act(node.Children[^1], AutomationActions.Select));
        Assert.Equal(expected[^1], combo.SelectedIndex);
    }

    [Fact]
    public void TheNodeBudgetKeepsTheCurrentItemToo()
    {
        Numbers list = Add(new Numbers(50), "list");
        list.focused = 4;
        _automation.MaxNodes = 4;                                  // the list and three items
        AutomationSnapshot snapshot = _automation.Capture(list);
        Assert.Equal(new[] { 0, 1, 4 }, Positions(snapshot.Root));
        Assert.True(snapshot.IsTruncated);
        _automation.MaxNodes = 1;
        snapshot = _automation.Capture(list);
        Assert.Empty(snapshot.Root.Children);
        Assert.True(snapshot.IsTruncated);
        Assert.Equal(Match.Incomplete, snapshot.Resolve(new() { Name = "Item 4" }).Status);
    }

    // ── texts that were cut ───────────────────────────────────────────────────

    [Fact]
    public void ACutTextHidesOnlyNamesThatBeginAsItDoes()
    {
        string text = new string('a', 400);
        Numbers list = Add(new Numbers(2), "list");
        list.Text = i => i == 0 ? text : "Short";
        AutomationSelector In(string name) => new() { Name = name, Within = Named("list") };
        Assert.Equal(Match.Incomplete, Resolve(In(text)).Status);
        Assert.Equal(Match.Incomplete, Resolve(In(text[..399] + "b")).Status);
        Assert.Equal(Match.NotFound, Resolve(In("Missing")).Status);
        Assert.Equal(Match.NotFound, Resolve(In("b" + text)).Status);
        Assert.Equal(Match.NotFound, Resolve(In("aaa")).Status);
        Assert.Equal("1", Resolve(In("Short")).Node!.Id.Item);
        // The end of a text is not all of the name: the role is still certain.
        Assert.Equal("1", Resolve(new() { Role = AutomationRole.ListItem, Ordinal = 1, Within = Named("list") }).Node!.Id.Item);
    }

    // ── depth ─────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(true, false, false)]      // nothing in it
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]      // the limit is deep enough
    public void AGroupAtTheDepthLimitIsIncompleteOnlyWhenItHasSomethingToShow(bool atLimit, bool filled, bool cut)
    {
        var group = Add(new TGroup(new TRect(1, 1, 40, 10)), "group");
        if (filled) Add(new TButton(new TRect(2, 2, 16, 4), "OK", 200, 0), "ok", group);
        _automation.MaxDepth = atLimit ? 1 : 2;
        AutomationSnapshot snapshot = _automation.Capture(_window);
        AutomationNode node = snapshot.Root.Children.Single(n => n.AssignedName == "group");
        Assert.Equal(cut, snapshot.IsTruncated);
        Assert.Equal(cut, node.Has(AutomationStates.Truncated));
        Assert.Equal(filled && !atLimit ? Match.Found : cut ? Match.Incomplete : Match.NotFound, snapshot.Resolve(Named("ok")).Status);
    }

    [Fact]
    public void HiddenAndDecorativeSubviewsAreNotMissedAtTheDepthLimit()
    {
        var group = Add(new TGroup(new TRect(1, 1, 40, 10)), "group");
        TButton button = Add(new TButton(new TRect(2, 2, 16, 4), "OK", 200, 0), "ok", group);
        button.Hide();
        var box = Add(new TGroupBox(new TRect(2, 12, 40, 16), "Empty"), "box");
        _automation.MaxDepth = 1;
        Assert.False(_automation.Capture(_window).IsTruncated);
        _automation.IncludeHidden = true;
        Assert.True(_automation.Capture(_window).IsTruncated);
        Assert.False(_automation.Capture(box).IsTruncated);
    }

    // ── help pages ────────────────────────────────────────────────────────────

    // Topic 1 has two links with the same text to topics 2 and 3; topic 2 has none; topic 3 has a hidden secret of its own.
    private void WithHelp(Action<THelpViewer> test)
    {
        using var streams = new StreamableRegistryScope();
        using var directory = new TempDirectory();
        Pstream.DeInitTypes();
        Pstream.RegisterType(THelpTopic.StreamableClass);
        Pstream.RegisterType(THelpIndex.StreamableClass);
        string path = Path.Combine(directory.Path, "a.hlp");
        var stream = new Fpstream(path);
        var file = new THelpFile(stream);
        Put(1, "\n  Contents\nsee more or more here.\n", (16, 4, 2), (24, 4, 3));
        Put(2, "Second page\n");
        Put(3, "Third page\nunseen\n", (0, 5, 1));
        file.Flush();
        stream.Close();
        stream = new Fpstream(path);
        var help = Add(new THelpViewer(new TRect(1, 1, 50, 10), null, null, new THelpFile(stream), 1), "help");
        try { test(help); }
        finally { stream.Close(); }

        void Put(ushort number, string text, params (ushort Offset, byte Length, ushort Topic)[] links)
        {
            var topic = new THelpTopic();
            byte[] bytes = Encoding.Latin1.GetBytes(text);
            topic.AddParagraph(new TParagraph { text = bytes, size = (ushort)bytes.Length, wrap = false });
            foreach ((ushort offset, byte length, ushort target) in links)
                topic.AddCrossRef(new TCrossRef { @ref = target, offset = offset, length = length });
            file.RecordPositionInIndex(number);
            file.PutTopic(topic);
        }
    }

    [Fact]
    public void AHelpPageTellsItsHeadingAndItsLinksAndNothingElse() => WithHelp(help =>
    {
        AutomationNode node = Node(help);
        Assert.Equal((AutomationRole.Custom, "Contents", 2L), (node.Role, node.Value, node.ItemCount));
        Assert.Equal(new[] { "more", "more" }, node.Children.Select(n => n.Name));
        Assert.All(node.Children, n => Assert.Equal(
            (AutomationRole.ListItem, AutomationItemIdentity.Exact, AutomationActions.Select | AutomationActions.Invoke), (n.Role, n.ItemIdentity, n.Actions)));
        string all = Everything(_automation.Capture());
        Assert.DoesNotContain("here", all, StringComparison.Ordinal);
        Assert.DoesNotContain("page", all, StringComparison.Ordinal);
        Assert.Equal(Match.Ambiguous, Resolve(new() { Name = "more", Within = Named("help") }).Status);
        Assert.Equal("1", Resolve(new() { Name = "more", Ordinal = 1, Within = Named("help") }).Node!.Id.Item);
    });

    [Fact]
    public void ALinkIsFollowedAsWithTheKeyboardAndBelongsToItsPage() => WithHelp(help =>
    {
        AutomationNode[] links = Node(help).Children.ToArray();
        Assert.Equal(AutomationResult.Success, Act(links[1], AutomationActions.Select));
        Assert.Equal(2, help.selected);
        Assert.True(Node(help).Children[1].Has(AutomationStates.Current | AutomationStates.Focused));
        Assert.Equal(AutomationResult.Success, Act(links[1], AutomationActions.Invoke));
        Assert.Equal(("Third page", 1), (Node(help).Value, Node(help).Children.Count));
        // Another page has another first link.
        Assert.Equal(AutomationStatus.Stale, Act(links[0], AutomationActions.Invoke).Status);
        Assert.Equal("Third page", Node(help).Value);
        Assert.False(_automation.Perform(links[1].Id, AutomationActions.Invoke).Succeeded);   // it has no second one
        help.GoBack();
        Assert.Equal("Contents", Node(help).Value);
        // The page was read again: links of the earlier one are not taken for the same.
        Assert.Equal(AutomationStatus.Stale, Act(links[0], AutomationActions.Select).Status);
        Assert.Equal(AutomationStatus.Unsupported, _automation.Perform(Node(help).Children[0].Id, AutomationActions.Toggle).Status);
    });

    [Fact]
    public void TheLinksOfAHelpPageKeepTheLimitAndTheCurrentOne() => WithHelp(help =>
    {
        _automation.MaxItemsPerCollection = 1;
        help.selected = 2;
        AutomationNode node = Node(help);
        Assert.Equal(new[] { 1 }, Positions(node));
        Assert.True(node.Has(AutomationStates.Truncated));
        help.NavigateTo(2);
        node = Node(help);
        Assert.Equal(("Second page", 0L, 0), (node.Value, node.ItemCount, node.Children.Count));
        Assert.False(node.Has(AutomationStates.Truncated));
    });
}
