#pragma warning disable TSVAUTO001 // the experimental automation API refers to itself
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using TSharpVision.Constants;

namespace TSharpVision.Automation;

/// <summary>
/// Driver-neutral UI automation for one program: immutable snapshots of its view tree and user-level actions on its
/// controls, for tests and host integrations. Create one per program; it holds that program's provider registrations
/// and view identities and shares nothing with other instances.
/// </summary>
/// <remarks>
/// Capture and actions run on the UI thread. From another thread use <see cref="CaptureAsync"/> and
/// <see cref="PerformAsync"/>, which go through <see cref="TView.InvokeAsync"/> and are delivered by the event loop,
/// modal loops included. This is not an operating-system accessibility bridge and opens no endpoint.
/// </remarks>
[Experimental(DiagnosticId)]
public sealed class TAutomation
{
    /// <summary>The diagnostic to suppress to opt in to the automation API.</summary>
    public const string DiagnosticId = "TSVAUTO001";

    private sealed class IdBox(long value) { public readonly long Value = value; }

    private readonly ConditionalWeakTable<TView, IdBox> _ids = new();
    private readonly Dictionary<long, WeakReference<TView>> _views = new();
    private readonly Dictionary<Type, AutomationProvider> _providers = new();
    private readonly object _registryLock = new();
    // Process-wide, so an identity taken from one instance can never name another view in a different instance.
    private static long s_nextId;

    /// <summary>Creates automation for <paramref name="program"/>.</summary>
    public TAutomation(TProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        Program = program;
    }

    /// <summary>The program this instance serves.</summary>
    public TProgram Program { get; }

    /// <summary>Most items listed for one collection (list, menu, table rows). Default 200.</summary>
    public int MaxItemsPerCollection { get; set; } = 200;

    /// <summary>Deepest view nesting captured. Default 64.</summary>
    public int MaxDepth { get; set; } = 64;

    /// <summary>Most nodes in one snapshot. Default 10 000.</summary>
    public int MaxNodes { get; set; } = 10_000;

    /// <summary>Whether hidden views are captured (without <see cref="AutomationStates.Visible"/>). Default false.</summary>
    public bool IncludeHidden { get; set; }

    // ── providers ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Registers <paramref name="provider"/> for views of exactly <paramref name="viewType"/> and of its subclasses
    /// that have no provider of their own. It takes precedence over the built-in description.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="viewType"/> is not a <see cref="TView"/> type.</exception>
    /// <exception cref="InvalidOperationException">A provider is already registered for that exact type; unregister it first.</exception>
    public void Register(Type viewType, AutomationProvider provider)
    {
        ArgumentNullException.ThrowIfNull(viewType);
        ArgumentNullException.ThrowIfNull(provider);
        if (!typeof(TView).IsAssignableFrom(viewType))
            throw new ArgumentException($"{viewType.Name} is not a TView type.", nameof(viewType));
        lock (_registryLock)
        {
            if (!_providers.TryAdd(viewType, provider))
                throw new InvalidOperationException($"An automation provider is already registered for {viewType.Name}.");
        }
    }

    /// <summary>Registers <paramref name="provider"/> for <typeparamref name="TViewType"/>; see <see cref="Register(Type, AutomationProvider)"/>.</summary>
    public void Register<TViewType>(AutomationProvider provider) where TViewType : TView => Register(typeof(TViewType), provider);

    /// <summary>Removes the provider registered for exactly <paramref name="viewType"/>. Returns whether there was one.</summary>
    public bool Unregister(Type viewType)
    {
        ArgumentNullException.ThrowIfNull(viewType);
        lock (_registryLock) return _providers.Remove(viewType);
    }

    private AutomationProvider? Resolve(Type type)
    {
        lock (_registryLock)
        {
            if (_providers.Count == 0) return null;
            for (Type? t = type; t != null && t != typeof(object); t = t.BaseType)
                if (_providers.TryGetValue(t, out AutomationProvider? provider)) return provider;
            return null;
        }
    }

    // ── identity ──────────────────────────────────────────────────────────────

    private long IdOf(TView view)
    {
        if (_ids.TryGetValue(view, out IdBox? box)) return box.Value;
        long id = Interlocked.Increment(ref s_nextId);
        _ids.Add(view, new IdBox(id));
        _views[id] = new WeakReference<TView>(view);
        return id;
    }

