using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.HelpSystem;
using TSharpVision.ThemeDesigner.Preview;
using TSharpVision.ThemeDesigner.Views;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner;

/// <summary>
/// The standalone Theme Designer. One document at a time. Every operation that could lose work asks Save / Discard /
/// Cancel, and nothing is saved, applied or rescanned unless a command asked for it.
/// </summary>
internal class ThemeDesignerApp : TApplication
{
    private const byte OpenHistoryId = 80;
    private const string AppTitle = "Theme Designer";
    private const string ExitLabel = "~Alt+X~ Exit";

    private readonly DesignerOptions _options;
    private readonly ThemePreview _preview;
    private readonly LivePreview _live;
    private readonly DesignerHelp _help;
    private readonly ImportFolders _imports = new();
    private ushort? _menuTopic; // of the menu item that F1 was pressed on, until the menu has closed
    private ushort _running;    // the command whose questions and messages may be on screen
    private PreviewWindow? _previewWindow;
    private string _folder;
    private string _saveFolder;
    private bool _started;
    private bool? _themeCommands;
    private bool _shuttingDown;
    private bool _replacing;
    private (TStatusItem Item, string Label)[]? _statusItems; // made by InitStatusLine, which the base constructor calls
    private TStatusItem? _spacer, _exit;

    public ThemeDesignerApp(DesignerOptions options, Func<IPresentationThemeService?> themes, string stagingDirectory)
    {
        _options = options;
        _folder = options.ThemesDirectory;
        _saveFolder = options.SaveDirectory;
        _preview = new ThemePreview(themes, stagingDirectory);
        _live = new LivePreview(stagingDirectory);
        _help = new DesignerHelp(themes);
        DisableCommand(Cmd.SampleDisabled);
        DisableCommand(Cmd.Spacer);
        SetThemeCommands(false);
        SetHistoryCommands();
    }

    internal EditorWindow? Editor { get; private set; }

    internal PreviewWindow? PreviewWindow => _previewWindow;

    internal ThemePreview Preview => _preview;

    internal LivePreview Live => _live;

    internal DesignerHelp Manual => _help;

