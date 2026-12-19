using TSharpVision.DialogDesigner.Document;
using TSharpVision.DialogDesigner.Metadata;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.ResourceCompiler;

namespace TSharpVision.DialogDesigner.Editing;

/// <summary>
/// Every model change the designer makes, each as one undoable step of a
/// <see cref="DesignDocumentSession"/>. The user interface calls these; tests call them
/// directly. Operations keep the document consistent: names stay unique, deleting a
/// control removes the links to it, renaming a control renames the links.
/// </summary>
public sealed class DocumentEditor
{
    public DesignDocumentSession Session { get; }

    public DocumentEditor(DesignDocumentSession session) => Session = session;

    private DesignDocument Doc => Session.Document;

    // ── Resources ─────────────────────────────────────────────────────────

    /// <summary>A key no resource uses yet, built from <paramref name="baseKey"/>.</summary>
    public string UniqueResourceKey(string baseKey)
    {
        if (Doc.FindResourceByKey(baseKey) == null) return baseKey;
        for (int i = 2; ; i++)
        {
            string key = baseKey + i;
            if (Doc.FindResourceByKey(key) == null) return key;
        }
    }

    /// <summary>Adds a new resource of <paramref name="kind"/> after the others; returns its id.</summary>
    public string AddResource(DesignResourceKind kind, string key = null)
    {
        key = string.IsNullOrEmpty(key) ? UniqueResourceKey(DefaultKey(kind)) : key;
        if (Doc.FindResourceByKey(key) != null)
            throw new DesignEditException($"A resource named \"{key}\" already exists.");

        DesignResource r = kind switch
        {
            DesignResourceKind.Dialog    => DesignDialogData.CreateDefault(key),
            DesignResourceKind.Menu      => DesignMenuData.CreateDefault(key),
            DesignResourceKind.StatusBar => DesignStatusBarData.CreateDefault(key),
            _                            => new DesignStringTableData { Key = key },
        };
        Session.Edit("AddResource", "Add " + DesignResource.KindDisplayName(kind), d => d.Resources.Add(r));
        return r.Id;
    }

    private static string DefaultKey(DesignResourceKind kind) => kind switch
    {
        DesignResourceKind.Dialog    => "dialog",
        DesignResourceKind.Menu      => "menu",
        DesignResourceKind.StatusBar => "statusbar",
        _                            => "strings",
    };

    /// <summary>Renames a resource; the key must be non-empty and unique.</summary>
    public void RenameResource(string resourceId, string newKey)
    {
        if (string.IsNullOrEmpty(newKey))
            throw new DesignEditException("The resource name cannot be empty.");
        var other = Doc.FindResourceByKey(newKey);
        if (other != null && other.Id != resourceId)
            throw new DesignEditException($"A resource named \"{newKey}\" already exists.");
        Session.Edit("RenameResource", "Rename Resource", d => Require(d, resourceId).Key = newKey);
    }

    /// <summary>Removes a resource.</summary>
    public void DeleteResource(string resourceId)
        => Session.Edit("DeleteResource", "Delete Resource", d => d.Resources.Remove(Require(d, resourceId)));

    /// <summary>Copies a resource under a new unique key, right after the original; returns the copy's id.</summary>
    public string DuplicateResource(string resourceId)
    {
        var source = Require(Doc, resourceId);
        var copy = source.Clone();
        copy.Id = DesignResource.NewId();
        copy.Key = UniqueResourceKey(source.Key + "_copy");
        ForgetOrigins(copy);
        Session.Edit("DuplicateResource", "Duplicate Resource", d =>
        {
            int index = d.Resources.FindIndex(r => r.Id == resourceId);
            d.Resources.Insert(index + 1, copy);
        });
        return copy.Id;
    }

    /// <summary>Moves a resource one place up (-1) or down (+1) in the file.</summary>
    public void MoveResource(string resourceId, int direction)
        => Session.Edit("MoveResource", "Move Resource", d =>
        {
            int i = d.Resources.FindIndex(r => r.Id == resourceId);
            int j = i + Math.Sign(direction);
            if (i < 0 || j < 0 || j >= d.Resources.Count) return;
            (d.Resources[i], d.Resources[j]) = (d.Resources[j], d.Resources[i]);
        });

