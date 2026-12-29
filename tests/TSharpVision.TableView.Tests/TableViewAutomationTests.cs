// TV20f: the TableView automation provider, registered from outside Core (the cross-assembly extension example).
#pragma warning disable TSVAUTO001
using TSharpVision.Automation;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.TableView.Tests;

public sealed class TableViewAutomationTests : IDisposable
{
    private readonly SynchronizationContext? _savedContext = SynchronizationContext.Current;
    private readonly DriverScope _driver = new(80, 25);
    private readonly TProgram _app;
    private readonly ScheduledTableView _table;
    private readonly TAutomation _automation;

    public TableViewAutomationTests()
    {
        // Reads run inline and post their blocks; see TableHarness.
        SynchronizationContext.SetSynchronizationContext(null);
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        _app = new TProgram();
        var window = new TWindow(new TRect(0, 0, 60, 14), "Orders", 0);
        _table = new ScheduledTableView(new TRect(1, 1, 59, 13), null, null, 8, TTableView.RowsPerRead, work => work());
        window.Insert(_table);
        window.Insert(new TLabel(new TRect(1, 0, 10, 1), "~O~rders", _table));
        _app.DeskTop!.Insert(window);
        _table.SetDataSource(new SyntheticTable(3, 100_000));
        TableHarness.Pump();
        _automation = new TAutomation(_app);
    }

    public void Dispose()
    {
        _app.ShutDown();
        TEventQueue.ClearPosted();
        _driver.Dispose();
        SynchronizationContext.SetSynchronizationContext(_savedContext);
    }

    private AutomationNode? Table() => _automation.Capture().Find(AutomationRole.Table);

    [Fact]
    public void WithoutTheProviderTheTableIsAnUnknownView()
    {
        Assert.Null(Table());
        Assert.Contains(_automation.Capture().FindAll(AutomationRole.Unknown), n => n.TypeName == nameof(ScheduledTableView));
    }

    [Fact]
    public void ProviderDescribesColumnsAndOnlyTheVisibleRows()
    {
        _automation.Register<TTableView>(new TableViewAutomationProvider());
        AutomationNode table = Table()!;

        Assert.Equal("Orders", table.Name);                       // from its label, as for Core controls
        Assert.Equal(100_000, table.ItemCount);
        Assert.Equal("Row 1, C0", table.Value);
        var columns = table.Children.Where(c => c.Role == AutomationRole.TableColumn).ToArray();
        Assert.Equal(new[] { "C0", "C1", "C2" }, columns.Select(c => c.Name));
        Assert.True(columns[0].Has(AutomationStates.Current));

        var rows = table.Children.Where(c => c.Role == AutomationRole.TableRow).ToArray();
        Assert.Equal(_table.VisibleRowCount, rows.Length);         // a window, not 100 000 rows
        Assert.Equal("row:0", rows[0].Id.Item);
        Assert.Equal("r0c0 | r0c1 | r0c2", rows[0].Value);
        Assert.True(rows[0].Has(AutomationStates.Current));
    }

    [Fact]
    public void SelectMovesTheCurrentCellThroughTheTableAndIsBoundsChecked()
    {
        _automation.Register<TTableView>(new TableViewAutomationProvider());
        AutomationNode table = Table()!;

        Assert.True(_automation.Perform(table.Id with { Item = "row:5000" }, AutomationActions.Select).Succeeded);
        Assert.True(_automation.Perform(table.Id with { Item = "col:2" }, AutomationActions.Select).Succeeded);
        Assert.Equal(5000, _table.CurrentRow);
        Assert.Equal(2, _table.CurrentColumn);
        Assert.True((_table.state & Constants.Views.sfFocused) != 0);

        AutomationNode moved = Table()!;
        AutomationNode current = moved.Children.Single(c => c.Id.Item == "row:5000");
        Assert.True(current.Has(AutomationStates.Current | AutomationStates.Focused));
        Assert.EndsWith("(loading)", current.Name);                // its block is read asynchronously
        TableHarness.Pump();
        Assert.Equal("r5000c0 | r5000c1 | r5000c2", Table()!.Children.Single(c => c.Id.Item == "row:5000").Value);
        Assert.Equal("Row 5001, C2", Table()!.Value);

        Assert.Equal(AutomationStatus.NotFound, _automation.Perform(table.Id with { Item = "row:100000" }, AutomationActions.Select).Status);
        Assert.Equal(AutomationStatus.NotFound, _automation.Perform(table.Id with { Item = "col:3" }, AutomationActions.Select).Status);
        Assert.Equal(AutomationStatus.Unsupported, _automation.Perform(table.Id with { Item = "row:1" }, AutomationActions.Invoke).Status);
        Assert.Equal(5000, _table.CurrentRow);
    }