    public override TMenuBar? InitMenuBar(TRect r)
    {
        r.b.y = r.a.y + 1;

        TMenuItem file = Chain(
            new TMenuItem("~N~ew...", Cmd.New, Keys.kbCtrlN, HelpTopics.NewTheme, "Ctrl+N"),
            new TMenuItem("~O~pen...", Cmd.Open, Keys.kbF3, HelpTopics.OpenTheme, "F3"),
            new TMenuItem("~S~ave", Cmd.Save, Keys.kbF2, HelpTopics.SaveTheme, "F2"),
            new TMenuItem("Save ~a~s...", Cmd.SaveAs, Keys.kbNoKey, HelpTopics.SaveTheme),
            new TMenuItem("~R~eload from disk", Cmd.Reload, Keys.kbNoKey, HelpTopics.ReloadTheme),
            new TMenuItem("~T~heme path...", Cmd.ThemePath, Keys.kbNoKey, HelpTopics.ThemeFiles),
            new TMenuItem("~C~lose", Cmd.CloseTheme, Keys.kbCtrlW, HelpTopics.UnsavedChanges, "Ctrl+W"),
            TMenuItem.NewLine(),
            new TMenuItem("E~x~it", Tv.cmQuit, Keys.kbAltX, HelpTopics.UnsavedChanges, "Alt+X"));
        TMenuItem edit = Chain(
            new TMenuItem("~U~ndo", Cmd.Undo, Keys.kbCtrlZ, HelpTopics.UndoRedo, "Ctrl+Z"),
            new TMenuItem("Re~d~o", Cmd.Redo, Keys.kbCtrlY, HelpTopics.UndoRedo, "Ctrl+Y"),
            TMenuItem.NewLine(),
            new TMenuItem("~F~ind property", Cmd.Find, Keys.kbCtrlF, HelpTopics.GroupsAndFind, "Ctrl+F"),
            new TMenuItem("~R~eset to inherited", Cmd.Reset, Keys.kbF4, HelpTopics.Inheritance, "F4"),
            new TMenuItem("~C~hoose color or value...", Cmd.Choose, Keys.kbCtrlEnter, HelpTopics.Workspace, "Ctrl+Enter"),
            new TMenuItem("~W~hole value and parent...", Cmd.WholeValue, Keys.kbNoKey, HelpTopics.WholeValues),
            new TMenuItem("Whole validation ~m~essage...", Cmd.WholeMessage, Keys.kbCtrlL, HelpTopics.Validation, "Ctrl+L"),
            new TMenuItem("Cell pale~t~te...", Cmd.Palette, Keys.kbF7, HelpTopics.PaletteTable, "F7"),
            new TMenuItem("~L~ogo...", Cmd.Logo, Keys.kbNoKey, HelpTopics.ImportLogo),
            new TMenuItem("Change ~p~arent...", Cmd.ChangeParent, Keys.kbNoKey, HelpTopics.ChangeParent),
            new TMenuItem("Re~v~ert all changes", Cmd.Revert, Keys.kbNoKey, HelpTopics.UnsavedChanges));
        TMenuItem preview = Chain(
            new TMenuItem("Li~v~e, unsaved", Cmd.LivePreview, Keys.kbF9, HelpTopics.LivePreview, "F9"),
            new TMenuItem("~A~pply saved", Cmd.Preview, Keys.kbShiftF9, HelpTopics.ApplySaved, "Shift+F9"),
            new TMenuItem("~S~witch editor / preview", Cmd.Switch, Keys.kbF6, HelpTopics.LivePreview, "F6"),
            new TMenuItem("~C~lose preview", Cmd.ClosePreview, Keys.kbF8, HelpTopics.LivePreview, "F8"),
            new TMenuItem("~T~ypography details...", Cmd.TypographyDetails, Keys.kbCtrlT, HelpTopics.LivePreview, "Ctrl+T"),
            TMenuItem.NewLine(),
            new TMenuItem("Editor in Modern ~L~ight", Cmd.LookLight, Keys.kbNoKey, HelpTopics.EditorLook),
            new TMenuItem("Editor in Modern ~D~ark", Cmd.LookDark, Keys.kbNoKey, HelpTopics.EditorLook),
            new TMenuItem("Editor in Cl~a~ssic", Cmd.LookClassic, Keys.kbNoKey, HelpTopics.EditorLook));
        TMenuItem help = Chain(
            new TMenuItem("~C~ontents", Cmd.HelpContents, Keys.kbNoKey, HelpTopics.Contents),
            new TMenuItem("~I~ndex", Cmd.HelpIndex, Keys.kbNoKey, HelpTopics.UsingHelp),
            new TMenuItem("~S~earch...", Cmd.HelpSearch, Keys.kbNoKey, HelpTopics.UsingHelp),
            TMenuItem.NewLine(),
            new TMenuItem("~H~elp on this", Tv.cmHelp, Keys.kbF1, HelpTopics.UsingHelp, "F1"),
            new TMenuItem("~A~bout this property", Cmd.About, Keys.kbShiftF1, HelpTopics.UsingHelp, "Shift+F1"),
            new TMenuItem("~K~eyboard shortcuts", Cmd.Shortcuts, Keys.kbNoKey, HelpTopics.Shortcuts));

        return new TMenuBar(r, new TMenu(Chain(
            new TMenuItem("~F~ile", Keys.kbAltF, new TMenu(file), HelpTopics.ThemeFiles),
            new TMenuItem("~E~dit", Keys.kbAltE, new TMenu(edit), HelpTopics.Workspace),
            new TMenuItem("~P~review", Keys.kbAltP, new TMenu(preview), HelpTopics.LivePreview),
            new TMenuItem("~H~elp", Keys.kbAltH, new TMenu(help), HelpTopics.UsingHelp))));
    }

