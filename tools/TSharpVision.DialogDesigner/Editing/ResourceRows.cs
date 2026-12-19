using TSharpVision.DialogDesigner.Model;

namespace TSharpVision.DialogDesigner.Editing;

/// <summary>What an entry row of a menu, status line or string table stands for.</summary>
public enum RowKind
{
    MenuItem,
    MenuSeparator,
    Submenu,
    StatusRange,
    StatusItem,
    String,
}

/// <summary>One line of a resource editor: display text and the path to the element.</summary>
public sealed record ResourceRow(string Text, RowKind Kind, IReadOnlyList<int> Path);

/// <summary>
/// Flattens menus, status lines and string tables into editor rows and edits them by
/// row path. Every operation works on a copy of the resource and returns it, so the
/// caller can record it as one undoable step (<see cref="DocumentEditor.ReplaceResource"/>).
/// </summary>
public static class ResourceRows
{
    // ── Rows ──────────────────────────────────────────────────────────────

    public static List<ResourceRow> Rows(DesignResource resource)
    {
        var rows = new List<ResourceRow>();
        switch (resource)
        {
            case DesignMenuData m:
                AddMenuRows(rows, m.Items, new List<int>(), 0);
                break;
            case DesignStatusBarData s:
                for (int r = 0; r < s.Ranges.Count; r++)
                {
                    var range = s.Ranges[r];
                    rows.Add(new ResourceRow($"Help contexts {range.Min}..{range.Max}", RowKind.StatusRange, new[] { r }));
                    for (int i = 0; i < range.Items.Count; i++)
                    {
                        var item = range.Items[i];
                        rows.Add(new ResourceRow("    " + item.Text + Details(item.Command, item.KeyText), RowKind.StatusItem, new[] { r, i }));
                    }
                }
                break;
            case DesignStringTableData t:
                for (int i = 0; i < t.Entries.Count; i++)
                    rows.Add(new ResourceRow($"{t.Entries[i].Key} = {t.Entries[i].Value}", RowKind.String, new[] { i }));
                break;
        }
        return rows;
    }

    private static void AddMenuRows(List<ResourceRow> rows, List<DesignMenuEntry> entries, List<int> parent, int depth)
    {
        string indent = new(' ', depth * 4);
        for (int i = 0; i < entries.Count; i++)
        {
            var path = new List<int>(parent) { i };
            var e = entries[i];
            switch (e.Kind)
            {
                case DesignMenuEntryKind.Separator:
                    rows.Add(new ResourceRow(indent + "────────", RowKind.MenuSeparator, path));
                    break;
                case DesignMenuEntryKind.Submenu:
                    rows.Add(new ResourceRow(indent + e.Title + "  ►", RowKind.Submenu, path));
                    AddMenuRows(rows, e.Children, path, depth + 1);
                    break;
                default:
                    rows.Add(new ResourceRow(indent + e.Title + Details(e.Command, e.KeyText), RowKind.MenuItem, path));
                    break;
            }
        }
    }

