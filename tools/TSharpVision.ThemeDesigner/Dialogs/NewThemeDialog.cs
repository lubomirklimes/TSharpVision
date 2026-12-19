using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.HelpSystem;
using TSharpVision.ThemeDesigner.Views;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Dialogs;

/// <summary>
/// New theme: id, name, description and parent. OK creates and validates the document; on an error the dialog stays
/// with what was typed.
/// </summary>
internal sealed class NewThemeDialog : TDialog
{
    private IReadOnlyList<ParentChoice> _parents = [];
    private string? _listedFolder;

    public NewThemeDialog(string folder) : base(new TRect(0, 0, 74, 21), "New theme")
    {
        options |= Tv.ofCentered;

        helpCtx = HelpTopics.NewTheme;
        IdInput = AddField("~I~d", 2, 64, "my-theme");
        NameInput = AddField("~N~ame", 4, 128, "My Theme");
        DescriptionInput = AddField("~D~escription", 6, 1024, "");
        FolderInput = AddField("Parents ~f~rom", 8, 512, folder, right: 46);
        Insert(new TButton(new TRect(47, 8, 59, 10), "~B~rowse...", Cmd.Browse, ButtonConstants.bfNormal));
        Insert(new TButton(new TRect(60, 8, 71, 10), "~L~ist", Cmd.ListParents, ButtonConstants.bfNormal));

        var bar = new TScrollBar(new TRect(70, 11, 71, 17));
        Insert(bar);
        ParentList = new RowList(new TRect(17, 11, 70, 17), bar, i => _parents[i].Text, _ => { },
            _ => PutEvent(Events.evCommand, Tv.cmOK, null));
        Insert(ParentList);
        Insert(new TLabel(new TRect(1, 11, 16, 12), "~P~arent", ParentList));

        Insert(new TButton(new TRect(42, 18, 55, 20), "~O~K", Tv.cmOK, ButtonConstants.bfDefault));
        Insert(new TButton(new TRect(57, 18, 71, 20), "~C~ancel", Tv.cmCancel, ButtonConstants.bfNormal));
        Reload();
        IdInput.Select();
    }

    public TInputLine IdInput { get; }

    public TInputLine NameInput { get; }

    public TInputLine DescriptionInput { get; }

    public TInputLine FolderInput { get; }

    public RowList ParentList { get; }

    public StyledThemeDocument? Result { get; private set; }

    public override void HandleEvent(ref TEvent @event)
    {
        if (@event.What == Events.evCommand && @event.message.command is Cmd.Browse or Cmd.ListParents)
        {
            if (@event.message.command == Cmd.Browse && owner != null && FolderPicker.Pick(owner, FolderInput.Data) is { } picked)
                FolderInput.SetData(picked);
            Reload();
            ClearEvent(ref @event);
            return;
        }
        base.HandleEvent(ref @event);
    }

    public override bool Valid(ushort command)
    {
        if (command != Tv.cmOK) return base.Valid(command);
        // An edited folder is listed first: the highlighted parent must come from the folder shown.
        if (_listedFolder != FolderInput.Data)
        {
            Reload();
            ParentList.Focus();
            return false;
        }
        if (_parents.Count == 0) return false;
        ParentChoice parent = _parents[ParentList.focused];
        if (!parent.Theme.IsValid)
        {
            Report(string.Join("\n", parent.Theme.Errors));
            return false;
        }
        try
        {
            string? folder = FolderInput.Data.Length == 0 ? null : FolderInput.Data;
            Result = StyledThemeDocument.Create(IdInput.Data, NameInput.Data, DescriptionInput.Data, parent.Theme.Id, folder);
            return true;
        }
        catch (StyledThemeDocumentException ex)
        {
            Report(string.Join("\n", ex.Errors));
            return false;
        }
    }

    private TInputLine AddField(string label, int row, int capacity, string value, int right = 71)
    {
        var input = new TInputLine(new TRect(17, row, right, row + 1), capacity);
        input.SetData(value);
        Insert(input);
        Insert(new TLabel(new TRect(1, row, 16, row + 1), label, input));
        return input;
    }

    private void Reload()
    {
        _listedFolder = FolderInput.Data;
        try
        {
            _parents = ParentChoices.List(_listedFolder.Length == 0 ? null : _listedFolder);
        }
        catch (StyledThemeDocumentException ex)
        {
            _parents = ParentChoices.List(null);
            Report(ex.Message);
        }
        ParentList.Show(_parents.Count, 0);
    }

    private void Report(string message)
    {
        if (owner != null) MsgBox.MessageBox(owner, message, (ushort)(MsgBox.mfError | MsgBox.mfOKButton));
    }
}
