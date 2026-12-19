using TSharpVision.ThemeDesigner.HelpSystem;

namespace TSharpVision.ThemeDesigner.Dialogs;

/// <summary>Picks a font file to import with Core's file dialog. It only returns the path.</summary>
internal static class FontPicker
{
    private const byte HistoryId = 82;
    private const string FontFiles = "*.ttf;*.otf;*.ttc;*.tvf";

    public static string? Pick(TGroup host)
    {
        var dialog = new TFileDialog(FontFiles, "Import font into theme", "~N~ame", FileDialogOptions.fdOpenButton, HistoryId)
        {
            helpCtx = HelpTopics.ImportFont,
        };
        try
        {
            if (host.ExecView(dialog) is not (Constants.Views.cmFileOpen or Constants.Views.cmOK)) return null;
            dialog.GetFileName(out string file);
            return file;
        }
        finally { dialog.ShutDown(); }
    }
}
