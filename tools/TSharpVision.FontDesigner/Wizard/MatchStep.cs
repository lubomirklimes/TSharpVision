using System.Text;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.HelpSystem;
using TSharpVision.FontDesigner.Mapping;
using TSharpVision.FontDesigner.Views;

namespace TSharpVision.FontDesigner.Wizard;

/// <summary>Mapping step 2: where the profile's positions are in this font, shown on samples before anything else.</summary>
internal sealed class MatchStep : MappingStep
{
    private const int ListTop = 2, ListBottom = 5, SampleTop = 12;

    private readonly MappingDraft _draft;
    private readonly List<MappingAddress> _addresses;
    private readonly TParamText _check, _samples;
    private readonly (PreviewStrip English, PreviewStrip Czech) _strips;
    private readonly bool _built;
    private MappingAddress _shown;
    private IReadOnlyList<string> _mismatches = [];

    public MatchStep(TPoint room, MappingDraft draft) : base(room, 2, "Match the source", HelpTopics.MapSource)
    {
        _draft = draft;
        _shown = draft.Address;
        _addresses = [.. draft.Font.LegacyMaps.Keys.Select(name => new MappingAddress(name)), MappingAddress.GlyphIds];

        var bar = new TScrollBar(new TRect(Right - 1, ListTop, Right, ListBottom));
        List = new RowList(new TRect(3, ListTop, Right - 1, ListBottom), bar, RowText) { Focused = _ => SourceChanged() };
        Insert(new TLabel(new TRect(2, 1, Right, 2), "~R~ead the positions from", List));
        Insert(bar);
        Insert(List);
        _check = Text(3, ListBottom, Right, SampleTop - 1);
        Override = new OptionBox(new TRect(3, SampleTop - 1, Right, SampleTop),
            "~U~se despite a mismatch: I checked the layout", draft.Confirmed, Refresh);
        Insert(Override);
        _samples = Text(3, SampleTop, Right, SampleTop + 4);
        _strips = AddSamples(SampleTop + 4, Bottom - 2);
        AddNavigation(back: true, "~N~ext >");

        _built = true;
        List.Show(_addresses.Count, Math.Max(0, _addresses.IndexOf(draft.Address)));
        List.Select();
        Refresh();
    }

    public RowList List { get; }

    public OptionBox Override { get; }

    public IReadOnlyList<string> MismatchList => _mismatches;

    public string SampleText { get; private set; } = "";

    public override string? Blocker => _mismatches.Count > 0 && !Override.On
        ? "The profile may be wrong for this font. Back chooses another; or check the samples and mark Use despite a mismatch."
        : null;

    private string RowText(int index) => _addresses[index].Map is { } name
        ? $"Legacy map {name}, {_draft.Font.LegacyMaps[name].Entries.Count} entries"
        : $"Glyph IDs, {_draft.Font.Glyphs.Count} glyphs";

    private void SourceChanged()
    {
        if (!_built || (uint)List.focused >= (uint)_addresses.Count) return;
        MappingAddress now = _addresses[List.focused];
        if (now != _shown)
        {
            _shown = now;
            Override.Set(false); // a confirmation is of one source
        }
        Refresh();
    }

    private void Refresh()
    {
        if (!_built) return;
        MappingProfile profile = _draft.Profile;
        var proposal = new MappingProposal(_draft.Font, profile, _shown);
        _mismatches = MappingProposal.Mismatches(_draft.Font, profile, _shown);
        _check.SetText(_mismatches.Count > 0
            ? "Mismatch:\n" + string.Join('\n', _mismatches)
            : "The layout fits; it cannot tell one variant of a character set from another, so check the glyphs."
              + (profile.Transform is { } transform ? $"\nConverted: {transform.Name}" : ""));

        // A letter of each case and a digit, else whatever the profile has first.
        MappingSlot[] named = [.. profile.Slots.Where(slot => slot is { Role: SlotRole.Mapped, Blank: false })];
        MappingSlot[] known = [.. named.Where(slot => slot.Scalar is 'A' or 'a' or '0').OrderBy(slot => "Aa0".IndexOf((char)slot.Scalar!.Value))];
        if (known.Length == 0) known = [.. named.Take(3)];
        var lines = new List<string> { "Samples: code, position, glyph, character" };
        foreach (MappingSlot slot in known)
        {
            MappingItem? item = proposal.Items.FirstOrDefault(row => row.Slot == slot && row.Scalar == slot.Scalar);
            string position = slot.Position is { } at ? $"{at:X2}" : "none";
            lines.Add($"  {slot.Code:X2} > {position} > {GlyphText(item?.GlyphId)} > {FontComparison.DescribeScalar(slot.Scalar!.Value)}");
        }
        SampleText = string.Join('\n', lines);
        _samples.SetText(SampleText);
        Show(_strips, proposal.Result());
        ShowState(_mismatches.Count > 0 ? "The mismatch is confirmed. Next shows every change."
            : "The strips show the result so far. Next shows every change.");
    }

    protected override void Leave()
    {
        _draft.Confirmed = Override.On;
        _draft.Use(_shown);
    }
}