    /// <summary>
    /// Replaces a resource with an edited copy (used by the menu, status line and string
    /// editors and the dialog properties); the copy must keep the resource's id.
    /// </summary>
    /// <remarks>
    /// With a <paramref name="stage"/> (the constants created in the property dialog that
    /// produced <paramref name="edited"/>), the staged constants the edit references are
    /// declared in the same undo step; when the edit is refused, neither is applied.
    /// </remarks>
    public bool ReplaceResource(DesignResource edited, string label, string groupKey = null, ConstantStage stage = null)
    {
        if (edited is { Key: var key } && Doc.Resources.Any(r => r.Id != edited.Id && r.Key == key))
            throw new DesignEditException($"A resource named \"{key}\" already exists.");
        return Session.Edit("EditResource", label, d =>
        {
            int index = d.Resources.FindIndex(r => r.Id == edited.Id);
            if (index < 0) throw new DesignEditException("The resource no longer exists.");
            d.Resources[index] = edited.Clone();
            stage?.ApplyReferenced(d);
        }, stage == null || stage.Staged.Count == 0 ? groupKey : null);
    }

    // ── Constants ─────────────────────────────────────────────────────────

    /// <summary>Replaces the constant list (the constants dialog edits a copy).</summary>
    public bool SetConstants(IEnumerable<DesignConstItem> constants)
    {
        var list = constants.Select(c => c.Clone()).ToList();
        var duplicate = list.GroupBy(c => c.Name, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate != null)
            throw new DesignEditException($"The constant \"{duplicate.Key}\" is defined twice.");
        var invalid = list.FirstOrDefault(c => !AstFormatter.IsIdentifier(c.Name));
        if (invalid != null)
            throw new DesignEditException($"\"{invalid.Name}\" is not a valid identifier.");
        return Session.Edit("Constants", "Edit Constants", d => d.Constants = list);
    }