    public override TStatusLine? InitStatusLine(TRect r)
    {
        r.a.y = r.b.y - 1;
        // The owner's order. Exit is last, at the right edge: the spacer is the blank between.
        _statusItems =
        [
            Item("~F2~ Save", Keys.kbF2, Cmd.Save),
            Item("~F3~ Open", Keys.kbF3, Cmd.Open),
            Item("~F4~ Reset", Keys.kbF4, Cmd.Reset),
            Item("~F6~ Switch", Keys.kbF6, Cmd.Switch),
            Item("~F9~ Preview", Keys.kbF9, Cmd.LivePreview),
            Item("~Ctrl+N~ New", Keys.kbCtrlN, Cmd.New),
            Item("~Ctrl+Z~ Undo", Keys.kbCtrlZ, Cmd.Undo),
            Item("~Ctrl+Y~ Redo", Keys.kbCtrlY, Cmd.Redo),
        ];
        _spacer = new TStatusItem(null, Keys.kbNoKey, Cmd.Spacer);
        _exit = new TStatusItem(ExitLabel, Keys.kbAltX, Tv.cmQuit);

        var items = new TStatusDef(0, HelpTopics.HelpWindow - 1);
        foreach ((TStatusItem item, _) in _statusItems) items += item;
        items = items
            + _spacer
            + _exit
            + new TStatusItem(null, Keys.kbF1, Tv.cmHelp) // help is not one of the nine
            + new TStatusItem(null, Keys.kbF10, Tv.cmMenu)
            + new TStatusItem(null, Keys.kbF5, Tv.cmZoom)
            + new TStatusItem(null, Keys.kbAltF3, Tv.cmClose);
        // The help window's own line. Its viewer handles the keys: here they are to be read and clicked.
        items.Next = new TStatusDef(HelpTopics.HelpWindow, ushort.MaxValue)
            + new TStatusItem("~Esc~ Close", Keys.kbNoKey, Tv.cmClose)
            + new TStatusItem("~Backspace~ Back", Keys.kbNoKey, Tv.cmHelpBack)
            + new TStatusItem("~Alt+C~ Contents", Keys.kbNoKey, Cmd.HelpContents)
            + new TStatusItem("~Alt+I~ Index", Keys.kbNoKey, Tv.cmHelpIndex)
            + new TStatusItem("~Alt+S~ Search", Keys.kbNoKey, Tv.cmHelpSearch)
            + new TStatusItem("~F1~ Using help", Keys.kbF1, Tv.cmHelp)
            + new TStatusItem(null, Keys.kbAltX, Tv.cmQuit)
            + new TStatusItem(null, Keys.kbF5, Tv.cmZoom)
            + new TStatusItem(null, Keys.kbAltF3, Tv.cmClose);
        var line = new TStatusLine(r, items);
        ShowStatusItems(r.b.x - r.a.x);
        return line;

        static (TStatusItem, string) Item(string label, ushort key, ushort command) => (new TStatusItem(label, key, command), label);
    }

    public override void ChangeBounds(TRect bounds)
    {
        ShowStatusItems(bounds.b.x - bounds.a.x);
        base.ChangeBounds(bounds);
        if (DeskTop != null) _live?.Arrange(DeskTop);
    }

    // Exit always has its place. Of the others, as many as fit have a text, in their order. The styled status line cuts
    // an item that does not fit where the classic one leaves it out. The keys work at every width.
    private void ShowStatusItems(int columns)
    {
        if (_statusItems is not { } items || _spacer is not { } spacer || _exit is not { } exit) return;
        int used = Width(ExitLabel);
        bool fits = true;
        foreach ((TStatusItem item, string label) in items)
        {
            fits = fits && used + Width(label) <= columns;
            item.Text = fits ? label : null;
            if (fits) used += Width(label);
        }
        int gap = columns - used; // a spacer takes two cells at least
        spacer.Text = gap >= 2 ? new string(' ', gap - 2) : null;
        exit.Text = gap == 1 ? " " + ExitLabel : ExitLabel;

        static int Width(string label) => label.Replace("~", "").Length + 2; // with its two blanks
    }

    public override void Idle()
    {
        SetThemeCommands(Editor != null);
        SetHistoryCommands();
        _live.Describe();
        if (!_started)
        {
            _started = true;
            PutEvent(Events.evCommand, Cmd.Startup, null);
        }
        base.Idle();
    }

    protected override void NormalizeKeyEvent(ref TEvent @event)
    {
        base.NormalizeKeyEvent(ref @event);
        // The drivers report Ctrl+Shift+Z as Ctrl+Z with Shift held, which the menu and status line would take for Undo.
        if (@event.What != Events.evKeyDown || @event.keyDown.keyCode != Keys.kbCtrlZ) return;
        if ((@event.keyDown.controlKeyState & Keys.kbShift) == 0) return;
        @event.keyDown.keyCode = Keys.kbCtrlY;
        @event.keyDown.charScan = new CharScanType(Keys.kbCtrlY);
    }

    // A modal loop never hands an unhandled command to the program, so help for dialogs is taken here, where every
    // loop reads. From an open menu it is left alone: a menu closes on a command and passes it on.
    public override void GetEvent(ref TEvent @event)
    {
        base.GetEvent(ref @event);
        if (@event.What != Events.evCommand || DeskTop is not { } desk) return;
        ushort command = @event.message.command;
        if (command is not (Tv.cmHelp or Cmd.HelpContents)) return;
        if (current is TMenuView menu && (menu.state & Tv.sfModal) != 0)
        {
            if (command == Tv.cmHelp && menu.GetHelpCtx() is var topic and not Tv.hcNoContext) _menuTopic ??= topic;
            return;
        }
        if (desk.current is not { } top || (top.state & Tv.sfModal) == 0) return; // HandleEvent has it
        ClearEvent(ref @event);
        OpenHelp(command);
    }

