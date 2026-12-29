#pragma warning disable TSVAUTO001 // the experimental automation API refers to itself
using System.Diagnostics.CodeAnalysis;

namespace TSharpVision.Automation;

/// <summary>
/// Describes, and optionally acts on, one kind of view for <see cref="TAutomation"/>. Register an instance for a view
/// type with <see cref="TAutomation.Register(Type, AutomationProvider)"/>, or for every automation of a program with
/// <see cref="AutomationProgramExtensions.RegisterSharedAutomationProvider(TProgram, Type, AutomationProvider)"/>; it then serves that
/// type and its subclasses that have no provider of their own, in place of the built-in description.
/// </summary>
/// <remarks>
/// Both members run on the UI thread, inside a capture or an action, with the live view. They must not keep the view,
/// change it while describing it, or start modal loops. New members added in later versions will be virtual with a
/// neutral default, so existing providers keep compiling.
/// <para>
/// A provider is code of the application and is trusted: it can read everything its views hold, and automation does not
/// isolate it. For an input line that hides its text <see cref="TAutomation"/> still discards the name, value, items,
/// messages and exception texts of a provider, so that a careless one gives no secret away.
/// </para>
/// </remarks>
[Experimental(TAutomation.DiagnosticId)]
public abstract class AutomationProvider
{
    /// <summary>
    /// Fills <paramref name="node"/> for <paramref name="view"/>. The node arrives with the generic description already
    /// applied (type name, bounds, visible/enabled/focused states, a label's text as its name, Focus for a selectable
    /// view); change what the control knows better and add its logical items.
    /// </summary>
    public abstract void Describe(TView view, AutomationNodeBuilder node);

    /// <summary>
    /// Performs <paramref name="action"/> on <paramref name="view"/>, or on its <paramref name="item"/> (the key given
    /// to <see cref="AutomationNodeBuilder.AddItem"/>). Called only after the target was found to exist, be shown,
    /// enabled and reachable by input. Use the control's ordinary methods so validation and events happen as for a user.
    /// The default supports nothing. When Focus on the view itself is answered with Unsupported and no message, automation
    /// focuses a selectable view itself; to refuse that, return Unsupported with a message.
    /// </summary>
    public virtual AutomationResult Perform(TView view, string? item, AutomationActions action, string? text)
        => AutomationResult.Unsupported();

    /// <summary>
    /// The application's stable key of an item, such as a record's primary key, or null when it has none or the item is not
    /// there (any more). It becomes <see cref="AutomationNode.DataKey"/>, makes the item
    /// <see cref="AutomationItemIdentity.Exact"/> and so allows <see cref="TAutomation.PerformVerified"/> to act on it.
    /// The default knows no key.
    /// </summary>
    /// <remarks>
    /// The provider answers for the key: it names one item among all items of the view, also those not listed, and never
    /// names another one later, whatever happens to the data. A text shown to the user or the position is no such key.
    /// Called for each listed item after <see cref="Describe"/>, and again before and during a verified action, with the
    /// item's current position; it must not change anything. The key is visible in the snapshot, so it must not be or
    /// contain a secret. Not called for a masked input line.
    /// </remarks>
    /// <param name="view">The live view.</param>
    /// <param name="item">The item as given to <see cref="AutomationNodeBuilder.AddItem"/>.</param>
    public virtual string? GetDataKey(TView view, string item) => null;

    /// <summary>
    /// Whether the action being performed may still go on: <paramref name="view"/> is in the program, shown, enabled and
    /// reachable by input, and in a verified action the captured view and item are still the captured ones. Call it in
    /// <see cref="Perform"/> after everything that runs application code, such as moving the focus, and before the
    /// effect, and return what it answers unless that is success. Do not return it once the effect has happened: a caller may take
    /// <see cref="AutomationStatus.Stale"/> for a reason to try again.
    /// </summary>
    /// <param name="view">The view given to <see cref="Perform"/>, or a part of it that is acted on.</param>
    protected static AutomationResult CheckTarget(TView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return TAutomation.CheckTarget(view, view.FindProgram());
    }