    [Fact]
    public void TheCurrentRowAndColumnAreNotSelectedAndFocusedOnlyWithTheTable()
    {
        _automation.Register<TTableView>(new TableViewAutomationProvider());
        var other = new TInputLine(new TRect(20, 0, 40, 1), 10);
        ((TGroup)_table.owner!).Insert(other);
        foreach (bool focused in new[] { false, true })
        {
            (focused ? (TView)_table : other).Select();
            AutomationNode[] items = Table()!.Children.Where(c => c.Has(AutomationStates.Current)).ToArray();
            Assert.Equal(new[] { "col:0", "row:0" }, items.Select(c => c.Id.Item));
            Assert.All(items, c => Assert.Equal(focused, c.Has(AutomationStates.Focused)));
            Assert.All(Table()!.Children, c => Assert.False(c.Has(AutomationStates.Selected)));
        }
    }

    [Fact]
    public void RowListingHonoursTheCollectionLimit()
    {
        _automation.Register<TTableView>(new TableViewAutomationProvider());
        _automation.MaxItemsPerCollection = 4;
        AutomationNode table = Table()!;
        Assert.Equal(4, table.Children.Count);                     // 3 columns + 1 row
        Assert.True(table.Has(AutomationStates.Truncated));
    }

    private sealed class LeavingInput(TRect bounds) : TInputLine(bounds, 20)
    {
        public Action? Leaving;

        public override void SetState(ushort aState, bool enable)
        {
            base.SetState(aState, enable);
            if (aState == Constants.Views.sfFocused && !enable) Leaving?.Invoke();
        }
    }

    [Fact]
    public void ATableWhoseDataIsReplacedWhileItTakesTheFocusIsNotMoved()
    {
        _automation.Register<TTableView>(new TableViewAutomationProvider());
        var first = new LeavingInput(new TRect(20, 0, 40, 1));
        ((TGroup)_table.owner!).Insert(first);
        first.Select();
        var row = new AutomationId(_automation.Capture(_table).Root.Id.View, "row:2");
        first.Leaving = () => _table.SetDataSource(new SyntheticTable(3, 4));
        AutomationResult r = _automation.Perform(row, AutomationActions.Select);
        Assert.Equal(AutomationStatus.Refused, r.Status);
        Assert.Equal(0, _table.CurrentRow);

        first.Leaving = null;
        first.Select();
        Assert.True(_automation.Perform(row, AutomationActions.Select).Succeeded);
        Assert.Equal(2, _table.CurrentRow);
    }

    // ── shared with other instances ───────────────────────────────────────────

    [Fact]
    public void ATableProviderIsUsedByAToolOnlyWhenTheApplicationSharesIt()
    {
        var provider = new TableViewAutomationProvider(row => (string?)row.Tag);
        var source = new KeyedRows("a", "b", "c");
        Show(source);
        _automation.Register<TTableView>(provider);
        var tool = new TAutomation(_app);
        Assert.Null(tool.Capture().Find(AutomationRole.Table));

        _app.RegisterSharedAutomationProvider<TTableView>(provider);
        AutomationNode theirs = tool.Capture(_table).Root.Children.Single(c => c.DataKey == "b");
        Assert.Equal((AutomationItemIdentity.Exact, "row:1"), (theirs.ItemIdentity, theirs.Id.Item));
        Assert.True(tool.PerformVerified(theirs, AutomationActions.Select).Succeeded);
        Assert.Equal(1, _table.CurrentRow);
        Assert.Equal("b", Item("row:1").DataKey);                  // the application's own instance is as it was

        source.Order = ["b", "a", "c"];
        Show(source);
        Assert.Equal(AutomationStatus.Stale, tool.PerformVerified(theirs, AutomationActions.Select).Status);
        Assert.Equal("row:0", tool.Capture(_table).Root.Children.Single(c => c.DataKey == "b").Id.Item);
        Assert.Equal(0, _table.CurrentRow);

        // Without row keys there is nothing to verify, shared or not.
        Assert.True(_app.UnregisterSharedAutomationProvider(typeof(TTableView)));
        _app.RegisterSharedAutomationProvider<TTableView>(new TableViewAutomationProvider());
        AutomationNode unkeyed = tool.Capture(_table).Root.Children.Single(c => c.Id.Item == "row:1");
        Assert.Equal(AutomationStatus.Unsupported, tool.PerformVerified(unkeyed, AutomationActions.Select).Status);
        Assert.True(tool.Perform(unkeyed.Id, AutomationActions.Select).Succeeded);
        Assert.Equal(1, _table.CurrentRow);
    }

    // ── verified actions ──────────────────────────────────────────────────────

