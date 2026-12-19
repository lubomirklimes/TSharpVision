using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Model;

namespace TSharpVision.DialogDesigner.Workspace;

/// <summary>Small modal choices of the designer.</summary>
internal static class ChoiceDialogs
{
    /// <summary>Asks which kind of resource to create; null when cancelled.</summary>
    public static DesignResourceKind? AskResourceKind(TProgram app)
    {
        var dlg = new TDialog(new TRect(0, 0, 36, 11), "New Resource");
        dlg.options |= Views.ofCentered;
        var kinds = new TRadioButtons(new TRect(3, 3, 33, 7),
            new TSItem("~D~ialog", new TSItem("~M~enu bar", new TSItem("~S~tatus line", new TSItem("S~t~ring table", null)))));
        dlg.Insert(kinds);
        dlg.Insert(new TLabel(new TRect(2, 2, 30, 3), "~K~ind", kinds));
        dlg.Insert(new TButton(new TRect(5, 8, 15, 10), "O~K~", Views.cmOK, ButtonConstants.bfDefault));
        dlg.Insert(new TButton(new TRect(18, 8, 30, 10), "Cancel", Views.cmCancel, ButtonConstants.bfNormal));
        dlg.SelectNext(false);
        if (app.ValidView(dlg) == null) return null;
        if (app.DeskTop.ExecView(dlg) != Views.cmOK) return null;
        return kinds.value switch
        {
            1 => DesignResourceKind.Menu,
            2 => DesignResourceKind.StatusBar,
            3 => DesignResourceKind.Strings,
            _ => DesignResourceKind.Dialog,
        };
    }

    /// <summary>Edits the designer preferences; returns the new value of "create backup", or null when cancelled.</summary>
    public static bool? AskPreferences(TProgram app, bool createBackup)
    {
        var dlg = new TDialog(new TRect(0, 0, 50, 9), "Preferences");
        dlg.options |= Views.ofCentered;
        var boxes = new TCheckBoxes(new TRect(3, 2, 47, 3), new TSItem("~K~eep a .bak copy when saving", null))
        {
            value = createBackup ? 1u : 0u,
        };
        dlg.Insert(boxes);
        dlg.Insert(new TStaticText(new TRect(3, 4, 47, 5), "The copy is the previous file, written on Save."));
        dlg.Insert(new TButton(new TRect(10, 6, 20, 8), "O~K~", Views.cmOK, ButtonConstants.bfDefault));
        dlg.Insert(new TButton(new TRect(23, 6, 35, 8), "Cancel", Views.cmCancel, ButtonConstants.bfNormal));
        dlg.SelectNext(false);
        if (app.ValidView(dlg) == null) return null;
        if (app.DeskTop.ExecView(dlg) != Views.cmOK) return null;
        return (boxes.value & 1) != 0;
    }

    /// <summary>Asks for a file name with the file dialog; null when cancelled.</summary>
    public static string AskFileName(TProgram app, string wildCard, string title, bool open)
    {
        var dlg = new TFileDialog(wildCard, title, "~N~ame",
                                  open ? FileDialogOptions.fdOpenButton : FileDialogOptions.fdOKButton, (byte)(open ? 1 : 2));
        if (app.ValidView(dlg) == null) return null;
        if (app.DeskTop.ExecView(dlg) == Views.cmCancel) return null;
        dlg.GetData(out string path);
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }
}
