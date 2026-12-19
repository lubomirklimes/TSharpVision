#pragma warning disable TSVAUTO001 // the experimental automation API refers to itself
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using TSharpVision.Constants;

namespace TSharpVision.Automation;

/// <summary>
/// Driver-neutral UI automation for one program: immutable snapshots of its view tree and user-level actions on its
/// controls, for tests and host integrations. Each instance has its own limits, view identities and provider registrations. A tool
/// can create one for a program that has another already; the one thing they have in common is what the application shares with
/// <see cref="AutomationProgramExtensions.RegisterSharedAutomationProvider(TProgram, Type, AutomationProvider)"/>.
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
    // Numbers of the objects that are items (tree nodes, menu items), data sources and providers. They keep nothing alive.
    private readonly ConditionalWeakTable<object, IdBox> _objects = new();
    private readonly long _number = Interlocked.Increment(ref s_nextId);
    private readonly AutomationProviderRegistry _providers = new();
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

    /// <summary>Deepest nesting captured, of views and of tree and menu items; 0 leaves only the root with its items. Default 64.</summary>
    public int MaxDepth { get; set; } = 64;

    /// <summary>Most nodes in one snapshot. Default 10 000.</summary>
    public int MaxNodes { get; set; } = 10_000;

    /// <summary>Whether hidden views are captured (without <see cref="AutomationStates.Visible"/>). Default false.</summary>
    public bool IncludeHidden { get; set; }

    // ── providers ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Registers <paramref name="provider"/> for views of exactly <paramref name="viewType"/> and of its subclasses
    /// that have no provider of their own. It takes precedence over the built-in description, and over a provider the application
    /// shares for the same type; one that is shared for a more derived type comes before it, as one registered here would. Only this instance uses it; to share it with every instance of the program use
    /// <see cref="AutomationProgramExtensions.RegisterSharedAutomationProvider(TProgram, Type, AutomationProvider)"/>.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="viewType"/> is not a <see cref="TView"/> type.</exception>
    /// <exception cref="InvalidOperationException">A provider is already registered for that exact type; unregister it first.</exception>
    public void Register(Type viewType, AutomationProvider provider) => _providers.Register(viewType, provider);

    /// <summary>Registers <paramref name="provider"/> for <typeparamref name="TViewType"/>; see <see cref="Register(Type, AutomationProvider)"/>.</summary>
    public void Register<TViewType>(AutomationProvider provider) where TViewType : TView => Register(typeof(TViewType), provider);

    /// <summary>
    /// Removes the provider this instance registered for exactly <paramref name="viewType"/>. Returns whether there was one. A provider the
    /// application shares for the type is then used.
    /// </summary>
    public bool Unregister(Type viewType) => _providers.Unregister(viewType);

    // Looked up anew each time, so what the application shares or takes back later counts too.
    private AutomationProvider? Resolve(Type type) =>
        AutomationProviderRegistry.Resolve(type, _providers, AutomationProgramExtensions.SharedProvidersOf(Program));

    // ── identity ──────────────────────────────────────────────────────────────

    private long IdOf(TView view)
    {
        if (_ids.TryGetValue(view, out IdBox? box)) return box.Value;
        long id = Interlocked.Increment(ref s_nextId);
        _ids.Add(view, new IdBox(id));
        _views[id] = new WeakReference<TView>(view);
        return id;
    }

    internal long NumberOf(object value) =>
        _objects.GetValue(value, static _ => new IdBox(Interlocked.Increment(ref s_nextId))).Value;

    private long NumberOf(AutomationProvider? provider) => provider == null ? 0 : NumberOf((object)provider);

    // ── capture ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Captures the UI below <paramref name="root"/> (default: the whole program). Call on the UI thread.
    /// </summary>
    /// <exception cref="InvalidOperationException">Not on the UI thread, the root is not a live view of this program, or a
    /// capture is running already: a provider must not capture while it describes a view.</exception>
    /// <remarks>An exception of a provider ends the capture and reaches the caller; no part of a snapshot is returned.</remarks>
    public AutomationSnapshot Capture(TView? root = null)
    {
        RequireUiThread();
        if (s_capturing) throw new InvalidOperationException("A capture is running; an automation provider cannot capture again.");
        s_capturing = true;
        try { return CaptureTree(root); }
        finally { s_capturing = false; }
    }

    [ThreadStatic] private static bool s_capturing;

    private AutomationSnapshot CaptureTree(TView? root)
    {
        root ??= Program;
        if (root.IsAsyncClosed || root.FindProgram() != Program)
            throw new InvalidOperationException("The capture root is not a live view of this program.");

        PruneDeadIds();
        var budget = new CaptureBudget(this, Math.Max(1, MaxItemsPerCollection), Math.Max(1, MaxNodes), Math.Max(1, MaxDepth));
        var visited = new HashSet<TView>(ReferenceEqualityComparer.Instance);
        bool truncated = false;
        bool shown = IsChainVisible(root.owner), enabled = IsChainEnabled(root.owner);
        budget.TryTake();
        AutomationNode node = Build(root, null, 0, shown, enabled, budget, visited, ref truncated);
        return new AutomationSnapshot(node, truncated || budget.Exhausted, RunningModal(Program) is { } modal ? new AutomationId(IdOf(modal)) : null);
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
        bool secret = HoldsSecret(view), cut = false;   // cut: some subviews are not captured
        TRect bounds = GlobalBounds(view);
        ushort helpContext = view.helpCtx;
        string? assignedName = view.GetAutomationName();

        // What is said about a secret is dropped below; a budget of its own keeps it out of the snapshot's limits too.
        CaptureBudget own = secret ? new CaptureBudget(this, budget.MaxItems, budget.MaxItems, budget.MaxDepth) : budget;
        var b = new AutomationNodeBuilder(own, IdOf(view), null, view.GetType().Name)
        {
            Name = labelName,
            HelpContext = helpContext,
            Bounds = bounds,
        };
        if (shown) b.States |= AutomationStates.Visible;
        if (enabled) b.States |= AutomationStates.Enabled;
        if ((view.state & Views.sfFocused) != 0) b.States |= AutomationStates.Focused;
        if ((view.state & Views.sfActive) != 0 && view is TWindow) b.States |= AutomationStates.Active;
        if ((view.state & Views.sfModal) != 0) b.States |= AutomationStates.Modal;
        if ((view.options & Views.ofSelectable) != 0 && shown && enabled) b.Actions |= AutomationActions.Focus;

        AutomationProvider? provider = Resolve(view.GetType());
        try
        {
            if (provider != null) provider.Describe(view, b);
            else BuiltInAutomation.Describe(view, b);
            if (provider != null)
            {
                NoteOmissions(b);
                if (view is TGroup && !b.IncludeSubviews && (b.States & AutomationStates.Truncated) != 0) b.Omission |= AutomationOmission.Views;
            }
            if (provider != null && b.Items.Count != 0 && !secret && !HoldsSecret(view)) AddKeys(provider, view, b);
        }
        catch (Exception ex) when (secret || HoldsSecret(view))
        {
            throw Withheld(ex, view);
        }
        // Secrets are enforced here, not left to providers: a masked input is a password whatever describes it.
        if (secret || HoldsSecret(view)) b.Redact(labelName, MaskedPopupOf(view) is TComboBoxDropDown ? null : bounds, helpContext);

        var children = new List<AutomationNode>();
        if (view is TGroup group && b.IncludeSubviews && MaskedPopupOf(view) == null)
        {
            List<TView> subviews = SubviewsInTabOrder(group, out cut);
            // Only a group that has something to show loses it to the depth limit.
            if (depth + 1 > MaxDepth) cut |= subviews.Exists(IsCaptured);
            else
            {
                Dictionary<TView, string>? labels = null;
                foreach (TView child in subviews)
                    if (child is TLabel { Link: { } linked } label)
                        (labels ??= new(ReferenceEqualityComparer.Instance))[linked] = BuiltInAutomation.TextOf(label);

                foreach (TView child in subviews)
                {
                    if (!IsCaptured(child)) continue;
                    if (!budget.TryTake()) { cut = true; break; }
                    string? name = labels != null && labels.TryGetValue(child, out string? text) ? text : null;
                    children.Add(Build(child, name, depth + 1, shown, enabled, budget, visited, ref truncated));
                }
            }
            if (cut) { b.States |= AutomationStates.Truncated; b.Omission |= AutomationOmission.Views; }

            bool IsCaptured(TView child) =>
                child is not (TFrame or TBackground or TGroupBox.Background) && !visited.Contains(child)
                && (IncludeHidden || (child.state & Views.sfVisible) != 0);
        }

        long describedBy = NumberOf(provider);
        foreach (AutomationNodeBuilder item in b.Items) children.Add(Freeze(item, describedBy, shown, enabled));
        if (b.ItemsTruncated) b.States |= AutomationStates.Truncated;
        truncated |= IsCut(b);

        if (!HoldsSecret(view)) b.Evidence = BuiltInAutomation.EvidenceOf(view, this);
        AutomationNode node = Freeze(b, describedBy, shown: true, enabled: true, withChildren: false, assignedName);
        node.SetChildren(children.ToArray());
        return node;
    }

    // Whether something is missing at the node or at one of its items.
    private static bool IsCut(AutomationNodeBuilder node)
    {
        if (node.ItemsTruncated || (node.States & AutomationStates.Truncated) != 0) return true;
        foreach (AutomationNodeBuilder item in node.Items)
            if (IsCut(item)) return true;
        return false;
    }

    // A provider that says it has more items than it lists, by the count or by the state, may leave out anything. So may one
    // that stops at the limit and gives no count of its own; one that the framework set before counts only the items of the control. What the framework's own description left out is marked there.
    private static void NoteOmissions(AutomationNodeBuilder node, bool describedByFramework = false)
    {
        describedByFramework |= node.FrameworkItems == node.Items.Count;
        if ((node.ItemCount > node.Items.Count && node.ItemCount != node.KnownItemCount) || (node.States & AutomationStates.Truncated) != 0
            || (!describedByFramework && (node.ItemCount == null || node.ItemCount == node.KnownItemCount) && node.Items.Count >= node.MaxItems))
            node.Omission |= AutomationOmission.Items;
        foreach (AutomationNodeBuilder item in node.Items) NoteOmissions(item, describedByFramework);
    }

    // The application's keys. A key given to two items names neither; they keep what the framework knows about them.
    private static void AddKeys(AutomationProvider provider, TView view, AutomationNodeBuilder node)
    {
        var keyed = new Dictionary<string, AutomationNodeBuilder>();
        Collect(node.Items);
        foreach ((string key, AutomationNodeBuilder item) in keyed)
            if (item.SharedKey == null) item.Evidence = (item.Evidence ?? new(AutomationItemIdentity.Positional)).WithKey(key);

        void Collect(IReadOnlyList<AutomationNodeBuilder> items)
        {
            foreach (AutomationNodeBuilder item in items)
            {
                string? key = provider.GetDataKey(view, item.ItemKey!);
                if (!string.IsNullOrEmpty(key) && !keyed.TryAdd(key, item)) keyed[key].SharedKey = item.SharedKey = key;
                Collect(item.Items);
            }
        }
    }

    // Whether the view's text is a secret; what automation tells about it is then limited, whatever describes the view.
    // The open list of a masked combo box or input line counts with everything in it: its list and scroll bar tell which item the text is.
    private static bool HoldsSecret(TView view) =>
        view is TInputLine { HoldsSecret: true } or TComboBox { HoldsSecret: true } || MaskedPopupOf(view) != null;

    // The open list of a masked combo box or input line that the view is or lies in, however deep: a window of the application may put
    // its list into groups of its own, and each of them can be captured alone. A history has no list for a masked line, but the
    // line may be masked while the list is open: the text was recorded when it opened. The place of a dropdown (not that of a history
    // list) is a secret too: it tells how many items there are and how wide the longest is.
    internal static TView? MaskedPopupOf(TView? view)
    {
        for (; view != null; view = view.owner)
            if (view is TComboBoxDropDown { Combo.HoldsSecret: true } or THistoryWindow { ListsSecret: true } || ListsMaskedHistory(view)) return view;
        return null;
    }

    // A history list that no THistory opened, so nobody said which line it is for: an application runs the window itself or puts the
    // viewer into its dialog. It is a secret when a masked line of the program has that history.
    private static bool ListsMaskedHistory(TView view)
    {
        THistoryViewer? viewer = view as THistoryViewer;
        for (TView? v = view; v != null; v = v.owner)
            if (v is THistoryWindow window)
            {
                if (window.Opener != null) return false;
                viewer ??= window.Viewer;
            }
        return viewer != null && view.FindProgram() is { } program && HasMaskedLine(program, viewer.HistoryId);
    }

    private static bool HasMaskedLine(TGroup group, ushort historyId)
    {
        TView? first = group.First();
        for (TView? v = first; v != null; v = ReferenceEquals(v.Next, first) ? null : v.Next)
            if (v is THistory { Link.HoldsSecret: true } history && history.HistoryId == historyId
                || v is TGroup inner && HasMaskedLine(inner, historyId)) return true;
        return false;
    }

    // Whether an action on the view may run the application code of a masked view: the target itself, or a view that has
    // the focus in the program or in a group around the target and so may be validated or left by the action.
    private static bool TouchesSecret(TView target)
    {
        if (HoldsSecret(target)) return true;
        if (target is THistory { Link: { } line } && TouchesSecret(line)) return true;   // opening the list moves the focus to the line
        for (TView? v = target.owner; v != null; v = v.owner)
            for (TView? c = (v as TGroup)?.current; c != null; c = (c as TGroup)?.current)
                if (HoldsSecret(c)) return true;
        return false;
    }

    // Application code (a provider, a validator, a focus handler) may quote the text it failed on, in the message or in an
    // inner exception. Only the type of the failure is passed on.
    private static InvalidOperationException Withheld(Exception ex, TView view) =>
        new($"{ex.GetType().Name} from application code during automation of a {view.GetType().Name}; its details are withheld because a masked input is involved and they may quote its text.");

    private AutomationNode Freeze(AutomationNodeBuilder b, long describedBy, bool shown, bool enabled, bool withChildren = true, string? assignedName = null)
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
        var node = new AutomationNode(b.Id, b.Role, b.Name, value, b.TypeName, states, b.Actions, b.Bounds, b.HelpContext, b.ItemCount,
            _number, describedBy, b.Evidence, assignedName, b.Omission, b.SharedKey);
        if (withChildren)
            node.SetChildren(b.Items.Select(i => Freeze(i, describedBy, shown, enabled)).ToArray());
        return node;
    }

    private const int MaxSubviews = 100_000;

    private static List<TView> SubviewsInTabOrder(TGroup group, out bool more)
    {
        more = false;
        var list = new List<TView>();
        TView? first = group.First();
        if (first == null) return list;
        TView? p = first;
        do
        {
            list.Add(p!);
            p = p!.Next;
        } while (p != null && !ReferenceEquals(p, first) && !(more = list.Count == MaxSubviews));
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
    /// focus veto or a validator rejection is reported in the result and has no effect on the target. The focus or the
    /// active window may already have moved by then.
    /// </summary>
    /// <remarks>
    /// An item is addressed by its position: when the items changed since the snapshot, the action is done on the item that
    /// is there now. <see cref="PerformVerified"/> acts on the captured item or not at all.
    /// </remarks>
    /// <param name="target">A node identity from a snapshot of this instance.</param>
    /// <param name="action">Exactly one action.</param>
    /// <param name="text">The text for <see cref="AutomationActions.SetText"/>.</param>
    /// <exception cref="InvalidOperationException">Not on the UI thread.</exception>
    public AutomationResult Perform(AutomationId target, AutomationActions action, string? text = null) =>
        Perform(target, action, text, null);

    /// <summary>
    /// Performs <paramref name="action"/> like <see cref="Perform(AutomationId, AutomationActions, string?)"/>, but only on
    /// the view or item that <paramref name="target"/> described when it was captured. When that is no longer there or is another
    /// one now, the result is <see cref="AutomationStatus.Stale"/>; an item that was captured without exact identity can never be
    /// verified, and the result is <see cref="AutomationStatus.Unsupported"/>. The action is never done
    /// on another item, and the captured one is not looked for elsewhere. Call on the UI thread.
    /// </summary>
    /// <remarks>
    /// Whether an item can be verified is told beforehand by <see cref="AutomationNode.ItemIdentity"/>, which must be
    /// <see cref="AutomationItemIdentity.Exact"/>. A view needs nothing of the kind: its node has no item identity and is verified by the
    /// view object. That the view is there, shown, enabled and reachable is looked at first. The view, its provider and
    /// the item are checked before the action and, by the built-in controls, again after the focus has moved and before the
    /// effect. A button must still have its captured title and command. A custom provider takes part in the later checks with
    /// <see cref="AutomationProvider.CheckTarget"/>. When the result is not success, the focus, the active window or
    /// the current item of the control may have moved nevertheless.
    /// </remarks>
    /// <param name="target">A node from a snapshot of this instance.</param>
    /// <param name="action">Exactly one action.</param>
    /// <param name="text">The text for <see cref="AutomationActions.SetText"/>.</param>
    /// <exception cref="InvalidOperationException">Not on the UI thread.</exception>
    public AutomationResult PerformVerified(AutomationNode target, AutomationActions action, string? text = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        return Perform(target.Id, action, text, target);
    }

    private AutomationResult Perform(AutomationId target, AutomationActions action, string? text, AutomationNode? verified)
    {
        RequireUiThread();
        if (action == AutomationActions.None || (action & (action - 1)) != 0)
            return new(AutomationStatus.InvalidArgument, "Exactly one action is required.");
        if (verified != null && verified.Automation != _number)
            return new(AutomationStatus.Stale, "The node was captured by another automation instance.");
        if (!_views.TryGetValue(target.View, out WeakReference<TView>? reference))
            return verified != null ? new(AutomationStatus.Stale, $"View {target.Owner} no longer exists.") : new(AutomationStatus.NotFound, $"No view {target.Owner} is known to this automation instance.");
        if (!reference.TryGetTarget(out TView? view))
            return new(AutomationStatus.Stale, $"View {target.Owner} has been closed or is no longer in the program.");

        AutomationResult reachable = CheckReachable(view, Program);
        if (!reachable.Succeeded) return reachable;

        AutomationProvider? provider = Resolve(view.GetType());
        bool secret = HoldsSecret(view), touchesSecret = TouchesSecret(view);
        AutomationResult result;
        // An action may run a loop in which other actions are performed; each has its own target.
        ActionScope? outer = s_action;
        s_action = new(this, view, verified);
        // What the application puts while the action runs must not replace an event that waits.
        object? held = Program.HoldWaitingEvent();
        try
        {
            // Asked about the provider that is going to act: another thread may change the registrations at any moment.
            if (verified != null && CheckIdentity(verified, view, provider) is { Succeeded: false } changed) return changed;
            // The node of a secret lists no items. Any other answer would tell which exist.
            if (secret && target.Item != null) return AutomationResult.Unsupported("A masked control has no items for automation.");
            // The built-in controls ask this themselves, after what else may be wrong with the target.
            if (provider != null && action == AutomationActions.Invoke && Program.HasWaitingOrHeldEvent) return EventWaits;
            result = provider != null
                ? provider.Perform(view, target.Item, action, text)
                : BuiltInAutomation.Perform(view, target.Item, action, text);
            // Focus is offered for every selectable view before its provider is asked, so a provider that only describes keeps it.
            bool fallback = action == AutomationActions.Focus && target.Item == null
                && result.Status == AutomationStatus.Unsupported && result.Message == null;
            if (fallback) result = BuiltInAutomation.FocusView(view);
            // The built-in messages are fixed texts; a provider's may quote what it read.
            else if (provider != null && result.Message != null && (secret || HoldsSecret(view)))
                result = new(result.Status, result.Status is AutomationStatus.Success or AutomationStatus.Unsupported
                    ? null : "The provider's explanation is withheld for a masked input.");
        }
        catch (Exception ex) when (touchesSecret || TouchesSecret(view))
        {
            throw Withheld(ex, view);
        }
        finally
        {
            s_action = outer;
            Program.ReleaseWaitingEvent(held);
        }
        if (result.Status == AutomationStatus.Unsupported && result.Message == null)
            result = AutomationResult.Unsupported($"{Describe(view)}{(target.Item != null ? " item " + target.Item : "")} does not support {action}.");
        return result;
    }

    // Invoke may put a command into the program's single pending slot, itself or through a handler of the application.
    // Replacing an event that waits there would silently lose it.
    internal static AutomationResult EventWaits =>
        new(AutomationStatus.Refused, "An earlier command or event has not been handled yet; let the event loop run and try again.");

    // The action being performed, for the checks inside it. Only the UI thread performs actions.
    private sealed record ActionScope(TAutomation Automation, TView View, AutomationNode? Verified);

    [ThreadStatic] private static ActionScope? s_action;

    /// <summary>Whether the action being performed is a verified one.</summary>
    internal static bool IsVerifying => s_action?.Verified != null;

    /// <summary>Asked again inside an action after application code ran: see <see cref="AutomationProvider.CheckTarget"/>.</summary>
    internal static AutomationResult CheckTarget(TView view, TProgram? program)
    {
        ActionScope? scope = s_action;
        program = scope?.Automation.Program ?? program;
        if (program == null) return new(AutomationStatus.Stale, $"The {view.GetType().Name} has been closed or is no longer in the program.");
        AutomationResult reachable = CheckReachable(view, program);
        if (!reachable.Succeeded || scope?.Verified is not { } node) return reachable;
        // A provider may ask about a part of its control; the captured target is the control.
        if (!ReferenceEquals(scope.View, view)) reachable = CheckReachable(scope.View, program);
        return reachable.Succeeded ? scope.Automation.CheckIdentity(node, scope.View, scope.Automation.Resolve(scope.View.GetType())) : reachable;
    }

    // Whether the view and the item at the captured position are still the captured ones. Whatever cannot be told is a no: Stale when the
    // node has what tells them apart, Unsupported when it never had.
    private AutomationResult CheckIdentity(AutomationNode node, TView view, AutomationProvider? provider)
    {
        // It never had what could be compared. That does not depend on what has happened since, so it is no matter of time.
        if (node.Id.Item is { } unproven && node.Evidence is not { Level: AutomationItemIdentity.Exact })
            return AutomationResult.Unsupported($"Item {unproven} was captured without exact identity, so no action on this node can be verified.");
        if (NumberOf(provider) != node.Provider)
            return new(AutomationStatus.Stale, $"Another automation provider serves the {view.GetType().Name} now; capture again.");
        if (node.Id.Item is not { } item)
        {
            return node.Evidence == null || node.Evidence.Equals(BuiltInAutomation.EvidenceOf(view, this))
                ? AutomationResult.Success
                : new(AutomationStatus.Stale, $"The {view.GetType().Name} has another title, command or input line now; capture again.");
        }
        if (HoldsSecret(view))
            return new(AutomationStatus.Stale, $"Item {item} belongs to a masked control now, which tells nothing about its items.");
        AutomationEvidence? now = provider != null ? provider.EvidenceOf(view, item, this) : BuiltInAutomation.EvidenceOf(view, item, this);
        if (now != null && provider != null) now = now.WithKey(provider.GetDataKey(view, item));
        return now != null && node.Evidence!.IsSame(now)
            ? AutomationResult.Success
            : new(AutomationStatus.Stale, $"Item {item} is no longer the captured one, or nothing tells now that it is (its data may be loading); capture again.");
    }

    // Whether input could reach the view now. Asked before an action, and again after the focus has moved, because moving it
    // runs application code (validators, focus handlers) that may close, hide or disable the target.
    internal static AutomationResult CheckReachable(TView view, TProgram program)
    {
        if (view.IsAsyncClosed || view.FindProgram() != program)
            return new(AutomationStatus.Stale, $"The {view.GetType().Name} has been closed or is no longer in the program.");
        for (TView? v = view; v != null; v = v.owner)
        {
            if ((v.state & Views.sfVisible) == 0) return new(AutomationStatus.Hidden, $"{Describe(v)} is hidden.");
            if ((v.state & Views.sfDisabled) != 0) return new(AutomationStatus.Disabled, $"{Describe(v)} is disabled.");
        }

        // The status line reads keys before any modal view does (TProgram.GetEvent), so it stays reachable.
        if (RunningModal(program) is { } modal && !IsInside(view, modal) && view is not TStatusLine)
            return new(AutomationStatus.Blocked, $"{Describe(modal)} is running modally; input cannot reach {Describe(view)}.");
        return AutomationResult.Success;
    }

    /// <summary>
    /// Performs an action from any thread; see <see cref="Perform(AutomationId, AutomationActions, string?)"/>. The task is canceled if the program shuts down
    /// before the loop delivers the action.
    /// </summary>
    public async Task<AutomationResult> PerformAsync(AutomationId target, AutomationActions action, string? text = null,
        CancellationToken cancellationToken = default)
    {
        AutomationResult result = default;
        await Program.InvokeAsync(() => result = Perform(target, action, text), cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>
    /// Performs a verified action from any thread; see <see cref="PerformVerified"/>. The checks are made when the loop
    /// delivers the action. The task is canceled if the program shuts down or <paramref name="cancellationToken"/> is
    /// canceled before that; an action that has begun is not interrupted.
    /// </summary>
    public async Task<AutomationResult> PerformVerifiedAsync(AutomationNode target, AutomationActions action, string? text = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        AutomationResult result = default;
        await Program.InvokeAsync(() => result = PerformVerified(target, action, text), cancellationToken).ConfigureAwait(false);
        return result;
    }

    // ── settled ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Waits until the event loop has handled everything it had been given: it completes after a whole pass of the loop, begun after
    /// this call, that found no event and no posted work, did the idle work and left nothing new behind. Call from any thread, but
    /// never block the UI thread on the task.
    /// </summary>
    /// <remarks>
    /// <para>This covers the commands and broadcasts put or kept for the running loop, posted actions
    /// (<see cref="TView.Post(Action)"/>, <see cref="TView.InvokeAsync"/>), queued input, and the enabled state of controls after
    /// commands were enabled or disabled. While a modal view runs, its loop is meant; what waits for the views behind it does not
    /// count. While a view waits for the release of a mouse button or for a key itself, the program is not settled.</para>
    /// <para>It does not cover work outside the loop: tasks, timers, input and output, operations of
    /// <see cref="TView.RunAsync"/> that await something, input the driver has not seen yet, drawing on a GPU. New input can
    /// arrive at any time, also before the caller goes on.</para>
    /// <para>A program that never runs out of work never settles: give a <paramref name="cancellationToken"/> with a deadline. The
    /// task is canceled when the token is, when the program shuts down and when its event loop ends. Before the first
    /// <see cref="TProgram.Run"/> it waits for the first loop, which can be that of a dialog; after a finished one it is canceled at once until the next. Its continuations do not run inside
    /// the event loop.</para>
    /// </remarks>
    public Task WaitForSettledAsync(CancellationToken cancellationToken = default) => Program.WaitForSettledAsync(cancellationToken);

    // The view that holds input back from the rest of the program, for snapshots and actions alike.
    private static TView? RunningModal(TProgram program) =>
        TView.ModalTopView is { } modal && !ReferenceEquals(modal, program) ? modal : null;

    internal static bool IsInside(TView view, TView container)
    {
        for (TView? v = view; v != null; v = v.owner)
            if (ReferenceEquals(v, container)) return true;
        return false;
    }

    // The title of a list window is the application's and may quote the entry; that of a masked one is not told.
    private static string Describe(TView view) => view is TWindow w && !HoldsSecret(w) && w.GetTitle(80) is { Length: > 0 } title
        ? $"{view.GetType().Name} \"{title}\""
        : view.GetType().Name;

    private static void RequireUiThread()
    {
        if (!TEventQueue.IsUiThread)
            throw new InvalidOperationException("Automation runs on the TSharpVision UI thread; use CaptureAsync or PerformAsync from other threads.");
    }
}