    // Rows whose keys are independent of what they show. Order[n] is the key of row n.
    private sealed class KeyedRows(params string[] order) : ITableDataSource
    {
        public string[] Order = order;
        public IReadOnlyList<TableColumn> Columns => new[] { new TableColumn("Name"), new TableColumn("Name") }; // new ones each time
        public long? RowCount => Order.Length;

        public ValueTask<TableRowBlock> ReadRowsAsync(long start, int count, CancellationToken cancellationToken) =>
            new(new TableRowBlock(start, Order.Skip((int)start).Take(count)
                .Select(key => new TableRow(new[] { new TableCell("Same"), new TableCell("Same") }, key)).ToArray(), start + count >= Order.Length));
    }

    private AutomationNode Item(string key) => Table()!.Children.Single(c => c.Id.Item == key);

    private void Show(ITableDataSource source)
    {
        _table.SetDataSource(source);
        TableHarness.Pump();
    }

    private AutomationResult SelectVerified(AutomationNode node) => _automation.PerformVerified(node, AutomationActions.Select);

    [Fact]
    public void RowsWithoutKeysCannotBeVerifiedAndColumnsCan()
    {
        _automation.Register<TTableView>(new TableViewAutomationProvider());
        Assert.Equal(AutomationItemIdentity.Checked, Item("row:1").ItemIdentity);
        Assert.Equal(AutomationStatus.Unsupported, SelectVerified(Item("row:1")).Status);
        Assert.Equal(0, _table.CurrentRow);

        Show(new KeyedRows("a", "b"));
        AutomationNode column = Item("col:1");
        Assert.Equal(AutomationItemIdentity.Exact, column.ItemIdentity);
        Assert.True(SelectVerified(column).Succeeded);
        Assert.Equal(1, _table.CurrentColumn);

        Show(new KeyedRows("a", "b"));                             // columns of the same titles, of another source
        Assert.Equal(AutomationStatus.Stale, SelectVerified(column).Status);
        Assert.Equal(0, _table.CurrentColumn);
    }

    [Fact]
    public void ARowIsVerifiedByTheKeyOfItsSource()
    {
        _automation.Register<TTableView>(new TableViewAutomationProvider(row => (string?)row.Tag));
        var source = new KeyedRows("a", "b", "c");
        Show(source);
        AutomationNode b = Item("row:1");
        Assert.Equal(AutomationItemIdentity.Exact, b.ItemIdentity);
        Assert.Equal("b", b.DataKey);
        Assert.True(SelectVerified(b).Succeeded);
        Assert.Equal(1, _table.CurrentRow);
        Assert.Equal(AutomationStatus.Unsupported, _automation.PerformVerified(b, AutomationActions.Invoke).Status);

        Show(source);                                              // read again, unchanged
        Assert.True(SelectVerified(b).Succeeded);

        foreach (string[] order in new[] { new[] { "x", "a", "b", "c" }, new[] { "b", "c" }, new[] { "c", "a", "b" }, new[] { "a", "x", "c" }, new[] { "a" } })
        {
            source.Order = order;
            Show(source);
            Assert.Equal(AutomationStatus.Stale, SelectVerified(b).Status);
            Assert.Equal(0, _table.CurrentRow);
        }

        Show(new KeyedRows("a", "b", "c"));                        // the same keys of another source
        Assert.Equal(AutomationStatus.Stale, SelectVerified(b).Status);
        Assert.Equal(0, _table.CurrentRow);
    }

    [Fact]
    public void ARowThatIsNotLoadedOrSharesItsKeyCannotBeVerified()
    {
        _automation.Register<TTableView>(new TableViewAutomationProvider(row => (string?)row.Tag));
        var source = new KeyedRows("a", "b", "a");
        Show(source);
        Assert.Null(Item("row:0").DataKey);
        Assert.Equal(AutomationItemIdentity.Checked, Item("row:2").ItemIdentity);
        Assert.Equal(AutomationStatus.Unsupported, SelectVerified(Item("row:2")).Status);

        AutomationNode b = Item("row:1");
        _table.SetDataSource(source);                              // its rows have not arrived yet
        AutomationNode loading = Item("row:1");
        Assert.Equal(AutomationItemIdentity.Positional, loading.ItemIdentity);
        Assert.Equal(AutomationStatus.Unsupported, SelectVerified(loading).Status);
        Assert.Equal(AutomationStatus.Stale, SelectVerified(b).Status);
        Assert.Equal(0, _table.CurrentRow);
        TableHarness.Pump();
        Assert.True(SelectVerified(b).Succeeded);
        Assert.Equal(1, _table.CurrentRow);
    }

    private sealed class ChangingColumns(params string[] titles) : ITableDataSource
    {
        public string[] Titles = titles;
        public IReadOnlyList<TableColumn> Columns => Titles.Select(t => new TableColumn(t)).ToArray();
        public long? RowCount => 3;

