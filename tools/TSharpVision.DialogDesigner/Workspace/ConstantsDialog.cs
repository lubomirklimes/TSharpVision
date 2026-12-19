using System.Globalization;
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Editing;
using TSharpVision.DialogDesigner.Metadata;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.DialogDesigner.Properties;
using static TSharpVision.DialogDesigner.Properties.PropertyParsers;

namespace TSharpVision.DialogDesigner.Workspace;

/// <summary>
/// The Constants Manager: the script's named constants grouped as commands, help
/// contexts and other constants, with New, Edit, Rename, Delete and Uses. Every change
/// is applied to the document at once as one undoable step (a rename together with all
/// its references).
/// <para>
/// The same dialog is the identifier picker of the property dialogs: in pick mode it
/// lists the constants of one category, the other (uncategorized) constants and the
/// built-in identifiers of that category, and Select returns the chosen name.
/// </para>
/// <para>
/// A picker opened from a property dialog works on a <see cref="ConstantStage"/>: New
/// stages the constant instead of declaring it, so it reaches the document only when the
/// property dialog is confirmed (and only if the edit uses it). Edit, Rename and Delete
/// are not offered there; they change the document at once and belong to the manager.
/// </para>
/// </summary>
internal sealed class ConstantsDialog : TDialog
{
    public const ushort CmNew = 582, CmEdit = 583, CmDelete = 584, CmRename = 585, CmUses = 586, CmSelect = 587;

    private const int Width = 76;
    private const int Height = 22;
    private const int ListRight = 58;

    /// <summary>One row of the list.</summary>
    internal sealed record Row(string Name, int? Value, ConstantCategory Category, bool Builtin, string Description, int Uses)
    {
        public bool IsNone => Name.Length == 0;
    }

    private static readonly string[] FilterNames = { "~C~ommands", "~H~elp contexts", "~O~ther", "~A~ll" };

    private readonly TProgram _app;
    private readonly DocumentEditor _editor;
    private readonly ConstantCategory? _pickCategory;
    private readonly ConstantStage _stage;
    private readonly TListBox _list;
    private readonly TRadioButtons _filter;
    private readonly InfoLine _info;
    private uint _lastFilter;
    private int _lastFocus = -1;

    /// <summary>The rows currently listed, in list order.</summary>
    internal List<Row> Rows { get; } = new();

    /// <summary>In pick mode, the chosen identifier ("" for none) after Select.</summary>
    public string Selected { get; private set; }

    /// <summary>Last message shown by the manager (tests).</summary>
    internal string LastMessage { get; private set; }

    /// <summary>Opens the manager (no category) or the picker of <paramref name="pickCategory"/>.</summary>
    public ConstantsDialog(TProgram app, DocumentEditor editor, ConstantCategory? pickCategory = null, string current = null,
                           ConstantStage stage = null)
        : base(new TRect(0, 0, Width, Height), pickCategory switch
        {
            ConstantCategory.Command     => "Select Command",
            ConstantCategory.HelpContext => "Select Help Context",
            _                            => "Constants",
        })
    {
        _app = app;
        _editor = editor;
        _pickCategory = pickCategory;
        _stage = pickCategory == null ? null : stage;
        options |= Views.ofCentered;

        int listTop = 4;
        if (pickCategory == null)
        {
            TSItem items = null;
            for (int k = FilterNames.Length - 1; k >= 0; k--) items = new TSItem(FilterNames[k], items);
            _filter = new TRadioButtons(new TRect(9, 1, Width - 3, 2), items) { value = 3, sel = 3 };
            Insert(_filter);
            Insert(new TLabel(new TRect(2, 1, 8, 2), "~S~how", _filter));
        }
        else
        {
            Insert(new InfoLine(new TRect(3, 1, ListRight, 2),
                pickCategory == ConstantCategory.Command
                    ? "Script commands, other constants and built-in commands."
                    : "Script help contexts, other constants and hcNoContext."));
        }

        Insert(new InfoLine(new TRect(3, listTop - 1, ListRight, listTop), $"{"Name",-24}{"Value",7}  {"Kind",-12}{"Uses",5}"));
        var vsb = new TScrollBar(new TRect(ListRight, listTop, ListRight + 1, 18));
        Insert(vsb);
        _list = new TListBox(new TRect(3, listTop, ListRight, 18), 1, vsb);
        Insert(_list);
        Insert(new TLabel(new TRect(2, listTop - 2, 30, listTop - 1), "~I~dentifiers", _list));

        int bx = ListRight + 2, by = 3;
        void Button(string title, ushort cmd, byte flags = ButtonConstants.bfNormal)
        {
            Insert(new TButton(new TRect(bx, by, Width - 2, by + 2), title, cmd, flags));
            by += 2;
        }
        if (pickCategory != null) Button("~S~elect", CmSelect, ButtonConstants.bfDefault);
        Button("~N~ew...", CmNew);
        if (_stage == null)
        {
            Button("~E~dit...", CmEdit);
            Button("Rena~m~e...", CmRename);   // not Re~n~ame: Alt+N is New
            Button("~D~elete...", CmDelete);
        }
        Button("~U~ses...", CmUses);
        Button(pickCategory != null ? "Cancel" : "Close", Views.cmCancel, pickCategory == null ? ButtonConstants.bfDefault : ButtonConstants.bfNormal);

        _info = new InfoLine(new TRect(3, 18, Width - 3, Height - 1));   // three rows: long lines wrap
        Insert(_info);

        Fill(current);
        _list.Select();
    }