    private static string Details(string command, string key)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(command)) parts.Add(command);
        if (!string.IsNullOrEmpty(key)) parts.Add(key);
        return parts.Count == 0 ? string.Empty : "   (" + string.Join(", ", parts) + ")";
    }

    // ── Menu operations ───────────────────────────────────────────────────

    /// <summary>
    /// Inserts <paramref name="entry"/> into a copy of <paramref name="menu"/>: into a
    /// selected submenu as its first entry, otherwise after the selected entry (at the end
    /// when nothing is selected). Returns the copy and the new entry's path.
    /// </summary>
    public static (DesignMenuData Menu, List<int> Path) InsertMenuEntry(DesignMenuData menu, IReadOnlyList<int> selected, DesignMenuEntry entry)
    {
        var copy = (DesignMenuData)menu.Clone();
        if (selected == null || selected.Count == 0)
        {
            copy.Items.Add(entry);
            return (copy, new List<int> { copy.Items.Count - 1 });
        }
        var target = MenuEntryAt(copy.Items, selected);
        if (target.Kind == DesignMenuEntryKind.Submenu)
        {
            target.Children.Insert(0, entry);
            return (copy, new List<int>(selected) { 0 });
        }
        var siblings = MenuSiblings(copy.Items, selected);
        int index = selected[^1] + 1;
        siblings.Insert(index, entry);
        var path = selected.Take(selected.Count - 1).ToList();
        path.Add(index);
        return (copy, path);
    }

    public static DesignMenuData DeleteMenuEntry(DesignMenuData menu, IReadOnlyList<int> path)
    {
        var copy = (DesignMenuData)menu.Clone();
        MenuSiblings(copy.Items, path).RemoveAt(path[^1]);
        return copy;
    }

    /// <summary>Moves an entry among its siblings; returns null when it cannot move further.</summary>
    public static (DesignMenuData Menu, List<int> Path)? MoveMenuEntry(DesignMenuData menu, IReadOnlyList<int> path, int direction)
    {
        var copy = (DesignMenuData)menu.Clone();
        var siblings = MenuSiblings(copy.Items, path);
        int i = path[^1], j = i + Math.Sign(direction);
        if (j < 0 || j >= siblings.Count) return null;
        (siblings[i], siblings[j]) = (siblings[j], siblings[i]);
        var newPath = path.Take(path.Count - 1).ToList();
        newPath.Add(j);
        return (copy, newPath);
    }

    /// <summary>Replaces the entry at <paramref name="path"/> with <paramref name="edited"/> (children kept from the edit).</summary>
    public static DesignMenuData ReplaceMenuEntry(DesignMenuData menu, IReadOnlyList<int> path, DesignMenuEntry edited)
    {
        var copy = (DesignMenuData)menu.Clone();
        MenuSiblings(copy.Items, path)[path[^1]] = edited;
        return copy;
    }

    public static DesignMenuEntry MenuEntryAt(List<DesignMenuEntry> items, IReadOnlyList<int> path)
        => MenuSiblings(items, path)[path[^1]];

    private static List<DesignMenuEntry> MenuSiblings(List<DesignMenuEntry> items, IReadOnlyList<int> path)
    {
        var list = items;
        for (int k = 0; k < path.Count - 1; k++)
            list = list[path[k]].Children;
        return list;
    }

    // ── Status line operations ────────────────────────────────────────────

    /// <summary>Adds a range after the selected range (or at the end).</summary>
    public static (DesignStatusBarData Bar, List<int> Path) InsertStatusRange(DesignStatusBarData bar, IReadOnlyList<int> selected, DesignStatusRange range)
    {
        var copy = (DesignStatusBarData)bar.Clone();
        int index = selected is { Count: > 0 } ? selected[0] + 1 : copy.Ranges.Count;
        copy.Ranges.Insert(index, range);
        return (copy, new List<int> { index });
    }

    /// <summary>Adds an item to the selected range (after the selected item); null when no range is selected or exists.</summary>
    public static (DesignStatusBarData Bar, List<int> Path)? InsertStatusItem(DesignStatusBarData bar, IReadOnlyList<int> selected, DesignStatusItem item)
    {
        var copy = (DesignStatusBarData)bar.Clone();
        if (copy.Ranges.Count == 0) return null;
        int r = selected is { Count: > 0 } ? selected[0] : copy.Ranges.Count - 1;
        int index = selected is { Count: 2 } ? selected[1] + 1 : copy.Ranges[r].Items.Count;
        copy.Ranges[r].Items.Insert(index, item);
        return (copy, new List<int> { r, index });
    }

    public static DesignStatusBarData DeleteStatusRow(DesignStatusBarData bar, IReadOnlyList<int> path)
    {
        var copy = (DesignStatusBarData)bar.Clone();
        if (path.Count == 1) copy.Ranges.RemoveAt(path[0]);
        else copy.Ranges[path[0]].Items.RemoveAt(path[1]);
        return copy;
    }

    public static (DesignStatusBarData Bar, List<int> Path)? MoveStatusRow(DesignStatusBarData bar, IReadOnlyList<int> path, int direction)
    {
        var copy = (DesignStatusBarData)bar.Clone();
        int d = Math.Sign(direction);
        if (path.Count == 1)
        {
            int i = path[0], j = i + d;
            if (j < 0 || j >= copy.Ranges.Count) return null;
            (copy.Ranges[i], copy.Ranges[j]) = (copy.Ranges[j], copy.Ranges[i]);
            return (copy, new List<int> { j });
        }
        var items = copy.Ranges[path[0]].Items;
        int a = path[1], b = a + d;
        if (b < 0 || b >= items.Count) return null;
        (items[a], items[b]) = (items[b], items[a]);
        return (copy, new List<int> { path[0], b });
    }

    // ── String table operations ───────────────────────────────────────────

    /// <summary>A key no entry of <paramref name="table"/> uses yet.</summary>
    public static string UniqueStringKey(DesignStringTableData table, string baseKey = "NewString")
    {
        if (table.Entries.All(e => e.Key != baseKey)) return baseKey;
        for (int i = 2; ; i++)
            if (table.Entries.All(e => e.Key != baseKey + i)) return baseKey + i;
    }

    public static (DesignStringTableData Table, List<int> Path) InsertString(DesignStringTableData table, IReadOnlyList<int> selected, DesignStringEntry entry)
    {
        var copy = (DesignStringTableData)table.Clone();
        int index = selected is { Count: > 0 } ? selected[0] + 1 : copy.Entries.Count;
        copy.Entries.Insert(index, entry);
        return (copy, new List<int> { index });
    }

    public static DesignStringTableData DeleteString(DesignStringTableData table, IReadOnlyList<int> path)
    {
        var copy = (DesignStringTableData)table.Clone();
        copy.Entries.RemoveAt(path[0]);
        return copy;
    }

    public static (DesignStringTableData Table, List<int> Path)? MoveString(DesignStringTableData table, IReadOnlyList<int> path, int direction)
    {
        var copy = (DesignStringTableData)table.Clone();
        int i = path[0], j = i + Math.Sign(direction);
        if (j < 0 || j >= copy.Entries.Count) return null;
        (copy.Entries[i], copy.Entries[j]) = (copy.Entries[j], copy.Entries[i]);
        return (copy, new List<int> { j });
    }

    /// <summary>Replaces the entry at <paramref name="path"/>; refuses a key another entry already has.</summary>
    public static DesignStringTableData ReplaceString(DesignStringTableData table, IReadOnlyList<int> path, DesignStringEntry edited)
    {
        if (table.Entries.Where((e, i) => i != path[0]).Any(e => e.Key == edited.Key))
            throw new DesignEditException($"The key \"{edited.Key}\" is already used in this table.");
        var copy = (DesignStringTableData)table.Clone();
        copy.Entries[path[0]] = edited;
        return copy;
    }
}
