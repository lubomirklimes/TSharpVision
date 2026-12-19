using TSharpVision.DialogDesigner.Model;
using TSharpVision.ResourceCompiler;

namespace TSharpVision.DialogDesigner.Document;

/// <summary>
/// Converts between the compiler's <c>.trc</c> syntax tree and the designer model.
/// <para>
/// <see cref="FromAst"/> keeps every value the source states (absent attributes stay
/// absent) and records, for each model element, the syntax node it came from.
/// <see cref="ToAst(DesignDocument)"/> produces the syntax tree the model stands for;
/// formatting both trees with <see cref="AstFormatter"/> tells whether the model still
/// says the same as the source.
/// </para>
/// </summary>
public static class TrcModelMapper
{
    /// <summary>
    /// Maps a parsed file. Throws <see cref="TrcMappingException"/> when the file holds
    /// something the designer cannot represent (a dialog or control without bounds).
    /// </summary>
    public static DesignDocument FromAst(TrcFile file, SourceMap map)
    {
        var doc = new DesignDocument();

        foreach (var c in file.Consts)
            doc.Constants.Add(new DesignConstItem { Name = c.Name, Value = c.Value, Origin = map.Add(c) });

        foreach (var r in file.Resources)
            doc.Resources.Add(FromResource(r, map));

        return doc;
    }

    private static DesignResource FromResource(ResourceDecl r, SourceMap map)
    {
        switch (r.Kind)
        {
            case ResourceKind.Dialog:
            {
                var body = r.Dialog ?? new DialogBody();
                if (body.Bounds == null)
                    throw new TrcMappingException(r.Line, r.Column,
                        $"Dialog \"{r.Key}\" has no bounds; add a 'bounds (x1, y1, x2, y2);' field.");
                var d = new DesignDialogData
                {
                    Key = r.Key, Origin = map.Add(r),
                    Bounds  = FromBounds(body.Bounds),
                    Title   = body.Title,
                    Palette = body.Palette,
                    Help    = body.Help,
                    Options = body.Options,
                };
                foreach (var c in body.Controls)
                    d.Controls.Add(FromControl(c, map));
                d.RenumberTabOrder();
                return d;
            }

            case ResourceKind.Menu:
            {
                var body = r.Menu ?? new MenuBody();
                var m = new DesignMenuData
                {
                    Key = r.Key, Origin = map.Add(r),
                    Bounds = body.Bounds == null ? null : FromBounds(body.Bounds),
                };
                foreach (var e in body.Items)
                    m.Items.Add(FromMenuEntry(e, map));
                return m;
            }

            case ResourceKind.StatusBar:
            {
                var body = r.StatusBar ?? new StatusBarBody();
                var s = new DesignStatusBarData
                {
                    Key = r.Key, Origin = map.Add(r),
                    Bounds = body.Bounds == null ? null : FromBounds(body.Bounds),
                };
                foreach (var range in body.Ranges)
                {
                    var dr = new DesignStatusRange { Min = range.Min, Max = range.Max, Origin = map.Add(range) };
                    foreach (var item in range.Items)
                        dr.Items.Add(new DesignStatusItem
                        {
                            Text = item.Text, Command = item.Command, KeyText = item.Key, Origin = map.Add(item),
                        });
                    s.Ranges.Add(dr);
                }
                return s;
            }

            default:
            {
                var t = new DesignStringTableData { Key = r.Key, Origin = map.Add(r) };
                foreach (var e in (r.Strings ?? new StringsBody()).Entries)
                    t.Entries.Add(new DesignStringEntry { Key = e.Key, Value = e.Value, Origin = map.Add(e) });
                return t;
            }
        }
    }

    private static DesignMenuEntry FromMenuEntry(MenuItemDecl e, SourceMap map)
    {
        var entry = new DesignMenuEntry
        {
            Kind = e.Kind switch
            {
                MenuItemKind.Separator => DesignMenuEntryKind.Separator,
                MenuItemKind.Submenu   => DesignMenuEntryKind.Submenu,
                _                      => DesignMenuEntryKind.Item,
            },
            Title   = e.Title ?? string.Empty,
            Command = e.Command,
            KeyText = e.Key,
            Origin  = map.Add(e),
        };
        foreach (var child in e.Children)
            entry.Children.Add(FromMenuEntry(child, map));
        return entry;
    }

