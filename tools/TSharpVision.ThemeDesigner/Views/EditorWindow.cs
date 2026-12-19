using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.HelpSystem;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Views;

/// <summary>
/// The editor: Groups at the left, the Properties table with Find above it, the selected value's editor below the
/// table (headed by the property's key: value and actions at the left, what it means or a colour's contrast pairs at
/// the right), Validation and
/// the theme at the bottom. A modeless dialog (so every theme family styles it) that fills the desktop and lays itself
/// out from its size. The table and the editor are a fixed partition.
/// </summary>
internal sealed class EditorWindow : TDialog
{
    public const int MinWidth = 78;
    public const int MinHeight = 21;
    private const int ValueCapacity = 1024;
    private const int EditorRows = 7;      // also the rows from which a colour's pairs are a list
    private const int SmallEditorRows = 5; // in a window of fewer than TallFrom rows
    private const int TallFrom = 28;
    private const int PickWidth = 7;
    private const int ButtonsWidth = 31;
    private const string DropEntry = "Esc drops the entry";
    private const string WholeValueHint = "Edit > Whole value shows all";
    private const string NeedsOwnLogo = "Logo options need this theme's own logo: Edit > Logo imports one.";

    private readonly Func<EditorWindow, bool> _confirmLoss;
    private readonly Action<EditorWindow> _closed;
    private readonly Action _changed;
    private readonly List<ThemeProperty> _rows = [];
    private readonly bool _built;

    private readonly TLabel _findLabel, _groupLabel, _rowLabel, _valueLabel, _pairLabel, _problemLabel;
    private readonly TScrollBar _groupBar, _rowBar, _pairBar, _problemBar;
    private readonly TParamText[] _headers;
    private readonly List<RowSwatch> _swatches = []; // two for each row in sight
    private readonly Dictionary<int, string> _rowTexts = [];
    private readonly Heading _key;
    private readonly TParamText _hint, _about, _pairUse, _summary, _status;
    private readonly ClickText _effective, _path;
    private readonly Swatch _pick;
    private readonly TButton _resetButton, _editButton, _parentButton;

    private TableColumns _columns;
    private int _tableLeft, _editorTop, _editorRows, _headingRow, _valueRow, _split, _infoRow;
    private string _group = ThemeProperties.All;
    private string _filter = "";
    private ThemeProperty? _current;
    private string? _selected; // the row the user chose: not one that a search only passed on the way
    private bool _rebuilding;
    private StyledThemeContrast[] _pairs = [];
    private string? _pairsOf;
    private bool _loading;
    private bool _syncingGroup;
    private bool _shutDown;
    private (string Problem, string Key) _visited;

    public EditorWindow(TRect bounds, EditSession session, Func<EditorWindow, bool> confirmLoss, Action<EditorWindow> closed,
        Action changed)
        : base(bounds, "Theme Designer")
    {
        Session = session;
        _confirmLoss = confirmLoss;
        _closed = closed;
        _changed = changed;
        flags = (byte)(Tv.wfMove | Tv.wfGrow | Tv.wfClose | Tv.wfZoom);
        growMode = (byte)(Tv.gfGrowHiX | Tv.gfGrowHiY);

        var r = new TRect(1, 1, 2, 2); // every bound comes from Arrange
        _groupBar = new TScrollBar(new TRect(1, 1, 2, 5));
        Groups = new RowList(r, _groupBar, i => ThemeProperties.Groups[i], SetGroup, _ => Properties!.Focus());
        _groupLabel = new TLabel(r, "~G~roups", Groups);
        Find = new ReportingInput(r, 64, SetFilter, () => Properties!.Focus());
        _findLabel = new TLabel(r, "Fi~n~d", Find);
        _rowBar = new TScrollBar(new TRect(1, 1, 2, 5));
        Properties = new RowList(r, _rowBar, RowText, SetCurrent, ChooseRow) { Entered = KeepSelection, Scrolled = UpdateSwatches };
        _rowLabel = new TLabel(r, "P~r~operties", Properties);
        _headers = [.. TableColumns.Titles.Select(title => new TParamText(r, title, 0))];
        _key = new Heading(r);
        Value = new ReportingInput(r, ValueCapacity, ValueChanged, () => Properties!.Focus()) { Left = Session.EndEdit, Entered = KeepSelection };
        _valueLabel = new TLabel(r, "~V~alue", Value);
        _pick = new Swatch(r) { Clicked = RequestPicker };
        _pick.Hide();
        _hint = Text(r);
        _effective = new ClickText(r, () => PutEvent(Events.evCommand, Cmd.WholeValue, null));
        // No hotkey on Reset or Edit: a plain letter typed in a list would press it. F4 and Enter do it.
        _resetButton = new TButton(new TRect(1, 1, 10, 3), "Reset", Cmd.Reset, ButtonConstants.bfNormal);
        _editButton = new TButton(new TRect(1, 1, 11, 3), "Edit...", Cmd.EditValue, ButtonConstants.bfNormal);
        _parentButton = new TButton(new TRect(1, 1, 13, 3), "P~a~rent...", Cmd.ChangeParent, ButtonConstants.bfNormal);
        _about = Text(r);
        _pairBar = new TScrollBar(new TRect(1, 1, 2, 5));
        Pairs = new RowList(r, _pairBar, PairText, _ => ShowPairUse(), ChoosePair);
        _pairLabel = new TLabel(r, "Contras~t~ pairs", Pairs);
        _pairUse = Text(r);
        foreach (TView view in new TView[] { _pairLabel, Pairs, _pairBar, _pairUse }) view.Hide();
        _problemBar = new TScrollBar(new TRect(1, 1, 2, 5));
        ProblemList = new RowList(r, _problemBar, ProblemText, _ => { }, ChooseProblem);
        _problemLabel = new TLabel(r, "Validati~o~n", ProblemList);
        _summary = Text(r);
        _path = new ClickText(r, () => PutEvent(Events.evCommand, Cmd.ThemePath, null));
        _status = Text(r);

        // Insertion order is the Tab order. The swatches come later, so they are in front of the table.
        foreach (TView view in (TView[])
                 [
                     _findLabel, Find, _groupLabel, _groupBar, Groups, _rowLabel, .. _headers, _rowBar, Properties, _key,
                     _valueLabel, Value, _pick, _hint, _effective, _resetButton, _editButton, _parentButton,
                     _about, _pairLabel, _pairBar, Pairs, _pairUse,
                     _problemLabel, _problemBar, ProblemList, _summary, _path, _status,
                 ])
            Insert(view);

        _built = true;
        Arrange();
        Groups.Show(ThemeProperties.Groups.Count, 0);
        RebuildRows();
        RefreshAll();
        Properties.Select();
    }

