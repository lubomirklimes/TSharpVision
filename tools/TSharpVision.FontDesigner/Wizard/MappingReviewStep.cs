using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.HelpSystem;
using TSharpVision.FontDesigner.Mapping;
using TSharpVision.FontDesigner.Views;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Wizard;

/// <summary>Mapping step 3: every key and every position that gets none, with the reason.</summary>
internal sealed class MappingReviewStep : MappingStep
{
    private const int ListTop = 4, ListBottom = 10, SampleTop = 15;

    private readonly MappingDraft _draft;
    private readonly MappingProposal _proposal;
    private readonly TParamText _summary, _detail, _english, _czech;
    private readonly GlyphPane _current, _proposed;
    private readonly (PreviewStrip English, PreviewStrip Czech) _strips;
    private readonly bool _built;
    private int _selected;

    public MappingReviewStep(TPoint room, MappingDraft draft) : base(room, 3, "Review", HelpTopics.MapReview)
    {
        _draft = draft;
        _proposal = draft.Proposal!;
        _summary = Text(3, 1, Right, 3);

        int listRight = Math.Max(42, Right * 3 / 5), pane = (Right - listRight - 2) / 2;
        var bar = new TScrollBar(new TRect(listRight, ListTop, listRight + 1, ListBottom));
        List = new RowList(new TRect(3, ListTop, listRight, ListBottom), bar, RowText)
        {
            Focused = _ => ShowItem(),
            Toggled = Toggle,
        };
        Insert(new TLabel(new TRect(2, ListTop - 1, listRight, ListTop), "~M~appings (Space chooses)", List));
        Insert(bar);
        Insert(List);
        int left = listRight + 2;
        Text(left, ListTop - 1, left + pane - 1, ListTop, "Now");
        Text(left + pane, ListTop - 1, Right, ListTop, "Proposed");
        _current = new GlyphPane(new TRect(left, ListTop, left + pane - 1, ListBottom));
        _proposed = new GlyphPane(new TRect(left + pane, ListTop, Right, ListBottom));
        Insert(_current);
        Insert(_proposed);
        _detail = Text(3, ListBottom, Right, SampleTop);
        int middle = 3 + (Right - 3) * 2 / 5;
        _english = Text(3, SampleTop, middle - 1, SampleTop + 1);
        _czech = Text(middle, SampleTop, Right, SampleTop + 1);
        _strips = AddSamples(SampleTop + 1, Bottom - 2);
        AddNavigation(back: true, "~N~ext >");

        _built = true;
        List.Show(_proposal.Items.Count);
        List.Select();
        Changed();
        ShowItem();
    }

    public RowList List { get; }

    public MappingProposal Proposal => _proposal;

    public MappingItem? Item => (uint)List.focused < (uint)_proposal.Items.Count ? _proposal.Items[List.focused] : null;

    public string SummaryText { get; private set; } = "";

    public override string? Blocker => _selected > 0 ? null
        : "No mapping is selected. Space chooses a row, Back changes the profile or source, Cancel keeps the font.";

    private string RowText(int index)
    {
        MappingItem item = _proposal.Items[index];
        string mark = !item.CanSelect ? "   " : item.Selected ? "[x]" : "[ ]";
        string what = item.Scalar is { } scalar ? FontComparison.DescribeScalar(scalar)
            : item.Slot is { } slot ? (item.Count > 1 ? $"{item.Count} from code {slot.Code:X2}" : $"code {slot.Code:X2}")
            : $"position {item.Position:X2}";
        return $"{mark} {StateName(item.State),-11} {what}";
    }

    /// <summary>Incomplete profile and incomplete font have different words.</summary>
    public static string StateName(MappingState state) => state switch
    {
        MappingState.Conflict => "conflict",
        MappingState.Collision => "collision",
        MappingState.Suspect => "check ink",
        MappingState.Unresolved => "unresolved",
        MappingState.Missing => "not in font",
        MappingState.NotDescribed => "not listed",
        MappingState.Add => "add",
        MappingState.Optional => "optional",
        MappingState.Unchanged => "unchanged",
        MappingState.Control => "control",
        _ => "excluded",
    };

    private void Toggle(int index)
    {
        if (!_proposal.Toggle(_proposal.Items[index]))
        {
            ShowState("There is nothing to choose in this row; its reason is under the list.");
            return;
        }
        Changed();
    }

    private void Changed()
    {
        if (!_built) return;
        _selected = _proposal.Items.Count(item => item.Selected);
        int N(MappingState state) => _proposal.Count(state);
        SummaryText = $"Add {_proposal.Additions}, repoint {_proposal.Repoints}, unchanged {N(MappingState.Unchanged)}, "
            + $"conflicts {N(MappingState.Conflict) + N(MappingState.Collision)}, check ink {N(MappingState.Suspect)}\n"
            + $"Unresolved {N(MappingState.Unresolved)}, not in font {N(MappingState.Missing)}, "
            + $"not listed {N(MappingState.NotDescribed)}, optional {N(MappingState.Optional)}";
        _summary.SetText(SummaryText);
        TvfFont result = _proposal.Result();
        _english.SetText($"{English}: {Covered(result, English)}");
        _czech.SetText($"{Czech}: {Covered(result, Czech)}");
        Show(_strips, result);
        List.DrawView();
        ShowState("Space chooses or skips. Nothing changes before Finish.");
    }

    private void ShowItem()
    {
        if (!_built) return;
        TvfFont font = _draft.Font;
        MappingItem? item = Item;
        _current.Show(item?.CurrentId is { } now ? font.Glyphs.GetValueOrDefault(now) : null, font.Baseline);
        _proposed.Show(item?.GlyphId is { } id ? font.Glyphs.GetValueOrDefault(id) : null, font.Baseline);
        if (item == null)
        {
            _detail.SetText("The profile gives nothing to this font.");
            return;
        }
        string where = item.Slot is { } slot
            ? $"Code {slot.Code:X2}{(item.Position is { } at ? $" > {at:X2}" : "")}, {GlyphText(item.GlyphId)}\n"
              + Short($"From {slot.Rule}", Right - 3)
            : $"Position {item.Position:X2}, {GlyphText(item.GlyphId)}";
        // The reason last, over the rows that are left.
        _detail.SetText($"{where}\n{Short(item.Detail, (Right - 5) * 3)}".TrimEnd());
    }
}