    private static DesignControlData FromControl(ControlDecl c, SourceMap map)
    {
        if (c.Bounds == null)
            throw new TrcMappingException(c.Line, c.Column,
                $"The '{AstFormatter.ControlKeyword(c.Kind)}' control has no bounds; add 'bounds=(x1, y1, x2, y2)'.");

        DesignControlData d;
        var carried = new DesignCarriedAttributes();
        string optionalTitle = c.HasTitle ? c.Title : null;

        switch (c.Kind)
        {
            case ControlKind.Button:
                d = new DesignButtonData
                {
                    Text = c.Title, Command = c.Command, IsDefault = c.IsDefault, Flags = c.Flags,
                };
                carried.Items = c.Items;
                carried.Validator = FromValidator(c.Validator);
                break;

            case ControlKind.Static:
                d = new DesignStaticTextData { Text = c.Title };
                CarryAll(c, carried);
                break;

            case ControlKind.Label:
                d = new DesignLabelData { Text = c.Title, LinkedControl = c.Link };
                CarryAll(c, carried);
                break;

            case ControlKind.Input:
                d = new DesignInputLineData
                {
                    Text = c.Title, MaxLength = c.MaxLen, Command = c.Command,
                    Validator = FromValidator(c.Validator) ?? new DesignValidator(),
                };
                carried.IsDefault = c.IsDefault;
                carried.Items = c.Items;
                break;

            case ControlKind.InputLong:
                d = new DesignInputLongData
                {
                    Text = optionalTitle, MaxLength = c.MaxLen, Min = c.Range?.Min, Max = c.Range?.Max,
                };
                CarryAll(c, carried);
                break;

            case ControlKind.Memo:
                d = new DesignMemoData
                {
                    Text = optionalTitle, HorizontalScrollBar = c.HScroll, VerticalScrollBar = c.VScroll,
                    BufferSize = c.BufSize,
                };
                CarryAll(c, carried);
                break;

            case ControlKind.ListBox:
                d = new DesignListBoxData
                {
                    Text = optionalTitle, Items = c.Items == null ? new List<string>() : new List<string>(c.Items),
                    Columns = c.Columns, VerticalScrollBar = c.VScroll, HorizontalScrollBar = c.HScroll,
                };
                carried.Command = c.Command;
                carried.IsDefault = c.IsDefault;
                carried.Validator = FromValidator(c.Validator);
                break;

            case ControlKind.ScrollBar:
                d = new DesignScrollBarData
                {
                    Text = optionalTitle, MinValue = c.Range?.Min, MaxValue = c.Range?.Max, Value = c.Value,
                };
                CarryAll(c, carried);
                break;

            case ControlKind.Checkbox:
            case ControlKind.Radio:
            case ControlKind.MultiCheck:
            {
                DesignClusterData cluster = c.Kind switch
                {
                    ControlKind.Checkbox => new DesignCheckBoxesData(),
                    ControlKind.Radio    => new DesignRadioButtonsData(),
                    _ => new DesignMultiCheckBoxesData { States = c.States, SelRange = c.SelRange, Flags = c.Flags },
                };
                cluster.Text    = c.Title;
                cluster.Items   = c.Items == null ? new List<string>() : new List<string>(c.Items);
                cluster.Value   = c.Value;
                cluster.Command = c.Command;
                carried.IsDefault = c.IsDefault;
                carried.Validator = FromValidator(c.Validator);
                d = cluster;
                break;
            }

            default:
                throw new TrcMappingException(c.Line, c.Column, $"Unsupported control kind '{c.Kind}'.");
        }

        d.Name      = c.Id;
        d.Bounds    = FromBounds(c.Bounds);
        d.Help      = c.Help;
        d.Options   = c.Options;
        d.EventMask = c.EventMask;
        d.GrowMode  = c.GrowMode;
        d.DragMode  = c.DragMode;
        d.Disabled  = c.Disabled;
        d.Carried   = carried.IsEmpty ? null : carried;
        d.Origin    = map.Add(c);
        return d;
    }

    private static void CarryAll(ControlDecl c, DesignCarriedAttributes carried)
    {
        carried.Command   = c.Command;
        carried.IsDefault = c.IsDefault;
        carried.Items     = c.Items == null ? null : new List<string>(c.Items);
        carried.Validator = FromValidator(c.Validator);
    }

    private static DesignValidator FromValidator(ValidatorNode v) => v switch
    {
        FilterValidatorNode f  => new DesignValidator { Kind = DesignValidatorKind.Filter, Text = f.ValidChars },
        RangeValidatorNode r   => new DesignValidator { Kind = DesignValidatorKind.Range, Min = r.Min, Max = r.Max },
        PictureValidatorNode p => new DesignValidator { Kind = DesignValidatorKind.Picture, Text = p.Pic },
        _                      => null,
    };

    private static DesignRect FromBounds(BoundsNode b) => new(b.X1, b.Y1, b.X2, b.Y2);

    // ── Model → syntax tree ───────────────────────────────────────────────