    public override void HandleEvent(ref TEvent @event)
    {
        // Before the base, which has a help window of its own, and before what finishes an edit: help is no edit.
        if (@event.What == Events.evCommand && DeskTop != null && @event.message.command
                is Tv.cmHelp or Tv.cmHelpSearch or Cmd.HelpContents or Cmd.HelpIndex or Cmd.HelpSearch or Cmd.Shortcuts)
        {
            ushort asked = @event.message.command;
            ClearEvent(ref @event);
            OpenHelp(asked);
            return;
        }
        base.HandleEvent(ref @event);
        if (@event.What != Events.evCommand || DeskTop == null) return;
        ushort command = @event.message.command;
        switch (command)
        {
            case Cmd.Startup:
            case Cmd.New:
            case Cmd.Open:
            case Cmd.Save:
            case Cmd.SaveAs:
            case Cmd.Reload:
            case Cmd.CloseTheme:
            case Cmd.Preview:
            case Cmd.LivePreview:
            case Cmd.ClosePreview:
            case Cmd.Reset:
            case Cmd.ChangeParent:
            case Cmd.Revert:
            case Cmd.LookLight:
            case Cmd.LookDark:
            case Cmd.LookClassic:
            case Cmd.Find:
            case Cmd.Choose:
            case Cmd.About:
            case Cmd.Undo:
            case Cmd.Redo:
            case Cmd.Logo:
            case Cmd.Palette:
            case Cmd.Switch:
            case Cmd.EditValue:
            case Cmd.WholeValue:
            case Cmd.WholeMessage:
            case Cmd.ThemePath:
            case Cmd.TypographyDetails:
                // Cleared first: the operations run modal loops of their own.
                ClearEvent(ref @event);
                Editor?.Session.EndEdit(); // a command finishes what was being typed
                _running = command;
                try { Run(command); }
                finally { _running = 0; }
                SetThemeCommands(Editor != null);
                SetHistoryCommands();
                break;
        }
    }

    public override void ShutDown()
    {
        _shuttingDown = true; // no theme call while the driver goes down
        _live.Quit();
        base.ShutDown();
        _help.Dispose();
    }

    private void Run(ushort command)
    {
        switch (command)
        {
            case Cmd.Startup: Start(); break;
            case Cmd.New: NewTheme(); break;
            case Cmd.Open: OpenTheme(); break;
            case Cmd.Save when Editor != null: Save(Editor); break;
            case Cmd.SaveAs when Editor != null: SaveAs(Editor); break;
            case Cmd.Reload when Editor != null: Reload(Editor); break;
            case Cmd.CloseTheme: Editor?.Close(); break;
            case Cmd.Preview when Editor != null: ShowPreview(Editor); break;
            case Cmd.LivePreview when Editor != null: ShowLive(Editor); break;
            case Cmd.ClosePreview: ClosePreview(); break;
            case Cmd.TypographyDetails: ShowTypography(); break;
            case Cmd.Reset when Editor != null:
                Editor.Select(); // never out of sight behind the preview
                Editor.ResetSelected();
                break;
            case Cmd.ChangeParent when Editor != null: ChangeParent(Editor); break;
            case Cmd.Revert when Editor != null: RevertAll(Editor); break;
            case Cmd.Find:
                if (Editor == null) break;
                Editor.Select();
                Editor.FocusFind();
                break;
            case Cmd.Choose when Editor != null:
                Editor.Select();
                Editor.ChooseSelected();
                break;
            case Cmd.EditValue when Editor != null:
                Editor.Select();
                Editor.EditSelected();
                break;
            case Cmd.WholeValue when Editor != null: Editor.ShowWholeValue(); break;
            case Cmd.WholeMessage when Editor != null: Editor.ShowWholeMessage(); break;
            case Cmd.ThemePath when Editor != null: Editor.ShowThemePath(); break;
            case Cmd.Switch when Editor != null:
                if (!_live.Switch(DeskTop!, Editor)) Editor.SetStatus("No live preview to switch to. F9 opens it.");
                break;
            case Cmd.About when Editor != null: Editor.ExplainSelected(); break;
            case Cmd.Undo when Editor?.Session.CanUndo == true: StepHistory(Editor, redo: false); break;
            case Cmd.Redo when Editor?.Session.CanRedo == true: StepHistory(Editor, redo: true); break;
            case Cmd.Logo when Editor != null:
                Editor.Select();
                Editor.EditLogo();
                break;
            case Cmd.Palette when Editor != null:
                Editor.Select();
                Editor.ShowPalette();
                break;
            case Cmd.LookLight: SetLook("modern-light"); break;
            case Cmd.LookDark: SetLook("modern-dark"); break;
            case Cmd.LookClassic: SetLook("classic"); break;
        }
    }

