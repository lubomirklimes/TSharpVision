#pragma warning disable TSVAUTO001 // the experimental automation API refers to itself
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace TSharpVision.Automation;

/// <summary>What a node is to a user or a test, independent of how it is drawn.</summary>
[Experimental(TAutomation.DiagnosticId)]
public enum AutomationRole
{
    /// <summary>A view with no known role.</summary>
    Unknown,
    /// <summary>The program (root).</summary>
    Application,
    /// <summary>The desktop that holds the windows.</summary>
    Desktop,
    /// <summary>A window.</summary>
    Window,
    /// <summary>A dialog.</summary>
    Dialog,
    /// <summary>A group of views with no role of its own.</summary>
    Group,
    /// <summary>The menu bar.</summary>
    MenuBar,
    /// <summary>A menu box or popup menu.</summary>
    Menu,
    /// <summary>An item of a menu bar or menu.</summary>
    MenuItem,
    /// <summary>The status line.</summary>
    StatusLine,
    /// <summary>An item of the status line.</summary>
    StatusItem,
    /// <summary>A push button.</summary>
    Button,
    /// <summary>A label that names another control.</summary>
    Label,
    /// <summary>Static or formatted text.</summary>
    Text,
    /// <summary>A single-line text input.</summary>
    InputLine,
    /// <summary>A group of check boxes.</summary>
    CheckBoxGroup,
    /// <summary>One check box of a group.</summary>
    CheckBox,
    /// <summary>A group of radio buttons.</summary>
    RadioGroup,
    /// <summary>One radio button of a group.</summary>
    RadioButton,
    /// <summary>A list.</summary>
    ListBox,
    /// <summary>One item of a list.</summary>
    ListItem,
    /// <summary>A scroll bar.</summary>
    ScrollBar,
    /// <summary>A progress bar.</summary>
    ProgressBar,
    /// <summary>A multi-line text editor or memo. Its text is not exposed.</summary>
    Editor,
    /// <summary>A table (grid).</summary>
    Table,
    /// <summary>A column of a table.</summary>
    TableColumn,
    /// <summary>A row of a table.</summary>
    TableRow,
    /// <summary>A control described by a provider with a role of its own; see the node's type name.</summary>
    Custom,
    /// <summary>A single-line field that chooses from a dropdown list of items, editable or not.</summary>
    ComboBox,
    /// <summary>A tree (outline).</summary>
    Tree,
    /// <summary>One node of a tree; its children are its displayed child nodes.</summary>
    TreeItem,
}

/// <summary>State flags of a node.</summary>
[Flags]
[Experimental(TAutomation.DiagnosticId)]
public enum AutomationStates
{
    /// <summary>No state.</summary>
    None = 0,
    /// <summary>Shown: the view and every owner are visible.</summary>
    Visible = 1 << 0,
    /// <summary>Enabled: neither the view nor an owner is disabled, and an item is available.</summary>
    Enabled = 1 << 1,
    /// <summary>Has the keyboard focus (for an item: the focused item of a focused control).</summary>
    Focused = 1 << 2,
    /// <summary>Selected: the current item, row or column.</summary>
    Selected = 1 << 3,
    /// <summary>Checked: a marked check box or the chosen radio button.</summary>
    Checked = 1 << 4,
    /// <summary>Runs a modal loop.</summary>
    Modal = 1 << 5,
    /// <summary>The active window.</summary>
    Active = 1 << 6,
    /// <summary>The default button of its dialog.</summary>
    Default = 1 << 7,
    /// <summary>A password input. Its value is never reported.</summary>
    Password = 1 << 8,
    /// <summary>A menu item that opens a submenu.</summary>
    HasSubmenu = 1 << 9,
    /// <summary>A progress bar without a known amount.</summary>
    Indeterminate = 1 << 10,
    /// <summary>Some children were left out because a capture limit was reached.</summary>
    Truncated = 1 << 11,
    /// <summary>Shows its children or its dropdown: an expanded tree node, an open combo box.</summary>
    Expanded = 1 << 12,
    /// <summary>Can show children or a dropdown but does not now: a collapsed tree node, a closed combo box.</summary>
    Collapsed = 1 << 13,
}

