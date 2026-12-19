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
    /// <summary>Has the keyboard focus or holds the view that has it; for an item: the <see cref="Current"/> one of a focused control.</summary>
    Focused = 1 << 2,
    /// <summary>Selected, as the control defines it: the chosen item of a combo box, the items a list or tree draws as
    /// selected (by default the current one). See <see cref="Current"/> for the place of the cursor.</summary>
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
    /// <summary>Some children were left out because a capture limit was reached, or because the control does not know yet how
    /// many there are. Items outside the window of a scrolled list do not set it: compare <see cref="AutomationNode.ItemCount"/>.</summary>
    Truncated = 1 << 11,
    /// <summary>Shows its children or its dropdown: an expanded tree node, an open combo box.</summary>
    Expanded = 1 << 12,
    /// <summary>Can show children or a dropdown but does not now: a collapsed tree node, a closed combo box.</summary>
    Collapsed = 1 << 13,
    /// <summary>The item the keyboard would act on: the cursor of a list, tree, check box or radio group, table (one row
    /// and one column) or menu. It stays while the control does not have the focus.</summary>
    Current = 1 << 14,
}

/// <summary>User-level actions a node supports.</summary>
[Flags]
[Experimental(TAutomation.DiagnosticId)]
public enum AutomationActions
{
    /// <summary>No action.</summary>
    None = 0,
    /// <summary>Press a button, choose a menu or status item, open a list item, follow a help link.</summary>
    Invoke = 1 << 0,
    /// <summary>Move the keyboard focus to the control.</summary>
    Focus = 1 << 1,
    /// <summary>Make an item, row or column the current one; choose a radio button.</summary>
    Select = 1 << 2,
    /// <summary>Toggle a check box.</summary>
    Toggle = 1 << 3,
    /// <summary>Replace the text of an input line.</summary>
    SetText = 1 << 4,
    /// <summary>Expand a tree node, or open the list of a combo box or of a history button.</summary>
    Expand = 1 << 5,
    /// <summary>Collapse a tree node, or close an open dropdown or history list without choosing.</summary>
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

/// <summary>What is known about the item behind a node of a snapshot, beyond its position. Only <see cref="Exact"/> lets
/// <see cref="TAutomation.PerformVerified"/> act on an item; for the others it answers <see cref="AutomationStatus.Unsupported"/>.</summary>
[Experimental(TAutomation.DiagnosticId)]
public enum AutomationItemIdentity
{
    /// <summary>The node is a view, not an item. Its <see cref="AutomationId.View"/> number names that one object, so a view
    /// can be verified.</summary>
    None,
    /// <summary>Only the position is known: a later snapshot may show another item there.</summary>
    Positional,
    /// <summary>The position and the item's text are known. That is no proof: another item may have the same text.</summary>
    Checked,
    /// <summary>The item can be told from every other one: by the object the control holds for it, by the revision of an
    /// unchanged collection, or by a stable key of the application (<see cref="AutomationNode.DataKey"/>).</summary>
    Exact,
}

/// <summary>
/// What a later action compares to find out whether an item is still the captured one. Numbers and texts only, never a
/// reference to an object of the UI.
/// </summary>
internal sealed record AutomationEvidence(AutomationItemIdentity Level)
{
    /// <summary>Number of the object that is the item, or of the source its key belongs to.</summary>
    public long Object { get; init; }

    /// <summary>Revision of the collection the item belongs to.</summary>
    public long Revision { get; init; }

    public int Command { get; init; }

    public string? Text { get; init; }

    /// <summary>The application's key.</summary>
    public string? Key { get; init; }

    /// <summary>The evidence once the application has named the item: its key takes the place of what is no proof.</summary>
    public AutomationEvidence WithKey(string? key) =>
        string.IsNullOrEmpty(key) ? this
        : Level == AutomationItemIdentity.Exact ? this with { Key = key }
        : new(AutomationItemIdentity.Exact) { Object = Object, Key = key };

    /// <summary>Whether <paramref name="now"/> is evidence of the same item. A key that was left out (a duplicate) is not compared.</summary>
    public bool IsSame(AutomationEvidence now) => this == (Key == null ? now with { Key = null } : now);
}

/// <summary>Outcome of an automation action.</summary>
[Experimental(TAutomation.DiagnosticId)]
public enum AutomationStatus
{
    /// <summary>The action was done or, for a command, accepted: it is queued, and a handler deals with it later.</summary>
    Success,
    /// <summary>No view or item with that identity exists in this program.</summary>
    NotFound,
    /// <summary>The snapshot is out of date: the view has been closed or moved out of the program or, for a verified action,
    /// what could be verified when it was captured is not there or not the same any more. No other view or item was acted on. When it changed because the focus or the cursor of the control moved for this
    /// action, that move has happened, a Select included; the built-in controls invoke and toggle nothing then. Capture again and decide anew.</summary>
    Stale,
    /// <summary>The target does not support the action, or it is a verified action on an item that was captured without
    /// <see cref="AutomationItemIdentity.Exact"/> identity; for such a node the answer stays the same.</summary>
    Unsupported,
    /// <summary>The target, an owner or the item is disabled, or its command is.</summary>
    Disabled,
    /// <summary>The target or an owner is hidden.</summary>
    Hidden,
    /// <summary>A modal view is running and the target is outside it, so user input could not reach it.</summary>
    Blocked,
    /// <summary>The control refused, as it would refuse a user: focus could not move, or a validator rejected the text.
    /// Also when the items of the control changed while the action moved the focus to it, a verified action found the control at
    /// another item, an earlier event still waits, or a dropdown or history list is closing.</summary>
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
    /// <summary>The action was done or accepted.</summary>
    public static AutomationResult Success { get; } = new(AutomationStatus.Success);