        public ValueTask<TableRowBlock> ReadRowsAsync(long start, int count, CancellationToken cancellationToken) =>
            new(new TableRowBlock(start, Enumerable.Range((int)start, count).Take(3 - (int)start)
                .Select(r => new TableRow(new[] { new TableCell("x"), new TableCell("y") }, "k" + r)).ToArray(), true));
    }

    [Fact]
    public void TheColumnsAreThoseTheTableShowsNotThoseTheSourceHasMeanwhile()
    {
        _automation.Register<TTableView>(new TableViewAutomationProvider());
        var source = new ChangingColumns("Name", "Price");
        Show(source);
        source.Titles = new[] { "Price", "Name", "More" };
        AutomationNode[] columns = Table()!.Children.Where(c => c.Role == AutomationRole.TableColumn).ToArray();
        Assert.Equal(new[] { "Name", "Price" }, columns.Select(c => c.Name));
        Assert.True(SelectVerified(columns[1]).Succeeded);
        Assert.Equal("Row 1, Price", Table()!.Value);
    }

    private sealed class MovingTable(TRect bounds) : TTableView(bounds, null, null)
    {
        public Action? Moved;
        protected override void OnViewChanged() { base.OnViewChanged(); Moved?.Invoke(); }
    }

    [Fact]
    public void ATableThatMovesOnIsNotReportedAsDoneAndTheOtherCoordinateIsTheCurrentOne()
    {
        _automation.Register<TTableView>(new TableViewAutomationProvider(row => (string?)row.Tag));
        TGroup group = _table.owner!;
        var first = new LeavingInput(new TRect(20, 0, 40, 1));
        group.Insert(first);
        first.Select();
        Show(new ChangingColumns("Name", "Price"));
        AutomationNode column = Item("col:1");
        first.Leaving = () => _table.MoveTo(2, 0);
        Assert.True(SelectVerified(column).Succeeded);
        Assert.Equal((2L, 1), (_table.CurrentRow, _table.CurrentColumn));
        first.Leaving = null;

        var table = new MovingTable(new TRect(1, 1, 59, 13));
        group.Insert(table);
        table.SetDataSource(new ChangingColumns("Name", "Price"));
        for (int i = 0; i < 200 && !table.TryGetRow(1, out _); i++) { Thread.Sleep(5); TableHarness.Pump(); }
        AutomationNode row = _automation.Capture(table).Root.Children.Single(c => c.Id.Item == "row:1");
        Assert.Equal(AutomationItemIdentity.Exact, row.ItemIdentity);
        table.Moved = () => { table.Moved = null; table.MoveTo(2, 0); };
        Assert.Equal(AutomationStatus.Refused, SelectVerified(row).Status);
        Assert.True(SelectVerified(row).Succeeded);
        Assert.Equal(1, table.CurrentRow);
    }

    [Fact]
    public void ARowReplacedBecauseTheCursorMovedIsStaleAlthoughTheCursorIsThere()
    {
        _automation.Register<TTableView>(new TableViewAutomationProvider(row => (string?)row.Tag));
        var table = new MovingTable(new TRect(1, 1, 59, 13));
        _table.owner!.Insert(table);
        var source = new KeyedRows("a", "b", "c");
        table.SetDataSource(source);
        for (int i = 0; i < 200 && !table.TryGetRow(1, out _); i++) { Thread.Sleep(5); TableHarness.Pump(); }
        AutomationNode row = _automation.Capture(table).Root.Children.Single(c => c.Id.Item == "row:1");
        Assert.Equal("b", row.DataKey);
        table.Moved = () => { table.Moved = null; source.Order = new[] { "b", "a", "c" }; table.SetDataSource(source, table.Position); };
        Assert.Equal(AutomationStatus.Stale, SelectVerified(row).Status);
        Assert.Equal(1, table.CurrentRow);
    }

    [Fact]
    public void ARowReplacedWhileTheTableTakesTheFocusIsStale()
    {
        _automation.Register<TTableView>(new TableViewAutomationProvider(row => (string?)row.Tag));
        var first = new LeavingInput(new TRect(20, 0, 40, 1));
        ((TGroup)_table.owner!).Insert(first);
        first.Select();
        var source = new KeyedRows("a", "b", "c");
        Show(source);
        AutomationNode b = Item("row:1"), column = Item("col:1");
        first.Leaving = () => { source.Order = new[] { "b", "a", "c", "d" }; Show(source); };
        Assert.Equal(AutomationStatus.Stale, SelectVerified(b).Status);
        first.Select();
        Assert.Equal(AutomationStatus.Stale, SelectVerified(column).Status);
        Assert.Equal((0L, 0), (_table.CurrentRow, _table.CurrentColumn));
        first.Leaving = null;
    }