    // ── capture ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Captures the UI below <paramref name="root"/> (default: the whole program). Call on the UI thread.
    /// </summary>
    /// <exception cref="InvalidOperationException">Not on the UI thread, or the root is not a live view of this program.</exception>
    public AutomationSnapshot Capture(TView? root = null)
    {
        RequireUiThread();
        root ??= Program;
        if (root.IsAsyncClosed || root.FindProgram() != Program)
            throw new InvalidOperationException("The capture root is not a live view of this program.");

        PruneDeadIds();
        var budget = new CaptureBudget(Math.Max(1, MaxItemsPerCollection), Math.Max(1, MaxNodes), Math.Max(1, MaxDepth));
        var visited = new HashSet<TView>(ReferenceEqualityComparer.Instance);
        bool truncated = false;
        bool shown = IsChainVisible(root.owner), enabled = IsChainEnabled(root.owner);
        budget.TryTake();
        AutomationNode node = Build(root, null, 0, shown, enabled, budget, visited, ref truncated);
        return new AutomationSnapshot(node, truncated || budget.Exhausted);
    }

    /// <summary>Captures on the UI thread from any thread. Canceled if the program shuts down first.</summary>
    public async Task<AutomationSnapshot> CaptureAsync(TView? root = null, CancellationToken cancellationToken = default)
    {
        AutomationSnapshot? snapshot = null;
        await Program.InvokeAsync(() => snapshot = Capture(root), cancellationToken).ConfigureAwait(false);
        return snapshot!;
    }

    private AutomationNode Build(TView view, string? labelName, int depth, bool parentShown, bool parentEnabled,
        CaptureBudget budget, HashSet<TView> visited, ref bool truncated)
    {
        visited.Add(view);
        bool shown = parentShown && (view.state & Views.sfVisible) != 0;
        bool enabled = parentEnabled && (view.state & Views.sfDisabled) == 0;

        var b = new AutomationNodeBuilder(budget, IdOf(view), null, view.GetType().Name)
        {
            Name = labelName,
            HelpContext = view.helpCtx,
            Bounds = GlobalBounds(view),
        };
        if (shown) b.States |= AutomationStates.Visible;
        if (enabled) b.States |= AutomationStates.Enabled;
        if ((view.state & Views.sfFocused) != 0) b.States |= AutomationStates.Focused;
        if ((view.state & Views.sfActive) != 0 && view is TWindow) b.States |= AutomationStates.Active;
        if ((view.state & Views.sfModal) != 0) b.States |= AutomationStates.Modal;
        if ((view.options & Views.ofSelectable) != 0 && shown && enabled) b.Actions |= AutomationActions.Focus;

        AutomationProvider? provider = Resolve(view.GetType());
        if (provider != null) provider.Describe(view, b);
        else BuiltInAutomation.Describe(view, b);
        // Secrets are enforced here, not left to providers: a masked input is a password whatever describes it.
        if (view is TInputLine { PasswordChar: not null }) b.States |= AutomationStates.Password;

        var children = new List<AutomationNode>();
        if (view is TGroup group && b.IncludeSubviews)
        {
            if (depth + 1 > MaxDepth) { b.States |= AutomationStates.Truncated; truncated = true; }
            else
            {
                List<TView> subviews = SubviewsInTabOrder(group);
                Dictionary<TView, string>? labels = null;
                foreach (TView child in subviews)
                    if (child is TLabel { Link: { } linked } label)
                        (labels ??= new(ReferenceEqualityComparer.Instance))[linked] = BuiltInAutomation.TextOf(label);

                foreach (TView child in subviews)
                {
                    if (child is TFrame or TBackground || visited.Contains(child)) continue;
                    if (!IncludeHidden && (child.state & Views.sfVisible) == 0) continue;
                    if (!budget.TryTake()) { b.States |= AutomationStates.Truncated; truncated = true; break; }
                    string? name = labels != null && labels.TryGetValue(child, out string? text) ? text : null;
                    children.Add(Build(child, name, depth + 1, shown, enabled, budget, visited, ref truncated));
                }
            }
        }

        foreach (AutomationNodeBuilder item in b.Items) children.Add(Freeze(item, shown, enabled));
        if (b.ItemsTruncated) { b.States |= AutomationStates.Truncated; truncated = true; }

        AutomationNode node = Freeze(b, shown: true, enabled: true, withChildren: false);
        node.SetChildren(children.ToArray());
        return node;
    }

    private static AutomationNode Freeze(AutomationNodeBuilder b, bool shown, bool enabled, bool withChildren = true)
    {
        AutomationStates states = b.States;
        if (b.ItemKey != null)
        {
            // An item is shown and enabled only while its view is.
            if (!shown) states &= ~AutomationStates.Visible;
            if (!enabled) states &= ~AutomationStates.Enabled;
        }
        if (withChildren && b.ItemsTruncated) states |= AutomationStates.Truncated;
        // Secrets: a password node never carries a value, whoever described it.
        string? value = (states & AutomationStates.Password) != 0 ? null : b.Value;
        var node = new AutomationNode(b.Id, b.Role, b.Name, value, b.TypeName, states, b.Actions, b.Bounds, b.HelpContext, b.ItemCount);
        if (withChildren)
            node.SetChildren(b.Items.Select(i => Freeze(i, shown, enabled)).ToArray());
        return node;
    }

