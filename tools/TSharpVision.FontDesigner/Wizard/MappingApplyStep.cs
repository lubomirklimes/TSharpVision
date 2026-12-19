using TSharpVision.FontDesigner.HelpSystem;
using TSharpVision.FontDesigner.Mapping;
using TSharpVision.Tvf;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.FontDesigner.Wizard;

/// <summary>Mapping step 4: what Finish does, and what stays to be done by hand.</summary>
internal sealed class MappingApplyStep : MappingStep
{
    private const int SampleTop = 14;

    private readonly int _repoints;

    public MappingApplyStep(TPoint room, MappingDraft draft) : base(room, 4, "Apply", HelpTopics.MapApply)
    {
        MappingProposal proposal = draft.Proposal!;
        Result = proposal.Result();
        _repoints = proposal.Repoints;

        MappingItem[] open = [.. proposal.Items.Where(item => item.State == MappingState.Unresolved)];
        string unresolved = open.Length == 0 ? "The profile leaves nothing unresolved."
            : $"{open.Length} unresolved, left unmapped: code "
              + string.Join(", ", open.Take(6).Select(item => $"{item.Slot!.Code:X2}")) + (open.Length > 6 ? ", ..." : "")
              + ". Back shows why.";
        Text(3, 1, Right, SampleTop - 1,
            $"Profile: {draft.Profile.Name}\n"
            + $"Read from: {proposal.Address}\n\n"
            + $"{proposal.Additions} Unicode mappings are added and {_repoints} existing ones are repointed.\n"
            + $"{unresolved}\n\n"
            + "Bitmaps, glyph IDs and legacy maps stay as they are. All of it is one Undo step (Ctrl+Z).\n"
            + "Next: map missing characters with Ctrl+U, look over accents, then File > Save As a .tvf.");
        Text(3, SampleTop - 1, Right, SampleTop, "The result:");
        Show(AddSamples(SampleTop, Bottom - 2), Result);
        AddNavigation(back: true, "~F~inish").Select(); // nothing else takes the focus, and Enter must not be Back
        int aliases = proposal.NewAliases;
        ShowState(aliases == 0 ? "Finish applies the mappings."
            : $"Note: {aliases} of them name glyphs that already have a character. After a wrong profile, undo that one first.");
    }

    /// <summary>The font that Finish commits.</summary>
    public TvfFont Result { get; }

    public override string? Blocker => null;

    public override bool Valid(ushort command)
    {
        if (command == Cmd.WizardNext && _repoints > 0
            && MsgBox.MessageBox(owner, $"Repoint {_repoints} existing Unicode mapping(s) to other glyphs?\nOne Undo restores them.",
                (ushort)(MsgBox.mfConfirmation | MsgBox.mfOKCancel)) != Tv.cmOK)
            return false;
        return base.Valid(command);
    }
}
