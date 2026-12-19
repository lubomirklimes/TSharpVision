using TSharpVision;
using TSharpVision.Constants;

namespace TSharpVision.DialogDesigner;

/// <summary>
/// Builds the menu bar and status line of the designer. Each menu item carries its
/// command number as help context, so the status line can show a hint for the
/// highlighted item (<see cref="DesignerStatusLine"/>).
/// </summary>
internal static class DialogDesignerMenuBuilder
{
    // Help contexts of the designer windows (status line hints per window).
    internal const ushort HcSurface  = 600;
    internal const ushort HcExplorer = 601;
    internal const ushort HcToolbox  = 602;
    internal const ushort HcList     = 603;

    public static TMenuBar BuildMenuBar(TRect r)
    {
        r.b.y = r.a.y + 1;
        return new TMenuBar(r, BuildMenu());
    }

    /// <summary>The root menu (File, Edit, Resource, Add, Operations, Options, Window, Help).</summary>
    public static TMenu BuildMenu() => new(
        FileMenu() + EditMenu() + ResourceMenu() + AddMenu() + OpsMenu() + OptMenu() + WinMenu() + HelpMenu());

    private static TMenuItem Item(string name, ushort cmd, ushort key = Keys.kbNoKey, string keyText = null)
        => new(name, cmd, key, cmd, keyText);

    public static TSubMenu FileMenu() =>
        new TSubMenu("~F~ile", Keys.kbAltF) +
            Item("~N~ew",                 Cmd.NewDocument, Keys.kbCtrlN, "Ctrl+N") +
            Item("~O~pen...",             Cmd.Open,        Keys.kbF3,    "F3") +
            Item("~I~mport .svd...",      Cmd.ImportSvd) +
            Item("~S~ave",                Cmd.Save,        Keys.kbF2,    "F2") +
            Item("Save ~a~s...",          Cmd.SaveAs) +
            Item("~R~eload",              Cmd.Reload) +
            Item("~C~lose document",      Cmd.CloseDocument) +
            TMenuItem.NewLine() +
            Item("C~h~ange dir...",       Cmd.ChangeDir) +
            TMenuItem.NewLine() +
            new TMenuItem("E~x~it", Views.cmQuit, Keys.kbAltX, Views.hcNoContext, "Alt+X");

    public static TSubMenu EditMenu() =>
        new TSubMenu("~E~dit", Keys.kbAltE) +
            Item("~U~ndo",                  Cmd.Undo,             Keys.kbCtrlZ, "Ctrl+Z") +
            Item("~R~edo",                  Cmd.Redo,             Keys.kbCtrlY, "Ctrl+Y") +
            TMenuItem.NewLine() +
            Item("~E~dit selected...",      Cmd.EditSelected,     Keys.kbF7,    "F7") +
            Item("Dialog ~p~arameters...",  Cmd.DialogParameters) +
            Item("Select ~a~ll",            Cmd.SelectAll,        Keys.kbF4,    "F4") +
            Item("~D~elete selected",       Cmd.DeleteSelected,   Keys.kbNoKey, "Del") +
            Item("~C~opy selected",         Cmd.CopySelected,     Keys.kbNoKey, "Ins") +
            Item("Select ~n~ext",           Cmd.SelectNext,       Keys.kbNoKey, "Tab") +
            Item("Select pre~v~ious",       Cmd.SelectPrevious,   Keys.kbNoKey, "Shift+Tab") +
            TMenuItem.NewLine() +
            Item("C~o~nstants...",          Cmd.Constants);

    public static TSubMenu ResourceMenu() =>
        new TSubMenu("~R~esource", Keys.kbAltR) +
            Item("New ~d~ialog",           Cmd.NewDialog) +
            Item("New ~m~enu bar",         Cmd.NewMenu) +
            Item("New ~s~tatus line",      Cmd.NewStatusLine) +
            Item("New s~t~ring table",     Cmd.NewStringTable) +
            TMenuItem.NewLine() +
            Item("~O~pen",                 Cmd.OpenResource,      Keys.kbNoKey, "Enter") +
            Item("~R~ename...",            Cmd.RenameResource) +
            Item("D~u~plicate",            Cmd.DuplicateResource) +
            Item("De~l~ete...",            Cmd.DeleteResource);

