using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Document;
using TSharpVision.DialogDesigner.Model;

namespace TSharpVision.DialogDesigner.Workspace;

/// <summary>
/// The resource explorer: every resource of the script (dialogs, menu bars, status lines,
/// string tables) in a list with a fixed column header, one empty row, and a row of buttons
/// to create, open, rename, duplicate and delete them directly above the bottom frame:
/// <code>
///   ┌──────────── Resources - x.trc ─────────────┐
///   │ Name          Type         Details          │   header, fixed
///   │ resource rows ...                         ▲│   list, follows the height
///   │                                           ▼│
///   │                                            │   empty row
///   │ [ New... ] [ Open ] [ Rename... ] ...      │   button faces
///   │  ▀▀▀▀▀▀▀▀   ▀▀▀▀▀▀   ▀▀▀▀▀▀▀▀▀▀▀            │   button shadows
///   └────────────────────────────────────────────┘
/// </code>
/// The header and the rows share one <see cref="ExplorerColumns"/> layout, computed from the
/// list's width and the rows shown. The buttons stay on the bottom when the window is
/// resized; the list takes the rest. The buttons send the designer's resource commands; the
/// application carries them out on <see cref="SelectedResourceId"/>. The list follows every
/// document change.
/// </summary>
internal sealed class ResourceExplorerWindow : TWindow
{
    private readonly DesignDocumentSession _session;
    private readonly ExplorerList _list;
    private readonly ExplorerHeader _header;
    private List<DesignResource> _shown = new();
    private List<ExplorerColumns.Cells> _cells = new();

    /// <summary>The command buttons, left to right.</summary>
    internal static readonly (string Title, ushort Command)[] Buttons =
    {
        ("~N~ew...",    Cmd.NewResource),
        ("~O~pen",      Cmd.OpenResource),
        ("~R~ename...", Cmd.RenameResource),
        ("D~u~plicate", Cmd.DuplicateResource),
        ("~D~elete...", Cmd.DeleteResource),
    };

    /// <summary>Left column of the first button, and the columns between buttons.</summary>
    internal const int ButtonsLeft = 2, ButtonGap = 1;

    /// <summary>The column header row (directly below the top frame).</summary>
    internal const int HeaderRow = 1;

    /// <summary>First list row (directly below the header).</summary>
    internal const int ListTop = HeaderRow + 1;

    /// <summary>Rows from the button faces to the bottom frame: the face, its shadow, then the frame.</summary>
    internal const int ButtonRowFromBottom = 3;

    /// <summary>Window-local row of the button faces in a window <paramref name="height"/> rows high.</summary>
    internal static int ButtonRowFor(int height) => height - ButtonRowFromBottom;

    /// <summary>The list's bottom bound (exclusive) in a window <paramref name="height"/> rows high: one empty row stays above the buttons.</summary>
    internal static int ListBottomFor(int height) => ButtonRowFor(height) - 1;

    /// <summary>Frame, header, one list row, empty row, button face, shadow, frame.</summary>
    internal const int MinHeight = ListTop + 1 + 1 + ButtonRowFromBottom;

    /// <summary>A button's width: its title without the shortcut marks, two columns each side.</summary>
    internal static int ButtonWidth(string title) => title.Replace("~", string.Empty).Length + 4;

    /// <summary>The narrowest window that shows every button: frame, margin, buttons, frame.</summary>
    internal static int MinWidth
        => ButtonsLeft + Buttons.Sum(b => ButtonWidth(b.Title)) + ButtonGap * (Buttons.Length - 1) + 2;

    internal TListBox List => _list;

    internal TView Header => _header;

    /// <summary>Called when a resource is chosen with Enter or a double click.</summary>
    public Action<string> OpenRequested { get; set; }