    // ── Rows ──────────────────────────────────────────────────────────────

    /// <summary>The document as this dialog shows it: with the staged constants in pick mode of a property dialog.</summary>
    private DesignDocument Doc => _stage?.View ?? _editor.Session.Document;

    /// <summary>The stage of the property dialog this picker belongs to, or null.</summary>
    internal ConstantStage Stage => _stage;

    /// <summary>The button that sends <paramref name="command"/>, or null when this dialog has none (tests).</summary>
    internal TButton FindButton(ushort command)
    {
        var v = First();
        if (v == null) return null;
        do
        {
            if (v is TButton b && b.Command == command) return b;
            v = v.Next;
        } while (v != null && v != First());
        return null;
    }

    /// <summary>The category filter of the manager (null in pick mode or when showing all).</summary>
    private ConstantCategory? FilterCategory
        => _pickCategory ?? (_filter?.value switch
        {
            0 => ConstantCategory.Command,
            1 => ConstantCategory.HelpContext,
            2 => ConstantCategory.Other,
            _ => (ConstantCategory?)null,
        });

    /// <summary>Shows only the constants of <paramref name="category"/> (null: all). Manager only.</summary>
    internal void ShowCategory(ConstantCategory? category)
    {
        if (_filter == null) return;
        _filter.value = category switch
        {
            ConstantCategory.Command     => 0u,
            ConstantCategory.HelpContext => 1u,
            ConstantCategory.Other       => 2u,
            _                            => 3u,
        };
        _filter.sel = (int)_filter.value;
        _filter.DrawView();
        Fill(FocusedRow?.Name);
    }

    private void Fill(string focusName)
    {
        // Refilling the list focuses an item, which broadcasts back to this dialog's
        // HandleEvent: record the filter first so that does not refill again.
        if (_filling) return;
        _filling = true;
        try
        {
            FillRows(focusName);
        }
        finally
        {
            _filling = false;
        }
    }

    private bool _filling;