    private void Start()
    {
        if (_options.OpenPath is { } path)
        {
            OpenPath(path);
            return;
        }
        var dialog = new StartDialog();
        ushort choice;
        try { choice = DeskTop!.ExecView(dialog); }
        finally { dialog.ShutDown(); }
        if (choice == Tv.cmYes) NewTheme();
        else if (choice == Tv.cmNo) OpenTheme();
    }

    // The editor's document, also from inside a preview. A live preview that lies over the editor stays in front: it
    // is where the step is seen.
    private void StepHistory(EditorWindow editor, bool redo)
    {
        LivePreviewWindow? watched = !_live.IsDocked && _live.Window is { } live && ReferenceEquals(DeskTop!.current, live) ? live : null;
        editor.Select();
        editor.StepHistory(redo);
        watched?.Select();
    }

    // ── Help ─────────────────────────────────────────────────────────────────

    private void OpenHelp(ushort command)
    {
        ushort? menu = _menuTopic;
        _menuTopic = null;
        ushort topic = command switch
        {
            Cmd.HelpContents => HelpTopics.Contents,
            Cmd.HelpIndex => HelpTopics.Index,
            Cmd.Shortcuts => HelpTopics.Shortcuts,
            Cmd.HelpSearch or Tv.cmHelpSearch => HelpTopics.Contents,
            _ when _help.Window != null => HelpTopics.UsingHelp,
            _ => menu ?? FocusTopic(),
        };
        EditSession? session = Editor?.Session;
        // The field loses the focus to help and gets it back. That ends no typing and so no undo step.
        bool held = session?.HoldTyping ?? false;
        if (session != null) session.HoldTyping = true;
        try { _help.Show(DeskTop!, topic, search: command is Cmd.HelpSearch or Tv.cmHelpSearch); }
        finally
        {
            if (session != null) session.HoldTyping = held;
        }
    }

    // The most specific topic of what has the focus.
    private ushort FocusTopic()
    {
        TView? top = DeskTop!.current;
        ushort context = top?.GetHelpCtx() ?? Tv.hcNoContext;
        if (context != Tv.hcNoContext) return context;
        if (top == null || (top.state & Tv.sfModal) == 0) return HelpTopics.Overview;
        // A question or a message has no topic of its own: it belongs to what is being done.
        return _running switch
        {
            Cmd.Save or Cmd.SaveAs => HelpTopics.SaveTheme,
            Cmd.Open or Cmd.Startup => HelpTopics.OpenTheme,
            Cmd.Reload => HelpTopics.ReloadTheme,
            Cmd.New => HelpTopics.NewTheme,
            Cmd.ChangeParent => HelpTopics.ChangeParent,
            Cmd.Revert or Cmd.CloseTheme => HelpTopics.UnsavedChanges,
            Cmd.Preview => HelpTopics.ApplySaved,
            Cmd.LivePreview => HelpTopics.LivePreview,
            Cmd.LookLight or Cmd.LookDark or Cmd.LookClassic => HelpTopics.EditorLook,
            Cmd.About or Cmd.Choose or Cmd.EditValue when Editor is { } editor => editor.PropertyTopic,
            _ => HelpTopics.Troubleshooting,
        };
    }

    // ── Documents ────────────────────────────────────────────────────────────

    private void NewTheme()
    {
        var dialog = new NewThemeDialog(_folder);
        StyledThemeDocument? created;
        try { created = DeskTop!.ExecView(dialog) == Tv.cmOK ? dialog.Result : null; }
        finally { dialog.ShutDown(); }
        if (created == null || !ConfirmLoss(Editor)) return;
        // The question may have saved a parent of the new theme: start from the folders as they are now.
        try
        {
            created = StyledThemeDocument.Create(created.Id, created.Name, created.Description, created.BaseThemeId, created.ThemesDirectory);
        }
        catch (StyledThemeDocumentException ex)
        {
            Error(ex);
            return;
        }
        ShowDocument(new EditSession(created, overwriteConfirmed: false));
        Editor!.SetStatus("New theme. Enter edits a value; F2 saves.");
    }

