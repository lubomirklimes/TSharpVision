using TSharpVision.ThemeDesigner.HelpSystem;
using TSharpVision.ThemeDesigner.Views;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Dialogs;

/// <summary>Chooses another parent from the document's own themes directory or the built-ins.</summary>
internal sealed class ParentDialog : TDialog
{
    private readonly IReadOnlyList<ParentChoice> _parents;

    public ParentDialog(IReadOnlyList<ParentChoice> parents, string currentId) : base(new TRect(0, 0, 60, 16), "Parent theme")
    {
        options |= Tv.ofCentered;
        helpCtx = HelpTopics.ChangeParent;
        _parents = parents;
        var bar = new TScrollBar(new TRect(56, 2, 57, 10));
        Insert(bar);
        List = new RowList(new TRect(3, 2, 56, 10), bar, i => _parents[i].Text, _ => { },
            _ => PutEvent(Constants.Events.evCommand, Tv.cmOK, null));
        Insert(List);
        Insert(new TStaticText(new TRect(3, 11, 57, 12), "Own values stay; inherited values follow the parent."));
        Insert(new TButton(new TRect(27, 13, 41, 15), "~O~K", Tv.cmOK, ButtonConstants.bfDefault));
        Insert(new TButton(new TRect(43, 13, 57, 15), "~C~ancel", Tv.cmCancel, ButtonConstants.bfNormal));

        int current = 0;
        for (int i = 0; i < parents.Count; i++)
            if (parents[i].Theme.Id == currentId) current = i;
        List.Show(parents.Count, current);
        List.Select();
    }

    public RowList List { get; }

    public string? Result { get; private set; }

    public override bool Valid(ushort command)
    {
        if (command != Tv.cmOK) return base.Valid(command);
        if (_parents.Count == 0) return false;
        ParentChoice chosen = _parents[List.focused];
        if (!chosen.Theme.IsValid)
        {
            if (owner != null)
                MsgBox.MessageBox(owner, string.Join("\n", chosen.Theme.Errors), (ushort)(MsgBox.mfError | MsgBox.mfOKButton));
            return false;
        }
        Result = chosen.Theme.Id;
        return true;
    }
}