    public ResourceExplorerWindow(TRect bounds, DesignDocumentSession session)
        : base(bounds, "Resources", Views.wnNoNumber)
    {
        _session = session;
        flags = (byte)(Views.wfMove | Views.wfGrow | Views.wfClose | Views.wfZoom);
        helpCtx = DialogDesignerMenuBuilder.HcExplorer;
        // Docked to the bottom of the desktop: when the desktop (screen) changes size the
        // window keeps its height, stays on the bottom edge and keeps the full width.
        growMode = Views.gfGrowLoY | Views.gfGrowHiY | Views.gfGrowHiX;

        // The header over the list's columns; it does not scroll.
        _header = new ExplorerHeader(new TRect(1, HeaderRow, size.x - 2, HeaderRow + 1), this)
        {
            growMode = Views.gfGrowHiX,
        };
        Insert(_header);

        // The list from below the header down to one empty row above the buttons; the scroll
        // bar is the list's right neighbour, inside the frame, with the list's rows.
        int listBottom = ListBottomFor(size.y);
        var vsb = new TScrollBar(new TRect(size.x - 2, ListTop, size.x - 1, listBottom))
        {
            growMode = Views.gfGrowLoX | Views.gfGrowHiX | Views.gfGrowHiY,
        };
        Insert(vsb);
        _list = new ExplorerList(new TRect(1, ListTop, size.x - 2, listBottom), vsb, this)
        {
            growMode = Views.gfGrowHiX | Views.gfGrowHiY,
        };
        Insert(_list);

        // One row of command buttons, anchored to the bottom. A button is two rows high:
        // its face, then its shadow, directly above the frame.
        int x = ButtonsLeft, buttonRow = ButtonRowFor(size.y);
        foreach (var (title, command) in Buttons)
        {
            int w = ButtonWidth(title);
            Insert(new TButton(new TRect(x, buttonRow, x + w, buttonRow + 2), title, command, ButtonConstants.bfNormal)
            {
                growMode = Views.gfGrowLoY | Views.gfGrowHiY,
            });
            x += w + ButtonGap;
        }

        _session.Changed += Refresh;
        Refresh();
        _list.Select();
    }

    /// <summary>The resource under the list cursor, or <c>null</c> when the script has none.</summary>
    public string SelectedResourceId
        => _shown.Count == 0 ? null : _shown[Math.Clamp(_list.focused, 0, _shown.Count - 1)].Id;

    /// <summary>The columns for the list's current width and the rows shown.</summary>
    internal ExplorerColumns Columns => ExplorerColumns.For(ExplorerColumns.TextWidth(_list.size.x), _cells);

    /// <summary>The header as shown, from the list's text column (for tests).</summary>
    internal string HeaderText => Columns.Format(ExplorerColumns.Headings);

    /// <summary>The rows shown, as text (for tests).</summary>
    public IReadOnlyList<string> RowTexts
    {
        get
        {
            var columns = Columns;
            return _cells.Select(columns.Format).ToList();
        }
    }

    /// <summary>Moves the list cursor to <paramref name="resourceId"/>.</summary>
    public void SelectResource(string resourceId)
    {
        int index = _shown.FindIndex(r => r.Id == resourceId);
        if (index >= 0)
        {
            _list.FocusItem(index);
            _list.DrawView();
        }
    }

    // The window can be made smaller, but not so small that a button or the list disappears.
    public override void SizeLimits(ref TPoint min, ref TPoint max)
    {
        base.SizeLimits(ref min, ref max);
        min.x = Math.Max(min.x, MinWidth);
        min.y = Math.Max(min.y, MinHeight);
    }

    public override void ShutDown()
    {
        _session.Changed -= Refresh;
        base.ShutDown();
    }

    /// <summary>Re-reads the resource list from the document, keeping the cursor on the same resource.</summary>
    public void Refresh()
    {
        string keep = SelectedResourceId;
        int keepIndex = _list.focused;
        _shown = _session.Document.Resources.ToList();
        _cells = _shown.Select(CellsOf).ToList();
        // The collection only gives the list its range; the text of row i is always
        // _shown[i], formatted with the current columns (see ExplorerList.GetText).
        var items = new TStringCollection();
        foreach (var r in _shown) items.Insert(r.Id);
        _list.NewList(items);
        if (_shown.Count > 0)
        {
            int index = _shown.FindIndex(r => r.Id == keep);
            _list.FocusItem(index >= 0 ? index : Math.Clamp(keepIndex, 0, _shown.Count - 1));
        }
        string file = _session.IsUntitled ? "untitled" : Path.GetFileName(_session.FilePath);
        title = $"Resources - {file}{(_session.IsDirty ? " *" : string.Empty)}";
        frame?.DrawView();
        _header.DrawView();
        _list.DrawView();
    }