    public EditSession Session { get; }

    public ReportingInput Find { get; }

    public ReportingInput Value { get; }

    public RowList Groups { get; }

    public RowList Properties { get; }

    public RowList ProblemList { get; }

    /// <summary>The table's columns at this width.</summary>
    public TableColumns Columns => _columns;

    /// <summary>The colour swatch of a row in sight, or null.</summary>
    /// <param name="key">The property.</param>
    /// <param name="ofParent">True for the Parent column's.</param>
    public RowSwatch? SwatchOf(string key, bool ofParent = false) =>
        _swatches.FirstOrDefault(s => s.OfParent == ofParent && s.Key == key && (s.state & Tv.sfVisible) != 0);

    /// <summary>The selected colour's contrast pairs, where there is room for them.</summary>
    public RowList Pairs { get; }

    public ThemeProperty? Current => _current;

    public IReadOnlyList<ThemeProperty> Rows => _rows;

    public string StatusText { get; private set; } = "";

    internal bool PairBarShown => (_pairBar.state & Tv.sfVisible) != 0;

    // A list hides its bar when its window is deactivated. The pairs' bar is shown with the list, selected or not, so
    // whoever deactivated the editor only to go away again puts it back.
    internal void RestorePairBar()
    {
        if ((Pairs.state & Tv.sfVisible) != 0) _pairBar.Show();
    }

    public override string? GetTitle(short maxSize)
    {
        if (Session == null) return title;
        string name = Session.Document.Name is { Length: > 0 } n ? n : Session.Document.Id;
        if (name.Length > 40) name = name[..39] + "…";
        return $"Theme Designer - {name}{(Session.IsDirty ? " *" : "")}";
    }

    /// <summary>Close and quit both validate the window: this is where unsaved work is offered Save / Discard / Cancel.</summary>
    public override bool Valid(ushort command)
    {
        if (!base.Valid(command)) return false;
        return command is not (Tv.cmClose or Tv.cmQuit) || _confirmLoss(this);
    }

    public override void ShutDown()
    {
        if (_shutDown) return;
        _shutDown = true;
        _closed(this);
        base.ShutDown();
    }

    public override void SizeLimits(ref TPoint min, ref TPoint max)
    {
        base.SizeLimits(ref min, ref max);
        min = new TPoint(MinWidth, MinHeight);
    }

    public override void SetState(ushort aState, bool enable)
    {
        base.SetState(aState, enable);
        if (_built && !_shutDown && enable && aState == Tv.sfActive) RestorePairBar();
    }

    public override void ChangeBounds(TRect bounds)
    {
        base.ChangeBounds(bounds);
        if (!_built || _shutDown) return;
        Lock();
        Arrange();
        ShowInfo();
        ShowStatus();
        RefreshDetails();
        Unlock();
        DrawView();
    }

    public override void HandleEvent(ref TEvent @event)
    {
        // Esc never closes or discards: it drops a half-typed value, then steps back from a field to the list.
        if (@event.What == Events.evCommand && @event.message.command == Tv.cmCancel && (state & Tv.sfModal) == 0)
        {
            if (_current != null && Session.CancelInvalid(_current))
            {
                LoadValue();
                RefreshAll();
                SetStatus("The invalid entry was dropped.");
            }
            else Properties.Focus();
            ClearEvent(ref @event);
            return;
        }
        base.HandleEvent(ref @event);
    }

    /// <summary>The selected property's topic.</summary>
    public ushort PropertyTopic => _current is { } row ? HelpTopics.ForProperty(row.Key) : HelpTopics.GroupsAndFind;

    /// <summary>The most specific topic of the part that has the focus.</summary>
    public override ushort GetHelpCtx()
    {
        if (!_built || _shutDown) return HelpTopics.Workspace;
        if (ReferenceEquals(current, Find)) return HelpTopics.GroupsAndFind;
        if (ReferenceEquals(current, Pairs)) return HelpTopics.Contrast;
        if (ReferenceEquals(current, _parentButton)) return HelpTopics.ChangeParent;
        if (ReferenceEquals(current, Groups))
        {
            return Groups.focused >= 0 && Groups.focused < ThemeProperties.Groups.Count
                ? HelpTopics.ForGroup(ThemeProperties.Groups[Groups.focused])
                : HelpTopics.GroupsAndFind;
        }
        if (!ReferenceEquals(current, ProblemList)) return PropertyTopic;
        IReadOnlyList<Problem> problems = Session.Problems;
        if (ProblemList.focused < 0 || ProblemList.focused >= problems.Count) return HelpTopics.Validation;
        Problem problem = problems[ProblemList.focused];
        // An error's rule is in its property's topic. A low pair is explained under Contrast.
        if (problem.IsError && problem.Key is { } key) return HelpTopics.ForProperty(key);
        return problem.Keys != null ? HelpTopics.Contrast : HelpTopics.Validation;
    }

    public void SetStatus(string message)
    {
        StatusText = message;
        ShowStatus();
    }

    private void ShowStatus() => _status.SetText(Fit(StatusText, _status.size.x));