    // What the framework itself can tell about an item now; null when there is no such item.
    internal virtual AutomationEvidence? EvidenceOf(TView view, string item, TAutomation automation) =>
        new(AutomationItemIdentity.Positional);
}

/// <summary>
/// The built-in description and actions as a provider, to be extended: override <see cref="AutomationProvider.GetDataKey"/>
/// to give the items of a list, a check box group or another built-in control stable keys, or
/// <see cref="Describe"/> to add to the description.
/// </summary>
[Experimental(TAutomation.DiagnosticId)]
public class BuiltInAutomationProvider : AutomationProvider
{
    /// <inheritdoc />
    public override void Describe(TView view, AutomationNodeBuilder node)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(node);
        BuiltInAutomation.Describe(view, node);
    }

    /// <inheritdoc />
    public override AutomationResult Perform(TView view, string? item, AutomationActions action, string? text)
    {
        ArgumentNullException.ThrowIfNull(view);
        return BuiltInAutomation.Perform(view, item, action, text);
    }

    // An item the control does not know may be one that a subclass added.
    internal override AutomationEvidence? EvidenceOf(TView view, string item, TAutomation automation) =>
        BuiltInAutomation.EvidenceOf(view, item, automation) ?? base.EvidenceOf(view, item, automation);
}

/// <summary>The mutable description of one node while a capture runs; providers fill it.</summary>
[Experimental(TAutomation.DiagnosticId)]
public sealed class AutomationNodeBuilder
{
    private readonly CaptureBudget _budget;
    private readonly long _viewId;
    private List<AutomationNodeBuilder>? _items;

    internal AutomationNodeBuilder(CaptureBudget budget, long viewId, string? itemKey, string typeName)
    {
        _budget = budget;
        _viewId = viewId;
        ItemKey = itemKey;
        TypeName = typeName;
    }

    /// <summary>The key of this item inside its view, or null for the view's own node.</summary>
    public string? ItemKey { get; }

    /// <summary>The role. Default: by class, else <see cref="AutomationRole.Unknown"/>.</summary>
    public AutomationRole Role { get; set; }

    /// <summary>The accessible name. Never put secret text here.</summary>
    public string? Name { get; set; }

    /// <summary>The current value. Never put secret text here.</summary>
    public string? Value { get; set; }

    /// <summary>State flags.</summary>
    public AutomationStates States { get; set; }

    /// <summary>Supported actions.</summary>
    public AutomationActions Actions { get; set; }

    /// <summary>Screen bounds in cells, when known.</summary>
    public TRect? Bounds { get; set; }

    /// <summary>Help context.</summary>
    public ushort HelpContext { get; set; }

    /// <summary>Total number of items of a collection, when the node lists only some of them.</summary>
    public long? ItemCount { get; set; }

    /// <summary>Whether the subviews of a group are captured as children. Default true.</summary>
    public bool IncludeSubviews { get; set; } = true;

    /// <summary>How many items this capture accepts for one node (<see cref="TAutomation.MaxItemsPerCollection"/>).</summary>
    public int MaxItems => _budget.MaxItems;

    /// <summary>The automation that captures; it numbers objects for <see cref="Evidence"/>.</summary>
    internal TAutomation Automation => _budget.Automation;

    /// <summary>What tells this item from others, as far as the framework knows; null for its position only.</summary>
    internal AutomationEvidence? Evidence { get; set; }

    internal string TypeName { get; }

    /// <summary>What this node has but does not list; see <see cref="AutomationNode.Omission"/>.</summary>
    internal AutomationOmission Omission { get; set; }

    /// <summary>The item count as the framework's own description set it. It then knows what is not listed.</summary>
    internal long? KnownItemCount { get; set; }

    /// <summary>How many items the framework's own description added, or -1. It says itself what it leaves out.</summary>
    internal int FrameworkItems { get; set; } = -1;

