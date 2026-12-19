#pragma warning disable TSVAUTO001 // the experimental automation API of TSharpVision
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using TSharpVision.Automation;

namespace TSharpVision.TableView;

/// <summary>
/// Automation description of <see cref="TTableView"/>: a table whose columns and visible rows are items. Register it
/// with <c>automation.Register&lt;TTableView&gt;(new TableViewAutomationProvider())</c>, or share it with every automation of the program with
/// <c>program.RegisterSharedAutomationProvider&lt;TTableView&gt;(...)</c>. It keeps nothing but the function for the row keys.
/// </summary>
/// <remarks>
/// Rows are listed only for the visible window and the current row; <see cref="AutomationNode.ItemCount"/> is the row count.
/// While that is unknown, it is the number of rows discovered so far, the table is <see cref="AutomationStates.Truncated"/>, and
/// rows in sight beyond that number are listed too, although they may turn out not to exist. A table without columns lists no rows.
/// <para>
/// Columns and rows together are bounded by <see cref="AutomationNodeBuilder.MaxItems"/>. Rows keep up to half of the room,
/// and the current row and, from a limit of 2, the current column are always listed. Columns that are scrolled out of sight are
/// listed like the others.
/// </para>
/// <para>
/// A row without data has no value and says why in its name: "(loading)", "(error)" when its block could not be read,
/// "(not supplied)" when the source left it out. The text of the error is not reported. The table reads only the rows it has
/// room to show, so others stay "(loading)".
/// </para>
/// <para>
/// Item keys: <c>col:N</c> and <c>row:N</c> (zero-based). Select on a row or column moves the current cell there through
/// <see cref="TTableView.MoveTo"/>, as the keyboard would. A table has no action for opening a row, so there is no Invoke.
/// </para>
/// <para>
/// A column is <see cref="AutomationItemIdentity.Exact"/> until the view gets another data source. A row is so only with a
/// key of the application (see <see cref="TableViewAutomationProvider(Func{TableRow, string})"/>) and while it is loaded;
/// the key belongs to the data source it was read from. A verified action on a row captured without key, or while it was loading, is
/// <see cref="AutomationStatus.Unsupported"/>; capture the row again when it is loaded.
/// </para>
/// </remarks>
[Experimental("TSVAUTO001")]
public sealed class TableViewAutomationProvider : AutomationProvider
{
    private const string ColumnPrefix = "col:";
    private const string RowPrefix = "row:";
    private readonly Func<TableRow, string?>? _rowKey;

    /// <summary>Creates the provider without row keys: rows are known by their position and text only.</summary>
    public TableViewAutomationProvider()
    {
    }

    /// <summary>Creates the provider with stable row keys, so that verified actions can be performed on rows.</summary>
    /// <param name="rowKey">
    /// Returns the key of a row, for example from <see cref="TableRow.Tag"/>, or null when it has none. Among all rows of a
    /// data source a key must name one row, always the same one; see <see cref="AutomationProvider.GetDataKey"/>.
    /// </param>
    public TableViewAutomationProvider(Func<TableRow, string?> rowKey)
    {
        ArgumentNullException.ThrowIfNull(rowKey);
        _rowKey = rowKey;
    }

    /// <inheritdoc />
    public override string? GetDataKey(TView view, string item) =>
        _rowKey != null && view is TTableView table && IsRow(item, out long r) && table.TryGetRow(r, out TableRow? row) ? _rowKey(row) : null;

    internal override AutomationEvidence? EvidenceOf(TView view, string item, TAutomation automation)
    {
        if (view is not TTableView { DataSource: { } source } table) return null;
        if (IsColumn(item, out int c)) return c < table.ColumnCount ? ColumnEvidence(table) : null;
        return IsRow(item, out long r) && r < table.ReachableRowEnd
            ? RowEvidence(source, table.TryGetRow(r, out _), automation) : null;
    }

    // The view reads the columns once for a data source and shows that copy.
    private static AutomationEvidence ColumnEvidence(TTableView table) =>
        new(AutomationItemIdentity.Exact) { Revision = table.DataGeneration };

    private static AutomationEvidence RowEvidence(ITableDataSource source, bool loaded, TAutomation automation) =>
        new(loaded ? AutomationItemIdentity.Checked : AutomationItemIdentity.Positional) { Object = automation.NumberOf(source) };

