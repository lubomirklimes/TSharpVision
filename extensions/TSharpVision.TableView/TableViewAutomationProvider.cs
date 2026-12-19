#pragma warning disable TSVAUTO001 // the experimental automation API of TSharpVision
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using TSharpVision.Automation;

namespace TSharpVision.TableView;

/// <summary>
/// Automation description of <see cref="TTableView"/>: a table whose columns and visible rows are items. Register it
/// with <c>automation.Register&lt;TTableView&gt;(new TableViewAutomationProvider())</c>.
/// </summary>
/// <remarks>
/// Rows are listed only for the visible window and the current row, bounded by
/// <see cref="AutomationNodeBuilder.MaxItems"/>; <see cref="AutomationNode.ItemCount"/> is the row count (the rows
/// discovered so far while it is unknown). A row whose block has not been read yet is listed as loading, without a
/// value. Item keys: <c>col:N</c> and <c>row:N</c> (zero-based). Select on a row or column moves the current cell
/// there through <see cref="TTableView.MoveTo"/>, as the keyboard would.
/// </remarks>
[Experimental("TSVAUTO001")]
public sealed class TableViewAutomationProvider : AutomationProvider
{
    private const string ColumnPrefix = "col:";
    private const string RowPrefix = "row:";

    /// <inheritdoc />
    public override void Describe(TView view, AutomationNodeBuilder node)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(node);
        node.Role = AutomationRole.Table;
        if (view is not TTableView table || table.DataSource is not { } source) return;

        IReadOnlyList<TableColumn> columns = source.Columns;
        long rows = table.RowCount ?? table.KnownRowCount;
        node.ItemCount = rows;
        if (rows > 0 && table.CurrentColumn < columns.Count)
            node.Value = $"Row {table.CurrentRow + 1}, {columns[table.CurrentColumn].Title}";

        for (int c = 0; c < columns.Count; c++)
        {
            AutomationNodeBuilder? column = node.AddItem(ColumnPrefix + c.ToString(CultureInfo.InvariantCulture),
                AutomationRole.TableColumn, columns[c].Title);
            if (column == null) return;
            column.States = AutomationStates.Visible | AutomationStates.Enabled;
            if (c == table.CurrentColumn) column.States |= AutomationStates.Selected;
            column.Actions = AutomationActions.Select;
        }

        var positions = new List<long>();
        long top = table.TopRow, end = Math.Min(rows, top + table.VisibleRowCount);
        if (rows > 0 && (table.CurrentRow < top || table.CurrentRow >= end)) positions.Add(table.CurrentRow);
        for (long r = top; r < end; r++) positions.Add(r);
        positions.Sort();

        foreach (long r in positions)
        {
            bool loaded = table.TryGetRow(r, out TableRow? row);
            string name = row?.Label is { Length: > 0 } label ? label : "Row " + (r + 1).ToString(CultureInfo.InvariantCulture);
            AutomationNodeBuilder? item = node.AddItem(RowPrefix + r.ToString(CultureInfo.InvariantCulture), AutomationRole.TableRow,
                loaded ? name : name + " (loading)");
            if (item == null) return;
            item.States = AutomationStates.Visible | AutomationStates.Enabled;
            if (r == table.CurrentRow) item.States |= AutomationStates.Selected;
            if (loaded) item.Value = string.Join(" | ", row!.Cells.Select(cell => cell.Text));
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
            return table.Focus() ? AutomationResult.Success : new(AutomationStatus.Refused, "The focus could not move to the table.");
        }
        if (action != AutomationActions.Select) return AutomationResult.Unsupported();
        if (table.DataSource is null) return new(AutomationStatus.NotFound, "The table has no data.");

        long row = table.CurrentRow;
        int column = table.CurrentColumn;
        if (item.StartsWith(RowPrefix, StringComparison.Ordinal)
            && long.TryParse(item.AsSpan(RowPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out long r))
        {
            long count = table.RowCount ?? table.KnownRowCount;
            if (r >= count) return new(AutomationStatus.NotFound, $"Row {r} is beyond the {count} rows known.");
            row = r;
        }
        else if (item.StartsWith(ColumnPrefix, StringComparison.Ordinal)
            && int.TryParse(item.AsSpan(ColumnPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int c))
        {
            if (c >= table.ColumnCount) return new(AutomationStatus.NotFound, $"Column {c} does not exist.");
            column = c;
        }
        else
        {
            return new(AutomationStatus.NotFound, $"No table item {item}.");
        }

        if (!table.Focus()) return new(AutomationStatus.Refused, "The focus could not move to the table.");
        table.MoveTo(row, column);
        return AutomationResult.Success;
    }
}