    /// <summary>How many items <see cref="AddItem"/> still takes for this node, by both limits.</summary>
    internal int RoomForItems => Math.Min(_budget.MaxItems - Items.Count, _budget.Remaining);

    internal string? SharedKey { get; set; }

    /// <summary>Set while a description of the framework adds items: it adds one kind, so what a limit cuts off is known.</summary>
    internal bool FrameworkDescribes { get => _budget.FrameworkDescribes; set => _budget.FrameworkDescribes = value; }

    internal IReadOnlyList<AutomationNodeBuilder> Items => (IReadOnlyList<AutomationNodeBuilder>?)_items ?? Array.Empty<AutomationNodeBuilder>();

    internal bool ItemsTruncated { get; private set; }

    /// <summary>
    /// Makes this the node of a secret: only the role, the actions and the plain states of the description stay. The
    /// name is the one the framework took from the linked label; everything that could hold the text or tell its length goes.
    /// </summary>
    internal void Redact(string? trustedName, TRect? bounds, ushort helpContext)
    {
        Name = trustedName;
        Value = null;
        Bounds = bounds;
        HelpContext = helpContext;
        ItemCount = null;
        _items = null;
        ItemsTruncated = false;
        Omission = AutomationOmission.None;
        KnownItemCount = null;
        FrameworkItems = -1;
        States = (States & ~AutomationStates.Truncated) | AutomationStates.Password;
    }

    /// <summary>Deepest item nesting below this node (<see cref="TAutomation.MaxDepth"/>); used by tree descriptions.</summary>
    internal int MaxItemDepth => _budget.MaxDepth;

    /// <summary>Records that the control has more items than were added (a limit, not the data, ended the list).</summary>
    internal void MarkItemsTruncated(AutomationOmission omitted)
    {
        ItemsTruncated = true;
        Omission |= omitted;
    }

    /// <summary>
    /// Adds a logical child (list item, menu item, row). <paramref name="key"/> identifies it inside the view and is
    /// given back to <see cref="AutomationProvider.Perform"/>; nested items get their own keys. Returns null, and marks
    /// the node truncated, once <see cref="MaxItems"/> items were added to this node or the capture's node budget is spent.
    /// </summary>
    /// <remarks>
    /// The key must be unique in the view, among nested items too. When not every item is added, set <see cref="ItemCount"/> to the
    /// total (without it a node with <see cref="MaxItems"/> items counts as incomplete) or add <see cref="AutomationStates.Truncated"/> to <see cref="States"/>; when the name of an item is not known yet, add that state to the
    /// item. Otherwise <see cref="AutomationSnapshot.Resolve"/> takes what is missing for absent and a listed match for the only one.
    /// </remarks>
    public AutomationNodeBuilder? AddItem(string key, AutomationRole role, string? name)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        _items ??= new();
        if (_items.Count >= _budget.MaxItems || !_budget.TryTake())
        {
            MarkItemsTruncated(FrameworkDescribes ? AutomationResolver.OmissionOf(role) : AutomationOmission.Items);
            return null;
        }
        var item = new AutomationNodeBuilder(_budget, _viewId, key, TypeName) { Role = role, Name = name };
        _items.Add(item);
        return item;
    }

    internal AutomationId Id => new(_viewId, ItemKey);
}

/// <summary>Node and item limits of one capture.</summary>
internal sealed class CaptureBudget(TAutomation automation, int maxItems, int maxNodes, int maxDepth)
{
    public TAutomation Automation { get; } = automation;

    private int _nodes;

    public int MaxItems { get; } = maxItems;

    public int MaxDepth { get; } = maxDepth;

    public bool Exhausted { get; private set; }

    public int Remaining => maxNodes - _nodes;

    public bool FrameworkDescribes { get; set; }

    public bool TryTake()
    {
        if (_nodes >= maxNodes) { Exhausted = true; return false; }
        _nodes++;
        return true;
    }
}
