using TSharpVision.DialogDesigner.Model;

namespace TSharpVision.DialogDesigner.Designer;

/// <summary>
/// The selected controls of the design surface. One of them is the primary selection
/// (the one properties and resizing apply to); moving and deleting apply to all.
/// </summary>
internal sealed class DesignSelectionController
{
    private readonly List<string> _ids = new();

    /// <summary>The primary selected control, or <c>null</c>.</summary>
    public string SelectedId => _ids.Count > 0 ? _ids[^1] : null;

    public IReadOnlyList<string> SelectedIds => _ids;

    public bool HasSelection => _ids.Count > 0;

    public bool IsSelected(string id) => _ids.Contains(id);

    /// <summary>Invoked after the selection changed.</summary>
    public Action OnSelectionChanged { get; set; }

    /// <summary>Selects only <paramref name="id"/>.</summary>
    public void Select(string id)
    {
        if (_ids.Count == 1 && _ids[0] == id) return;
        _ids.Clear();
        if (id != null) _ids.Add(id);
        OnSelectionChanged?.Invoke();
    }

    /// <summary>Adds <paramref name="id"/> to the selection, or removes it when it is already selected.</summary>
    public void Toggle(string id)
    {
        if (id == null) return;
        if (!_ids.Remove(id)) _ids.Add(id);
        OnSelectionChanged?.Invoke();
    }

    /// <summary>Replaces the selection; the last id becomes the primary one.</summary>
    public void SetAll(IEnumerable<string> ids)
    {
        var list = ids.Distinct().ToList();
        if (list.SequenceEqual(_ids)) return;
        _ids.Clear();
        _ids.AddRange(list);
        OnSelectionChanged?.Invoke();
    }

    public void Clear()
    {
        if (_ids.Count == 0) return;
        _ids.Clear();
        OnSelectionChanged?.Invoke();
    }

    /// <summary>Drops ids of controls that no longer exist (after undo, delete …).</summary>
    public void Prune(DesignDialogData dialog)
    {
        int before = _ids.Count;
        _ids.RemoveAll(id => dialog?.FindControl(id) == null);
        if (_ids.Count != before) OnSelectionChanged?.Invoke();
    }

    /// <summary>Selects the next or previous control in tab order, wrapping around.</summary>
    public void SelectNext(DesignDialogData dialog, bool forward)
    {
        var controls = dialog?.Controls;
        if (controls == null || controls.Count == 0)
        {
            Clear();
            return;
        }
        int idx = controls.FindIndex(c => c.Id == SelectedId);
        if (idx < 0) idx = forward ? controls.Count - 1 : 0;
        idx = forward ? (idx + 1) % controls.Count : (idx - 1 + controls.Count) % controls.Count;
        Select(controls[idx].Id);
    }
}
