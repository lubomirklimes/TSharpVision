using TSharpVision.ThemeDesigner.HelpSystem;

namespace TSharpVision.ThemeDesigner.Dialogs;

/// <summary>
/// Picks a folder with Core's change-directory dialog. That dialog works on the process's current directory, so it is
/// put back afterwards: choosing a folder has no side effect.
/// </summary>
internal static class FolderPicker
{
    private const ushort HistoryId = 81;

    public static string? Pick(TGroup host, string start)
    {
        string previous = Directory.GetCurrentDirectory();
        try
        {
            if (Directory.Exists(start)) Directory.SetCurrentDirectory(start);
            var dialog = new TChDirDialog(ChDirDialogOptions.cdNormal, HistoryId) { helpCtx = HelpTopics.ThemeFiles };
            try
            {
                return host.ExecView(dialog) == Constants.Views.cmOK ? Directory.GetCurrentDirectory() : null;
            }
            finally { dialog.ShutDown(); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MsgBox.MessageBox(host, $"Cannot browse '{start}': {ex.Message}", (ushort)(MsgBox.mfError | MsgBox.mfOKButton));
            return null;
        }
        finally { Directory.SetCurrentDirectory(previous); }
    }
}