    // The bottom line. The counts are never cut; the id gives way to them and the path to both.
    private void ShowInfo()
    {
        const string caption = "File: ";
        const int pathRoom = 14;
        int left = 2, right = Math.Max(MinWidth, size.x) - 2;
        IReadOnlyList<Problem> problems = Session.Problems;
        var document = Session.Document;
        string counts = $"Errors {problems.Count(p => p.IsError)}, warnings {problems.Count(p => p.IsWarning)}";
        int room = Math.Max(8, right - left - counts.Length - 5 - pathRoom);
        string summary = $"{Cells.Cut($"{document.Id} extends {document.BaseThemeId}", room)}   {counts}";
        int path = Math.Min(right - pathRoom, left + Cells.Width(summary) + 3);
        Place(_summary, left, _infoRow, path - 1, _infoRow + 1);
        Place(_path, path, _infoRow, right, _infoRow + 1);
        _summary.SetText(summary);
        string file = document.FilePath ?? "Not saved yet";
        int space = _path.size.x - caption.Length;
        // In little space the end says more than both ends.
        _path.SetText(caption + (file.Length < space ? file
            : space < 24 ? "…" + file[^Math.Max(1, space - 2)..]
            : Fit(file, space)));
    }

    public void FocusFind()
    {
        Find.Focus();
        Find.SelectAll(true);
    }

    /// <summary>Resets the focused colour or typed property to inherited.</summary>
    public void ResetSelected()
    {
        if (_current is not { } property || !(property.IsColour || property.IsTyped))
        {
            SetStatus("Select a color or property to reset.");
            return;
        }
        bool had = Session.Reset(property);
        LoadValue();
        RefreshAll();
        bool toDefault = property.IsLogoOption && Session.HasOwnLogo;
        SetStatus(
            had && toDefault ? $"{property.Label}: the default of this theme's own logo."
            : had ? $"{property.Label}: inherited from {Session.Document.BaseThemeId}."
            : toDefault ? $"{property.Label} is already the default."
            : $"{property.Label} is already inherited.");
    }

    /// <summary>Takes back or applies again one step and selects what it changed.</summary>
    public void StepHistory(bool redo)
    {
        IReadOnlyList<string> keys = redo ? Session.Redo() : Session.Undo();
        if (keys.Count > 0 && (_current == null || !keys.Contains(_current.Key))) ShowProperty(keys[0]);
        LoadValue();
        RefreshAll();
        string what = redo ? "Redo" : "Undo";
        if (keys.Count == 0)
        {
            SetStatus($"Nothing to {what.ToLowerInvariant()}.");
            return;
        }
        string label = ThemeProperties.Rows.FirstOrDefault(r => r.Key == keys[0])?.Label.Trim() ?? keys[0];
        string others = keys.Count > 1 ? $" and {keys.Count - 1} more" : "";
        SetStatus($"{what}: {label}{others}.{(Session.IsDirty ? "" : " As saved.")}");
    }

    /// <summary>Selects the logo's file and opens its dialog.</summary>
    public void EditLogo()
    {
        ShowProperty(ThemeProperties.LogoPathKey);
        ChooseSelected();
    }

    /// <summary>
    /// Opens the editor of the focused property's whole value: the picker of a colour, choice, font or logo, or the
    /// dialog of an id, name or description.
    /// </summary>
    public void ChooseSelected()
    {
        if (_current is { IsColour: true } colour)
        {
            EditColours(colour);
            return;
        }
        if (_current is { } text && IsTextRow(text))
        {
            if (Session.CanEdit(text)) EditText(text);
            else ShowWholeValue();
            return;
        }
        if (_current is not { Help: { } help } row || !Session.IsPicked(row) || owner is not { } host)
        {
            SetStatus("Choose value is for colors, decorations, text styles, fonts and the logo. Type other values.");
            return;
        }
        Session.EndEdit();
        if (row.IsLogoOption && !Session.HasOwnLogo)
        {
            SetStatus(NeedsOwnLogo);
            return;
        }
        StyledThemeProperty property = Session.Document.GetProperty(row.Key);
        bool changed;
        if (property.Kind == StyledThemePropertyKind.Choice)
        {
            var dialog = new ChoiceDialog(property, help);
            string? chosen;
            try { chosen = host.ExecView(dialog) == Tv.cmOK ? dialog.Result : null; }
            finally { dialog.ShutDown(); }
            changed = chosen != null;
            if (chosen != null && Session.Choose(row, chosen) is { } error)
            {
                SetStatus(error);
                return;
            }
        }
        else if (property.Kind == StyledThemePropertyKind.Asset)
        {
            StyledThemeDocument document = Session.Document;
            document.DiscardUnusedImports();
            var dialog = new LogoDialog(property, document.BaseThemeId, Session.SetLogo, document.ImportLogo);
            try
            {
                host.ExecView(dialog);
                changed = dialog.Applied;
            }
            finally
            {
                dialog.ShutDown();
                document.DiscardUnusedImports();
                Session.Changed();
            }
        }
        else
        {
            bool ownUiFont = Session.Document.GetProperty(ThemeProperties.UiFontKey).IsOverridden;
            StyledThemeDocument document = Session.Document;
            document.DiscardUnusedImports(); // left by a reset: they must not take an import's name
            var dialog = new FontDialog(property, help, ownUiFont, references => Session.SetFonts(row, references),
                document.ImportFont);
            try
            {
                host.ExecView(dialog);
                changed = dialog.Applied;
            }
            finally
            {
                dialog.ShutDown();
                document.DiscardUnusedImports(); // a cancelled import leaves nothing
                Session.Changed();
            }
        }
        LoadValue();
        RefreshAll();
        Properties.Focus();
        if (changed) SetStatus($"{row.Label}: {Session.Shown(row)}. Not saved yet.");
    }

    /// <summary>The Edit button: what Enter does on the row, and always the dialog for a text.</summary>
    public void EditSelected()
    {
        if (_current is not { } row) SetStatus("Select a property to edit.");
        else if (IsTextRow(row)) ChooseSelected();
        else ChooseRow(_rows.IndexOf(row));
    }

    private static bool IsTextRow(ThemeProperty row) =>
        row.Kind is PropertyKind.Id or PropertyKind.Name or PropertyKind.Description;

