namespace TSharpVision.DialogDesigner.Document;

/// <summary>
/// Snapshot-based undo/redo history of one document.
/// <para>
/// An edit is a transaction: <see cref="Begin"/> captures the state before the edit,
/// <see cref="Commit"/> records it as an undo step. Consecutive <see cref="Begin"/>
/// calls with the same kind and group key (keyboard nudges of the same selection, a
/// drag) continue one transaction, so they undo as one step.
/// </para>
/// <para>
/// Every state carries an opaque token; the token of the last saved state makes
/// <see cref="IsAtSavedBaseline"/> true again after undoing back to it.
/// </para>
/// </summary>
/// <typeparam name="TState">Snapshot type; snapshots must not be mutated after they are handed over.</typeparam>
public sealed class DocumentHistory<TState> where TState : class
{
    /// <summary>Maximum number of undo steps kept.</summary>
    public const int MaxDepth = 100;

    private sealed record Entry(TState State, object Token, string Kind, string Label, string GroupKey);

    private readonly LinkedList<Entry> _undo = new();
    private readonly Stack<Entry> _redo = new();
    private object _currentToken = new();
    private object _savedToken;

    private Entry _pending;          // before-state of the open transaction
    private Entry _lastCommitted;    // the step a continued group extends

    public DocumentHistory() => _savedToken = _currentToken;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string UndoLabel => _undo.Last?.Value.Label;
    public string RedoLabel => _redo.TryPeek(out var e) ? e.Label : null;
    public int UndoCount => _undo.Count;

    /// <summary>True when the current state is the one last marked saved.</summary>
    public bool IsAtSavedBaseline => ReferenceEquals(_currentToken, _savedToken);

    /// <summary>True while a transaction is open.</summary>
    public bool InTransaction => _pending != null;

    /// <summary>
    /// Opens a transaction with <paramref name="before"/> as the state to return to.
    /// When the last committed step has the same <paramref name="kind"/> and a non-null
    /// equal <paramref name="groupKey"/> and nothing was undone since, the new edit is
    /// merged into that step instead.
    /// </summary>
    public void Begin(string kind, string label, string groupKey, TState before)
    {
        _pending = new Entry(before, _currentToken, kind, label, groupKey);
    }

    /// <summary>
    /// Records the open transaction as an undo step and clears the redo stack.
    /// Returns false (and records nothing) when no transaction is open.
    /// </summary>
    public bool Commit()
    {
        if (_pending == null) return false;
        var pending = _pending;
        _pending = null;

        bool merge = pending.GroupKey != null && _lastCommitted != null && _redo.Count == 0
                     && _undo.Last?.Value == _lastCommitted
                     && _lastCommitted.Kind == pending.Kind && _lastCommitted.GroupKey == pending.GroupKey
                     && !ReferenceEquals(pending.Token, _savedToken);
        if (merge)
        {
            // Keep the older before-state; the state token moves on.
            _currentToken = new object();
            return true;
        }

        if (_undo.Count >= MaxDepth) _undo.RemoveFirst();
        _undo.AddLast(pending);
        _lastCommitted = pending;
        _redo.Clear();
        _currentToken = new object();
        return true;
    }

    /// <summary>Discards the open transaction (the edit changed nothing).</summary>
    public void Cancel() => _pending = null;

    /// <summary>Ends grouping: the next edit starts a new undo step even with the same group key.</summary>
    public void BreakGroup() => _lastCommitted = null;

    /// <summary>Steps back; <paramref name="current"/> is kept for redo. Returns the state to restore, or null.</summary>
    public TState Undo(TState current)
    {
        _pending = null;
        var last = _undo.Last;
        if (last == null) return null;
        _undo.RemoveLast();
        var entry = last.Value;
        _redo.Push(new Entry(current, _currentToken, entry.Kind, entry.Label, entry.GroupKey));
        _currentToken = entry.Token;
        _lastCommitted = null;
        return entry.State;
    }

    /// <summary>Steps forward; <paramref name="current"/> is kept for undo. Returns the state to restore, or null.</summary>
    public TState Redo(TState current)
    {
        _pending = null;
        if (!_redo.TryPop(out var entry)) return null;
        if (_undo.Count >= MaxDepth) _undo.RemoveFirst();
        _undo.AddLast(new Entry(current, _currentToken, entry.Kind, entry.Label, entry.GroupKey));
        _currentToken = entry.Token;
        _lastCommitted = null;
        return entry.State;
    }

    /// <summary>Marks the current state as saved.</summary>
    public void MarkSaved()
    {
        _savedToken = _currentToken;
        _lastCommitted = null;
    }

    /// <summary>Forgets all steps; the current state becomes the saved one.</summary>
    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _pending = null;
        _lastCommitted = null;
        _currentToken = new object();
        _savedToken = _currentToken;
    }
}
