using TSharpVision.Constants;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.HelpSystem;
using TSharpVision.FontDesigner.Views;
using TSharpVision.Tvf;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.FontDesigner.Dialogs;

/// <summary>
/// The Compare / Merge workspace over a reference and the edited font. Every operation goes through the review; only
/// a confirmed one reaches the session, as one undo step.
/// </summary>
internal sealed class CompareDialog : TDialog
{
    private const int ListTop = 6;

    private readonly TvfFont _source;
    private readonly FontSession _session;
    private readonly string _sourceName;
    private readonly ChoiceGroup _mode;
    private readonly TParamText _sourceText, _targetText, _warning, _counts, _detail, _message;
    private readonly GlyphPane _sourcePane, _targetPane;
    private readonly OverlayPane _aligned;
    private readonly HashSet<(int Key, bool Unmapped, bool InSource)> _marked = [];
    private readonly bool _built;
    private List<CompareRow> _shown = [];
    private CompareState? _filter;
    private string? _sourceMap, _targetMap;
    // Merges applied in this Compare and not undone, and those undone here: Undo and Redo inside Compare stay within
    // them, so they never step back into edits made before Compare opened.
    private int _applied, _undone;

    public CompareDialog(TPoint room, TvfFont source, string sourceName, FontSession session, string? currentMap)
        : base(new TRect(0, 0, Math.Max(78, room.x), Math.Clamp(room.y, 23, 40)), "Compare / Merge")
    {
        options |= Tv.ofCentered;
        helpCtx = HelpTopics.Compare;
        _source = source;
        _sourceName = sourceName;
        _session = session;
        _sourceMap = currentMap != null && source.LegacyMaps.ContainsKey(currentMap) ? currentMap : source.LegacyMaps.Keys.FirstOrDefault();
        // The same name, existing or to be created. Another map is only ever chosen by the user.
        _targetMap = _sourceMap;

        int right = size.x - 3, h = size.y;
        _mode = new ChoiceGroup(new TRect(15, 1, right, 2), 0, ModeChanged, "Unicode", "Legacy code", "Glyph ID");
        Insert(new TLabel(new TRect(2, 1, 15, 2), "Compare ~b~y", _mode));
        Insert(_mode);
        _sourceText = Line(2);
        _targetText = Line(3);
        _warning = Line(4);
        _counts = Line(5);

        int listRight = 3 + Math.Max(32, (right - 3) * 2 / 5), paneLeft = listRight + 2, actions = h - 6;
        var bar = new TScrollBar(new TRect(listRight, ListTop, listRight + 1, actions - 1));
        List = new RowList(new TRect(3, ListTop, listRight, actions - 1), bar, RowText) { Focused = _ => ShowRow(), Toggled = Mark };
        Insert(bar);
        Insert(List);

        int pane = (right - paneLeft) / 3, paneBottom = actions - 6; // five rows for the details
        Title(paneLeft, "Source");
        Title(paneLeft + pane, "Target");
        Title(paneLeft + 2 * pane, "Aligned");
        _sourcePane = new GlyphPane(new TRect(paneLeft, ListTop + 1, paneLeft + pane - 1, paneBottom));
        _targetPane = new GlyphPane(new TRect(paneLeft + pane, ListTop + 1, paneLeft + 2 * pane - 1, paneBottom));
        _aligned = new OverlayPane(new TRect(paneLeft + 2 * pane, ListTop + 1, right, paneBottom));
        Insert(_sourcePane);
        Insert(_targetPane);
        Insert(_aligned);
        _detail = new TParamText(new TRect(paneLeft, paneBottom, right, actions - 1), "", 0);
        Insert(_detail);
        _message = Line(actions - 1);

        Button(3, 20, actions, "Copy ~M~issing", Cmd.MergeMissing);
        Button(20, 40, actions, "~R~eplace Selected", Cmd.MergeReplace);
        Button(40, 58, actions, "Merge Ma~p~pings", Cmd.MergeMappings);
        Button(58, 75, actions, "Copy ~G~lyph", Cmd.MergeCopyGlyph);
        Button(3, 20, actions + 2, "~S~how...", Cmd.CompareShow);
        Button(20, 40, actions + 2, "Ch~o~ose Maps...", Cmd.CompareMaps);
        Button(40, 58, actions + 2, "~U~ndo", Cmd.Undo);
        Button(58, 75, actions + 2, "~C~lose", Tv.cmCancel);

        Comparison = new FontComparison(source, session.Current, Scope());
        _built = true;
        Rebuild();
        List.Select();
        Report("Space marks rows. Aligned: white both, green source, red target.");

        TParamText Line(int row)
        {
            var text = new TParamText(new TRect(3, row, right, row + 1), "", 0);
            Insert(text);
            return text;
        }

        void Title(int left, string text) => Insert(new TStaticText(new TRect(left, ListTop, left + pane - 1, ListTop + 1), text));

        void Button(int left, int end, int row, string title, ushort command) =>
            Insert(new TButton(new TRect(left, row, end, row + 2), title, command, ButtonConstants.bfNormal));
    }