    /// <summary>Whether the action was done or accepted.</summary>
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
        AutomationStates states, AutomationActions actions, TRect? bounds, ushort helpContext, long? itemCount,
        long automation, long provider, AutomationEvidence? evidence, string? assignedName, AutomationOmission omission, string? sharedKey)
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
        Automation = automation;
        Provider = provider;
        Evidence = evidence;
        AssignedName = assignedName;
        Omission = omission;
        SharedKey = sharedKey;
        ItemIdentity = id.Item == null ? AutomationItemIdentity.None : evidence?.Level ?? AutomationItemIdentity.Positional;
    }

    /// <summary>Number of the <see cref="TAutomation"/> that captured the node.</summary>
    internal long Automation { get; }

    /// <summary>Number of the provider that described the view, 0 for the built-in description.</summary>
    internal long Provider { get; }

    internal AutomationEvidence? Evidence { get; }

    /// <summary>What this node has but does not list.</summary>
    internal AutomationOmission Omission { get; }

    /// <summary>The key the application gave to this item and to another one, which therefore is no <see cref="DataKey"/>.</summary>
    internal string? SharedKey { get; }

    /// <summary>Identity of the node.</summary>
    public AutomationId Id { get; }

    /// <summary>How well the item behind the node is known; None for a view.</summary>
    public AutomationItemIdentity ItemIdentity { get; }

    /// <summary>
    /// The stable key the application gave the item (<see cref="AutomationProvider.GetDataKey"/>), or null: for a view, for
    /// an item without a key, and for items of one view that were given the same key, because it tells them not apart.
    /// </summary>
    public string? DataKey => Evidence?.Key;

    /// <summary>
    /// The name the application gave the view (<see cref="AutomationViewExtensions.SetAutomationName"/>) when the snapshot was
    /// taken, or null: for a view without one and for every item. It is never displayed; the displayed name is <see cref="Name"/>.
    /// </summary>
    public string? AssignedName { get; }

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

    internal AutomationSnapshot(AutomationNode root, bool truncated, AutomationId? modalView)
    {
        ModalView = modalView;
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

    /// <summary>The node of the innermost focused view of the captured root, or null when no view in it has the focus.</summary>
    public AutomationNode? Focused { get; }

    /// <summary>
    /// The modal view that runs on top, or null while none runs but the program itself. Actions on views outside it are
    /// <see cref="AutomationStatus.Blocked"/>, except on the status line.
    /// </summary>
    /// <remarks>
    /// An identity and not a node as <see cref="Focused"/> is, because the view blocks actions also when only a part of the program was
    /// captured that does not hold it. <see cref="Find(AutomationId)"/> gives its node, or null in that case.
    /// </remarks>
    public AutomationId? ModalView { get; }

    /// <summary>Whether a capture limit was reached or a node is marked <see cref="AutomationStates.Truncated"/>.</summary>
    public bool IsTruncated { get; }

    /// <summary>Number of nodes.</summary>
    public int Count => _byId.Count;

    /// <summary>The node with the identity, or null.</summary>
    public AutomationNode? Find(AutomationId id) => _byId.GetValueOrDefault(id);

    /// <summary>
    /// Finds the one node <paramref name="selector"/> means, or says why that is not possible. It never picks one of several
    /// matching nodes unless the selector has an <see cref="AutomationSelector.Ordinal"/>.
    /// </summary>
    /// <remarks>
    /// Only this snapshot is read; nothing is captured. The node may be out of date by the time it is used, so act on it with
    /// <see cref="TAutomation.PerformVerified"/>. What the snapshot does not describe on purpose counts as not there: hidden views
    /// (see <see cref="TAutomation.IncludeHidden"/>), decoration, parts of a control that are no nodes, what lies outside the
    /// captured root, and what is withheld about a masked input. Items or views left out for another reason, such as a capture limit,
    /// the rows of a list outside its window or the children of a collapsed tree item, make the outcome
    /// <see cref="AutomationMatchStatus.Incomplete"/> when one of them could match.
    /// </remarks>
    /// <exception cref="ArgumentException">The selector, or one it is nested in, has no criterion, an empty assigned name, type name or data key, a negative
    /// ordinal, a data key without a scope or together with an ordinal or an assigned name, or is nested too deeply.</exception>
    public AutomationMatch Resolve(AutomationSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return AutomationResolver.Resolve(Root, selector);
    }

    /// <summary>The first node with the role (and name), searching the whole snapshot.</summary>
    public AutomationNode? Find(AutomationRole role, string? name = null) => Root.Find(role, name);

    /// <summary>Every node with the role (and name).</summary>
    public IReadOnlyList<AutomationNode> FindAll(AutomationRole role, string? name = null) => Root.FindAll(role, name);
}
