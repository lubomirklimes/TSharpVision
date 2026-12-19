using TSharpVision.Constants;
using TSharpVision.ThemeDesigner.HelpSystem;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Dialogs;

internal enum UnsavedChoice
{
    Cancel,
    Save,
    Discard,
}

/// <summary>The unsaved-changes question. Esc, the close gadget and an interrupted loop all mean Cancel.</summary>
internal sealed class UnsavedDialog : TDialog
{
    public UnsavedDialog(string name) : base(new TRect(0, 0, 56, 10), "Unsaved changes")
    {
        options |= Tv.ofCentered;
        helpCtx = HelpTopics.UnsavedChanges;
        Insert(new TStaticText(new TRect(3, 2, 53, 5), $"Theme '{name}' has unsaved changes.\nSave them first?"));
        var save = new TButton(new TRect(5, 6, 18, 8), "~S~ave", Tv.cmYes, ButtonConstants.bfDefault);
        Insert(save);
        Insert(new TButton(new TRect(21, 6, 35, 8), "~D~iscard", Tv.cmNo, ButtonConstants.bfNormal));
        Insert(new TButton(new TRect(38, 6, 51, 8), "~C~ancel", Tv.cmCancel, ButtonConstants.bfNormal));
        save.Select();
    }

    public static UnsavedChoice Ask(TGroup host, string name)
    {
        var dialog = new UnsavedDialog(name);
        try
        {
            return host.ExecView(dialog) switch
            {
                Tv.cmYes => UnsavedChoice.Save,
                Tv.cmNo => UnsavedChoice.Discard,
                _ => UnsavedChoice.Cancel,
            };
        }
        finally { dialog.ShutDown(); }
    }
}

/// <summary>Preview shows what is saved, so a dirty theme is saved first or the preview is cancelled.</summary>
internal sealed class SaveForPreviewDialog : TDialog
{
    public SaveForPreviewDialog() : base(new TRect(0, 0, 54, 10), "Preview")
    {
        options |= Tv.ofCentered;
        helpCtx = HelpTopics.ApplySaved;
        Insert(new TStaticText(new TRect(3, 2, 51, 5), "Preview shows the saved theme.\nSave the changes now?"));
        var save = new TButton(new TRect(10, 6, 25, 8), "~S~ave", Tv.cmYes, ButtonConstants.bfDefault);
        Insert(save);
        Insert(new TButton(new TRect(29, 6, 44, 8), "~C~ancel", Tv.cmCancel, ButtonConstants.bfNormal));
        save.Select();
    }

    public static bool Ask(TGroup host)
    {
        var dialog = new SaveForPreviewDialog();
        try { return host.ExecView(dialog) == Tv.cmYes; }
        finally { dialog.ShutDown(); }
    }
}

/// <summary>What to do first when the designer starts without a file.</summary>
internal sealed class StartDialog : TDialog
{
    public StartDialog() : base(new TRect(0, 0, 54, 11), "Theme Designer")
    {
        options |= Tv.ofCentered;
        helpCtx = HelpTopics.GettingStarted;
        Insert(new TStaticText(new TRect(3, 2, 51, 6),
            "Create a theme that extends another one,\nor open a theme.json file."));
        var create = new TButton(new TRect(3, 7, 18, 9), "~N~ew...", Tv.cmYes, ButtonConstants.bfDefault);
        Insert(create);
        Insert(new TButton(new TRect(20, 7, 35, 9), "~O~pen...", Tv.cmNo, ButtonConstants.bfNormal));
        Insert(new TButton(new TRect(37, 7, 51, 9), "~C~ancel", Tv.cmCancel, ButtonConstants.bfNormal));
        create.Select();
    }
}