/// <summary>User-level actions a node supports.</summary>
[Flags]
[Experimental(TAutomation.DiagnosticId)]
public enum AutomationActions
{
    /// <summary>No action.</summary>
    None = 0,
    /// <summary>Press a button, choose a menu or status item, open a list item.</summary>
    Invoke = 1 << 0,
    /// <summary>Move the keyboard focus to the control.</summary>
    Focus = 1 << 1,
    /// <summary>Make an item, row or column the current one; choose a radio button.</summary>
    Select = 1 << 2,
    /// <summary>Toggle a check box.</summary>
    Toggle = 1 << 3,
    /// <summary>Replace the text of an input line.</summary>
    SetText = 1 << 4,
    /// <summary>Expand a tree node, or open a combo box's dropdown.</summary>
    Expand = 1 << 5,
    /// <summary>Collapse a tree node, or close an open dropdown without choosing.</summary>
    Collapse = 1 << 6,
}

/// <summary>
/// Identity of a node. <see cref="View"/> is a number a <see cref="TAutomation"/> gives a live view object the first
/// time it sees it; it stays the same for that object and is never reused. <see cref="Item"/> names a logical child of
/// that view, such as <c>"3"</c> (list position), <c>"0/2"</c> (menu path), <c>"row:42"</c> or <c>"col:1"</c>; it is
/// positional within the control's current data.
/// </summary>
/// <param name="View">The view number, or 0 for none.</param>
/// <param name="Item">The item inside the view, or null for the view itself.</param>
[Experimental(TAutomation.DiagnosticId)]
public readonly record struct AutomationId(long View, string? Item = null)
{
    /// <summary>The identity of the view this item belongs to (itself, for a view node).</summary>
    public AutomationId Owner => new(View);

    /// <inheritdoc />
    public override string ToString() =>
        Item == null ? "v" + View.ToString(CultureInfo.InvariantCulture)
                     : "v" + View.ToString(CultureInfo.InvariantCulture) + "/" + Item;
}

/// <summary>Outcome of an automation action.</summary>
[Experimental(TAutomation.DiagnosticId)]
public enum AutomationStatus
{
    /// <summary>The action was performed.</summary>
    Success,
    /// <summary>No view or item with that identity exists in this program.</summary>
    NotFound,
    /// <summary>The view existed but has been closed or moved out of the program.</summary>
    Stale,
    /// <summary>The target does not support the action.</summary>
    Unsupported,
    /// <summary>The target, an owner or the item is disabled, or its command is.</summary>
    Disabled,
    /// <summary>The target or an owner is hidden.</summary>
    Hidden,
    /// <summary>A modal view is running and the target is outside it, so user input could not reach it.</summary>
    Blocked,
    /// <summary>The control refused, as it would refuse a user: focus could not move, or a validator rejected the text.</summary>
    Refused,
    /// <summary>The argument does not fit the target (no text, too long, item out of range).</summary>
    InvalidArgument,
}

/// <summary>The result of an automation action.</summary>
/// <param name="Status">What happened.</param>
/// <param name="Message">A short explanation for a status other than success.</param>
[Experimental(TAutomation.DiagnosticId)]
public readonly record struct AutomationResult(AutomationStatus Status, string? Message = null)
{
    /// <summary>The action was performed.</summary>
    public static AutomationResult Success { get; } = new(AutomationStatus.Success);

    /// <summary>Whether the action was performed.</summary>
    public bool Succeeded => Status == AutomationStatus.Success;

    /// <summary>A result for an unsupported action.</summary>
    public static AutomationResult Unsupported(string? message = null) => new(AutomationStatus.Unsupported, message);
}

/// <summary>
/// One node of an <see cref="AutomationSnapshot"/>: a view or a logical item of a view. Immutable and free of
/// references to live views, so it can be read on any thread after the capture.
/// </summary>
[Experimental(TAutomation.DiagnosticId)]
public sealed class AutomationNode
{
    private static readonly ReadOnlyCollection<AutomationNode> NoChildren = new(Array.Empty<AutomationNode>());

    internal AutomationNode(AutomationId id, AutomationRole role, string? name, string? value, string typeName,
        AutomationStates states, AutomationActions actions, TRect? bounds, ushort helpContext, long? itemCount)
    {
        Id = id;
        Role = role;
        Name = name;
        Value = value;
        TypeName = typeName;
        States = states;
        Actions = actions;
        Bounds = bounds;
        HelpContext = helpContext;
        ItemCount = itemCount;
        Children = NoChildren;
    }

    /// <summary>Identity of the node.</summary>
    public AutomationId Id { get; }

    /// <summary>What the node is.</summary>
    public AutomationRole Role { get; }