    public FontComparison Comparison { get; private set; }

    public RowList List { get; }

    public IReadOnlyList<CompareRow> Shown => _shown;

    public string ReportText { get; private set; } = "";

    /// <summary>The glyph of the last merge, for the editor to show afterward.</summary>
    public int? ChangedGlyph { get; private set; }

    public CompareRow? Row => (uint)List.focused < (uint)_shown.Count ? _shown[List.focused] : null;

    private CompareScope Scope() => new((CompareMode)_mode.Choice, _sourceMap, _targetMap);

    private void ModeChanged()
    {
        if (!_built) return;
        _marked.Clear(); // a mark is a key of one mode
        Rebuild();
    }

    private void Rebuild()
    {
        CompareRow? held = Row;
        Comparison = new FontComparison(_source, _session.Current, Scope());
        _shown = [.. _filter is { } only ? Comparison.Rows.Where(row => row.State == only) : Comparison.Rows];

        bool byCode = Comparison.Scope.Mode == CompareMode.LegacyCode;
        string from = byCode ? $", map {Short(_sourceMap ?? "none", 16)}" : "";
        string to = !byCode || _targetMap == null ? ""
            : $", map {Short(_targetMap, 16)}{(Comparison.TargetMap == null ? " (create)" : "")}";
        _sourceText.SetText($"Source: {Short(_sourceName, byCode ? 14 : 30)}, {Comparison.SourceCell}{from}");
        _targetText.SetText($"Target: {Short(_session.Current.Metadata.Family, byCode ? 14 : 30)}, {Comparison.TargetCell}{to}");
        _warning.SetText(Comparison.Warning);
        _counts.SetText($"Same {Comparison.Count(CompareState.Same)}  Different {Comparison.Count(CompareState.Different)}  "
            + $"Src only {Comparison.Count(CompareState.SourceOnly)}  Tgt only {Comparison.Count(CompareState.TargetOnly)}  "
            + $"Unmapped {Comparison.Count(CompareState.Unmapped)}  Ambiguous {Comparison.Count(CompareState.Ambiguous)}");

        int focus = held == null ? 0 : Math.Max(0, _shown.FindIndex(row => Identity(row) == Identity(held)));
        List.Show(_shown.Count, focus);
        ShowRow();

        static string Short(string text, int most) => text.Length > most ? text[..(most - 1)] + "…" : text;
    }

    private static (int, bool, bool) Identity(CompareRow row) =>
        (row.Key, row.State == CompareState.Unmapped, row.State == CompareState.Unmapped && row.Source != null);

    private string RowText(int index)
    {
        CompareRow row = _shown[index];
        return $"{(_marked.Contains(Identity(row)) ? "[x]" : "[ ]")} {Comparison.KeyText(row),-10} {FontComparison.StateText(row.State)}";
    }