    [Fact]
    public void ATableClosedWhileItTakesTheFocusIsStale()
    {
        _automation.Register<TTableView>(new TableViewAutomationProvider());
        var first = new LeavingInput(new TRect(20, 0, 40, 1));
        TGroup group = _table.owner!;
        group.Insert(first);
        first.Select();
        AutomationId table = _automation.Capture(_table).Root.Id;
        first.Leaving = () => group.Remove(_table);
        Assert.Equal(AutomationStatus.Stale, _automation.Perform(table, AutomationActions.Focus).Status);
        first.Leaving = null;
    }

    // ── selectors (TV20-R4b.2) ────────────────────────────────────────────────

    private AutomationMatch Resolve(AutomationSelector selector) => _automation.Capture().Resolve(selector);

    private AutomationMatchStatus Row(string key) =>
        Resolve(new() { DataKey = key, Within = new() { AssignedName = "orders" } }).Status;

    [Fact]
    public void ARowIsResolvedByItsKeyAndOneOutsideTheWindowIsNotAbsent()
    {
        _automation.Register<TTableView>(new TableViewAutomationProvider(row => (string?)row.Tag));
        _table.SetAutomationName("orders");
        var source = new KeyedRows(Enumerable.Range(0, 1000).Select(i => "k" + i).ToArray());
        Show(source);
        AutomationMatch third = Resolve(new() { DataKey = "k2", Role = AutomationRole.TableRow, Within = new() { AssignedName = "orders" } });
        Assert.Equal("row:2", third.Node!.Id.Item);
        Assert.True(SelectVerified(third.Node).Succeeded);
        Assert.Equal(2, _table.CurrentRow);

        Assert.Equal(AutomationMatchStatus.Incomplete, Row("k900"));
        Assert.Equal(AutomationMatchStatus.Incomplete, Resolve(new() { Role = AutomationRole.TableRow, Ordinal = 500 }).Status);
        Assert.Equal(AutomationMatchStatus.NotFound, Resolve(new() { Role = AutomationRole.Button }).Status);
        Assert.Equal(_table.GetAutomationName(), Resolve(new() { AssignedName = "orders" }).Node!.AssignedName);

        _table.MoveTo(900, 0);
        TableHarness.Pump();
        Assert.Equal(AutomationMatchStatus.Found, Row("k900"));

        Show(new KeyedRows("a", "b", "a"));                        // all rows are listed
        Assert.Equal(AutomationMatchStatus.NotFound, Row("k2"));
        Assert.Equal(AutomationMatchStatus.Ambiguous, Row("a"));
        Assert.Equal(AutomationMatchStatus.Found, Row("b"));
        Assert.Equal(AutomationStatus.Stale, SelectVerified(third.Node).Status);
    }

    private sealed class Shrinking(int rows, int columns) : ITableDataSource
    {
        public int Rows = rows;
        public IReadOnlyList<TableColumn> Columns { get; } = Enumerable.Range(0, columns).Select(i => new TableColumn("C" + i)).ToArray();
        public long? RowCount => Rows;
        public ValueTask<TableRowBlock> ReadRowsAsync(long start, int count, CancellationToken cancellationToken) =>
            new(new TableRowBlock(start, Enumerable.Range((int)start, (int)Math.Max(0, Math.Min(count, Rows - start)))
                .Select(i => new TableRow(Columns.Select(_ => new TableCell("x")).ToArray(), "k" + i)).ToArray(), start + count >= Rows));
    }

    [Fact]
    public void ARowTheSourceNoLongerHasIsNotListedAndHidesNoMissingOne()
    {
        _automation.Register<TTableView>(new TableViewAutomationProvider(row => (string?)row.Tag));
        _table.SetAutomationName("orders");
        var source = new Shrinking(12, 2);
        Show(source);
        _table.MoveTo(11, 0);
        _table.MoveTo(_table.TopRow, 0);
        TableHarness.Pump();
        long top = _table.TopRow;
        _table.MoveTo(11, 0);
        Assert.True(top > 0);
        source.Rows = 11;                                          // the table has not looked yet
        AutomationNode table = Table()!;
        Assert.DoesNotContain(table.Children, n => n.Id.Item == "row:11");
        Assert.Equal(AutomationMatchStatus.Incomplete, Row("k0"));
        Assert.Null(table.Value);
    }

    [Theory]
    [InlineData(5, 0)]
    [InlineData(0, 2)]
    [InlineData(0, 0)]
    public void ATableWithoutRowsOrColumnsCanBeCaptured(int rows, int columns)
    {
        _automation.Register<TTableView>(new TableViewAutomationProvider());
        Show(new Shrinking(rows, columns));
        Assert.Equal(columns, Table()!.Children.Count(n => n.Role == AutomationRole.TableColumn));
        Assert.DoesNotContain(Table()!.Children, n => n.Id.Item!.Contains('-'));
    }