    public static TSubMenu AddMenu() =>
        new TSubMenu("~A~dd", Keys.kbAltA) +
            Item("~S~tatic text",          Cmd.AddStaticText) +
            Item("~I~nput line",           Cmd.AddInputLine) +
            Item("Input lon~g~int",        Cmd.AddInputLongint) +
            Item("~B~utton",               Cmd.AddButton) +
            Item("~C~heck boxes",          Cmd.AddCheckBoxes) +
            Item("Multi-s~t~ate boxes",    Cmd.AddMultiCheckBoxes) +
            Item("~R~adio buttons",        Cmd.AddRadioButtons) +
            Item("Li~s~t box",             Cmd.AddListBox) +
            Item("~M~emo",                 Cmd.AddMemo) +
            Item("~H~. Scrollbar",         Cmd.AddHScrollBar) +
            Item("~V~. Scrollbar",         Cmd.AddVScrollBar) +
            Item("~L~abel",                Cmd.AddLabel);

    public static TSubMenu OpsMenu() =>
        new TSubMenu("~O~perations", Keys.kbAltO) +
            Item("~T~ry",                  Cmd.Try,              Keys.kbF9,     "F9") +
            Item("~O~rder...",             Cmd.Order,            Keys.kbF8,     "F8") +
            TMenuItem.NewLine() +
            Item("~C~ompile to .tvr...",   Cmd.CompileResources, Keys.kbCtrlF9, "Ctrl+F9") +
            Item("C~h~eck document",       Cmd.CheckDocument) +
            Item("~V~iew source",          Cmd.ViewSource) +
            TMenuItem.NewLine() +
            Item("~G~enerate C# identifiers...", Cmd.GenerateCSharp);

    public static TSubMenu OptMenu() =>
        new TSubMenu("O~p~tions", Keys.kbAltP) +
            Item("~P~references...",       Cmd.Backups) +
            Item("Constant ~n~umbering...", Cmd.ConstantNumbering);

    public static TSubMenu WinMenu() =>
        new TSubMenu("~W~indow", Keys.kbAltW) +
            Item("Resource e~x~plorer",    Cmd.ResourceExplorer, Keys.kbAlt0,   "Alt+0") +
            Item("~D~esign window",        Cmd.DesignWindow) +
            Item("~T~oolbox",              Cmd.ShowToolPalette,  Keys.kbCtrlF6, "Ctrl+F6") +
            TMenuItem.NewLine() +
            new TMenuItem("T~i~le",          Views.cmTile,    Keys.kbNoKey,  Views.hcNoContext) +
            new TMenuItem("C~a~scade",       Views.cmCascade, Keys.kbNoKey,  Views.hcNoContext) +
            new TMenuItem("~R~esize/move",   Views.cmResize,  Keys.kbCtrlF5, Views.hcNoContext, "Ctrl+F5") +
            new TMenuItem("~Z~oom",          Views.cmZoom,    Keys.kbF5,     Views.hcNoContext, "F5") +
            new TMenuItem("~N~ext",          Views.cmNext,    Keys.kbF6,     Views.hcNoContext, "F6") +
            new TMenuItem("~P~revious",      Views.cmPrev,    Keys.kbShiftF6, Views.hcNoContext, "Shift+F6") +
            new TMenuItem("~C~lose",         Views.cmClose,   Keys.kbAltF3,  Views.hcNoContext, "Alt+F3");

    public static TSubMenu HelpMenu() =>
        new TSubMenu("~H~elp", Keys.kbAltH) +
            Item("~K~eys and mouse",       Cmd.HelpKeys,         Keys.kbF1,     "F1") +
            TMenuItem.NewLine() +
            Item("~A~bout...",             Cmd.About);

    // ── Status line ───────────────────────────────────────────────────────

    public static TStatusLine BuildStatusLine(TRect r, Func<string> contextHint = null)
    {
        r.a.y = r.b.y - 1;
        var defs =
            new TStatusDef(0, 0xFFFF) +
                new TStatusItem("~F1~ Help",   Keys.kbF1,      Cmd.HelpKeys) +
                new TStatusItem("~F2~ Save",   Keys.kbF2,      Cmd.Save) +
                new TStatusItem("~F3~ Open",   Keys.kbF3,      Cmd.Open) +
                new TStatusItem("~F7~ Edit",   Keys.kbF7,      Cmd.EditSelected) +
                new TStatusItem("~F9~ Try",    Keys.kbF9,      Cmd.Try) +
                new TStatusItem("~Alt+X~ Exit", Keys.kbAltX,   Views.cmQuit) +
                new TStatusItem(null,          Keys.kbF10,     Views.cmMenu) +
                new TStatusItem(null,          Keys.kbAltF3,   Views.cmClose) +
                new TStatusItem(null,          Keys.kbF5,      Views.cmZoom) +
                new TStatusItem(null,          Keys.kbCtrlF5,  Views.cmResize) +
                new TStatusItem(null,          Keys.kbF6,      Views.cmNext) +
                new TStatusItem(null,          Keys.kbShiftF6, Views.cmPrev);
        return new DesignerStatusLine(r, defs, contextHint);
    }