    /// <summary>The syntax tree the model stands for (no source locations).</summary>
    public static TrcFile ToAst(DesignDocument doc)
    {
        var file = new TrcFile();
        foreach (var c in doc.Constants)
            file.Consts.Add(ToConst(c));
        foreach (var r in doc.Resources)
            file.Resources.Add(ToResource(r));
        return file;
    }

    public static ConstDirective ToConst(DesignConstItem c) => new() { Name = c.Name ?? string.Empty, Value = c.Value };

    public static ResourceDecl ToResource(DesignResource r)
    {
        var decl = new ResourceDecl { Key = r.Key ?? string.Empty };
        switch (r)
        {
            case DesignDialogData d:
                decl.Kind = ResourceKind.Dialog;
                decl.Dialog = new DialogBody
                {
                    Bounds = ToBounds(d.Bounds), Title = d.Title, Palette = d.Palette,
                    Help = string.IsNullOrEmpty(d.Help) ? null : d.Help, Options = d.Options,
                };
                foreach (var c in d.Controls)
                    decl.Dialog.Controls.Add(ToControl(c));
                break;

            case DesignMenuData m:
                decl.Kind = ResourceKind.Menu;
                decl.Menu = new MenuBody { Bounds = m.Bounds == null ? null : ToBounds(m.Bounds) };
                foreach (var e in m.Items)
                    decl.Menu.Items.Add(ToMenuEntry(e));
                break;

            case DesignStatusBarData s:
                decl.Kind = ResourceKind.StatusBar;
                decl.StatusBar = new StatusBarBody { Bounds = s.Bounds == null ? null : ToBounds(s.Bounds) };
                foreach (var range in s.Ranges)
                    decl.StatusBar.Ranges.Add(ToStatusRange(range));
                break;

            case DesignStringTableData t:
                decl.Kind = ResourceKind.Strings;
                decl.Strings = new StringsBody();
                foreach (var e in t.Entries)
                    decl.Strings.Entries.Add(ToStringEntry(e));
                break;
        }
        return decl;
    }

    public static MenuItemDecl ToMenuEntry(DesignMenuEntry e)
    {
        var decl = new MenuItemDecl
        {
            Kind = e.Kind switch
            {
                DesignMenuEntryKind.Separator => MenuItemKind.Separator,
                DesignMenuEntryKind.Submenu   => MenuItemKind.Submenu,
                _                             => MenuItemKind.Item,
            },
        };
        switch (e.Kind)
        {
            case DesignMenuEntryKind.Item:
                decl.Title   = e.Title ?? string.Empty;
                decl.Command = NullIfEmpty(e.Command);
                decl.Key     = NullIfEmpty(e.KeyText);
                break;
            case DesignMenuEntryKind.Submenu:
                decl.Title = e.Title ?? string.Empty;
                foreach (var child in e.Children)
                    decl.Children.Add(ToMenuEntry(child));
                break;
        }
        return decl;
    }

    public static StatusRangeDecl ToStatusRange(DesignStatusRange r)
    {
        var decl = new StatusRangeDecl { Min = r.Min, Max = r.Max };
        foreach (var item in r.Items)
            decl.Items.Add(ToStatusItem(item));
        return decl;
    }

    public static StatusItemDecl ToStatusItem(DesignStatusItem i) => new()
    {
        Text = i.Text ?? string.Empty, Command = NullIfEmpty(i.Command), Key = NullIfEmpty(i.KeyText),
    };

    public static StringEntryDecl ToStringEntry(DesignStringEntry e) => new()
    {
        Key = e.Key ?? string.Empty, Value = e.Value ?? string.Empty,
    };

