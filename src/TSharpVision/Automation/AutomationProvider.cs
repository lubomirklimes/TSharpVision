#pragma warning disable TSVAUTO001 // the experimental automation API refers to itself
using System.Diagnostics.CodeAnalysis;

namespace TSharpVision.Automation;

/// <summary>
/// Describes, and optionally acts on, one kind of view for <see cref="TAutomation"/>. Register an instance for a view
/// type with <see cref="TAutomation.Register(Type, AutomationProvider)"/>; it then serves that type and its
/// subclasses that have no provider of their own, in place of the built-in description.
/// </summary>
/// <remarks>
/// Both members run on the UI thread, inside a capture or an action, with the live view. They must not keep the view,
/// change it while describing it, or start modal loops. New members added in later versions will be virtual with a
/// neutral default, so existing providers keep compiling.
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
    /// The default supports nothing.
    /// </summary>
    public virtual AutomationResult Perform(TView view, string? item, AutomationActions action, string? text)
        => AutomationResult.Unsupported();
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

    /// <summary>How many more items this capture accepts for one collection (<see cref="TAutomation.MaxItemsPerCollection"/>).</summary>
    public int MaxItems => _budget.MaxItems;

    internal string TypeName { get; }

    internal IReadOnlyList<AutomationNodeBuilder> Items => (IReadOnlyList<AutomationNodeBuilder>?)_items ?? Array.Empty<AutomationNodeBuilder>();

    internal bool ItemsTruncated { get; private set; }

    /// <summary>Deepest item nesting below this node (<see cref="TAutomation.MaxDepth"/>); used by tree descriptions.</summary>
    internal int MaxItemDepth => _budget.MaxDepth;

    /// <summary>Records that the control has more items than were added (a limit, not the data, ended the list).</summary>
    internal void MarkItemsTruncated() => ItemsTruncated = true;

    /// <summary>
    /// Adds a logical child (list item, menu item, row). <paramref name="key"/> identifies it inside the view and is
    /// given back to <see cref="AutomationProvider.Perform"/>; nested items get their own keys. Returns null, and marks
    /// the node truncated, once <see cref="MaxItems"/> items were added to this node or the capture's node budget is spent.
    /// </summary>
    public AutomationNodeBuilder? AddItem(string key, AutomationRole role, string? name)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        _items ??= new();
        if (_items.Count >= _budget.MaxItems || !_budget.TryTake())
        {
            ItemsTruncated = true;
            return null;
        }
        var item = new AutomationNodeBuilder(_budget, _viewId, key, TypeName) { Role = role, Name = name };
        _items.Add(item);
        return item;
    }

    internal AutomationId Id => new(_viewId, ItemKey);
}

/// <summary>Node and item limits of one capture.</summary>
internal sealed class CaptureBudget(int maxItems, int maxNodes, int maxDepth)
{
    private int _nodes;

    public int MaxItems { get; } = maxItems;

    public int MaxDepth { get; } = maxDepth;

    public bool Exhausted { get; private set; }

    public bool TryTake()
    {
        if (_nodes >= maxNodes) { Exhausted = true; return false; }
        _nodes++;
        return true;
    }
}