    private void OpenTheme()
    {
        var dialog = new TFileDialog("*.json", "Open theme", "~N~ame", FileDialogOptions.fdOpenButton, OpenHistoryId)
        {
            helpCtx = HelpTopics.OpenTheme,
        };
        string? path = null;
        try
        {
            if (Directory.Exists(_folder)) dialog.SetData(Path.Combine(_folder, "*.json"));
            if (DeskTop!.ExecView(dialog) is Tv.cmFileOpen or Tv.cmOK)
            {
                dialog.GetFileName(out string chosen);
                path = chosen;
            }
        }
        finally { dialog.ShutDown(); }
        if (path != null) OpenPath(path);
    }

    internal void OpenPath(string path)
    {
        StyledThemeDocument opened;
        try
        {
            // Validated before the question: a bad file never costs the current document anything.
            opened = StyledThemeDocument.Open(path);
            bool wasDirty = Editor?.Session.IsDirty == true;
            if (!ConfirmLoss(Editor)) return;
            if (wasDirty) opened = StyledThemeDocument.Open(path); // Save may have written this very file or its parent
        }
        catch (StyledThemeDocumentException ex)
        {
            Error(ex, $"Cannot open {path}");
            return;
        }
        ShowDocument(new EditSession(opened, overwriteConfirmed: false));
        if (opened.ThemesDirectory is { } directory) _folder = directory;
        Editor!.SetStatus("Opened. The file changes only on Save.");
    }

    /// <summary>
    /// TV20-R2d: reads the theme's file again, with its parents, fonts and logo as they are now. The document that comes
    /// of it is a new one: what was read is the saved state, and there is nothing to undo, because an old step may refer
    /// to files or parents that are gone. A file that cannot be used leaves the document, its edits and history alone.
    /// </summary>
    private void Reload(EditorWindow editor)
    {
        if (editor.Session.Document.FilePath is not { } path)
        {
            MsgBox.MessageBox(DeskTop!, "This theme has not been saved yet, so there is no file to reload.",
                (ushort)(MsgBox.mfInformation | MsgBox.mfOKButton));
            return;
        }
        StyledThemeDocument read;
        bool saved = false;
        try
        {
            read = StyledThemeDocument.Open(path); // before the question, as in OpenPath
            bool wasDirty = editor.Session.IsDirty;
            if (!ConfirmLoss(editor)) return;
            saved = wasDirty && !editor.Session.IsDirty;
            if (wasDirty) read = StyledThemeDocument.Open(path); // Save may have written it
        }
        catch (StyledThemeDocumentException ex)
        {
            Error(ex, $"Not reloaded, {(saved ? "but your edits were saved" : "nothing here has changed")}. {path}");
            return;
        }
        (string, string, string?) view = editor.ViewState();
        TRect bounds = _live.UndockedBounds(DeskTop!.size) ?? editor.GetBounds();
        ShowDocument(new EditSession(read, overwriteConfirmed: false), bounds);
        Editor!.RestoreView(view);
        Editor.SetStatus("Reloaded from disk. Undo starts here.");
    }

    private void ShowDocument(EditSession session, TRect? place = null)
    {
        // A saved preview belongs to the theme it was asked for. The live one follows the document.
        _previewWindow?.Close();
        // The old window has been confirmed: shut it down without asking again.
        if (Editor is { } old)
        {
            _replacing = true;
            try
            {
                DeskTop!.Remove(old);
                old.ShutDown();
            }
            finally { _replacing = false; }
        }
        SetThemeCommands(true); // before the window: a button of a disabled command starts disabled
        TRect bounds = place ?? DeskTop!.GetExtent();
        var window = new EditorWindow(bounds, session, ConfirmLoss, EditorClosed, EditorChanged, _imports);
        Editor = window;
        DeskTop!.Insert(window);
        SetHistoryCommands();
        if (_live.Window != null)
        {
            _live.Follow(window);
            _live.Arrange(DeskTop);
            window.Select();
        }
    }

    private void EditorClosed(EditorWindow window)
    {
        if (!ReferenceEquals(Editor, window)) return;
        // A document that replaces this one keeps the preview.
        if (!_replacing && !_shuttingDown) _live.Close();
        Editor = null;
        SetHistoryCommands();
    }

    private void EditorChanged()
    {
        SetHistoryCommands();
        _live.Refresh();
    }

