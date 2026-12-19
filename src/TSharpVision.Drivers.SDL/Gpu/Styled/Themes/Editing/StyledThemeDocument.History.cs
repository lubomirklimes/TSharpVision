using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Themes;

// Undo and redo. A step is a reference to an immutable edit state, and it lives here because only the
// document knows which staged imports a state still needs.
public sealed partial class StyledThemeDocument
{
    internal const int MaxHistory = 256;

    // Staged content that only the history needs. Beyond it the oldest steps go, except the last one.
    internal const long MaxHistoryBytes = 64L * 1024 * 1024;

    // The nearest step last.
    private readonly List<ThemeEditState> _undo = [];
    private readonly List<ThemeEditState> _redo = [];
    private ThemeEditState? _editStart;
    private bool _openChange; // the open step differs from its start; asked on every idle pass

    /// <summary>True when <see cref="Undo"/> would change something.</summary>
    public bool CanUndo => _undo.Count > 0 || _openChange;

    /// <summary>True when <see cref="Redo"/> would change something.</summary>
    public bool CanRedo => _redo.Count > 0 && !_openChange;

    /// <summary>
    /// Starts one undo step for the edits up to <see cref="EndEdit"/>, for example the keystrokes of one field. Without
    /// it each change is a step of its own. Calling it again before the end has no effect.
    /// </summary>
    public void BeginEdit() => _editStart ??= _state;

    /// <summary>Ends the step of <see cref="BeginEdit"/>. Edits that changed nothing leave no step and keep the redo.</summary>
    public void EndEdit()
    {
        if (_editStart is not { } start) return;
        _editStart = null;
        _openChange = false;
        if (!start.SameAs(_state)) Record(start);
    }

    /// <summary>Takes back the edits since <see cref="BeginEdit"/> and leaves no step.</summary>
    public void CancelEdit()
    {
        if (_editStart is not { } start) return;
        _editStart = null;
        _openChange = false;
        if (!start.SameAs(_state)) Restore(start);
    }

    /// <summary>
    /// Takes back the last step (an open <see cref="BeginEdit"/> step first). Steps from before a <see cref="Save"/>
    /// stay available, and <see cref="IsDirty"/> keeps comparing with what was saved. No disk write.
    /// </summary>
    /// <returns>The keys that changed (<c>id</c>, <c>name</c>, <c>description</c> and <c>baseTheme</c> included), or none.</returns>
    public IReadOnlyList<string> Undo()
    {
        EndEdit();
        return Step(_undo, _redo);
    }

    /// <summary>Applies again the last step that <see cref="Undo"/> took back, until the next change. No disk write.</summary>
    /// <returns>The keys that changed, or none.</returns>
    public IReadOnlyList<string> Redo()
    {
        EndEdit();
        return Step(_redo, _undo);
    }

    internal int UndoDepth => _undo.Count;

    private IEnumerable<ThemeEditState> History => _undo.Concat(_redo);

    private string[] Step(List<ThemeEditState> from, List<ThemeEditState> to)
    {
        if (from.Count == 0) return [];
        ThemeEditState before = _state, next = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(before);
        Restore(next);
        return ChangedKeys(before, next);
    }

    private void Record(ThemeEditState before)
    {
        List<ThemeEditState> dropped = [.. _redo];
        _redo.Clear();
        _undo.Add(before);
        if (_undo.Count > MaxHistory)
        {
            dropped.Add(_undo[0]);
            _undo.RemoveAt(0);
        }
        Forget(dropped);
        TrimToBytes();
    }

    private void ClearHistory()
    {
        _undo.Clear();
        _redo.Clear();
        _editStart = null;
        _openChange = false;
    }

    private void TrimToBytes()
    {
        if (_imports.Count == 0) return;
        while (_undo.Count > 1 && HistoryOnlyBytes() > MaxHistoryBytes)
        {
            ThemeEditState oldest = _undo[0];
            _undo.RemoveAt(0);
            Forget([oldest]);
        }
    }

    private long HistoryOnlyBytes()
    {
        var counted = new HashSet<byte[]>(ReferenceEqualityComparer.Instance);
        long total = 0;
        foreach ((string name, byte[] bytes) in _imports)
            if (!References(_state, name) && History.Any(step => References(step, name)) && counted.Add(bytes))
                total += bytes.Length;
        return total;
    }

    // An import of a dropped step is released. One that no state names yet belongs to an edit still being made.
    private void Forget(List<ThemeEditState> dropped)
    {
        if (dropped.Count == 0 || _imports.Count == 0) return;
        foreach (string name in _imports.Keys.Where(n => dropped.Any(step => References(step, n)) && !InUse(n)).ToArray())
        {
            _imports.Remove(name);
            _evaluation = null;
        }
    }

    private bool InUse(string import) =>
        References(_state, import) || (_editStart is { } start && References(start, import))
        || History.Any(step => References(step, import));

    // A save can normalize the current state (the loader trims a name): a step equal to it would undo nothing.
    private void DropEmptySteps()
    {
        while (_undo.Count > 0 && _undo[^1].SameAs(_state)) _undo.RemoveAt(_undo.Count - 1);
        while (_redo.Count > 0 && _redo[^1].SameAs(_state)) _redo.RemoveAt(_redo.Count - 1);
    }

    // After Save As: the steps get the new identity, and end before one whose parent the new directory does not have.
    private void MoveHistory(string id, string? newName)
    {
        Move(_undo);
        Move(_redo);

        void Move(List<ThemeEditState> steps)
        {
            var kept = new List<ThemeEditState>();
            ThemeEditState nearer = _state;
            for (int i = steps.Count - 1; i >= 0; i--)
            {
                string parent = steps[i].BaseTheme;
                if (parent == id || _folders.Catalog.Find(parent)?.Theme == null) break;
                ThemeEditState moved = steps[i] with { Id = id, Name = newName ?? steps[i].Name };
                if (moved.SameAs(nearer)) continue;
                kept.Add(moved);
                nearer = moved;
            }
            kept.Reverse();
            steps.Clear();
            steps.AddRange(kept);
        }
    }

    private static string[] ChangedKeys(ThemeEditState a, ThemeEditState b)
    {
        var keys = new List<string>();
        if (a.Id != b.Id) keys.Add("id");
        if (a.Name != b.Name) keys.Add("name");
        if (a.Description != b.Description) keys.Add("description");
        if (a.BaseTheme != b.BaseTheme) keys.Add("baseTheme");
        keys.AddRange(s_colorKeys.Where(k => a.Overrides.GetValueOrDefault(k) != b.Overrides.GetValueOrDefault(k)));
        keys.AddRange(s_propertyKeys.Where(k => !Equals(a.Properties.GetValueOrDefault(k), b.Properties.GetValueOrDefault(k))));
        return [.. keys];
    }
}