    /// <summary>The constant named <paramref name="name"/>, or null.</summary>
    public DesignConstItem FindConstant(string name)
        => Doc.Constants.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.Ordinal));

    /// <summary>The category of a constant (see <see cref="ConstantReferences.Classify"/>).</summary>
    public Metadata.ConstantCategory CategoryOf(DesignConstItem constant) => ConstantReferences.Classify(Doc, constant);

    /// <summary>
    /// Declares a new constant after the existing ones, as one undo step. The name must be
    /// a new identifier that does not hide a built-in name; the value must suit the
    /// <paramref name="category"/> (see <see cref="ConstantRules"/>).
    /// </summary>
    public DesignConstItem AddConstant(string name, long value, Metadata.ConstantCategory category)
    {
        var problems = ConstantRules.CheckName(Doc, name, null);
        problems.AddRange(ConstantRules.CheckValue(Doc, value, category, null));
        if (problems.Count > 0) throw new DesignEditException(string.Join("\n", problems));

        var item = new DesignConstItem { Name = name, Value = (int)value };
        Session.Edit("AddConstant", "Add Constant", d => d.Constants.Add(item.Clone()));
        return FindConstant(name);
    }

    /// <summary>
    /// Where automatic numbering of new commands and help contexts starts (a designer
    /// preference of this run; never stored in the script).
    /// </summary>
    public ConstantNumbering Numbering { get; set; } = ConstantNumbering.Default;

    /// <summary>The value New Constant proposes for <paramref name="category"/> (see <see cref="ConstantRules.Allocate"/>).</summary>
    public int AllocateValue(ConstantCategory category, DesignDocument view = null)
        => ConstantRules.Allocate(view ?? Doc, category, Numbering);

    /// <summary>
    /// Renames a constant and/or changes its value, as one undo step. A rename rewrites
    /// every reference in the document (commands and help contexts of dialogs, controls,
    /// menu items and status items); nothing else in the source changes.
    /// Value rules apply only when the value changes.
    /// </summary>
    public int UpdateConstant(string oldName, string newName, long newValue)
    {
        var current = FindConstant(oldName) ?? throw new DesignEditException($"The constant '{oldName}' does not exist.");
        var problems = new List<string>();
        if (newName != oldName) problems.AddRange(ConstantRules.CheckName(Doc, newName, current));
        if (newValue != current.Value)
            problems.AddRange(ConstantRules.CheckValue(Doc, newValue, CategoryOf(current), current));
        if (problems.Count > 0) throw new DesignEditException(string.Join("\n", problems));

        int renamed = 0;
        string label = newName != oldName ? "Rename Constant" : "Edit Constant";
        Session.Edit("EditConstant", label, d =>
        {
            var c = d.Constants.First(x => x.Name == oldName);
            if (newName != oldName)
            {
                renamed = ConstantReferences.Rename(d, oldName, newName);
                c.Name = newName;
            }
            c.Value = (int)newValue;
        });
        return renamed;
    }

    /// <summary>Renames a constant and its references (one undo step); returns the number of references changed.</summary>
    public int RenameConstant(string oldName, string newName)
    {
        var current = FindConstant(oldName) ?? throw new DesignEditException($"The constant '{oldName}' does not exist.");
        return UpdateConstant(oldName, newName, current.Value);
    }

    /// <summary>
    /// Deletes a constant. A constant that is still referenced is not deleted unless a
    /// <paramref name="replacement"/> is given: then every reference is changed to it and
    /// the constant is removed, as one undo step. References are never rewritten to 0.
    /// </summary>
    public void DeleteConstant(string name, string replacement = null)
    {
        var current = FindConstant(name) ?? throw new DesignEditException($"The constant '{name}' does not exist.");
        var refs = ConstantReferences.Find(Doc, name);
        if (refs.Count > 0 && string.IsNullOrEmpty(replacement))
            throw new DesignEditException(
                $"'{name}' is used {refs.Count} time(s) and was not deleted:\n" +
                string.Join("\n", refs.Take(5).Select(r => "  " + r.Location)) +
                (refs.Count > 5 ? $"\n  ... and {refs.Count - 5} more" : string.Empty));
        if (refs.Count > 0)
        {
            if (replacement == name) throw new DesignEditException("A constant cannot replace itself.");
            foreach (var expected in refs.Select(r => r.Expected).Distinct())
            {
                string problem = ReplacementProblem(replacement, expected, name);
                if (problem != null) throw new DesignEditException(problem);
            }
        }
        Session.Edit("DeleteConstant", "Delete Constant", d =>
        {
            if (refs.Count > 0) ConstantReferences.Rename(d, name, replacement);
            d.Constants.RemoveAll(c => c.Name == name);
        });
    }

    /// <summary>Why <paramref name="replacement"/> cannot stand where a <paramref name="expected"/> is required, or null.</summary>
    private string ReplacementProblem(string replacement, Metadata.ConstantCategory expected, string excluded)
    {
        bool builtin = expected == Metadata.ConstantCategory.Command
            ? Metadata.IdentifierCatalog.IsBuiltinCommand(replacement)
            : Metadata.IdentifierCatalog.IsBuiltinHelpContext(replacement);
        if (builtin) return null;
        var target = Doc.Constants.FirstOrDefault(c => c.Name == replacement && c.Name != excluded);
        if (target == null)
            return $"'{replacement}' is not a {(expected == Metadata.ConstantCategory.Command ? "command" : "help context")} of this document.";
        var category = CategoryOf(target);
        if (category != expected && category != Metadata.ConstantCategory.Other)
            return $"'{replacement}' is a {Metadata.IdentifierCatalog.DisplayName(category).ToLowerInvariant()}, " +
                   $"not a {Metadata.IdentifierCatalog.DisplayName(expected).ToLowerInvariant()}.";
        return null;
    }

    // ── Controls ──────────────────────────────────────────────────────────

    public DesignDialogData Dialog(string dialogId) => Doc.FindResource(dialogId) as DesignDialogData;

    /// <summary>Adds a control at the end of the tab order; returns its id.</summary>
    public string AddControl(string dialogId, DesignControlData control)
    {
        Session.Edit("AddControl", "Add " + DisplayName(control.ControlType), d =>
        {
            var dialog = RequireDialog(d, dialogId);
            dialog.Controls.Add(control);
            dialog.RenumberTabOrder();
        });
        return control.Id;
    }

    /// <summary>Deletes controls; links that pointed at them are removed.</summary>
    public bool DeleteControls(string dialogId, IReadOnlyCollection<string> controlIds)
    {
        if (controlIds.Count == 0) return false;
        return Session.Edit("DeleteControls", controlIds.Count == 1 ? "Delete Control" : "Delete Controls", d =>
        {
            var dialog = RequireDialog(d, dialogId);
            var removed = dialog.Controls.Where(c => controlIds.Contains(c.Id)).ToList();
            foreach (var c in removed)
            {
                dialog.Controls.Remove(c);
                if (!string.IsNullOrEmpty(c.Name))
                    foreach (var other in dialog.Controls)
                        other.RenameLink(c.Name, null);
            }
            dialog.RenumberTabOrder();
        });
    }

    /// <summary>
    /// Moves controls by a delta, keeping each inside the dialog frame. Repeated moves of the
    /// same selection with the same <paramref name="groupKey"/> form one undo step.
    /// </summary>
    public bool MoveControls(string dialogId, IReadOnlyCollection<string> controlIds, int dx, int dy, string groupKey = null)
        => Session.Edit("MoveControls", "Move", d =>
        {
            var dialog = RequireDialog(d, dialogId);
            foreach (var c in dialog.Controls.Where(c => controlIds.Contains(c.Id)))
                c.Bounds = Geometry.Moved(c.Bounds, dx, dy, dialog.Width, dialog.Height);
        }, groupKey);

    /// <summary>Resizes a control by a delta of its lower-right corner, keeping it at least 1×1 and inside the dialog frame.</summary>
    public bool ResizeControl(string dialogId, string controlId, int dw, int dh, string groupKey = null)
        => Session.Edit("ResizeControl", "Resize", d =>
        {
            var dialog = RequireDialog(d, dialogId);
            var c = RequireControl(dialog, controlId);
            c.Bounds = Geometry.Resized(c.Bounds, dw, dh, dialog.Width, dialog.Height);
        }, groupKey);

    /// <summary>Sets a control's bounds (kept inside the dialog frame).</summary>
    public bool SetBounds(string dialogId, string controlId, DesignRect bounds, string groupKey = null)
        => Session.Edit("SetBounds", "Move", d =>
        {
            var dialog = RequireDialog(d, dialogId);
            RequireControl(dialog, controlId).Bounds = Geometry.Clamped(bounds, dialog.Width, dialog.Height);
        }, groupKey);

    /// <summary>
    /// Copies controls next to the originals (one cell down and right when there is room);
    /// copies get new names. Returns the ids of the copies.
    /// </summary>
    public List<string> DuplicateControls(string dialogId, IReadOnlyCollection<string> controlIds)
    {
        var ids = new List<string>();
        Session.Edit("DuplicateControls", "Duplicate", d =>
        {
            var dialog = RequireDialog(d, dialogId);
            foreach (var c in dialog.Controls.Where(c => controlIds.Contains(c.Id)).ToList())
            {
                var copy = c.Clone();
                copy.Id = DesignResource.NewId();
                copy.Origin = null;
                copy.Name = string.IsNullOrEmpty(c.Name) ? null : UniqueControlName(dialog, c.Name);
                copy.Bounds = Geometry.Moved(c.Bounds, 1, 1, dialog.Width, dialog.Height);
                dialog.Controls.Add(copy);
                ids.Add(copy.Id);
            }
            dialog.RenumberTabOrder();
        });
        return ids;
    }

    /// <summary>
    /// Replaces a control with an edited copy (property dialog). A changed name renames
    /// the links to it; the name must be empty or a unique identifier.
    /// </summary>
    /// <remarks>
    /// With a <paramref name="stage"/>, the constants created in the property dialog and
    /// referenced by the edited control are declared in the same undo step; a refused edit
    /// applies neither.
    /// </remarks>
    public bool UpdateControl(string dialogId, DesignControlData edited, ConstantStage stage = null)
    {
        var dialog = Dialog(dialogId) ?? throw new DesignEditException("The dialog no longer exists.");
        var current = RequireControl(dialog, edited.Id);
        if (!string.IsNullOrEmpty(edited.Name))
        {
            if (!AstFormatter.IsIdentifier(edited.Name))
                throw new DesignEditException($"\"{edited.Name}\" is not a valid control name (letters, digits and _).");
            if (dialog.Controls.Any(c => c.Id != edited.Id && c.Name == edited.Name))
                throw new DesignEditException($"Another control is already named \"{edited.Name}\".");
        }
        string oldName = current.Name;
        return Session.Edit("EditControl", "Edit " + DisplayName(edited.ControlType), d =>
        {
            var dlg = RequireDialog(d, dialogId);
            int index = dlg.Controls.FindIndex(c => c.Id == edited.Id);
            var copy = edited.Clone();
            copy.Bounds = Geometry.Clamped(copy.Bounds, dlg.Width, dlg.Height);
            dlg.Controls[index] = copy;
            if (!string.IsNullOrEmpty(oldName) && oldName != copy.Name)
                foreach (var other in dlg.Controls)
                    other.RenameLink(oldName, string.IsNullOrEmpty(copy.Name) ? null : copy.Name);
            dlg.RenumberTabOrder();
            stage?.ApplyReferenced(d);
        });
    }

    /// <summary>Sets the tab order (and z-order) to <paramref name="orderedIds"/>; ids not listed keep their relative order after them.</summary>
    public bool SetTabOrder(string dialogId, IReadOnlyList<string> orderedIds)
        => Session.Edit("TabOrder", "Change Order", d =>
        {
            var dialog = RequireDialog(d, dialogId);
            var byId = dialog.Controls.ToDictionary(c => c.Id);
            var ordered = orderedIds.Where(byId.ContainsKey).Distinct().Select(id => byId[id]).ToList();
            ordered.AddRange(dialog.Controls.Where(c => !orderedIds.Contains(c.Id)));
            dialog.Controls = ordered;
            dialog.RenumberTabOrder();
        });

    /// <summary>Changes the dialog's size (the design window was resized); controls are clamped into it.</summary>
    public bool ResizeDialog(string dialogId, int width, int height, string groupKey = null)
        => Session.Edit("ResizeDialog", "Resize Dialog", d =>
        {
            var dialog = RequireDialog(d, dialogId);
            width = Math.Max(Geometry.MinDialogWidth, width);
            height = Math.Max(Geometry.MinDialogHeight, height);
            var b = dialog.Bounds;
            dialog.Bounds = new DesignRect(b.Left, b.Top, b.Left + width, b.Top + height);
            foreach (var c in dialog.Controls)
                c.Bounds = Geometry.Clamped(c.Bounds, dialog.Width, dialog.Height);
        }, groupKey);

    /// <summary>A control name not used in <paramref name="dialog"/>, built from <paramref name="baseName"/>.</summary>
    public static string UniqueControlName(DesignDialogData dialog, string baseName)
    {
        string stem = baseName.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        if (stem.Length == 0) stem = "Control";
        for (int i = 1; ; i++)
        {
            string name = stem + i;
            if (dialog.FindControlByName(name) == null) return name;
        }
    }

    /// <summary>Gives the control a unique name when it has none (needed before something links to it).</summary>
    public static string EnsureName(DesignDialogData dialog, DesignControlData control)
    {
        if (string.IsNullOrEmpty(control.Name))
            control.Name = UniqueControlName(dialog, control.ControlType.ToString());
        return control.Name;
    }

    public static string DisplayName(DesignControlType type) => type switch
    {
        DesignControlType.Label           => "Label",
        DesignControlType.InputLine       => "Input Line",
        DesignControlType.InputLongint    => "Input Longint",
        DesignControlType.Memo            => "Memo",
        DesignControlType.StaticText      => "Static Text",
        DesignControlType.Button          => "Button",
        DesignControlType.ListBox         => "List Box",
        DesignControlType.CheckBoxes      => "Check Boxes",
        DesignControlType.MultiCheckBoxes => "Multi-state Check Boxes",
        DesignControlType.RadioButtons    => "Radio Buttons",
        DesignControlType.ScrollBar       => "Scroll Bar",
        _                                 => type.ToString(),
    };

    // ── Helpers ───────────────────────────────────────────────────────────

    private static DesignResource Require(DesignDocument d, string id)
        => d.FindResource(id) ?? throw new DesignEditException("The resource no longer exists.");

    private static DesignDialogData RequireDialog(DesignDocument d, string id)
        => d.FindResource(id) as DesignDialogData ?? throw new DesignEditException("The dialog no longer exists.");

    private static DesignControlData RequireControl(DesignDialogData dialog, string id)
        => dialog.FindControl(id) ?? throw new DesignEditException("The control no longer exists.");

    /// <summary>A copied resource is new source text: it must not claim the original's statements.</summary>
    private static void ForgetOrigins(DesignResource r)
    {
        r.Origin = null;
        switch (r)
        {
            case DesignDialogData d:
                foreach (var c in d.Controls) { c.Origin = null; c.Id = DesignResource.NewId(); }
                break;
            case DesignMenuData m:
                foreach (var e in m.Items) ForgetMenu(e);
                break;
            case DesignStatusBarData s:
                foreach (var range in s.Ranges)
                {
                    range.Origin = null;
                    foreach (var i in range.Items) i.Origin = null;
                }
                break;
            case DesignStringTableData t:
                foreach (var e in t.Entries) e.Origin = null;
                break;
        }
    }

    private static void ForgetMenu(DesignMenuEntry e)
    {
        e.Origin = null;
        foreach (var c in e.Children) ForgetMenu(c);
    }
}

