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
        Assert.True(columns[0].Has(AutomationStates.Selected));

        var rows = table.Children.Where(c => c.Role == AutomationRole.TableRow).ToArray();
        Assert.Equal(_table.VisibleRowCount, rows.Length);         // a window, not 100 000 rows
        Assert.Equal("row:0", rows[0].Id.Item);
        Assert.Equal("r0c0 | r0c1 | r0c2", rows[0].Value);
        Assert.True(rows[0].Has(AutomationStates.Selected));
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
        Assert.True(current.Has(AutomationStates.Selected));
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
    public void RowListingHonoursTheCollectionLimit()
    {
        _automation.Register<TTableView>(new TableViewAutomationProvider());
        _automation.MaxItemsPerCollection = 4;
        AutomationNode table = Table()!;
        Assert.Equal(4, table.Children.Count);                     // 3 columns + 1 row
        Assert.True(table.Has(AutomationStates.Truncated));
    }
}