    private static bool IsRow(string item, out long row)
    {
        row = 0;
        return item.StartsWith(RowPrefix, StringComparison.Ordinal)
            && long.TryParse(item.AsSpan(RowPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out row);
    }

    private static bool IsColumn(string item, out int column)
    {
        column = 0;
        return item.StartsWith(ColumnPrefix, StringComparison.Ordinal)
            && int.TryParse(item.AsSpan(ColumnPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out column);
    }

    /// <inheritdoc />
    public override void Describe(TView view, AutomationNodeBuilder node)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(node);
        node.Role = AutomationRole.Table;
        if (view is not TTableView table || table.DataSource is not { } source) return;
        long? before = node.ItemCount;   // of a provider that calls this one
        int listed = node.Items.Count;
        node.FrameworkDescribes = true;
        try { Describe(table, source, node); }
        finally { node.FrameworkDescribes = false; }
        node.KnownItemCount = node.ItemCount;
        node.FrameworkItems = listed == 0 ? node.Items.Count : -1;
        if (before != null && (before != node.ItemCount || (listed != 0 && before > listed))) node.Omission |= AutomationOmission.Items;
    }

    private static void Describe(TTableView table, ITableDataSource source, AutomationNodeBuilder node)
    {
        IReadOnlyList<TableColumn> columns = table.ShownColumns;
        long? known = table.RowCount;
        long count = known ?? table.KnownRowCount, rows = known is long all && columns.Count > 0 ? all : table.ReachableRowEnd;
        node.ItemCount = count;
        // The source may have shrunk since the table looked at it last.
        bool hasCurrent = table.CurrentRow >= 0 && table.CurrentRow < rows;
        if (hasCurrent && table.CurrentColumn >= 0 && table.CurrentColumn < columns.Count)
            node.Value = $"Row {table.CurrentRow + 1}, {columns[table.CurrentColumn].Title}";

        AutomationStates current = AutomationStates.Current
            | (node.States.HasFlag(AutomationStates.Focused) ? AutomationStates.Focused : AutomationStates.None);
        long top = table.TopRow, end = Math.Min(rows, top + table.VisibleRowCount);
        long shown = Math.Max(0, end - top) + (hasCurrent && (table.CurrentRow < top || table.CurrentRow >= end) ? 1 : 0);
        int room = node.RoomForItems, forRows = (int)Math.Min(shown, (room + 1) / 2);
        List<long> columnPositions = BuiltInAutomation.Window(0, columns.Count, table.CurrentColumn, columns.Count, room - forRows, out bool columnsCut);
        if (columnsCut) node.MarkItemsTruncated(AutomationOmission.TableColumns);
        foreach (int c in columnPositions)
        {
            AutomationNodeBuilder? column = node.AddItem(ColumnPrefix + c.ToString(CultureInfo.InvariantCulture),
                AutomationRole.TableColumn, columns[c].Title);
            if (column == null) return;
            column.States = AutomationStates.Visible | AutomationStates.Enabled;
            if (c == table.CurrentColumn) column.States |= current;
            column.Evidence = ColumnEvidence(table);
            column.Actions = AutomationActions.Select;
        }

        List<long> positions = BuiltInAutomation.Window(top, end, table.CurrentRow, rows, node.RoomForItems, out bool rowsCut);
        // ItemCount tells of the rows outside the window, but not that there may be more than it says.
        if (rowsCut || known == null) node.MarkItemsTruncated(AutomationOmission.TableRows);
        else if (positions.Count < count) node.Omission |= AutomationOmission.TableRows;

        foreach (long r in positions)
        {
            bool loaded = table.TryGetRow(r, out TableRow? row);
            string? problem = loaded ? null : table.RowProblem(r);
            string name = row?.Label is { Length: > 0 } label ? label : "Row " + (r + 1).ToString(CultureInfo.InvariantCulture);
            AutomationNodeBuilder? item = node.AddItem(RowPrefix + r.ToString(CultureInfo.InvariantCulture), AutomationRole.TableRow,
                loaded ? name : $"{name} ({problem})");
            if (item == null) return;
            if (!loaded) item.Omission |= AutomationOmission.OwnName;
            item.States = AutomationStates.Visible | AutomationStates.Enabled;
            if (r == table.CurrentRow) item.States |= current;
            if (loaded) item.Value = string.Join(" | ", row!.Cells.Take(columns.Count).Select(cell => cell.Text));   // the table ignores others
            item.Evidence = RowEvidence(source, loaded, item.Automation);
            item.Actions = AutomationActions.Select;
        }
    }

    /// <inheritdoc />
    public override AutomationResult Perform(TView view, string? item, AutomationActions action, string? text)
    {
        if (view is not TTableView table) return AutomationResult.Unsupported();
        if (item == null)
        {
            if (action != AutomationActions.Focus) return AutomationResult.Unsupported();
            bool running = table.FindProgram() != null;
            if (!table.Focus()) return new(AutomationStatus.Refused, "The focus could not move to the table.");
            return running ? CheckTarget(table) : AutomationResult.Success;
        }
        if (action != AutomationActions.Select) return AutomationResult.Unsupported();
        if (table.DataSource is null) return new(AutomationStatus.NotFound, "The table has no data.");

        long? row = null;
        int? column = null;
        if (IsRow(item, out long r))
        {
            long end = table.ReachableRowEnd;
            if (r >= end) return new(AutomationStatus.NotFound, $"Row {r} is beyond the {end} rows that can be reached.");
            row = r;
        }
        else if (IsColumn(item, out int c))
        {
            if (c >= table.ColumnCount) return new(AutomationStatus.NotFound, $"Column {c} does not exist.");
            column = c;
        }
        else
        {
            return new(AutomationStatus.NotFound, $"No table item {item}.");
        }

        ITableDataSource source = table.DataSource;
        long? known = table.RowCount;
        bool inProgram = table.FindProgram() != null;
        if (!table.Focus()) return new(AutomationStatus.Refused, "The focus could not move to the table.");
        // Moving the focus runs application code; MoveTo would clamp to another row or column if the data changed.
        if (inProgram)
        {
            AutomationResult still = CheckTarget(table);
            if (!still.Succeeded) return still;
        }
        if (!ReferenceEquals(source, table.DataSource) || column >= table.ColumnCount
            || row >= table.ReachableRowEnd || (known != null && table.RowCount < known))   // finding the unknown end is no change
            return new(TAutomation.IsVerifying ? AutomationStatus.Stale : AutomationStatus.Refused, "The table's data changed while it took the focus; capture again.");
        table.MoveTo(row ?? table.CurrentRow, column ?? table.CurrentColumn);
        if (!TAutomation.IsVerifying) return AutomationResult.Success;
        // The view tells its application about the move, which may have moved it on.
        AutomationResult after = CheckTarget(table);
        return !after.Succeeded || (table.CurrentRow == (row ?? table.CurrentRow) && table.CurrentColumn == (column ?? table.CurrentColumn))
            ? after : new(AutomationStatus.Refused, "The table moved to another cell than the one asked for.");
    }
}