    private void EditText(ThemeProperty row)
    {
        if (owner is not { } host) return;
        Session.EndEdit();
        string before = Session.Text(row);
        var dialog = ValueDialog.Edit(row.Label, before, text => Session.SetText(row, text), RoomFor(host),
            row.Kind == PropertyKind.Description);
        dialog.helpCtx = HelpTopics.ForProperty(row.Key);
        dialog.CentreOver(this);
        bool accepted;
        try { accepted = host.ExecView(dialog) == Tv.cmOK; }
        finally { dialog.ShutDown(); }
        LoadValue();
        RefreshAll();
        Properties.Focus();
        SetStatus(!accepted ? $"{row.Label}: canceled, nothing changed."
            : Session.Text(row) == before ? $"{row.Label}: unchanged."
            : $"{row.Label} changed. Not saved yet.");
    }

    /// <summary>The focused property's value and parent's with nothing cut off, to read and copy.</summary>
    public void ShowWholeValue()
    {
        if (_current is not { } row) return;
        ShowWhole($"{row.Label.Trim()} ({row.Key})", Session.WholeValue(row), Session.WholeParent(row), HelpTopics.WholeValues);
    }

    /// <summary>The theme file's whole path, to read and copy.</summary>
    public void ShowThemePath() =>
        ShowWhole("Theme file", Session.Document.FilePath ?? "Not saved yet", null, HelpTopics.ThemeFiles);

    private void ShowWhole(string caption, string value, string? parent, ushort topic)
    {
        if (owner is not { } host) return;
        var dialog = ValueDialog.Show(caption, value, parent, RoomFor(host));
        dialog.helpCtx = topic;
        dialog.CentreOver(this);
        try { host.ExecView(dialog); }
        finally { dialog.ShutDown(); }
    }

    // Beside a preview the dialog is no wider than the editor, which leaves the sample in sight.
    private TPoint RoomFor(TGroup host) => new(Math.Min(host.size.x, size.x), host.size.y);

    /// <summary>
    /// The colour picker, one after another and never one over another: each OK is one step, and Cancel takes back
    /// nothing that an earlier OK set.
    /// </summary>
    private void EditColours(ThemeProperty first)
    {
        if (owner is not { } host) return;
        Session.EndEdit();
        for (ThemeProperty? row = first; row != null;)
        {
            ThemeProperty? previous = NeighbourColour(row, -1), next = NeighbourColour(row, +1);
            var dialog = new ColourDialog(Session, row, previous != null, next != null, host.size.y);
            dialog.CentreOver(this);
            ColourCandidate? chosen;
            try { chosen = host.ExecView(dialog) == Tv.cmOK ? dialog.Candidate : null; }
            finally { dialog.ShutDown(); }

            bool changed = chosen != null && Session.Commit(row, chosen);
            LoadValue();
            RefreshAll();
            Properties.Focus();
            if (chosen == null)
            {
                SetStatus($"{row.Label.Trim()}: canceled, nothing changed.");
                return;
            }
            string state = Session.Document.IsOverridden(row.Key) ? "" : $", inherited from {Session.Document.BaseThemeId}";
            SetStatus(changed
                ? $"{row.Label.Trim()}: {Session.Document.GetColor(row.Key)}{state}. Not saved yet."
                : $"{row.Label.Trim()}: unchanged.");
            row = dialog.Step switch
            {
                PickerStep.Previous => previous,
                PickerStep.Next => next,
                PickerStep.Pair => ThemeProperties.Rows.FirstOrDefault(r => r.Key == dialog.GoTo),
                _ => null,
            };
            if (row != null) ShowProperty(row.Key);
        }
    }

    // The colour above or below, in the list as it is shown.
    private ThemeProperty? NeighbourColour(ThemeProperty from, int step)
    {
        for (int i = _rows.IndexOf(from); i >= 0 && i + step >= 0 && i + step < _rows.Count;)
        {
            i += step;
            if (_rows[i].IsColour) return _rows[i];
        }
        return null;
    }

    /// <summary>The 16 cell colours together. The table closes before the picker opens.</summary>
    public void ShowPalette()
    {
        if (owner is not { } host) return;
        Session.EndEdit();
        int start = _current == null ? -1 : ThemeProperties.CellIndex(_current.Key);
        var dialog = new PaletteDialog(Session, Math.Max(0, start), host.size.y);
        dialog.CentreOver(this);
        bool chosen;
        try { chosen = host.ExecView(dialog) == Tv.cmOK; }
        finally { dialog.ShutDown(); }
        if (!chosen || dialog.Chosen is not { } row) return;
        ShowProperty(row.Key);
        if (dialog.Edit) EditColours(row);
    }

    /// <summary>Shows the whole explanation of the focused property, at any window size.</summary>
    public void ExplainSelected()
    {
        if (owner == null || _current is not { } row) return;
        string body = row.Help is { } help ? help.Explain()
            : row.IsColour && Session.DescribeContrast(row.Key) is { Length: > 0 } pairs ? $"{Format(row)}\n\n{pairs}"
            : Format(row);
        MsgBox.MessageBox(owner, $"{row.Label.Trim()} ({row.Key})\n\n{body}", (ushort)(MsgBox.mfInformation | MsgBox.mfOKButton));
    }

    private static string Format(ThemeProperty row) =>
        row.IsCell ? $"{row.Hint}. It changes every Keep cell pair with this index (F7 shows them)." : row.Hint;

    /// <summary>The document changed under the editor (saved, reverted, parent changed): show it.</summary>
    public void DocumentChanged()
    {
        Session.Changed();
        LoadValue();
        RefreshAll();
    }

    /// <summary>Shows and focuses the property <paramref name="key"/>, clearing the filter that hides it.</summary>
    public void ShowProperty(string key)
    {
        if (!_rows.Any(r => r.Key == key))
        {
            _filter = "";
            Find.SetData("");
            _group = ThemeProperties.All;
            Groups.FocusItem(0);
            RebuildRows();
        }
        int index = _rows.FindIndex(r => r.Key == key);
        if (index < 0) return;
        Properties.FocusItem(index);
        Properties.Focus();
    }

    private static TParamText Text(TRect bounds) => new(bounds, "", 0);

