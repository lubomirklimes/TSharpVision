using TSharpVision.Constants;
using TSharpVision.FontDesigner.HelpSystem;
using TSharpVision.FontDesigner.Mapping;
using TSharpVision.FontDesigner.Views;

namespace TSharpVision.FontDesigner.Wizard;

/// <summary>Mapping step 1: a profile from the folder or from any file.</summary>
internal sealed class ProfileStep : MappingStep
{
    private const int ListTop = 4, ListBottom = 9;

    private readonly MappingDraft _draft;
    private readonly List<MappingChoice> _choices;
    private readonly Func<string?> _browse;
    private readonly TParamText _about;
    private readonly bool _built;

    public ProfileStep(TPoint room, MappingDraft draft, List<MappingChoice> choices, Func<string?> browse)
        : base(room, 1, "Choose a profile", HelpTopics.MapProfile)
    {
        _draft = draft;
        _choices = choices;
        _browse = browse;
        Text(3, 1, Right, 3, (draft.Font.Unicode.Count == 0
                ? "No mappings present: that is why text shows boxes while raw bytes look right. "
                : "Text shows a box for each character that has no Unicode mapping. ")
            + "A profile says which position is which character.");

        var bar = new TScrollBar(new TRect(Right - 16, ListTop, Right - 15, ListBottom));
        List = new RowList(new TRect(3, ListTop, Right - 16, ListBottom), bar, RowText) { Focused = _ => ShowChoice() };
        Insert(new TLabel(new TRect(2, ListTop - 1, Right - 16, ListTop), "~P~rofiles (= this font's layout fits)", List));
        Insert(bar);
        Insert(List);
        Insert(new TButton(new TRect(Right - 13, ListTop, Right, ListTop + 2), "Bro~w~se...", Cmd.WizardBrowse,
            ButtonConstants.bfNormal));
        _about = Text(3, ListBottom, Right, Bottom - 2);
        AddNavigation(back: false, "~N~ext >");

        _built = true;
        List.Show(choices.Count, draft.Chosen is { } chosen ? Math.Max(0, choices.IndexOf(chosen)) : 0);
        List.Select();
        ShowChoice();
    }

    public RowList List { get; }

    public MappingChoice? Highlighted => (uint)List.focused < (uint)_choices.Count ? _choices[List.focused] : null;

    public string AboutText { get; private set; } = "";

    public override string? Blocker => Highlighted switch
    {
        null => "Browse for a profile file.",
        { Profile: null } => "This file is no usable profile. Choose another, or Browse.",
        _ => null,
    };

    private string RowText(int index)
    {
        MappingChoice choice = _choices[index];
        if (choice.Profile is not { } profile) return $"! {Path.GetFileName(choice.Path)}";
        string own = choice.BuiltIn ? "" : "(file) ";
        return $"{(FitsLayout(_draft.Font, profile) ? '=' : ' ')} {own}{profile.Name}";
    }

    private void ShowChoice()
    {
        if (!_built) return;
        MappingChoice? choice = Highlighted;
        AboutText = choice?.Profile is { } profile ? About(profile) : Short(choice?.Error ?? "", 500);
        _about.SetText(AboutText);
        ShowState("Up and Down compare profiles. Next checks this one against the font.");
    }

    private string About(MappingProfile profile)
    {
        string state = profile.Completeness switch
        {
            MappingCompleteness.Complete => "Complete",
            MappingCompleteness.Partial => "Partial",
            _ => "Completeness not stated",
        };
        string reads = profile.Source.ByGlyphId ? "glyph IDs" : $"codes of {MappingProposal.MapList(profile.Source.Maps)}";
        return profile.Description
            + $"\n{state}. {profile.CompletenessNote}".TrimEnd()
            + (profile.Layout.Length > 0 ? $"\nLayout: {profile.Layout}" : "")
            + $"\nReads: {reads}"
            + (FitsLayout(_draft.Font, profile)
                ? "\nThe layout fits. That does not prove the character set."
                : "\nThe layout differs from this font. Next says how.");
    }

    protected override void Leave()
    {
        if (Highlighted is { Profile: not null } choice) _draft.Choose(choice);
    }

    public override void HandleEvent(ref TEvent @event)
    {
        base.HandleEvent(ref @event);
        if (@event.What != Events.evCommand || @event.message.command != Cmd.WizardBrowse) return;
        ClearEvent(ref @event);
        if (_browse() is not { } path) return;
        try
        {
            MappingChoice opened = _draft.Catalog.Open(path);
            int at = _choices.FindIndex(choice => !choice.BuiltIn && choice.Path == opened.Path);
            if (at >= 0) _choices[at] = opened;
            else
            {
                at = _choices.Count;
                _choices.Add(opened);
            }
            List.Show(_choices.Count, at);
            List.Select();
            ShowChoice();
        }
        catch (MappingProfileException ex)
        {
            MsgBox.MessageBox(owner, ex.Message, (ushort)(MsgBox.mfError | MsgBox.mfOKButton));
        }
    }
}
