using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.HelpSystem;
using TSharpVision.ThemeDesigner.Views;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Dialogs;

/// <summary>
/// Save As: <c>&lt;themes folder&gt;/&lt;id&gt;/theme.json</c>, shown before it is written. OK does the save; on an
/// error the dialog stays with what was typed and the document is untouched.
/// </summary>
internal sealed class SaveAsDialog : TDialog
{
    private readonly StyledThemeDocument _document;
    private readonly TParamText _destination;

    public SaveAsDialog(StyledThemeDocument document, string folder) : base(new TRect(0, 0, 74, 17), "Save theme as")
    {
        options |= Tv.ofCentered;
        helpCtx = HelpTopics.SaveTheme;
        _document = document;
        _destination = new TParamText(new TRect(3, 9, 71, 12), "", 0);

        IdInput = AddField("New ~i~d", 2, 64, document.Id);
        NameInput = AddField("~N~ame", 4, 128, document.Name);
        FolderInput = AddField("Themes ~f~older", 6, 512, folder, right: 57);
        Insert(new TButton(new TRect(58, 6, 71, 8), "~B~rowse...", Cmd.Browse, ButtonConstants.bfNormal));
        Insert(_destination);
        Insert(new TButton(new TRect(40, 14, 54, 16), "~S~ave", Tv.cmOK, ButtonConstants.bfDefault));
        Insert(new TButton(new TRect(56, 14, 71, 16), "~C~ancel", Tv.cmCancel, ButtonConstants.bfNormal));
        ShowDestination();
        IdInput.Select();
    }

    public ReportingInput IdInput { get; }

    public ReportingInput NameInput { get; }

    public ReportingInput FolderInput { get; }

    public bool Saved { get; private set; }

    public override void HandleEvent(ref TEvent @event)
    {
        if (@event.What == Events.evCommand && @event.message.command == Cmd.Browse)
        {
            if (owner != null && FolderPicker.Pick(owner, FolderInput.Data) is { } picked)
            {
                FolderInput.SetData(picked);
                ShowDestination();
            }
            ClearEvent(ref @event);
            return;
        }
        base.HandleEvent(ref @event);
    }

    public override bool Valid(ushort command)
    {
        if (command != Tv.cmOK) return base.Valid(command);
        if (owner is not { } host) return false;
        string folder = FolderInput.Data;
        try
        {
            if (!Path.IsPathFullyQualified(folder))
            {
                Report(host, "Give the themes folder as a full path.");
                return false;
            }
            IReadOnlyList<string> missing = _document.GetMissingBaseThemes(folder);
            if (missing.Count > 0)
            {
                string question = $"That folder has no {string.Join(", ", missing)}, which this theme extends.\n"
                    + "Copy the parent theme folder(s) there too?";
                if (MsgBox.MessageBox(host, question, (ushort)(MsgBox.mfConfirmation | MsgBox.mfOKCancel)) != Tv.cmOK)
                    return false;
            }
            _document.SaveAs(folder, IdInput.Data, NameInput.Data, copyMissingBaseThemes: missing.Count > 0);
            Saved = true;
            return true;
        }
        catch (StyledThemeDocumentException ex)
        {
            Report(host, string.Join("\n", ex.Errors));
            return false;
        }
    }

    private ReportingInput AddField(string label, int row, int capacity, string value, int right = 71)
    {
        var input = new ReportingInput(new TRect(18, row, right, row + 1), capacity, _ => ShowDestination());
        input.SetData(value);
        Insert(input);
        Insert(new TLabel(new TRect(1, row, 17, row + 1), label, input));
        return input;
    }

    private void ShowDestination()
    {
        if (IdInput == null || FolderInput == null) return;
        string separator = Path.DirectorySeparatorChar.ToString();
        string folder = FolderInput.Data.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _destination.SetText($"Creates: {folder}{separator}{IdInput.Data}{separator}theme.json");
    }

    private static void Report(TGroup host, string message) =>
        MsgBox.MessageBox(host, message, (ushort)(MsgBox.mfError | MsgBox.mfOKButton));
}