    public static ControlDecl ToControl(DesignControlData d)
    {
        var c = new ControlDecl
        {
            Bounds    = ToBounds(d.Bounds),
            Id        = NullIfEmpty(d.Name),
            Help      = NullIfEmpty(d.Help),
            Options   = d.Options,
            EventMask = d.EventMask,
            GrowMode  = d.GrowMode,
            DragMode  = d.DragMode,
            Disabled  = d.Disabled,
        };

        switch (d)
        {
            case DesignButtonData b:
                c.Kind = ControlKind.Button; c.Title = b.Text ?? string.Empty;
                c.Command = NullIfEmpty(b.Command); c.IsDefault = b.IsDefault; c.Flags = b.Flags;
                break;
            case DesignStaticTextData s:
                c.Kind = ControlKind.Static; c.Title = s.Text ?? string.Empty;
                break;
            case DesignLabelData l:
                c.Kind = ControlKind.Label; c.Title = l.Text ?? string.Empty; c.Link = NullIfEmpty(l.LinkedControl);
                break;
            case DesignInputLineData i:
                c.Kind = ControlKind.Input; c.Title = i.Text ?? string.Empty;
                c.MaxLen = i.MaxLength; c.Command = NullIfEmpty(i.Command); c.Validator = ToValidator(i.Validator);
                break;
            case DesignInputLongData il:
                c.Kind = ControlKind.InputLong; SetOptionalTitle(c, il.Text);
                c.MaxLen = il.MaxLength;
                if (il.Min.HasValue || il.Max.HasValue)
                    c.Range = new RangeNode { Min = il.Min ?? int.MinValue, Max = il.Max ?? int.MaxValue };
                break;
            case DesignMemoData m:
                c.Kind = ControlKind.Memo; SetOptionalTitle(c, m.Text);
                c.HScroll = NullIfEmpty(m.HorizontalScrollBar); c.VScroll = NullIfEmpty(m.VerticalScrollBar);
                c.BufSize = m.BufferSize;
                break;
            case DesignListBoxData lb:
                c.Kind = ControlKind.ListBox; SetOptionalTitle(c, lb.Text);
                c.Items = lb.Items.Count > 0 ? new List<string>(lb.Items) : null;
                c.Columns = lb.Columns;
                c.HScroll = NullIfEmpty(lb.HorizontalScrollBar); c.VScroll = NullIfEmpty(lb.VerticalScrollBar);
                break;
            case DesignScrollBarData sb:
                c.Kind = ControlKind.ScrollBar; SetOptionalTitle(c, sb.Text);
                if (sb.MinValue.HasValue || sb.MaxValue.HasValue)
                    c.Range = new RangeNode { Min = sb.MinValue ?? 0, Max = sb.MaxValue ?? 0 };
                c.Value = sb.Value;
                break;
            case DesignClusterData cl:
                c.Kind = cl switch
                {
                    DesignCheckBoxesData   => ControlKind.Checkbox,
                    DesignRadioButtonsData => ControlKind.Radio,
                    _                      => ControlKind.MultiCheck,
                };
                c.Title = cl.Text ?? string.Empty;
                c.Items = cl.Items.Count > 0 ? new List<string>(cl.Items) : null;
                c.Value = cl.Value;
                c.Command = NullIfEmpty(cl.Command);
                if (cl is DesignMultiCheckBoxesData mc)
                {
                    c.States = mc.States; c.SelRange = mc.SelRange; c.Flags = mc.Flags;
                }
                break;
        }

        var carried = d.Carried;
        if (carried != null)
        {
            c.Command   ??= NullIfEmpty(carried.Command);
            c.IsDefault  |= carried.IsDefault;
            c.Items     ??= carried.Items == null ? null : new List<string>(carried.Items);
            c.Validator ??= ToValidator(carried.Validator);
        }
        return c;
    }

    private static void SetOptionalTitle(ControlDecl c, string title)
    {
        c.HasTitle = title != null;
        c.Title = title ?? string.Empty;
    }

    private static ValidatorNode ToValidator(DesignValidator v)
    {
        if (v == null) return null;
        return v.Kind switch
        {
            DesignValidatorKind.Filter  => new FilterValidatorNode { ValidChars = v.Text ?? string.Empty },
            DesignValidatorKind.Range   => new RangeValidatorNode { Min = v.Min, Max = v.Max },
            DesignValidatorKind.Picture => new PictureValidatorNode { Pic = v.Text ?? string.Empty },
            _                           => null,
        };
    }

    private static BoundsNode ToBounds(DesignRect r)
        => new() { X1 = r.Left, Y1 = r.Top, X2 = r.Right, Y2 = r.Bottom };

    private static string NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;
}

/// <summary>Links model elements to the syntax nodes they were read from.</summary>
public sealed class SourceMap
{
    private readonly Dictionary<SourceRef, object> _nodes = new(ReferenceEqualityComparer.Instance);

    /// <summary>Creates a reference for <paramref name="node"/>.</summary>
    public SourceRef Add(object node)
    {
        var r = new SourceRef();
        _nodes[r] = node;
        return r;
    }

    /// <summary>Links an existing reference to a (new) syntax node.</summary>
    public void Set(SourceRef r, object node) => _nodes[r] = node;

    /// <summary>The syntax node of <paramref name="r"/>, or <c>null</c> when unknown.</summary>
    public T Get<T>(SourceRef r) where T : class
        => r != null && _nodes.TryGetValue(r, out var node) ? node as T : null;

    public int Count => _nodes.Count;

    public bool Contains(SourceRef r) => r != null && _nodes.ContainsKey(r);
}

/// <summary>The source holds something the designer cannot represent.</summary>
public sealed class TrcMappingException : Exception
{
    public int Line   { get; }
    public int Column { get; }

    public TrcMappingException(int line, int column, string message) : base(message)
    {
        Line = line;
        Column = column;
    }
}