    private void SetGroup(int index)
    {
        if (_syncingGroup || index < 0 || index >= ThemeProperties.Groups.Count) return;
        string group = ThemeProperties.Groups[index];
        if (group == _group && _filter.Length == 0) return;
        _group = group;
        if (_filter.Length > 0)
        {
            _filter = "";
            Find.SetData("");
        }
        if (_built) RebuildRows();
    }

    private void SetFilter(string text)
    {
        _filter = text.Trim();
        // Find searches every group, so that is the group shown; choosing a group ends the search.
        _group = ThemeProperties.All;
        _syncingGroup = true;
        Groups.FocusItem(0);
        Groups.DrawView();
        _syncingGroup = false;
        RebuildRows();
    }

    private void RebuildRows()
    {
        string? key = _selected;
        _rows.Clear();
        _rows.AddRange(ThemeProperties.Rows.Where(InView));
        _current = null;
        _rebuilding = true;
        _rowTexts.Clear();
        Properties.Show(_rows.Count, Math.Max(0, _rows.FindIndex(r => r.Key == key)));
        _rebuilding = false;
        UpdateSwatches();
    }

    private void KeepSelection()
    {
        if (_current is { } row) _selected = row.Key;
    }

    // A filter searches every group. The two state groups are evaluated when chosen, so a row being edited stays put.
    private bool InView(ThemeProperty row)
    {
        if (_filter.Length > 0) return row.Matches(_filter);
        return _group switch
        {
            ThemeProperties.All => true,
            ThemeProperties.Overridden => Session.IsOwn(row),
            ThemeProperties.Edited => Session.IsEdited(row),
            _ => row.IsIn(_group),
        };
    }

    private void SetCurrent(int index)
    {
        if (!_built) return;
        ThemeProperty? next = index >= 0 && index < _rows.Count ? _rows[index] : null;
        if (next != null && !_rebuilding) _selected = next.Key;
        if (Equals(next, _current)) return;
        _current = next;
        LoadValue();
        RefreshDetails();
    }

    private void LoadValue()
    {
        _loading = true;
        Session.EndEdit(); // another row, or the same after a command
        bool picked = _current != null && Session.IsPicked(_current);
        Value.Pick = picked ? RequestPicker : null;
        bool editable = picked || (_current != null && Session.CanEdit(_current));
        if (!editable && (Value.state & Tv.sfSelected) != 0) Properties.Select();
        if (((Value.state & Tv.sfDisabled) == 0) != editable)
        {
            Value.SetState(Tv.sfDisabled, !editable);
            Value.DrawView();
        }
        ArrangeDetails(); // the field's width first: it scrolls to the cursor
        Value.SetData(_current == null ? "" : Session.Text(_current));
        _loading = false;
    }

    private void RequestPicker() => PutEvent(Events.evCommand, Cmd.Choose, null);

    private void ValueChanged(string text)
    {
        if (_loading || _current == null) return;
        Session.Edit(_current, text);
        RefreshAll();
    }

    private void ChooseRow(int index)
    {
        ThemeProperty row = _rows[index];
        if (row.Kind == PropertyKind.Parent)
        {
            PutEvent(Events.evCommand, Cmd.ChangeParent, null);
            return;
        }
        if (row.IsColour || Session.IsPicked(row))
        {
            RequestPicker();
            return;
        }
        if (!Session.CanEdit(row))
        {
            if (IsTextRow(row) && IsShortened(row)) PutEvent(Events.evCommand, Cmd.WholeValue, null);
            SetStatus(row.IsLogoOption ? NeedsOwnLogo : "The id of a saved theme is fixed. Use Save As for a new id.");
            return;
        }
        if (IsTextRow(row) && Cells.Width(Session.Text(row)) > Value.size.x - 2)
        {
            RequestPicker(); // longer than the field: in a dialog
            return;
        }
        if (row.IsTyped)
        {
            SetStatus($"{row.Label}: Enter keeps the number. F1 explains it.");
        }
        Value.Focus();
        Value.SelectAll(true);
    }

    private void ChooseProblem(int index)
    {
        IReadOnlyList<Problem> problems = Session.Problems;
        if (index >= problems.Count) return;
        Problem problem = problems[index];
        string[] keys = [.. (problem.Keys ?? (problem.Key is { } only ? [only] : []))
            .Where(key => ThemeProperties.Rows.Any(r => r.Key == key))];
        if (keys.Length > 0)
        {
            // The first Enter goes to the property at fault; again on the same finding, to the others involved.
            int at = 0;
            if (_visited.Problem == problem.Text && _current?.Key == _visited.Key)
                at = (Array.IndexOf(keys, _visited.Key) + 1) % keys.Length;
            _visited = (problem.Text, keys[at]);
            ShowProperty(keys[at]);
            SetStatus(keys.Length == 1 ? problem.Text : $"{at + 1}/{keys.Length} {problem.Text}");
        }
        else
            MsgBox.MessageBox(owner, problem.Text,
                (ushort)(MsgBox.mfOKButton
                    | (problem.IsError ? MsgBox.mfError : problem.IsNote ? MsgBox.mfInformation : MsgBox.mfWarning)));
    }

    private string ProblemText(int index)
    {
        if (Session.Problems.Count == 0) return "No problems.";
        Problem problem = Session.Problems[index];
        return $"{(problem.IsError ? "Error  " : problem.IsNote ? "Note   " : "Warning")} {problem.Text}";
    }

    private string RowText(int index)
    {
        if (_rowTexts.TryGetValue(index, out string? known)) return known;
        return _rowTexts[index] = FormatRow(_rows[index]);
    }

    private string FormatRow(ThemeProperty row)
    {
        char mark = Session.HasError(row) ? '!' : Session.IsEdited(row) ? '*' : ' ';
        char own = Session.IsOwn(row) ? '•' : ' ';
        return Cells.Column($"{mark}{own}", _columns.Status.Width)
            + Cells.Column(row.Label, _columns.Name.Width)
            + Cells.Column(ValueCell(row), _columns.Value.Width)
            + Cells.Column(ParentCell(row), _columns.Parent.Width)
            + SourceCell(row);
    }