    /// <summary>The accessible name: a title, a label's text, an item's text, without <c>~</c> markers.</summary>
    public string? Name { get; }

    /// <summary>The current value, where meaningful (input text, list choice, progress). Never set for a password.</summary>
    public string? Value { get; }

    /// <summary>The view's class name (for an item, the owning view's).</summary>
    public string TypeName { get; }

    /// <summary>State flags.</summary>
    public AutomationStates States { get; }

    /// <summary>Supported actions.</summary>
    public AutomationActions Actions { get; }

    /// <summary>Screen bounds in cells, when known (items of a collection may have none).</summary>
    public TRect? Bounds { get; }

    /// <summary>The view's help context, 0 for none.</summary>
    public ushort HelpContext { get; }

    /// <summary>
    /// For a collection: its total number of items. <see cref="Children"/> may hold only a bounded window of them
    /// (the visible items and the current one).
    /// </summary>
    public long? ItemCount { get; }

    /// <summary>The parent node, or null for the root.</summary>
    public AutomationNode? Parent { get; private set; }

    /// <summary>Child nodes: subviews in tab (insertion) order, then items.</summary>
    public IReadOnlyList<AutomationNode> Children { get; private set; }

    /// <summary>Whether every flag of <paramref name="states"/> is set.</summary>
    public bool Has(AutomationStates states) => (States & states) == states;

    /// <summary>This node and all nodes below it, depth first.</summary>
    public IEnumerable<AutomationNode> DescendantsAndSelf()
    {
        var stack = new Stack<AutomationNode>();
        stack.Push(this);
        while (stack.Count != 0)
        {
            AutomationNode node = stack.Pop();
            yield return node;
            for (int i = node.Children.Count - 1; i >= 0; i--) stack.Push(node.Children[i]);
        }
    }

    /// <summary>The first node at or below this one with the role, and the name when given (ordinal comparison).</summary>
    public AutomationNode? Find(AutomationRole role, string? name = null) =>
        DescendantsAndSelf().FirstOrDefault(n => n.Role == role && (name == null || n.Name == name));

    /// <summary>Every node at or below this one with the role, and the name when given.</summary>
    public IReadOnlyList<AutomationNode> FindAll(AutomationRole role, string? name = null) =>
        DescendantsAndSelf().Where(n => n.Role == role && (name == null || n.Name == name)).ToArray();

    /// <inheritdoc />
    public override string ToString() => $"{Role} \"{Name}\" {Id}";

    internal void SetChildren(AutomationNode[] children)
    {
        if (children.Length == 0) return;
        foreach (AutomationNode child in children) child.Parent = this;
        Children = new ReadOnlyCollection<AutomationNode>(children);
    }
}

/// <summary>An immutable picture of a program's UI, taken on the UI thread by <see cref="TAutomation.Capture"/>.</summary>
[Experimental(TAutomation.DiagnosticId)]
public sealed class AutomationSnapshot
{
    private readonly Dictionary<AutomationId, AutomationNode> _byId;

    internal AutomationSnapshot(AutomationNode root, bool truncated)
    {
        Root = root;
        IsTruncated = truncated;
        _byId = new Dictionary<AutomationId, AutomationNode>();
        foreach (AutomationNode node in root.DescendantsAndSelf())
        {
            _byId.TryAdd(node.Id, node);
            if (node.Has(AutomationStates.Focused) && node.Id.Item == null) Focused = node;
        }
    }

    /// <summary>The node of the captured root view.</summary>
    public AutomationNode Root { get; }

    /// <summary>The innermost focused view, or null.</summary>
    public AutomationNode? Focused { get; }

    /// <summary>Whether a capture limit cut the tree somewhere (see <see cref="AutomationStates.Truncated"/>).</summary>
    public bool IsTruncated { get; }

    /// <summary>Number of nodes.</summary>
    public int Count => _byId.Count;

    /// <summary>The node with the identity, or null.</summary>
    public AutomationNode? Find(AutomationId id) => _byId.GetValueOrDefault(id);

    /// <summary>The first node with the role (and name), searching the whole snapshot.</summary>
    public AutomationNode? Find(AutomationRole role, string? name = null) => Root.Find(role, name);

    /// <summary>Every node with the role (and name).</summary>
    public IReadOnlyList<AutomationNode> FindAll(AutomationRole role, string? name = null) => Root.FindAll(role, name);
}