    private bool Save(EditorWindow editor)
    {
        EditSession session = editor.Session;
        if (Blocked(editor, "save")) return false;
        if (session.Document.FilePath is not { } path) return SaveAs(editor);
        if (session.IsDirty && !session.OverwriteConfirmed)
        {
            string packaged = IsUnder(path, AppContext.BaseDirectory) ? "This is a copy shipped with the designer.\n" : "";
            string question = $"Overwrite this file?\n{path}\n{packaged}Save As keeps the original.";
            if (MsgBox.MessageBox(DeskTop!, question, (ushort)(MsgBox.mfConfirmation | MsgBox.mfOKCancel)) != Tv.cmOK) return false;
            session.OverwriteConfirmed = true;
        }
        try
        {
            bool changed = session.IsDirty;
            session.Document.Save();
            editor.DocumentChanged();
            editor.SetStatus(changed ? $"Saved: {path}" : "No changes to save.");
            return true;
        }
        catch (StyledThemeDocumentException ex)
        {
            Error(ex, "Not saved");
            return false;
        }
    }

    private bool SaveAs(EditorWindow editor)
    {
        if (Blocked(editor, "save")) return false;
        StyledThemeDocument document = editor.Session.Document;
        // An opened theme's own folder, unless that is the copy shipped with the designer.
        string folder = document.FilePath is { } path && !IsUnder(path, AppContext.BaseDirectory)
            ? document.ThemesDirectory ?? _saveFolder
            : _saveFolder;
        var dialog = new SaveAsDialog(document, folder);
        bool saved;
        try
        {
            DeskTop!.ExecView(dialog);
            saved = dialog.Saved;
        }
        finally { dialog.ShutDown(); }
        if (!saved) return false;
        editor.Session.OverwriteConfirmed = true;
        _folder = _saveFolder = document.ThemesDirectory ?? _saveFolder;
        editor.DocumentChanged();
        editor.SetStatus($"Saved: {document.FilePath}");
        return true;
    }

    private bool ConfirmLoss(EditorWindow? editor)
    {
        if (editor == null || !editor.Session.IsDirty || DeskTop == null) return true;
        return UnsavedDialog.Ask(DeskTop, editor.Session.Document.Name) switch
        {
            UnsavedChoice.Save => Save(editor),
            UnsavedChoice.Discard => true,
            _ => false,
        };
    }

    private void ChangeParent(EditorWindow editor)
    {
        StyledThemeDocument document = editor.Session.Document;
        ParentDialog dialog;
        try
        {
            dialog = new ParentDialog(ParentChoices.List(document.ThemesDirectory, document.Id), document.BaseThemeId);
        }
        catch (StyledThemeDocumentException ex)
        {
            Error(ex);
            return;
        }
        string? chosen;
        try { chosen = DeskTop!.ExecView(dialog) == Tv.cmOK ? dialog.Result : null; }
        finally { dialog.ShutDown(); }
        if (chosen == null || chosen == document.BaseThemeId) return;

        if (editor.Session.IsDirty)
        {
            switch (UnsavedDialog.Ask(DeskTop!, document.Name))
            {
                case UnsavedChoice.Cancel: return;
                case UnsavedChoice.Discard: editor.Session.Revert(); break;
                case UnsavedChoice.Save when !Save(editor): return;
            }
        }
        try
        {
            document.SetBaseTheme(chosen);
            editor.SetStatus($"Parent: {chosen}. Not saved yet.");
        }
        catch (StyledThemeDocumentException ex)
        {
            Error(ex, "The parent was not changed");
        }
        editor.DocumentChanged();
    }

    private void RevertAll(EditorWindow editor)
    {
        if (!editor.Session.IsDirty) return;
        const string question = "Discard every change since the theme was last saved?";
        if (MsgBox.MessageBox(DeskTop!, question, (ushort)(MsgBox.mfConfirmation | MsgBox.mfOKCancel)) != Tv.cmOK) return;
        editor.Session.Revert();
        editor.DocumentChanged();
        editor.SetStatus("Reverted.");
    }

    // ── Preview ──────────────────────────────────────────────────────────────

    private void ShowPreview(EditorWindow editor)
    {
        if (Blocked(editor, "preview")) return;
        StyledThemeDocument document = editor.Session.Document;
        if (editor.Session.IsDirty && (!SaveForPreviewDialog.Ask(DeskTop!) || !Save(editor))) return;

        _live.Close(); // this one changes the whole designer
        PresentationThemeResult result = _preview.Show(document);
        editor.SetStatus(result.Message);
        if (!result.Success)
        {
            Error(result.Message);
            return;
        }
        bool logo = document.GetProperty(ThemeProperties.LogoPathKey).Value != null;
        if (_previewWindow is { } shown && shown.title == $"Preview - {document.Name}" && shown.HasLogo == logo)
        {
            if (shown.IsMinimized) shown.Restore();
            else shown.Select();
            return;
        }
        ReplacePreviewWindow(document.Name, logo);
    }