    private void FillRows(string focusName)
    {
        _lastFilter = _filter?.value ?? 0;
        Rows.Clear();
        var filter = FilterCategory;
        if (_pickCategory != null)
            Rows.Add(new Row(string.Empty, null, _pickCategory.Value, false, "No " + (_pickCategory == ConstantCategory.Command ? "command" : "help context"), 0));

        foreach (var c in Doc.Constants)
        {
            var category = ConstantReferences.Classify(Doc, c);
            bool show = _pickCategory != null
                ? category == _pickCategory || category == ConstantCategory.Other
                : filter == null || category == filter;
            if (show)
                Rows.Add(new Row(c.Name, c.Value, category, false, string.Empty, ConstantReferences.Find(Doc, c.Name).Count));
        }

        var builtins = _pickCategory switch
        {
            ConstantCategory.Command     => IdentifierCatalog.BuiltinCommands,
            ConstantCategory.HelpContext => IdentifierCatalog.BuiltinHelpContexts,
            _                            => Array.Empty<BuiltinIdentifier>(),
        };
        foreach (var b in builtins)
            Rows.Add(new Row(b.Name, b.Value, b.Category, true, b.Description, ConstantReferences.Find(Doc, b.Name).Count));

        var items = new TStringCollection();
        foreach (var r in Rows) items.Insert(Format(r));
        _list.NewList(items);
        int focus = Rows.FindIndex(r => r.Name == (focusName ?? string.Empty));
        if (Rows.Count > 0) _list.FocusItem(Math.Max(0, focus));
        _list.DrawView();
        _lastFilter = _filter?.value ?? 0;
        _lastFocus = -1;
        UpdateInfo();
    }

    internal static string Format(Row r)
    {
        if (r.IsNone) return "(none)";
        string kind = r.Builtin ? "built-in" : IdentifierCatalog.DisplayName(r.Category).ToLowerInvariant();
        string value = r.Value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        string name = r.Name.Length > 23 ? r.Name[..22] + "\u2026" : r.Name;
        return $"{name,-24}{value,7}  {kind,-12}{r.Uses,5}";
    }

    internal Row FocusedRow => Rows.Count == 0 ? null : Rows[Math.Clamp(_list.focused, 0, Rows.Count - 1)];

    /// <summary>Focuses the row of <paramref name="name"/> (tests and keyboard users).</summary>
    internal void Focus(string name)
    {
        int i = Rows.FindIndex(r => r.Name == name);
        if (i >= 0) _list.FocusItem(i);
        UpdateInfo();
    }

    private void UpdateInfo()
    {
        var row = FocusedRow;
        string first;
        if (row == null) first = "No constants. New... declares one.";
        else if (row.IsNone) first = row.Description + ": the field is left empty.";
        else if (row.Builtin) first = $"{row.Name} = {row.Value}: {row.Description} (built in, cannot be changed).";
        else if (_stage != null && _stage.IsStaged(row.Name))
            first = $"{row.Name} = {row.Value}: new; added when the property dialog is confirmed and uses it.";
        else first = $"{row.Name} = {row.Value}: {ConstantReferences.Explain(Doc, row.Name)}" +
                     (row.Uses == 0 ? "." : $", used {row.Uses} time(s).");
        var problems = ConstantRules.CheckReferences(Doc);
        string second = problems.Count == 0 ? string.Empty
            : problems.Count == 1 ? "Problem: " + problems[0].Message
            : $"{problems.Count} problems, first: " + problems[0].Message;
        _info.Text = first + "\n" + second;
        _lastFocus = _list.focused;
    }

    // ── Events ────────────────────────────────────────────────────────────

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        // Inserting the views broadcasts to this dialog before the list and info line exist.
        if (_filling || _info == null) return;
        if (_filter != null && _filter.value != _lastFilter) Fill(FocusedRow?.Name);
        if (_list.focused != _lastFocus) UpdateInfo();