    private void Mark(int index)
    {
        (int, bool, bool) identity = Identity(_shown[index]);
        if (!_marked.Remove(identity)) _marked.Add(identity);
        List.DrawView();
        Report($"{_marked.Count} marked. With no mark, Copy Missing takes all missing.");
    }

    private void ShowRow()
    {
        if (!_built) return;
        CompareRow? row = Row;
        TvfFont target = Comparison.Target;
        _sourcePane.Show(row?.Source?.Glyph, _source.Baseline);
        _targetPane.Show(row?.Target?.Glyph, target.Baseline);
        _aligned.Show(_source, row?.Source?.Glyph, target, row?.Target?.Glyph);
        _detail.SetText(row == null
            ? "Nothing to show in this mode and filter."
            : $"{Side("Src", row.Source, Comparison.SourceScalars)}\n{Side("Tgt", row.Target, Comparison.TargetScalars)}\n{row.Note}");

        static string Side(string name, ShownGlyph? shown, Func<int, IEnumerable<int>> scalars)
        {
            if (shown == null) return $"{name}: none";
            int[] mapped = [.. scalars(shown.Id)];
            string characters = mapped.Length == 0 ? "no Unicode"
                : FontComparison.DescribeScalar(mapped[0]) + (mapped.Length > 1 ? $" +{mapped.Length - 1}" : "");
            // The cells are in the two lines at the top: here there is room for what differs by row.
            return $"{name}: ID {FontComparison.DescribeId(shown.Id)}{(shown.Inverse ? " inv" : "")} {characters}";
        }
    }

    private void Report(string text)
    {
        ReportText = text;
        _message.SetText(text);
    }

    private List<CompareRow> Marked() => [.. Comparison.Rows.Where(row => _marked.Contains(Identity(row)))];

    private List<CompareRow> Selected()
    {
        if (_marked.Count > 0) return Marked();
        return Row is { } row ? [row] : [];
    }

    private void CopyMissing() => Review(MergePlan.CopyMissing(Comparison, Marked()),
        "Nothing missing in this scope. Codes 80-FF of an inverse map follow 00-7F.");

    private void Replace() => Review(MergePlan.ReplaceSelected(Comparison, Selected()),
        "Nothing to replace: select or mark rows that are Different.");

    private void CopyGlyph()
    {
        if (Row is { } row)
            Review(MergePlan.CopyGlyph(Comparison, row), "Select a row with a source glyph.");
    }

    private void Mappings()
    {
        List<string> entries = [$"Unicode ({_source.Unicode.Count} entries)"];
        string[] maps = [.. _source.LegacyMaps.Keys];
        entries.AddRange(maps.Select(name => $"Legacy map {name} ({_source.LegacyMaps[name].Entries.Count} entries)"));
        int? chosen = PickDialog.Ask(owner!, "Merge mappings", HelpTopics.Compare, entries, 0, "Which mappings to transfer:",
            _ => "Counterparts come from the current comparison mode. Only a free entry with one identical counterpart "
                + "transfers by itself; everything else waits for your decision.");
        if (chosen is { } index)
            Review(MergePlan.MergeMappings(Comparison, index == 0 ? null : maps[index - 1], Marked()),
                "No mapping to merge: all in this scope are already present, or there are none.");
    }

    private void Review(MergePlan plan, string empty)
    {
        if (plan.Items.Count == 0)
        {
            MsgBox.MessageBox(owner, empty, (ushort)(MsgBox.mfInformation | MsgBox.mfOKButton));
            return;
        }
        if (MergeReviewDialog.Ask(owner!, plan) is not { } result)
        {
            Report("Canceled. Nothing changed.");
            return;
        }
        if (ReferenceEquals(result.Font, plan.Comparison.Target))
        {
            Report("All skipped. Nothing changed.");
            return;
        }
        _session.Apply(result.Font);
        _applied++;
        _undone = 0;
        ChangedGlyph = result.Focus ?? ChangedGlyph;
        _marked.Clear();
        Rebuild();
        Report($"Done: {result.Added} added, {result.Replaced} replaced, {result.Mapped} mapped. Ctrl+Z undoes all.");
    }