    private string ValueCell(ThemeProperty row)
    {
        string text = row.IsTyped || Session.Text(row).Length > 0 ? OneLine(Session.Shown(row)) : "—";
        // Of a font list the first name gives way, not how many follow it.
        int more = row.Help?.Group == PropertyHelp.TypographyGroup ? text.LastIndexOf(" +", StringComparison.Ordinal) : -1;
        int room = _columns.Value.Width - 1;
        if (more > 0 && Cells.Width(text) > room) return Cells.Cut(text[..more], room - (text.Length - more)) + text[more..];
        return row.IsColour && Session.Document.GetColor(row.Key) != null ? Boxed(text) : text;
    }

    private string ParentCell(ThemeProperty row)
    {
        string text = OneLine(Session.ShownParent(row));
        return row.IsColour && Session.Document.GetInheritedColor(row.Key) != null ? Boxed(text) : text;
    }

    // The swatch's place, in brackets so that a colour like the list's own can still be seen.
    private string Boxed(string text) => $"[{new string(' ', _columns.SwatchWidth)}]{text}";

    private int BoxWidth(ThemeProperty row) => row.IsColour ? _columns.SwatchWidth + 2 : 0;

    private static string OneLine(string text) => text.ReplaceLineEndings(" ").Replace('\t', ' ');

    private string SourceCell(ThemeProperty row)
    {
        string source = Session.Source(row);
        int width = _columns.Source.Width;
        if (source.Length > width)
        {
            source = source switch
            {
                "Own = parent" => "Own=parent",
                "Logo default" => "Logo def.",
                "Reset by UI font" => "UI reset",
                _ => source,
            };
        }
        return Cells.Cut(source, width);
    }

    private bool IsShortened(ThemeProperty row) =>
        Cells.Width(OneLine(Session.Shown(row))) + BoxWidth(row) >= _columns.Value.Width
        || Cells.Width(ParentCell(row)) >= _columns.Parent.Width
        || Session.WholeValue(row) != Session.Shown(row);

    private void UpdateSwatches()
    {
        if (!_built || _shutDown) return;
        int lines = Math.Max(0, Properties.size.y);
        while (_swatches.Count < 2 * lines)
        {
            int line = _swatches.Count / 2;
            foreach (bool ofParent in new[] { false, true })
            {
                var swatch = new RowSwatch(Properties, line, ofParent, SwatchClicked);
                _swatches.Add(swatch);
                Insert(swatch); // in front of the table
            }
        }
        int width = _columns.SwatchWidth;
        foreach (RowSwatch swatch in _swatches)
        {
            int item = Properties.topItem + swatch.Line;
            TableColumn column = swatch.OfParent ? _columns.Parent : _columns.Value;
            ThemeProperty? row = swatch.Line < lines && item < Properties.range && item < _rows.Count ? _rows[item] : null;
            string? colour = row is not { IsColour: true } ? null
                : swatch.OfParent ? Session.Document.GetInheritedColor(row.Key)
                : Session.Document.GetColor(row.Key);
            if (colour == null || column.Width <= width + 2)
            {
                SetShown(swatch, false);
                continue;
            }
            int x = Properties.origin.x + 1 + column.Start + 1, y = Properties.origin.y + swatch.Line;
            Place(swatch, x, y, x + width, y + 1);
            swatch.Set(row!.Key, colour, Session.Backdrop(row.Key));
            SetShown(swatch, true);
        }
    }

    private void SwatchClicked(RowSwatch swatch)
    {
        int item = Properties.topItem + swatch.Line;
        if (item >= _rows.Count || !Properties.Focus()) return;
        Properties.FocusItem(item);
        if (!swatch.OfParent) ChooseRow(item); // the parent's colour is not edited here
    }

    private static void SetShown(TView view, bool shown)
    {
        if (shown == ((view.state & Tv.sfVisible) != 0)) return;
        if (shown) view.Show();
        else view.Hide();
    }

    private void RefreshAll()
    {
        IReadOnlyList<Problem> problems = Session.Problems;
        ShowInfo();
        ProblemList.Refresh(Math.Max(1, problems.Count), ProblemList.focused);
        _rowTexts.Clear();
        Properties.DrawView();
        UpdateSwatches();
        RefreshDetails();
        frame?.DrawView();
        _changed();
    }

    private void RefreshDetails()
    {
        ArrangeDetails();
        ShowPairs();
        ShowAbout();
        if (_current is not { } row)
        {
            _key.Show("No matching property", plate: false);
            _hint.SetText("");
            _effective.SetText("");
            _pick.Colour = null;
            return;
        }
        _key.Show(row.Key);
        bool invalid = Session.IsInvalid(row.Key);
        if (row.IsTyped)
        {
            RefreshTyped(row);
            return;
        }
        _hint.SetText(Cells.Cut(
            invalid ? $"Invalid: {(!row.IsColour || _hint.size.x > 34 ? row.Hint : "not a color")}"
            : row.Kind == PropertyKind.Id && !Session.CanEdit(row) ? "Fixed: use Save As"
            : row.Hint, _hint.size.x));
        if (!row.IsColour)
        {
            _effective.SetText(Cells.Cut(invalid ? DropEntry : IsShortened(row) ? WholeValueHint : "", _effective.size.x));
            _pick.Colour = null;
            return;
        }
        string? effective = Session.Document.GetColor(row.Key);
        _effective.SetText(invalid ? DropEntry : $"Effective {effective ?? "-"}");
        _pick.Colour = Colours.Shown(effective, Session.Backdrop(row.Key));
    }