    [Fact]
    public void ARowThatIsNotLoadedMayHaveTheKey()
    {
        _automation.Register<TTableView>(new TableViewAutomationProvider(row => (string?)row.Tag));
        _table.SetAutomationName("orders");
        _table.SetDataSource(new KeyedRows("a", "b"));             // its rows have not arrived yet
        Assert.Equal(AutomationMatchStatus.Incomplete, Row("missing"));
        // Its name is a placeholder, so it may be any; its role is known.
        AutomationSelector table = new() { AssignedName = "orders" };
        Assert.Equal(AutomationMatchStatus.Incomplete, Resolve(new() { Name = "Same", Role = AutomationRole.TableRow, Within = table }).Status);
        Assert.Equal(AutomationMatchStatus.Incomplete, Resolve(new() { Name = "Same", Ordinal = 0, Within = table }).Status);
        Assert.Equal(AutomationMatchStatus.NotFound, Resolve(new() { Name = "Same", Role = AutomationRole.TableColumn, Within = table }).Status);
        Assert.Equal("row:1", Resolve(new() { Role = AutomationRole.TableRow, Ordinal = 1, Within = table }).Node!.Id.Item);
        TableHarness.Pump();
        Assert.Equal(AutomationMatchStatus.NotFound, Row("missing"));
    }

    // ── coverage (TV20-R4b.3) ─────────────────────────────────────────────────

    private AutomationNode Register(ITableDataSource? source)
    {
        _automation.Register<TTableView>(new TableViewAutomationProvider(row => row.Tag as string));
        _table.SetAutomationName("orders");
        _table.SetDataSource(source);
        TableHarness.Pump();
        return Table()!;
    }

    private static string?[] Rows(AutomationNode table) => table.Children.Where(n => n.Role == AutomationRole.TableRow).Select(n => n.Name).ToArray();

    private AutomationMatchStatus Find(AutomationRole role, string name, int? ordinal = null) =>
        Resolve(new() { Role = role, Name = name, Ordinal = ordinal, Within = new() { AssignedName = "orders" } }).Status;

    private sealed class Faulty(bool fails) : ITableDataSource
    {
        public IReadOnlyList<TableColumn> Columns { get; } = new[] { new TableColumn("C") };
        public long? RowCount => 3;
        public ValueTask<TableRowBlock> ReadRowsAsync(long start, int count, CancellationToken cancellationToken) => fails
            ? throw new InvalidOperationException("password=hunter2 for db://server")
            : new(new TableRowBlock(start, new[] { new TableRow(new[] { new TableCell("x") }, "k0") }, false));
    }

    [Fact]
    public void ARowThatCouldNotBeReadSaysSoWithoutTheTextOfTheError()
    {
        AutomationNode table = Register(new Faulty(fails: true));
        Assert.Equal(new[] { "Row 1 (error)", "Row 2 (error)", "Row 3 (error)" }, Rows(table));
        Assert.All(table.Children.Where(n => n.Role == AutomationRole.TableRow), n => Assert.Null(n.Value));
        Assert.DoesNotContain("hunter2", string.Join("|", _automation.Capture().Root.DescendantsAndSelf().Select(n => $"{n}{n.Value}{n.DataKey}")));
        Assert.Equal(AutomationMatchStatus.Incomplete, Row("k0"));
        Assert.Equal(AutomationMatchStatus.Incomplete, Find(AutomationRole.TableRow, "Order 1"));
    }

    [Fact]
    public void ARowTheSourceDidNotSupplyIsNotCalledLoading()
    {
        AutomationNode table = Register(new Faulty(fails: false));
        Assert.Equal("Row 1", Rows(table)[0]);
        Assert.All(Rows(table)[1..], name => Assert.EndsWith("(not supplied)", name));
        Assert.Equal(AutomationMatchStatus.Found, Row("k0"));
        Assert.Equal(AutomationMatchStatus.Incomplete, Row("k1"));
    }

    [Fact]
    public void AnUnknownNumberOfRowsIsNeverTakenForAll()
    {
        AutomationNode table = Register(new SyntheticTable(2, 100_000) { CountIsKnown = false });
        Assert.Null(_table.RowCount);
        Assert.Equal(_table.KnownRowCount, table.ItemCount);
        Assert.True(table.Has(AutomationStates.Truncated));
        Assert.True(_automation.Capture().IsTruncated);
        Assert.Equal(AutomationMatchStatus.Incomplete, Find(AutomationRole.TableRow, "Row 90000"));
        Assert.Equal(AutomationMatchStatus.NotFound, Find(AutomationRole.TableColumn, "C9"));     // the columns are all there
    }

