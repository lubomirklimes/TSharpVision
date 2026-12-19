using TSharpVision.ThemeDesigner.HelpSystem;

namespace TSharpVision.ThemeDesigner.Dialogs;

/// <summary>Picks a logo file to import with Core's file dialog. It only returns the path.</summary>
internal static class LogoPicker
{
    private const byte HistoryId = 83;
    private const string ImageFiles = "*.png"; // the only format the driver's decoder reads

    public static string? Pick(TGroup host)
    {
        var dialog = new TFileDialog(ImageFiles, "Import logo into theme", "~N~ame", FileDialogOptions.fdOpenButton, HistoryId)
        {
            helpCtx = HelpTopics.ImportLogo,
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