    private void RefreshTyped(ThemeProperty row)
    {
        StyledThemeProperty property = Session.Document.GetProperty(row.Key);
        PropertyHelp? help = row.Help;
        string hint = property.Kind switch
        {
            StyledThemePropertyKind.Number => string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{property.Minimum} to {property.Maximum} {help?.Unit}").TrimEnd(),
            StyledThemePropertyKind.Choice => $"Enter or click: {property.Choices.Count} values",
            StyledThemePropertyKind.Asset => "Enter or click to import",
            _ => "Enter or click to edit",
        };
        if (row.IsLogoOption && !Session.HasOwnLogo) hint = "Set Logo file first";
        if (Session.IsInvalid(row.Key)) hint = $"Invalid: {hint}";
        else if (property.Error != null) hint = "Invalid: see Validation";
        _hint.SetText(Fit(hint, _hint.size.x));

        _effective.SetText(Session.IsInvalid(row.Key) ? DropEntry
            : "Effective " + ShortValue(EditSession.Show(row, property.Value), _effective.size.x - 10));
        _pick.Colour = null;
    }

    // Only the value is shortened, never its caption; an installed font's file name says more than "system:".
    private static string ShortValue(string value, int width)
    {
        const string system = "system:";
        if (value.Length >= width && value.StartsWith(system, StringComparison.Ordinal)) value = value[system.Length..];
        return Fit(value, width);
    }

    // The whole explanation where it fits, else the short one; F1 always has the whole topic.
    private void ShowAbout()
    {
        string text = "";
        if (_current is { IsColour: true } colour) text = ColourSummary(colour);
        else if (_current?.Help is { } help)
        {
            int width = _about.size.x, height = _about.size.y;
            if (RowsNeeded(help.Detail, width) <= height) text = help.Detail;
            else
            {
                text = help.Summary;
                string more = text + "\nF1: more";
                if (RowsNeeded(more, width) <= height) text = more;
            }
            // A text row says this in the editor, where a typed one has its value in effect.
            string whole = $"{text}\n{WholeValueHint}";
            if (IsShortened(_current) && RowsNeeded(whole, width) <= height) text = whole;
        }
        else if (_current is { } identity) text = AboutIdentity(identity.Kind);
        _about.SetText(text);
    }

    private static string AboutIdentity(PropertyKind kind) => kind switch
    {
        PropertyKind.Id => "The name of the theme's folder, which applications and child themes use.",
        PropertyKind.Name => "The name that theme lists show.",
        PropertyKind.Description => "A sentence about the theme. Edit... shows all of it.",
        PropertyKind.Parent => "The theme that gives every value this one does not set.",
        _ => "",
    };

    private bool HasPairList => _current is { IsColour: true } && _editorRows >= EditorRows;

    // Beside the heading, over the pairs: what the colour is, in one row or wrapped into two. Where the pairs have no
    // room as a list: the worst one, and where the others are.
    private string ColourSummary(ThemeProperty row)
    {
        int width = _about.size.x;
        if (HasPairList)
        {
            string about = row.IsCell ? "A cell color, shared by every cell of its index. F7: table"
                : $"{row.Group}. Enter: picker, all pairs";
            if (Cells.Width(about) <= width || RowsNeeded(about, width) <= _about.size.y) return about;
            return Cells.Cut(row.IsCell ? "F7: table, Keep cell use" : "Enter: picker, all pairs", width);
        }
        string second = row.IsCell ? "F7: table, Keep cell use" : "Enter: picker, all pairs";
        if (_pairs.Length == 0) return Cells.Cut(second, width);
        StyledThemeContrast worst = _pairs[0];
        string first = $"{ContrastReport.Verdict(worst)} {ContrastReport.Number(worst.Ratio)} {ContrastReport.Other(worst, row.Key)}";
        return $"{Cells.Cut(first, width)}\n{Cells.Cut(second, width)}";
    }

    private void ShowPairs()
    {
        ThemeProperty? row = _current is { IsColour: true } colour ? colour : null;
        _pairs = row != null && Session.Document.GetContrast() is { } all ? ContrastReport.Of(all, row.Key) : [];
        bool room = HasPairList;
        if (room)
        {
            int left = _split + 1, right = Math.Max(MinWidth, size.x) - 2;
            int top = _editorTop + 2, bottom = _editorTop + _editorRows;
            Place(_pairLabel, _split, top, right, top + 1);
            Place(Pairs, left, top + 1, right - 1, bottom - 1);
            Place(_pairBar, right - 1, top + 1, right, bottom - 1);
            Place(_pairUse, left, bottom - 1, right, bottom);
            Pairs.SetNumCols(1);
            bool same = row!.Key == _pairsOf;
            _pairsOf = row.Key;
            int count = Math.Max(1, _pairs.Length);
            if (same) Pairs.Refresh(count, Pairs.focused);
            else Pairs.Show(count, 0);
        }
        if (room == ((Pairs.state & Tv.sfVisible) != 0)) return;
        if (!room && (Pairs.state & Tv.sfSelected) != 0) Properties.Select();
        // A selectable view that appears or goes away makes its group select its first one, which would take the focus
        // from the list that is being walked.
        ushort options = Pairs.options;
        Pairs.options = (ushort)(options & ~Tv.ofSelectable);
        foreach (TView view in new TView[] { _pairLabel, Pairs, _pairBar, _pairUse }) SetShown(view, room);
        Pairs.options = options;
    }

    private string PairText(int index)
    {
        if (_current is not { IsColour: true } row) return "";
        if (index >= _pairs.Length) return "No checked pair.";
        StyledThemeContrast pair = _pairs[index];
        string other = ContrastReport.Other(pair, row.Key);
        string ratio = ContrastReport.Number(pair.Ratio);
        return Pairs.size.x >= 36
            ? $"{ContrastReport.Verdict(pair),-4} {ratio + "/" + ContrastReport.Number(pair.Minimum),-9} {other}"
            : $"{ContrastReport.Verdict(pair)} {ratio} {other}";
    }

    private void ShowPairUse()
    {
        int index = Pairs.focused;
        _pairUse.SetText(index >= 0 && index < _pairs.Length
            ? Cells.Cut($"needs {ContrastReport.Number(_pairs[index].Minimum)}: {ContrastReport.Meaning(_pairs[index])}", _pairUse.size.x)
            : "");
    }

