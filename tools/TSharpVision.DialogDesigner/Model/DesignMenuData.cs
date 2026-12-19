namespace TSharpVision.DialogDesigner.Model;

/// <summary>A menu bar resource: <c>resource menu "key" { … }</c>.</summary>
public sealed class DesignMenuData : DesignResource
{
    public override DesignResourceKind Kind => DesignResourceKind.Menu;

    /// <summary>Explicit bounds (<c>bounds (…);</c>); <c>null</c> uses the full top line.</summary>
    public DesignRect Bounds { get; set; }

    /// <summary>Top-level menu entries in source order.</summary>
    public List<DesignMenuEntry> Items { get; set; } = new();

    public override DesignResource Clone() => new DesignMenuData
    {
        Id = Id, Key = Key, Origin = Origin,
        Bounds = Bounds?.Clone(),
        Items  = Items.Select(i => i.Clone()).ToList(),
    };

    /// <summary>A new menu bar with one <c>~F~ile</c> submenu holding an Exit item.</summary>
    public static DesignMenuData CreateDefault(string key)
    {
        var file = new DesignMenuEntry { Kind = DesignMenuEntryKind.Submenu, Title = "~F~ile" };
        file.Children.Add(new DesignMenuEntry { Title = "E~x~it", Command = "cmQuit", KeyText = "Alt+X" });
        var menu = new DesignMenuData { Key = key };
        menu.Items.Add(file);
        return menu;
    }
}

public enum DesignMenuEntryKind
{
    Item,
    Separator,
    Submenu,
}

/// <summary>A menu item, separator, or submenu with nested entries.</summary>
public sealed class DesignMenuEntry
{
    public DesignMenuEntryKind Kind { get; set; } = DesignMenuEntryKind.Item;

    /// <summary>Displayed title with <c>~</c> hot-key markers; unused for a separator.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Command identifier of an item; <c>null</c> when absent.</summary>
    public string Command { get; set; }

    /// <summary>Key text of an item (<c>key="F3"</c>); <c>null</c> when absent.</summary>
    public string KeyText { get; set; }

    /// <summary>Entries of a submenu.</summary>
    public List<DesignMenuEntry> Children { get; set; } = new();

    public SourceRef Origin { get; set; }

    public DesignMenuEntry Clone() => new()
    {
        Kind = Kind, Title = Title, Command = Command, KeyText = KeyText, Origin = Origin,
        Children = Children.Select(c => c.Clone()).ToList(),
    };
}

/// <summary>A status line resource: <c>resource statusbar "key" { … }</c>.</summary>
public sealed class DesignStatusBarData : DesignResource
{
    public override DesignResourceKind Kind => DesignResourceKind.StatusBar;

    /// <summary>Explicit bounds (<c>bounds (…);</c>); <c>null</c> uses the bottom line.</summary>
    public DesignRect Bounds { get; set; }

    /// <summary>Help-context ranges in source order.</summary>
    public List<DesignStatusRange> Ranges { get; set; } = new();

    public override DesignResource Clone() => new DesignStatusBarData
    {
        Id = Id, Key = Key, Origin = Origin,
        Bounds = Bounds?.Clone(),
        Ranges = Ranges.Select(r => r.Clone()).ToList(),
    };

    /// <summary>A new status line with one range (0–65535) holding an Alt+X Exit item.</summary>
    public static DesignStatusBarData CreateDefault(string key)
    {
        var range = new DesignStatusRange { Min = 0, Max = 65535 };
        range.Items.Add(new DesignStatusItem { Text = "~Alt+X~ Exit", Command = "cmQuit", KeyText = "Alt+X" });
        var bar = new DesignStatusBarData { Key = key };
        bar.Ranges.Add(range);
        return bar;
    }
}

/// <summary><c>range MIN MAX { … }</c>: items shown while the help context is in the range.</summary>
public sealed class DesignStatusRange
{
    public int Min { get; set; }
    public int Max { get; set; }
    public List<DesignStatusItem> Items { get; set; } = new();
    public SourceRef Origin { get; set; }

    public DesignStatusRange Clone() => new()
    {
        Min = Min, Max = Max, Origin = Origin,
        Items = Items.Select(i => i.Clone()).ToList(),
    };
}

/// <summary><c>item "text" command=ID key="F1";</c> inside a status range.</summary>
public sealed class DesignStatusItem
{
    public string    Text    { get; set; } = string.Empty;
    public string    Command { get; set; }
    public string    KeyText { get; set; }
    public SourceRef Origin  { get; set; }

    public DesignStatusItem Clone() => (DesignStatusItem)MemberwiseClone();
}

/// <summary>A string table resource: <c>resource strings "key" { … }</c>.</summary>
public sealed class DesignStringTableData : DesignResource
{
    public override DesignResourceKind Kind => DesignResourceKind.Strings;

    public List<DesignStringEntry> Entries { get; set; } = new();

    public override DesignResource Clone() => new DesignStringTableData
    {
        Id = Id, Key = Key, Origin = Origin,
        Entries = Entries.Select(e => e.Clone()).ToList(),
    };
}

/// <summary><c>Key = "value";</c> inside a string table.</summary>
public sealed class DesignStringEntry
{
    public string    Key    { get; set; } = string.Empty;
    public string    Value  { get; set; } = string.Empty;
    public SourceRef Origin { get; set; }

    public DesignStringEntry Clone() => (DesignStringEntry)MemberwiseClone();
}