    private static List<TView> SubviewsInTabOrder(TGroup group)
    {
        var list = new List<TView>();
        TView? first = group.First();
        if (first == null) return list;
        TView? p = first;
        do
        {
            list.Add(p!);
            p = p!.Next;
        } while (p != null && !ReferenceEquals(p, first) && list.Count < 100_000);
        list.Reverse();   // the circular list runs front to back; insertion order is back to front
        return list;
    }

    private static TRect GlobalBounds(TView view)
    {
        TPoint a = view.owner != null ? view.owner.MakeGlobal(view.origin) : view.origin;
        return new TRect(a.x, a.y, a.x + view.size.x, a.y + view.size.y);
    }

    private static bool IsChainVisible(TView? view)
    {
        for (; view != null; view = view.owner)
            if ((view.state & Views.sfVisible) == 0) return false;
        return true;
    }

    private static bool IsChainEnabled(TView? view)
    {
        for (; view != null; view = view.owner)
            if ((view.state & Views.sfDisabled) != 0) return false;
        return true;
    }

    private void PruneDeadIds()
    {
        List<long>? dead = null;
        foreach ((long id, WeakReference<TView> reference) in _views)
            if (!reference.TryGetTarget(out _)) (dead ??= new()).Add(id);
        if (dead != null) foreach (long id in dead) _views.Remove(id);
    }

    // ── actions ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Performs <paramref name="action"/> on the node <paramref name="target"/> through the control's ordinary
    /// behavior. Call on the UI thread. Nothing is bypassed: a hidden, disabled, closed or modally blocked target, a
    /// focus veto or a validator rejection is reported in the result and leaves the UI as it was.
    /// </summary>
    /// <param name="target">A node identity from a snapshot of this instance.</param>
    /// <param name="action">Exactly one action.</param>
    /// <param name="text">The text for <see cref="AutomationActions.SetText"/>.</param>
    /// <exception cref="InvalidOperationException">Not on the UI thread.</exception>
    public AutomationResult Perform(AutomationId target, AutomationActions action, string? text = null)
    {
        RequireUiThread();
        if (action == AutomationActions.None || (action & (action - 1)) != 0)
            return new(AutomationStatus.InvalidArgument, "Exactly one action is required.");
        if (!_views.TryGetValue(target.View, out WeakReference<TView>? reference))
            return new(AutomationStatus.NotFound, $"No view {target.Owner} is known to this automation instance.");
        if (!reference.TryGetTarget(out TView? view) || view.IsAsyncClosed || view.FindProgram() != Program)
            return new(AutomationStatus.Stale, $"View {target.Owner} has been closed or is no longer in the program.");

        for (TView? v = view; v != null; v = v.owner)
        {
            if ((v.state & Views.sfVisible) == 0) return new(AutomationStatus.Hidden, $"{Describe(v)} is hidden.");
            if ((v.state & Views.sfDisabled) != 0) return new(AutomationStatus.Disabled, $"{Describe(v)} is disabled.");
        }

        TView? modal = TView.ModalTopView;
        // The status line reads keys before any modal view does (TProgram.GetEvent), so it stays reachable.
        if (modal != null && modal != Program && !IsInside(view, modal) && view is not TStatusLine)
            return new(AutomationStatus.Blocked, $"{Describe(modal)} is running modally; input cannot reach {Describe(view)}.");

        AutomationProvider? provider = Resolve(view.GetType());
        AutomationResult result = provider != null
            ? provider.Perform(view, target.Item, action, text)
            : BuiltInAutomation.Perform(view, target.Item, action, text);
        if (result.Status == AutomationStatus.Unsupported && result.Message == null)
            result = AutomationResult.Unsupported($"{Describe(view)}{(target.Item != null ? " item " + target.Item : "")} does not support {action}.");
        return result;
    }

    /// <summary>
    /// Performs an action from any thread; see <see cref="Perform"/>. The task is canceled if the program shuts down
    /// before the loop delivers the action.
    /// </summary>
    public async Task<AutomationResult> PerformAsync(AutomationId target, AutomationActions action, string? text = null,
        CancellationToken cancellationToken = default)
    {
        AutomationResult result = default;
        await Program.InvokeAsync(() => result = Perform(target, action, text), cancellationToken).ConfigureAwait(false);
        return result;
    }

    private static bool IsInside(TView view, TView container)
    {
        for (TView? v = view; v != null; v = v.owner)
            if (ReferenceEquals(v, container)) return true;
        return false;
    }

    private static string Describe(TView view) => view is TWindow w && w.GetTitle(80) is { Length: > 0 } title
        ? $"{view.GetType().Name} \"{title}\""
        : view.GetType().Name;

    private static void RequireUiThread()
    {
        if (!TEventQueue.IsUiThread)
            throw new InvalidOperationException("Automation runs on the TSharpVision UI thread; use CaptureAsync or PerformAsync from other threads.");
    }
}