/// <summary>An edit was refused (duplicate name, missing element …); the document is unchanged.</summary>
public sealed class DesignEditException : Exception
{
    public DesignEditException(string message) : base(message) { }
}

/// <summary>
/// Geometry rules of the design surface. Control bounds are relative to the dialog's
/// top-left corner, frame included, exactly as the program inserts them; controls are kept
/// inside the frame: columns 1 to width - 2, rows 1 to height - 2.
/// </summary>
public static class Geometry
{
    public const int MinDialogWidth  = 16;
    public const int MinDialogHeight = 6;

    /// <summary>Moves by a delta and keeps the rectangle inside the frame of a dialog of the given size.</summary>
    public static DesignRect Moved(DesignRect b, int dx, int dy, int dialogWidth, int dialogHeight)
    {
        int w = b.Width, h = b.Height;
        int left = Math.Max(1, Math.Min(Math.Max(1, dialogWidth - 1 - w), b.Left + dx));
        int top  = Math.Max(1, Math.Min(Math.Max(1, dialogHeight - 1 - h), b.Top + dy));
        return new DesignRect(left, top, left + w, top + h);
    }

    /// <summary>Moves the lower-right corner by a delta; at least 1×1 and inside the frame.</summary>
    public static DesignRect Resized(DesignRect b, int dw, int dh, int dialogWidth, int dialogHeight)
    {
        int right  = Math.Max(b.Left + 1, Math.Min(Math.Max(b.Left + 1, dialogWidth - 1), b.Right + dw));
        int bottom = Math.Max(b.Top + 1, Math.Min(Math.Max(b.Top + 1, dialogHeight - 1), b.Bottom + dh));
        return new DesignRect(b.Left, b.Top, right, bottom);
    }

    /// <summary>Keeps a rectangle at least 1×1 and, where it fits, inside the frame.</summary>
    public static DesignRect Clamped(DesignRect b, int dialogWidth, int dialogHeight)
    {
        int w = Math.Max(1, b.Width), h = Math.Max(1, b.Height);
        var r = new DesignRect(b.Left, b.Top, b.Left + w, b.Top + h);
        return Moved(r, 0, 0, dialogWidth, dialogHeight);
    }
}