    private string RowText(int item)
        => item >= 0 && item < _cells.Count ? Columns.Format(_cells[item]) : string.Empty;

    private static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";

    /// <summary>The name, type and details of a resource, as the explorer shows them.</summary>
    internal static ExplorerColumns.Cells CellsOf(DesignResource r)
    {
        string detail = r switch
        {
            DesignDialogData d       => Count(d.Controls.Count, "control"),
            DesignMenuData m         => Count(m.Items.Count, "menu"),
            DesignStatusBarData s    => Count(s.Ranges.Count, "range"),
            DesignStringTableData t  => Count(t.Entries.Count, "string"),
            _                        => string.Empty,
        };
        return new ExplorerColumns.Cells(r.Key, DesignResource.KindDisplayName(r.Kind), detail);
    }

    public override void HandleEvent(ref TEvent ev)
    {
        if (ev.What == Events.evKeyDown && GetState(Views.sfSelected) && _list.GetState(Views.sfFocused))
        {
            ushort command = ev.keyDown.keyCode switch
            {
                // The list itself opens with Space or a double click only; Enter is the
                // explorer's "open" key (status line hint and Resource > Open).
                Keys.kbEnter => Cmd.OpenResource,
                Keys.kbIns => Cmd.NewResource,
                Keys.kbDel => Cmd.DeleteResource,
                _          => 0,
            };
            if (command != 0)
            {
                ClearEvent(ref ev);
                var post = new TEvent { What = Events.evCommand };
                post.message.command = command;
                PutEvent(ref post);
                return;
            }
        }
        base.HandleEvent(ref ev);
        if (ev.What == Events.evBroadcast && ev.message.command == Views.cmListItemSelected
            && ReferenceEquals(ev.message.infoPtr, _list))
        {
            ClearEvent(ref ev);
            string id = SelectedResourceId;
            if (id != null) OpenRequested?.Invoke(id);
        }
    }

    private static readonly TPalette DialogPalette = new(
        "\x20\x21\x22\x23\x24\x25\x26\x27\x28\x29\x2A\x2B\x2C\x2D\x2E\x2F" +
        "\x30\x31\x32\x33\x34\x35\x36\x37\x38\x39\x3A\x3B\x3C\x3D\x3E\x3F",
        32);

    public override TPalette GetPalette() => DialogPalette;

    /// <summary>
    /// The resource list. Its rows are formatted on demand with the window's current columns,
    /// so they follow width changes. When its height changes it keeps the focused resource in
    /// view and leaves no empty rows below the last resource while earlier ones are scrolled away.
    /// </summary>
    internal sealed class ExplorerList : TListBox
    {
        private readonly ResourceExplorerWindow _owner;

        public ExplorerList(TRect bounds, TScrollBar vsb, ResourceExplorerWindow owner) : base(bounds, 1, vsb)
            => _owner = owner;

        public override string GetText(int item, int maxChars) => _owner.RowText(item);

        public override void ChangeBounds(TRect bounds)
        {
            base.ChangeBounds(bounds);
            if (vScrollBar != null)
                vScrollBar.SetStep(Math.Max(1, size.y - 1), vScrollBar.arStep);
            if (range <= 0 || size.y <= 0) return;
            topItem = Math.Clamp(topItem, 0, Math.Max(0, range - size.y));
            FocusItem(Math.Clamp(focused, 0, range - 1));
            DrawView();
        }
    }