        bool chosen = ev.What == Events.evBroadcast && ev.message.command == Views.cmListItemSelected
                      && ReferenceEquals(ev.message.infoPtr, _list);
        if (!chosen && !(ev.What == Events.evCommand && ev.message.command is CmNew or CmEdit or CmDelete or CmRename or CmUses or CmSelect))
            return;
        ushort command = chosen ? (_pickCategory != null ? CmSelect : CmEdit) : ev.message.command;
        ClearEvent(ref ev);
        Execute(command);
    }

    /// <summary>Carries out a button's command.</summary>
    internal void Execute(ushort command)
    {
        var row = FocusedRow;
        switch (command)
        {
            case CmSelect when row != null:
                Selected = row.Name;
                EndModal(Views.cmOK);
                return;
            case CmNew:
                NewConstant();
                break;
            case CmEdit when _stage == null && Editable(row):
                EditConstant(row.Name, renameOnly: false);
                break;
            case CmRename when _stage == null && Editable(row):
                EditConstant(row.Name, renameOnly: true);
                break;
            case CmDelete when _stage == null && Editable(row):
                DeleteConstant(row.Name);
                break;
            case CmUses when row != null && !row.IsNone:
                ShowUses(row.Name);
                break;
        }
        _list.Select();
    }

    private bool Editable(Row row)
    {
        if (row == null || row.IsNone) return false;
        if (!row.Builtin) return true;
        Message($"{row.Name} is built in; it cannot be changed.", MsgBox.mfInformation | MsgBox.mfOKButton);
        return false;
    }

    private ushort Message(string text, ushort flags)
    {
        LastMessage = text;
        return _app is DialogDesignerApp designer
            ? designer.ShowMessage(text, flags)
            : MsgBox.MessageBox(owner, text, flags);
    }

    // ── Operations ────────────────────────────────────────────────────────

    private static readonly string[] CategoryOptions = { "~C~ommand", "~H~elp context", "~O~ther" };

    private static string Stem(ConstantCategory c) => c switch
    {
        ConstantCategory.Command     => "cmCommand",
        ConstantCategory.HelpContext => "hcTopic",
        _                            => "Constant",
    };

    /// <summary>
    /// The sheet of a new constant: name, category and value (empty = the next free value
    /// of the category). Checks with <see cref="ConstantRules"/>; returns the sheet and its result.
    /// </summary>
    internal static (PropertySheet Sheet, Func<(string Name, ConstantCategory Category, long Value)> Result)
        NewSheet(DesignDocument doc, ConstantCategory initial, ConstantNumbering numbering = null)
    {
        string name = ConstantRules.UniqueName(doc, Stem(initial));
        int category = (int)initial;
        string valueText = string.Empty;
        var sheet = new PropertySheet("New Constant");
        sheet.Text("~N~ame", () => name, Setter<string>(text =>
        {
            var (ok, n, error) = Identifier(text);
            if (!ok) return (false, null, error);
            var problems = ConstantRules.CheckName(doc, n, null);
            return problems.Count > 0 ? (false, null, problems[0]) : (true, n, null);
        }, v => name = v), 32);
        sheet.Choice("~K~ind", CategoryOptions, () => category, v => category = v);
        sheet.Text("~V~alue (empty: auto)", () => valueText, Setter(OptionalLong, v => valueText = v?.ToString(CultureInfo.InvariantCulture) ?? string.Empty), 12);
        return (sheet, () =>
        {
            var c = (ConstantCategory)category;
            long value = valueText.Length == 0 ? ConstantRules.Allocate(doc, c, numbering) : long.Parse(valueText, CultureInfo.InvariantCulture);
            return (name, c, value);
        });
    }

    private void NewConstant()
    {
        var (sheet, result) = NewSheet(Doc, FilterCategory ?? ConstantCategory.Command, _editor.Numbering);
        while (PropertyDialog.Run(_app, sheet))
        {
            try
            {
                var (name, category, value) = result();
                if (_stage != null)
                {
                    // Provisional: the property dialog's OK declares it, its Cancel drops it.
                    _stage.Add(name, value, category);
                    Fill(name);
                    return;
                }
                // A .trc file has no category: say so when the name will not keep the kind chosen.
                string note = ConstantReferences.CategoryNote(name, category);
                if (note != null && Message(note + "\n\nCreate it anyway?",
                        MsgBox.mfConfirmation | MsgBox.mfYesButton | MsgBox.mfNoButton) != Views.cmYes)
                    continue;
                _editor.AddConstant(name, value, category);
                if (FilterCategory is { } f && f != ConstantReferences.Classify(Doc, name).Category) ShowCategory(null);
                Fill(name);
                if (category != ConstantCategory.Other)
                    _info.Text = $"{name} = {value} created; the value is free in this script only.\n" +
                                 "Constants the application defines elsewhere are not known here.";
                return;
            }
            catch (DesignEditException ex)
            {
                // The value did not suit the kind (reserved, taken …): say why and edit again.
                Message(ex.Message, MsgBox.mfError | MsgBox.mfOKButton);
            }
        }
    }

    /// <summary>
    /// The sheet that edits a constant (or only renames it). It checks the new name and a
    /// changed value with <see cref="ConstantRules"/>; the result is (name, value).
    /// </summary>
    internal static (PropertySheet Sheet, Func<(string Name, long Value)> Result)
        EditSheet(DesignDocument doc, DesignConstItem item, ConstantCategory category, bool renameOnly)
    {
        string name = item.Name;
        long value = item.Value;
        var sheet = new PropertySheet((renameOnly ? "Rename " : "Edit ") + IdentifierCatalog.DisplayName(category));
        sheet.Text("~N~ame", () => name, Setter<string>(text =>
        {
            var (ok, n, error) = Identifier(text);
            if (!ok) return (false, null, error);
            if (n == item.Name) return (true, n, null);
            var problems = ConstantRules.CheckName(doc, n, item);
            return problems.Count > 0 ? (false, null, problems[0]) : (true, n, null);
        }, v => name = v), 32);
        if (!renameOnly)
            sheet.Text("~V~alue", () => value.ToString(CultureInfo.InvariantCulture), Setter<long>(text =>
            {
                var (ok, v, error) = OptionalLong(text);
                if (!ok || v == null) return (false, 0L, error ?? "is required");
                if (v == item.Value) return (true, v.Value, null);
                var problems = ConstantRules.CheckValue(doc, v.Value, category, item);
                return problems.Count > 0 ? (false, 0L, problems[0]) : (true, v.Value, null);
            }, v => value = v), 12);
        return (sheet, () => (name, value));
    }

    /// <summary>
    /// A plain name and value sheet on <paramref name="item"/> (checks the name against
    /// <paramref name="others"/>; the value may be decimal or 0x hex). Kept for scripts
    /// that edit a constant outside a document.
    /// </summary>
    public static PropertySheet SheetFor(DesignConstItem item, IReadOnlyList<DesignConstItem> others)
    {
        var sheet = new PropertySheet("Constant");
        sheet.Text("~N~ame", () => item.Name, Setter<string>(text =>
        {
            var (ok, name, error) = Identifier(text);
            if (ok && others.Any(o => !ReferenceEquals(o, item) && o.Name == name))
                return (false, null, $"'{name}' is already defined");
            return (ok, name, error);
        }, v => item.Name = v), 32);
        sheet.Text("~V~alue", () => item.Value.ToString(CultureInfo.InvariantCulture), Setter(Int, v => item.Value = v), 12);
        return sheet;
    }

    private void EditConstant(string name, bool renameOnly)
    {
        var item = _editor.FindConstant(name);
        if (item == null) return;
        var (sheet, result) = EditSheet(Doc, item, _editor.CategoryOf(item), renameOnly);
        if (!PropertyDialog.Run(_app, sheet)) return;
        var (newName, value) = result();
        int renamed;
        try
        {
            renamed = _editor.UpdateConstant(name, newName, value);
        }
        catch (DesignEditException ex)
        {
            Message(ex.Message, MsgBox.mfError | MsgBox.mfOKButton);
            return;
        }
        Fill(newName);
        if (newName != name)
            _info.Text = $"Renamed {name} to {newName}; {renamed} reference(s) updated.\n" + _info.Text.Split('\n').Last();
    }

    private void DeleteConstant(string name)
    {
        var refs = ConstantReferences.Find(Doc, name);
        if (refs.Count == 0)
        {
            if (Message($"Delete the constant {name}?", MsgBox.mfConfirmation | MsgBox.mfYesButton | MsgBox.mfNoButton) != Views.cmYes)
                return;
            _editor.DeleteConstant(name);
            Fill(null);
            return;
        }

        string list = string.Join("\n", refs.Take(4).Select(r => " " + r.Location));
        if (refs.Count > 4) list += $"\n ... and {refs.Count - 4} more";
        if (Message($"{name} is used {refs.Count} time(s) and cannot simply be deleted:\n{list}\n\n" +
                    "Replace those references with another identifier and delete it?",
                    MsgBox.mfWarning | MsgBox.mfYesButton | MsgBox.mfNoButton) != Views.cmYes)
            return;

        var expected = refs.Select(r => r.Expected).Distinct().ToList();
        if (expected.Count != 1)
        {
            Message($"{name} is used both as a command and as a help context; rename or change those references first.",
                    MsgBox.mfError | MsgBox.mfOKButton);
            return;
        }
        string replacement = Pick(_app, _editor, expected[0], null, exclude: name);
        if (string.IsNullOrEmpty(replacement)) return;
        try
        {
            _editor.DeleteConstant(name, replacement);
        }
        catch (DesignEditException ex)
        {
            Message(ex.Message, MsgBox.mfError | MsgBox.mfOKButton);
            return;
        }
        Fill(replacement);
    }

    private void ShowUses(string name)
    {
        var refs = ConstantReferences.Find(Doc, name);
        var lines = refs.Count == 0
            ? new List<string> { $"{name} is not used in this script." }
            : refs.Select(r => r.Location).ToList();
        var dlg = new UsesDialog($"Uses of {name}", lines);
        if (_app.ValidView(dlg) == null) return;
        _app.DeskTop.ExecView(dlg);
        dlg.ShutDown();
    }

    // ── Entry points ──────────────────────────────────────────────────────

    /// <summary>Opens the Constants Manager.</summary>
    public static void Manage(TProgram app, DocumentEditor editor, ConstantCategory? show = null)
    {
        var dlg = new ConstantsDialog(app, editor);
        if (show.HasValue) dlg.ShowCategory(show);
        if (app.ValidView(dlg) == null) return;
        app.DeskTop.ExecView(dlg);
        dlg.ShutDown();
    }

    /// <summary>
    /// Opens the picker for <paramref name="category"/> with <paramref name="current"/> focused.
    /// Returns the chosen identifier, "" for none, or null when cancelled.
    /// </summary>
    /// <remarks>With a <paramref name="stage"/> (picker of a property dialog), New stages the constant; see <see cref="ConstantStage"/>.</remarks>
    public static string Pick(TProgram app, DocumentEditor editor, ConstantCategory category, string current, string exclude = null,
                              ConstantStage stage = null)
    {
        var dlg = new ConstantsDialog(app, editor, category, current, stage);
        if (exclude != null)
        {
            int i = dlg.Rows.FindIndex(r => r.Name == exclude);
            if (i >= 0) { dlg.Rows.RemoveAt(i); dlg.RefreshList(current); }
        }
        if (app.ValidView(dlg) == null) return null;
        ushort code = app.DeskTop.ExecView(dlg);
        string selected = dlg.Selected;
        dlg.ShutDown();
        return code == Views.cmOK ? selected : null;
    }

    private void RefreshList(string focusName)
    {
        _filling = true;
        try
        {
            RefreshRows(focusName);
        }
        finally
        {
            _filling = false;
        }
        UpdateInfo();
    }

    private void RefreshRows(string focusName)
    {
        var items = new TStringCollection();
        foreach (var r in Rows) items.Insert(Format(r));
        _list.NewList(items);
        int focus = Rows.FindIndex(r => r.Name == (focusName ?? string.Empty));
        if (Rows.Count > 0) _list.FocusItem(Math.Max(0, focus));
        UpdateInfo();
    }
}

/// <summary>A modal list of text lines with an OK button (references of a constant).</summary>
internal sealed class UsesDialog : TDialog
{
    /// <summary>The lines shown (tests).</summary>
    internal IReadOnlyList<string> Lines { get; }

    public UsesDialog(string title, IReadOnlyList<string> lines)
        : base(new TRect(0, 0, 76, Math.Min(20, lines.Count + 7)), title)
    {
        Lines = lines;
        options |= Views.ofCentered;
        int bottom = size.y - 4;
        var vsb = new TScrollBar(new TRect(size.x - 3, 2, size.x - 2, bottom));
        Insert(vsb);
        var list = new TListBox(new TRect(2, 2, size.x - 3, bottom), 1, vsb);
        var items = new TStringCollection();
        foreach (var l in lines) items.Insert(l);
        list.NewList(items);
        Insert(list);
        Insert(new TButton(new TRect(size.x / 2 - 5, size.y - 3, size.x / 2 + 5, size.y - 1), "O~K~", Views.cmOK, ButtonConstants.bfDefault));
        list.Select();
    }
}