    /// <summary>Hint text for a help context (menu item or window), or empty.</summary>
    public static string HintFor(ushort helpCtx) => helpCtx switch
    {
        Cmd.NewDocument        => "Start a new resource script",
        Cmd.Open               => "Open a .trc resource script",
        Cmd.ImportSvd          => "Import a dialog saved by an earlier designer (.svd)",
        Cmd.Save               => "Save the script; unchanged text is kept as it is",
        Cmd.SaveAs             => "Save the script under a new name",
        Cmd.Reload             => "Discard changes and read the file again",
        Cmd.CloseDocument      => "Close the script and start an empty one",
        Cmd.ChangeDir          => "Change the current folder",
        Cmd.Undo               => "Undo the last change",
        Cmd.Redo               => "Redo the change last undone",
        Cmd.EditSelected       => "Edit the properties of the selected control or entry",
        Cmd.DialogParameters   => "Edit the name, title, size and help of the dialog",
        Cmd.SelectAll          => "Select every control of the dialog",
        Cmd.DeleteSelected     => "Delete the selected controls",
        Cmd.CopySelected       => "Duplicate the selected controls",
        Cmd.SelectNext         => "Select the next control in tab order",
        Cmd.SelectPrevious     => "Select the previous control in tab order",
        Cmd.Constants          => "Constants manager: commands, help contexts and other constants",
        Cmd.NewDialog          => "Add a dialog resource",
        Cmd.NewMenu            => "Add a menu bar resource",
        Cmd.NewStatusLine      => "Add a status line resource",
        Cmd.NewStringTable     => "Add a string table",
        Cmd.OpenResource       => "Open the resource selected in the explorer",
        Cmd.RenameResource     => "Rename the selected resource",
        Cmd.DuplicateResource  => "Copy the selected resource",
        Cmd.DeleteResource     => "Delete the selected resource",
        >= Cmd.AddStaticText and <= Cmd.AddLabel => "Place a new control at the first free spot of the dialog",
        Cmd.Try                => "Run the selected resource as the program will",
        Cmd.Order              => "Set the tab order of the dialog's controls",
        Cmd.CompileResources   => "Compile the script to a binary .tvr resource file",
        Cmd.CheckDocument      => "Check the script for errors",
        Cmd.ViewSource         => "Show the script text that Save would write",
        Cmd.GenerateCSharp     => "Write a C# file with the script's command, help and resource identifiers",
        Cmd.Backups            => "Designer preferences",
        Cmd.ConstantNumbering  => "First values for new commands and help contexts (this run only)",
        Cmd.ResourceExplorer   => "Show the list of resources",
        Cmd.DesignWindow       => "Show the dialog being designed",
        Cmd.ShowToolPalette    => "Show the toolbox",
        Cmd.HelpKeys           => "Keys and mouse actions of the designer",
        Cmd.About              => "About the designer",
        HcSurface  => "Arrows move  Shift+arrows size  Ins copy  Del delete  Enter edit",
        HcExplorer => "Enter open  Ins new dialog  Del delete  F2 save",
        HcToolbox  => "Click a control, then click in the dialog  Double click: free spot",
        HcList     => "Ins add  Enter edit  Del delete",
        _ => string.Empty,
    };
}

/// <summary>Status line that shows the hint of the highlighted menu item or the active window.</summary>
internal sealed class DesignerStatusLine : TStatusLine
{
    private readonly Func<string> _contextHint;

    public DesignerStatusLine(TRect bounds, TStatusDef defs, Func<string> contextHint) : base(bounds, defs)
        => _contextHint = contextHint;

    public override string Hint(ushort aHelpCtx)
    {
        string hint = DialogDesignerMenuBuilder.HintFor(aHelpCtx);
        if (aHelpCtx is >= DialogDesignerMenuBuilder.HcSurface and <= DialogDesignerMenuBuilder.HcList || hint.Length == 0)
        {
            string context = _contextHint?.Invoke();
            if (!string.IsNullOrEmpty(context)) return context;
        }
        return hint;
    }
}