    /// <summary>
    /// The column header: the headings at the columns the list uses, in the dialog's
    /// highlighted label color, one row above the list. It is a separate view, so the list's
    /// scrolling and selection never touch it.
    /// </summary>
    internal sealed class ExplorerHeader : TView
    {
        // Dialog palette entry 8: the label color of a label whose control is focused.
        private static readonly TPalette HeaderPalette = new("\x08", 1);
        private readonly ResourceExplorerWindow _owner;

        public ExplorerHeader(TRect bounds, ResourceExplorerWindow owner) : base(bounds) => _owner = owner;

        public override TPalette GetPalette() => HeaderPalette;

        public override void Draw()
        {
            var b = new TDrawBuffer();
            ushort color = GetColor(1);
            b.moveChar(0, ' ', color, size.x);
            // Column 0 is blank as in the list, whose text starts in its column 1.
            string text = _owner.HeaderText;
            if (text.Length > size.x - ExplorerColumns.TextLeft)
                text = text[..Math.Max(0, size.x - ExplorerColumns.TextLeft)];
            b.moveStr(ExplorerColumns.TextLeft, text, color);
            WriteLine(0, 0, size.x, 1, b);
        }
    }
}

/// <summary>
/// The explorer's column layout, shared by its header and its rows: Name, Type and Details,
/// separated by <see cref="Gap"/> blanks. Name and Type are as wide as their longest text
/// (Name at least <see cref="PreferredNameWidth"/> when there is room); Details takes the rest.
/// In a narrow list the gaps shrink to one column first, then long names are shortened with
/// an ellipsis, so columns never overlap.
/// </summary>
internal readonly record struct ExplorerColumns(int NameWidth, int TypeWidth, int Gap)
{
    /// <summary>One row's texts.</summary>
    internal readonly record struct Cells(string Name, string Type, string Details);

    internal static readonly Cells Headings = new("Name", "Type", "Details");

    /// <summary>The Name column is at least this wide when the list has room for it.</summary>
    internal const int PreferredNameWidth = 16;

    /// <summary>Blanks between columns when there is room.</summary>
    internal const int PreferredGap = 2;

    /// <summary>The list draws its text from its column 1; the header does the same.</summary>
    internal const int TextLeft = 1;

    /// <summary>The columns of text a list <paramref name="listWidth"/> wide shows.</summary>
    internal static int TextWidth(int listWidth) => Math.Max(0, listWidth - TextLeft);

    /// <summary>The first column of Type, counted from the text start.</summary>
    internal int TypeColumn => NameWidth + Gap;

    /// <summary>The first column of Details, counted from the text start.</summary>
    internal int DetailsColumn => TypeColumn + TypeWidth + Gap;

    /// <summary>The layout for rows <paramref name="rows"/> in <paramref name="width"/> text columns.</summary>
    internal static ExplorerColumns For(int width, IReadOnlyCollection<Cells> rows)
    {
        int longestName = Math.Max(Headings.Name.Length, rows.Count == 0 ? 0 : rows.Max(r => r.Name.Length));
        int type = Math.Max(Headings.Type.Length, rows.Count == 0 ? 0 : rows.Max(r => r.Type.Length));
        int details = Math.Max(Headings.Details.Length, rows.Count == 0 ? 0 : rows.Max(r => r.Details.Length));

        int gap = PreferredGap;
        int Room(int g) => width - (type + details + 2 * g);
        if (longestName > Room(gap)) gap = 1;
        int name = longestName <= Room(gap)
            ? Math.Max(longestName, Math.Min(PreferredNameWidth, Room(gap)))
            : Math.Max(Headings.Name.Length, Room(gap));   // shortened names; never narrower than the heading
        return new ExplorerColumns(name, type, gap);
    }

    /// <summary>One row's text from the text start: the name fitted to its column, the type, the details.</summary>
    internal string Format(Cells cells)
        => Fit(cells.Name, NameWidth) + new string(' ', Gap) + cells.Type.PadRight(TypeWidth) + new string(' ', Gap) + cells.Details;

    private static string Fit(string text, int width)
        => text.Length <= width ? text.PadRight(width) : text[..Math.Max(0, width - 1)] + "…";
}
