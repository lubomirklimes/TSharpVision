using TSharpVision.Constants;
using TSharpVision.FontDesigner.HelpSystem;
using TSharpVision.FontDesigner.Import;
using TSharpVision.FontDesigner.Views;

namespace TSharpVision.FontDesigner.Wizard;

/// <summary>Step 1: the file, read into a snapshot.</summary>
internal sealed class SourceStep : WizardStep
{
    private const int PathCapacity = 1024;

    private readonly ImportDraft _draft;
    private readonly Func<string?> _browse;
    private readonly TCheckBoxes _compatibility;

    public SourceStep(TPoint room, ImportDraft draft, Func<string?> browse)
        : base(room, 1, "Select source", HelpTopics.ImportSource)
    {
        _draft = draft;
        _browse = browse;
        Text(3, 1, Right, 3, "Import converts a font or bitmap file into TVF. The source is only read, "
            + "and nothing changes before Finish in step 4.");

        PathInput = new WatchedInput(new TRect(3, 5, Right - 15, 6), PathCapacity, Refresh);
        PathInput.SetData(draft.Path);
        Insert(new TLabel(new TRect(2, 4, 20, 5), "File ~p~ath", PathInput));
        Insert(PathInput);
        Insert(new TButton(new TRect(Right - 13, 5, Right, 7), "Bro~w~se...", Cmd.WizardBrowse, ButtonConstants.bfNormal));

        Text(3, 8, Right, 14,
            ".tvf               a bitmap font, read as stored\n"
            + ".ttf .otf .ttc     outline fonts, converted at a pixel size you choose\n"
            + "any extension      already extracted bitmap rows, described by you\n\n"
            + "The content decides. Fonts inside programs and disk images are not extracted.");

        _compatibility = new TCheckBoxes(new TRect(3, 15, Right, 16),
            new TSItem("Also offer co~m~patibility profiles for specialized layouts", null));
        _compatibility.SetData((ushort)(draft.Compatibility ? 1 : 0));
        Insert(_compatibility);
        AddNavigation(back: false, "~N~ext >");
        PathInput.Select();
        Refresh();
    }

    public WatchedInput PathInput { get; }

    private string Chosen => PathInput.Data.Trim().Trim('"');

    public override string? Blocker => Chosen.Length == 0 ? "Choose a file, or type its path." : null;

    private void Refresh() => ShowState("Next reads the file and lists how it can be interpreted.");

    protected override void Leave() => _draft.Path = Chosen;

    public override bool Valid(ushort command)
    {
        if (command == Cmd.WizardNext && Blocker == null)
        {
            try
            {
                _draft.Take(FontSource.Read(Chosen), (_compatibility.value & 1) != 0);
            }
            catch (FontImportException ex)
            {
                if (owner != null) MsgBox.MessageBox(owner, ex.Message, (ushort)(MsgBox.mfError | MsgBox.mfOKButton));
                PathInput.SelectAll(true); // the next thing typed is another path
                PathInput.Select();
                return false;
            }
        }
        return base.Valid(command);
    }

    public override void HandleEvent(ref TEvent @event)
    {
        base.HandleEvent(ref @event);
        if (@event.What != Events.evCommand || @event.message.command != Cmd.WizardBrowse) return;
        ClearEvent(ref @event);
        if (_browse() is not { } path) return;
        PathInput.SetData(path);
        PathInput.Select();
        Refresh();
    }
}