    private void ReplacePreviewWindow(string name, bool withLogo)
    {
        PreviewWindow? old = _previewWindow;
        _previewWindow = null; // the old window's close callback must not restore the editor's look
        if (old != null)
        {
            DeskTop!.Remove(old);
            old.ShutDown();
        }
        PreviewWindow window;
        PreviewWindow? self = null;
        try
        {
            window = new PreviewWindow(name, () => PreviewClosed(self), _preview.StagingDirectory, withLogo);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _preview.Restore();
            Error($"The preview window could not be created: {ex.Message}");
            return;
        }
        self = window;
        _previewWindow = window;
        TPoint desk = DeskTop!.size;
        window.MoveTo(Math.Max(0, desk.x - window.size.x - 1), Math.Max(0, desk.y - window.size.y - 1));
        DeskTop.Insert(window);
    }

    private void PreviewClosed(PreviewWindow? window)
    {
        if (window == null || !ReferenceEquals(window, _previewWindow)) return;
        _previewWindow = null;
        if (!_shuttingDown) _preview.Restore();
    }

    // F8 ends whichever preview there is. The live one changed no theme, so there is no look to put back.
    private void ClosePreview()
    {
        if (_previewWindow is { } window) window.Close();
        else if (_live.Window != null) _live.Close();
        else _preview.Restore();
    }

    // TV20-R2c: what the live preview actually renders with. Read only: nothing is edited, marked or saved.
    private void ShowTypography()
    {
        if (_live.Window is not { } window || _live.Diagnostics is not { } diagnostics)
        {
            MsgBox.MessageBox(DeskTop!, "Open the live preview (F9) first: the typography details are what it renders with.",
                (ushort)(MsgBox.mfInformation | MsgBox.mfOKButton));
            return;
        }
        var dialog = new TypographyDialog(DeskTop!.size, diagnostics, window.StateText);
        if (Editor is { } editor) dialog.CentreOver(editor);
        try { DeskTop!.ExecView(dialog); }
        finally { dialog.ShutDown(); }
    }

    private void ShowLive(EditorWindow editor)
    {
        // The whole designer in the saved theme would say nothing about the unsaved one beside it.
        _previewWindow?.Close();
        try { _live.Show(DeskTop!, editor); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error($"The live preview could not be created: {ex.Message}");
        }
    }

    private void SetLook(string id)
    {
        if (_previewWindow is { } window) window.Close();
        PresentationThemeResult result = _preview.SetEditorLook(id);
        if (result.Success) Editor?.SetStatus(result.Message);
        else Error(result.Message);
    }

    // ── Reporting ────────────────────────────────────────────────────────────

    private bool Blocked(EditorWindow editor, string action)
    {
        if (!editor.Session.HasErrors) return false;
        Error($"Cannot {action} while there are errors:\n"
              + string.Join("\n", editor.Session.Problems.Where(p => p.IsError).Take(4).Select(p => p.Text)));
        return true;
    }

    private void Error(StyledThemeDocumentException exception, string? heading = null) =>
        Error((heading == null ? "" : heading + ":\n") + string.Join("\n", exception.Errors.Take(6)));

    private void Error(string message) =>
        MsgBox.MessageBox(DeskTop!, message, (ushort)(MsgBox.mfError | MsgBox.mfOKButton));

    private void SetThemeCommands(bool enabled)
    {
        // A modal loop restores the command set when it ends, so compare with what is in force, not only what was set.
        if (_themeCommands == enabled && CommandEnabled(Cmd.Save) == enabled) return;
        _themeCommands = enabled;
        foreach (ushort command in Cmd.NeedTheme)
        {
            if (enabled) EnableCommand(command);
            else DisableCommand(command);
        }
    }

    private void SetHistoryCommands()
    {
        Enable(Cmd.Undo, Editor?.Session.CanUndo == true);
        Enable(Cmd.Redo, Editor?.Session.CanRedo == true);

        static void Enable(ushort command, bool enabled)
        {
            if (CommandEnabled(command) == enabled) return;
            if (enabled) EnableCommand(command);
            else DisableCommand(command);
        }
    }

    private static bool IsUnder(string path, string directory) =>
        path.StartsWith(Path.GetFullPath(directory),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static TMenuItem Chain(params TMenuItem[] items)
    {
        for (int i = 0; i + 1 < items.Length; i++) items[i].Next = items[i + 1];
        return items[0];
    }
}