    private void ChoosePair(int index)
    {
        if (_current is not { } row || index >= _pairs.Length) return;
        StyledThemeContrast pair = _pairs[index];
        ShowProperty(pair.ForegroundKey == row.Key ? pair.BackgroundKey : pair.ForegroundKey);
        SetStatus($"{ContrastReport.Relation(pair)}: {ContrastReport.Number(pair.Ratio)}:1, needs "
            + $"{ContrastReport.Number(pair.Minimum)} ({ContrastReport.Meaning(pair)}). Enter edits.");
    }

    // Word wrapping as TStaticText lays it out, or a row more; never a row fewer.
    private static int RowsNeeded(string text, int width)
    {
        if (width < 2) return int.MaxValue;
        int rows = 0;
        foreach (string line in text.Split('\n'))
        {
            int used = 0;
            rows++;
            foreach (string word in line.Split(' '))
            {
                if (used > 0 && used + 1 + word.Length >= width)
                {
                    rows++;
                    used = 0;
                }
                used += (used > 0 ? 1 : 0) + word.Length;
            }
        }
        return rows;
    }

    // What depends on the kind of the selected property: a colour has a swatch beside its field, and its pairs.
    private void ArrangeDetails()
    {
        int right = Math.Max(MinWidth, size.x) - 2, top = _valueRow;
        bool colour = _current is { IsColour: true };
        if (!colour) SetShown(_pick, false);
        Place(Value, _tableLeft + 6, top, colour ? _split - PickWidth - 1 : _split, top + 1);
        if (colour)
        {
            Place(_pick, _split - PickWidth, top, _split, top + 1);
            SetShown(_pick, true);
        }
        // The key is never cut: one that is wider than the left half moves the explanation beside it to the right.
        int keyEnd = Math.Max(_split, _tableLeft + (_current is { } row ? Cells.Width(row.Key) + 1 : 0));
        Place(_key, _tableLeft - 1, _headingRow, keyEnd, _headingRow + 1);
        // With pairs the explanation is the two rows above them, from the split to the frame. Alone it keeps a gap.
        bool pairs = HasPairList;
        Place(_about, pairs ? keyEnd : keyEnd + 1, _headingRow, pairs ? right + 1 : right,
            pairs ? _headingRow + 2 : _editorTop + _editorRows);
    }

    private void Arrange()
    {
        int w = Math.Max(MinWidth, size.x), h = Math.Max(MinHeight, size.y);
        int right = w - 2;

        // From the bottom: what is fixed. The table gets the rest.
        int status = h - 2;
        _infoRow = status - 1;
        int problemRows = h < 30 ? 2 : 3 + Math.Max(0, (h - 36) / 20);
        int problemsTop = _infoRow - problemRows;
        int problemTitle = problemsTop - 1;
        _editorRows = h >= TallFrom ? EditorRows : SmallEditorRows;
        _editorTop = problemTitle - _editorRows;
        int gapRow = _editorTop - 1; // empty, between the table and the details
        // The key, an empty row, then the value. A short window has room for neither empty row: the key is in the gap.
        bool tall = _editorRows >= EditorRows;
        _headingRow = tall ? _editorTop : gapRow;
        _valueRow = tall ? _editorTop + 2 : _editorTop;
        const int header = 2, tableTop = header + 1;

        int groupRight = w >= 100 ? 22 : 18;
        _tableLeft = groupRight + 2;
        int listRight = right - 1;

        int findWidth = Math.Clamp(w / 5, 16, 32);
        Place(_groupLabel, 1, 1, groupRight, 2);
        Place(_rowLabel, _tableLeft - 1, 1, _tableLeft + 13, 2);
        Place(_findLabel, right - findWidth - 7, 1, right - findWidth, 2);
        Place(Find, right - findWidth, 1, right, 2);

        Place(Groups, 2, header, groupRight, problemTitle);
        Place(_groupBar, groupRight, header, groupRight + 1, problemTitle);

        _columns = TableColumns.For(listRight - _tableLeft - 1);
        _rowTexts.Clear();
        for (int i = 0; i < _headers.Length; i++)
        {
            int start = _tableLeft + 1 + _columns[i].Start;
            Place(_headers[i], start, header, i + 1 < _headers.Length ? start + _columns[i].Width : right, header + 1);
        }
        Place(Properties, _tableLeft, tableTop, listRight, gapRow);
        Place(_rowBar, listRight, tableTop, listRight + 1, gapRow);

        int area = right - _tableLeft;
        _split = _tableLeft + Math.Max(ButtonsWidth, area * 2 / 5);
        int top = _valueRow, buttons = _editorTop + _editorRows - 2;
        Place(_valueLabel, _tableLeft - 1, top, _tableLeft + 6, top + 1);
        Place(_hint, _tableLeft, top + 1, _split, top + 2);
        Place(_effective, _tableLeft, top + 2, _split, top + 3);
        Place(_resetButton, _tableLeft, buttons, _tableLeft + 9, buttons + 2);
        Place(_editButton, _tableLeft + 9, buttons, _tableLeft + 19, buttons + 2);
        Place(_parentButton, _tableLeft + 19, buttons, _tableLeft + ButtonsWidth, buttons + 2);
        ArrangeDetails();

        Place(_problemLabel, 1, problemTitle, 18, problemsTop);
        Place(ProblemList, 2, problemsTop, right - 1, _infoRow);
        Place(_problemBar, right - 1, problemsTop, right, _infoRow);
        Place(_status, 2, status, right, status + 1);

        foreach (RowList list in new[] { Groups, Properties, ProblemList }) list.SetNumCols(1); // page steps follow the height
        UpdateSwatches();
    }

    private static void Place(TView view, int left, int top, int rightEdge, int bottom) =>
        view.Locate(new TRect(left, top, rightEdge, bottom));

    // One row: a long message keeps its start (what happened) and its end (the file). The text view would otherwise
    // wrap a path to a row that is not there and show none of it.
    private static string Fit(string text, int width)
    {
        int room = width - 1;
        if (room < 8 || text.Length <= room) return text;
        int head = Math.Min(16, room / 3);
        return text[..head] + "..." + text[^(room - head - 3)..];
    }
}