    private void ChooseMaps()
    {
        string[] from = [.. _source.LegacyMaps.Keys];
        if (from.Length == 0)
        {
            MsgBox.MessageBox(owner, "The source has no legacy map.", (ushort)(MsgBox.mfInformation | MsgBox.mfOKButton));
            return;
        }
        int? source = PickDialog.Ask(owner!, "Source map", HelpTopics.Compare, from,
            Math.Max(0, Array.IndexOf(from, _sourceMap)), "The map of the codes in the source:");
        if (source is not { } sourceIndex) return;
        string name = from[sourceIndex];
        List<string> to = [.. _session.Current.LegacyMaps.Keys];
        bool creates = !to.Contains(name);
        if (creates) to.Insert(0, name);
        int? target = PickDialog.Ask(owner!, "Target map", HelpTopics.Compare,
            [.. to.Select((map, i) => creates && i == 0 ? $"{map} (create)" : map)], to.IndexOf(name),
            "The map of the codes in the target:",
            _ => "A map of another name is another definition: each code to copy will then need your decision.");
        if (target is not { } targetIndex) return;
        _sourceMap = name;
        _targetMap = to[targetIndex];
        _mode.SetData((ushort)CompareMode.LegacyCode);
        _mode.DrawView();
        _marked.Clear();
        Rebuild();
    }

    private void ChooseFilter()
    {
        CompareState[] states = Enum.GetValues<CompareState>();
        List<string> entries = ["All", .. states.Select(FontComparison.StateText)];
        int? chosen = PickDialog.Ask(owner!, "Show", HelpTopics.Compare, entries,
            _filter is { } now ? Array.IndexOf(states, now) + 1 : 0, "The rows to list:");
        if (chosen is not { } index) return;
        _filter = index == 0 ? null : states[index - 1];
        Rebuild();
    }

    private void Step(bool undo)
    {
        if ((undo ? _applied : _undone) == 0)
        {
            Report(undo ? "No merge here to undo. Earlier edits: close Compare, then Ctrl+Z." : "Nothing to redo.");
            return;
        }
        bool changed = undo ? _session.Undo() : _session.Redo();
        if (changed)
        {
            _applied += undo ? -1 : 1;
            _undone += undo ? 1 : -1;
            Rebuild();
        }
        Report(changed ? (undo ? "Undone." : "Redone.") : (undo ? "Nothing to undo." : "Nothing to redo."));
    }

    public override void HandleEvent(ref TEvent @event)
    {
        base.HandleEvent(ref @event);
        if (@event.What != Events.evCommand) return;
        ushort command = @event.message.command;
        if (command is not (Cmd.MergeMissing or Cmd.MergeReplace or Cmd.MergeMappings or Cmd.MergeCopyGlyph
            or Cmd.CompareShow or Cmd.CompareMaps or Cmd.Undo or Cmd.Redo))
            return;
        ClearEvent(ref @event);
        try
        {
            switch (command)
            {
                case Cmd.MergeMissing: CopyMissing(); break;
                case Cmd.MergeReplace: Replace(); break;
                case Cmd.MergeMappings: Mappings(); break;
                case Cmd.MergeCopyGlyph: CopyGlyph(); break;
                case Cmd.CompareShow: ChooseFilter(); break;
                case Cmd.CompareMaps: ChooseMaps(); break;
                default: Step(undo: command == Cmd.Undo); break;
            }
        }
        catch (FontEditException ex)
        {
            MsgBox.MessageBox(owner, ex.Message, (ushort)(MsgBox.mfError | MsgBox.mfOKButton));
        }
    }
}