    [Fact]
    public void ACompleteTableIsNotTruncatedAndAnotherOneOfTheSameSizeIsNotTakenForIt()
    {
        AutomationNode before = Register(new KeyedRows("a", "b", "c"));
        Assert.False(before.Has(AutomationStates.Truncated));
        AutomationNode b = before.Children.Single(n => n.DataKey == "b"), column = before.Children[0];
        Show(new KeyedRows("x", "b", "z"));                        // as many rows and columns, and even the same key
        AutomationNode after = Table()!;
        Assert.Equal((before.ItemCount, before.Children.Count), (after.ItemCount, after.Children.Count));
        Assert.Equal(AutomationMatchStatus.NotFound, Row("a"));
        Assert.Equal(AutomationMatchStatus.Found, Row("b"));
        Assert.Equal(AutomationStatus.Stale, SelectVerified(b).Status);
        Assert.Equal(AutomationStatus.Stale, SelectVerified(column).Status);
        Assert.Equal(0, _table.CurrentRow);
    }

    // Adds an item of its own to the description of the table, with the same total or with another one.
    private sealed class Beside(TableViewAutomationProvider table, long? count) : AutomationProvider
    {
        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            node.ItemCount = count;
            node.AddItem("filter", AutomationRole.Text, "Filter");
            table.Describe(view, node);
        }
    }

    [Theory]
    [InlineData(3)]      // as many as the table has rows
    [InlineData(50)]
    public void ItemsOfAnApplicationBesideTheRowsMayNotAllBeListed(long count)
    {
        Register(new KeyedRows("a", "b", "c"));
        _automation.Unregister(typeof(TTableView));
        _automation.Register<TTableView>(new Beside(new TableViewAutomationProvider(), count));
        AutomationSelector missing = new() { Name = "Sort", Within = new() { AssignedName = "orders" } };
        Assert.Equal(AutomationMatchStatus.Incomplete, Resolve(missing).Status);
        Assert.Equal(AutomationMatchStatus.Found, Resolve(new() { AssignedName = "orders" }).Status);
    }

    [Fact]
    public void AnApplicationThatFillsTheRoomWithItemsBesideTheRowsMayHaveMore()
    {
        int all = Register(new KeyedRows("a", "b", "c")).Children.Count + 1;
        _automation.Unregister(typeof(TTableView));
        _automation.Register<TTableView>(new Beside(new TableViewAutomationProvider(), null));
        AutomationSelector missing = new() { Name = "Sort", Within = new() { AssignedName = "orders" } };
        Assert.Equal(AutomationMatchStatus.NotFound, Resolve(missing).Status);
        _automation.MaxItemsPerCollection = all;
        Assert.Equal(all, Table()!.Children.Count);
        Assert.Equal(AutomationMatchStatus.Incomplete, Resolve(missing).Status);
    }

    [Theory]
    [InlineData(1, new[] { "row:20" })]
    [InlineData(2, new[] { "col:30", "row:20" })]
    [InlineData(5, new[] { "col:0", "col:30", "row:20", "row:21", "row:22" })]
    public void AWideTableKeepsItsCurrentColumnAndRoomForRows(int limit, string[] expected)
    {
        Register(new SyntheticTable(40, 1000));
        _table.MoveTo(20, 30);
        _table.MoveTo(20 + _table.VisibleRowCount - 1, 30);
        _table.MoveTo(20, 30);
        TableHarness.Pump();
        _automation.MaxItemsPerCollection = limit;
        long top = _table.TopRow;
        AutomationNode table = Table()!;
        Assert.Equal(expected.Length, table.Children.Count);
        Assert.Equal(expected.Count(e => e[0] == 'c'), table.Children.Count(n => n.Role == AutomationRole.TableColumn));
        Assert.Contains(table.Children, n => n.Id.Item == "row:20" && n.Has(AutomationStates.Current));
        if (limit > 1) Assert.Contains(table.Children, n => n.Id.Item == "col:30" && n.Has(AutomationStates.Current));
        Assert.True(table.Has(AutomationStates.Truncated));
        Assert.Equal(AutomationMatchStatus.Incomplete, Find(AutomationRole.TableColumn, "C17"));
        Assert.True(top <= 20);
    }

    [Fact]
    public void ColumnsOutOfSightAreListedAndCanBeSelected()
    {
        AutomationNode table = Register(new SyntheticTable(40, 3));
        Assert.Equal(40, table.Children.Count(n => n.Role == AutomationRole.TableColumn));
        Assert.True(SelectVerified(table.Children.Single(n => n.Name == "C39")).Succeeded);
        Assert.Equal(39, _table.CurrentColumn);
        Assert.Equal(AutomationMatchStatus.NotFound, Find(AutomationRole.TableColumn, "C40"));
    }

    private sealed class Reads(int columns, long? rows, Func<long, int, TableRowBlock> read) : ITableDataSource
    {
        public IReadOnlyList<TableColumn> Columns { get; } = Enumerable.Range(0, columns).Select(i => new TableColumn("C" + i)).ToArray();
        public long? RowCount => rows;
        public ValueTask<TableRowBlock> ReadRowsAsync(long start, int count, CancellationToken cancellationToken) => new(read(start, count));
    }

    private static TableRowBlock Block(long start, int count, int cells = 1) =>
        new(start, Enumerable.Range(0, count).Select(i => new TableRow(Enumerable.Range(0, cells).Select(c => new TableCell($"r{start + i}c{c}")).ToArray())).ToArray(), false);

    [Fact]
    public void RowsInSightBeyondThoseFoundSoFarAreListedWithTheirState()
    {
        AutomationNode table = Register(new Reads(1, null, (_, _) => throw new IOException("x")));
        Assert.Equal(0, table.ItemCount);
        Assert.Equal(_table.VisibleRowCount, Rows(table).Length);
        Assert.All(Rows(table), name => Assert.EndsWith("(error)", name));
        Assert.Equal("Row 1, C0", table.Value);
        Assert.True(table.Has(AutomationStates.Truncated));

        Show(new Reads(1, null, (start, count) => start >= TTableView.RowsPerRead ? throw new IOException("x") : Block(start, count)));
        long row = TTableView.RowsPerRead + 2;
        _table.MoveTo(row, 0);
        TableHarness.Pump();
        table = Table()!;
        AutomationNode current = table.Children.Single(n => n.Role == AutomationRole.TableRow && n.Has(AutomationStates.Current));
        Assert.Equal(("row:" + row, $"Row {row + 1} (error)"), (current.Id.Item, current.Name));
        Assert.Contains(table.Children, n => n.Value == $"r{TTableView.RowsPerRead - 1}c0");
        Assert.True(_automation.Perform(table.Id with { Item = "row:" + (row - 1) }, AutomationActions.Select).Succeeded);
        Assert.Equal(row - 1, _table.CurrentRow);
        Assert.Equal(AutomationStatus.NotFound, _automation.Perform(table.Id with { Item = "row:100000" }, AutomationActions.Select).Status);
    }

    [Fact]
    public void FindingTheEndWhileTheFocusMovesIsNoChangeOfTheData()
    {
        TableRowBlock Read(long start, int count) => start + count < 100 ? Block(start, count)
            : new(start, Block(start, (int)(100 - start)).Rows, true);
        AutomationNode table = Register(new Reads(1, null, Read));
        Assert.Null(_table.RowCount);
        var other = new TInputLine(new TRect(1, 0, 10, 1), 10);
        _table.owner!.Insert(other);
        other.Select();
        // Leaving the other control runs a loop in which the last rows arrive.
        other.Validator = new Loop(() => { _table.MoveTo(TTableView.RowsPerRead + 1, 0); TableHarness.Pump(); });
        other.options |= TSharpVision.Constants.Views.ofValidate;
        Assert.True(_automation.Perform(table.Id with { Item = "row:3" }, AutomationActions.Select).Succeeded);
        Assert.Equal((100L, 3L), (_table.RowCount, _table.CurrentRow));
    }

    private sealed class Loop(Action run) : TValidator
    {
        public override bool IsValid(string? s) { run(); return true; }
    }

    [Fact]
    public void ATableWithoutColumnsHasNoRowToSelect()
    {
        AutomationNode table = Register(new Reads(0, 10, (start, count) => Block(start, count)));
        Assert.Empty(table.Children);
        Assert.Equal(10, table.ItemCount);
        Assert.Equal(AutomationStatus.NotFound, _automation.Perform(table.Id with { Item = "row:3" }, AutomationActions.Select).Status);
        Assert.Equal(AutomationMatchStatus.Incomplete, Find(AutomationRole.TableRow, "Row 4"));
    }

    [Fact]
    public void CellsTheTableIgnoresAreNotTold() =>
        Assert.Equal("r0c0", Register(new Reads(1, 2, (start, count) => Block(start, count, cells: 3))).Children.First(n => n.Role == AutomationRole.TableRow).Value);

    [Fact]
    public void ATableWithoutASourceHasNoItemsAndNoAction()
    {
        AutomationNode table = Register(null);
        Assert.Equal((AutomationRole.Table, null, null, 0), (table.Role, table.Value, table.ItemCount, table.Children.Count));
        Assert.Equal(AutomationStatus.NotFound, _automation.Perform(table.Id with { Item = "row:0" }, AutomationActions.Select).Status);
        foreach (AutomationActions action in new[] { AutomationActions.Invoke, AutomationActions.SetText, AutomationActions.Expand })
            Assert.Equal(AutomationStatus.Unsupported, _automation.Perform(table.Id, action, "x").Status);
    }
}
