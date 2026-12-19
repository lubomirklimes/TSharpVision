using System.Collections;
using TSharpVision.DialogDesigner.Metadata;
using TSharpVision.DialogDesigner.Model;

namespace TSharpVision.DialogDesigner.Editing;

/// <summary>
/// The constants created inside one property-dialog session (from the command or
/// help-context picker of a control, dialog, menu item or status item). They are
/// provisional: nothing is written to the document while the property dialog is open.
/// <list type="bullet">
/// <item>Confirming the property dialog commits the edited object together with the staged
/// constants it references, as one undo step (<see cref="DocumentEditor.UpdateControl"/>,
/// <see cref="DocumentEditor.ReplaceResource"/>).</item>
/// <item>Cancelling the property dialog, or a refused commit, leaves the document unchanged:
/// the stage is simply dropped.</item>
/// <item>A staged constant the confirmed edit no longer references (created, then another
/// identifier was chosen) is not added.</item>
/// </list>
/// As a collection the stage is the document's constants followed by the staged ones, so
/// the property sheet's identifier checks accept a staged name.
/// </summary>
public sealed class ConstantStage : IReadOnlyCollection<DesignConstItem>
{
    private readonly DocumentEditor _editor;
    private readonly List<DesignConstItem> _staged = new();
    private DesignDocument _view;
    private DesignDocument _viewOf;
    private int _viewCount = -1;

    public ConstantStage(DocumentEditor editor) => _editor = editor;

    /// <summary>The constants created in this session, in creation order (not in the document yet).</summary>
    public IReadOnlyList<DesignConstItem> Staged => _staged;

    public bool IsStaged(string name) => _staged.Any(c => c.Name == name);

    /// <summary>
    /// The document as the property dialog sees it: a copy of the current document with the
    /// staged constants appended. Used for listing, validation and allocation; never saved.
    /// </summary>
    public DesignDocument View
    {
        get
        {
            var doc = _editor.Session.Document;
            if (_view == null || !ReferenceEquals(_viewOf, doc) || _viewCount != _staged.Count)
            {
                _view = doc.Clone();
                foreach (var c in _staged) _view.Constants.Add(c.Clone());
                _viewOf = doc;
                _viewCount = _staged.Count;
            }
            return _view;
        }
    }

    /// <summary>
    /// Stages a new constant after checking it against the document and the constants staged
    /// before it (<see cref="ConstantRules"/>). Throws <see cref="DesignEditException"/> when refused.
    /// </summary>
    public DesignConstItem Add(string name, long value, ConstantCategory category)
    {
        var view = View;
        var problems = ConstantRules.CheckName(view, name, null);
        problems.AddRange(ConstantRules.CheckValue(view, value, category, null));
        if (problems.Count > 0) throw new DesignEditException(string.Join("\n", problems));
        var item = new DesignConstItem { Name = name, Value = (int)value };
        _staged.Add(item);
        return item;
    }

    /// <summary>
    /// Adds to <paramref name="doc"/> (inside the commit's edit) every staged constant that the
    /// edited document references; returns the names added.
    /// </summary>
    internal List<string> ApplyReferenced(DesignDocument doc)
    {
        var added = new List<string>();
        foreach (var c in _staged)
        {
            if (doc.Constants.Any(x => x.Name == c.Name))
                throw new DesignEditException($"'{c.Name}' was defined meanwhile; choose another name.");
            if (ConstantReferences.Find(doc, c.Name).Count == 0) continue;
            doc.Constants.Add(c.Clone());
            added.Add(c.Name);
        }
        return added;
    }

    // The document's constants, then the staged ones (what a property field may name).
    public int Count => _editor.Session.Document.Constants.Count + _staged.Count;

    public IEnumerator<DesignConstItem> GetEnumerator()
        => _editor.Session.Document.Constants.Concat(_staged).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
