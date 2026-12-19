using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Designer;
using TSharpVision.DialogDesigner.Document;
using TSharpVision.DialogDesigner.Editing;
using TSharpVision.DialogDesigner.Generation;
using TSharpVision.DialogDesigner.Io;
using TSharpVision.DialogDesigner.Metadata;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.DialogDesigner.Properties;
using TSharpVision.DialogDesigner.Workspace;
using TSharpVision.ResourceCompiler;

namespace TSharpVision.DialogDesigner;

/// <summary>
/// The designer application: one open resource script (<see cref="DesignDocumentSession"/>)
/// shown in a resource explorer, a design window for dialogs, editor windows for menu bars,
/// status lines and string tables, and the toolbox. All edits go through
/// <see cref="DocumentEditor"/>, so they are undoable and mark the script as changed.
/// </summary>
public class DialogDesignerApp : TApplication
{
    private readonly ToolPaletteController _palette = new();
    private readonly DesignSurfaceController _surface;
    private readonly ToolDragTracker _drag;
    private readonly TryMode _try;
    private readonly Dictionary<string, ResourceListWindow> _listWindows = new();
    private ResourceExplorerWindow _explorer;
    private string _lastHint;

    public DesignDocumentSession Session { get; private set; }
    internal DocumentEditor Editor { get; private set; }

    internal DesignSurfaceController Controller => _surface;
    internal ToolPaletteController PaletteController => _palette;
    internal ToolDragTracker DragTracker => _drag;
    internal TryMode TryMode => _try;
    internal ResourceExplorerWindow Explorer => _explorer?.owner != null ? _explorer : null;
    internal IReadOnlyDictionary<string, ResourceListWindow> ListWindows => _listWindows;

    /// <summary>The document being edited.</summary>
    public DesignDocument CurrentDocument => Session.Document;

    /// <summary>True when the script has changes that are not saved.</summary>
    public bool IsModified => Session.IsDirty;

    /// <summary>Shows a message box; tests replace it to answer prompts without a screen.</summary>
    internal Func<string, ushort, ushort> MessageBoxHandler { get; set; }

    /// <summary>Asks for a file name; tests replace it.</summary>
    internal Func<string, string, bool, string> FileNameHandler { get; set; }

    /// <summary>Last message shown with <see cref="ShowMessage"/> (status and tests).</summary>
    internal string LastMessage { get; private set; }

    public DialogDesignerApp() : this(null) { }

    /// <summary>Starts the designer with the script at <paramref name="path"/> open, or a new script.</summary>
    public DialogDesignerApp(string path) : base()
    {
        MessageBoxHandler = (text, options) => MsgBox.MessageBox(DeskTop, text, options);
        FileNameHandler = (wildCard, title, open) => ChoiceDialogs.AskFileName(this, wildCard, title, open);

        _surface = new DesignSurfaceController
        {
            EditControlRequested = EditControl,
            ReportError = message => ShowMessage(message, MsgBox.mfError | MsgBox.mfOKButton),
        };
        _drag = new ToolDragTracker(_surface);
        _try = new TryMode(this, CommandName);
        _palette.DragRequested = (tool, mouseDown, source) =>
        {
            // Click to pick the control up, click in the dialog to put it down.
            while (DeskTop != null)
            {
                var result = _drag.Track(tool, mouseDown, source, DeskTop);
                if (result != ToolDropResult.Outside || _drag.LastClick is not { } click) return;
                var cell = _palette.Palette?.Hosts.FirstOrDefault(h => h.MouseInView(click.mouse.where));
                if (cell == null) return;   // a click anywhere else just drops the control
                if (cell == source)
                {
                    // The second click of a double click on the cell: place at a free spot.
                    if (click.mouse.doubleClick && _surface.IsOpen)
                    {
                        _surface.PlaceAtFreeSpot(tool);
                        _surface.Surface.Select();
                    }
                    return;   // a later click on the same cell puts the control back
                }
                // A click on another cell picks that control instead.
                tool = cell.Tool;
                mouseDown = click;
                source = cell;
            }
        };

        DesignDocumentSession session = null;
        string error = null;
        if (!string.IsNullOrEmpty(path))
        {
            try
            {
                session = File.Exists(path) ? DesignDocumentSession.Open(path) : null;
                if (session == null) error = $"The file '{path}' does not exist.";
            }
            catch (Exception ex) when (IsDocumentError(ex))
            {
                error = DescribeLoadError(path, ex);
            }
        }
        SetSession(session ?? DesignDocumentSession.CreateNew());
        OpenStartupWorkspace();
        if (error != null) ShowMessage(error, MsgBox.mfError | MsgBox.mfOKButton);
    }

    public override TMenuBar InitMenuBar(TRect r) => DialogDesignerMenuBuilder.BuildMenuBar(r);

    public override TStatusLine InitStatusLine(TRect r) => DialogDesignerMenuBuilder.BuildStatusLine(r, ContextHint);

    // ── Session and windows ───────────────────────────────────────────────

    private void SetSession(DesignDocumentSession session)
    {
        CloseDocumentWindows();
        Session = session;
        Editor = new DocumentEditor(session) { Numbering = _numbering };
    }

    // Options, Constant numbering: a preference of this run, for every document opened in it.
    private ConstantNumbering _numbering = ConstantNumbering.Default;

    /// <summary>Where automatic numbering of new commands and help contexts starts.</summary>
    internal ConstantNumbering Numbering
    {
        get => _numbering;
        set
        {
            _numbering = value ?? ConstantNumbering.Default;
            if (Editor != null) Editor.Numbering = _numbering;
        }
    }

    /// <summary>
    /// Options, Constant numbering: the first command and help-context values New Constant
    /// proposes. Kept for this run only; the script is not changed.
    /// </summary>
    internal void EditNumbering()
    {
        string cmd = _numbering.StartFor(ConstantCategory.Command).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string help = _numbering.StartFor(ConstantCategory.HelpContext).ToString(System.Globalization.CultureInfo.InvariantCulture);
        Func<string, (bool, string, string)> Start(ConstantCategory category) => text =>
        {
            var (ok, v, error) = PropertyParsers.OptionalLong(text);
            if (!ok) return (false, null, error);
            if (v == null) return (true, string.Empty, null);   // empty: the default
            string problem = ConstantRules.CheckStart(category, v.Value);
            return problem == null ? (true, v.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), null) : (false, null, problem);
        };
        var sheet = new PropertySheet("Constant Numbering");
        sheet.Text("First ~c~ommand", () => cmd, PropertyParsers.Setter(Start(ConstantCategory.Command), v => cmd = v), 8);
        sheet.Text("First ~h~elp context", () => help, PropertyParsers.Setter(Start(ConstantCategory.HelpContext), v => help = v), 8);
        if (!PropertyDialog.Run(this, sheet)) return;
        int? Parse(string s) => string.IsNullOrEmpty(s) ? null : int.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
        Numbering = new ConstantNumbering(Parse(cmd), Parse(help));
        ShowMessage($"New commands are numbered from {Numbering.StartFor(ConstantCategory.Command)}, help contexts from " +
                    $"{Numbering.StartFor(ConstantCategory.HelpContext)}, skipping reserved, framework and script values.\n\n" +
                    "The designer cannot see constants defined elsewhere in the application. This setting is kept until the designer closes.",
                    MsgBox.mfInformation | MsgBox.mfOKButton);
    }

    private void CloseDocumentWindows()
    {
        _surface.Detach();
        foreach (var w in _listWindows.Values.ToList())
            if (w.owner != null) w.Close();
        _listWindows.Clear();
        if (_explorer?.owner != null) _explorer.Close();
        _explorer = null;
    }

    /// <summary>
    /// The startup arrangement (<see cref="WorkspaceLayout"/>): the explorer across the bottom,
    /// the toolbox on the left and the first dialog in the design window in the middle. The
    /// design window is the active window; the window order, top first, is design window,
    /// toolbox, explorer, so where the desktop is too small the explorer is what is covered.
    /// </summary>
    private void OpenStartupWorkspace()
    {
        ShowExplorer();
        var first = Session.Document.Resources.FirstOrDefault();
        if (first != null) OpenResource(first.Id);
        if (first is DesignDialogData) _palette.Open(this, focus: false);
        if (_surface.IsOpen) _surface.Surface.Select();
        else _explorer?.Select();
    }

    internal void ShowExplorer()
    {
        if (DeskTop == null) return;
        if (_explorer?.owner != null)
        {
            _explorer.Select();
            return;
        }
        var win = new ResourceExplorerWindow(WorkspaceLayout.For(DeskTop.GetExtent()).Explorer, Session)
        {
            OpenRequested = OpenResource,
        };
        if (ValidView(win) is ResourceExplorerWindow valid)
        {
            DeskTop.Insert(valid);
            _explorer = valid;
        }
    }

    /// <summary>Opens a resource: dialogs in the design window, others in an entry editor.</summary>
    internal void OpenResource(string resourceId)
    {
        var resource = Session.Document.FindResource(resourceId);
        switch (resource)
        {
            case null:
                return;
            case DesignDialogData:
                _surface.Open(Editor, resourceId, this);
                if (_surface.IsOpen) _surface.Surface.helpCtx = DialogDesignerMenuBuilder.HcSurface;
                break;
            default:
                if (_listWindows.TryGetValue(resourceId, out var existing) && existing.owner != null)
                {
                    existing.Select();
                    break;
                }
                var desk = DeskTop.GetExtent();
                var bounds = new TRect(2, 1, Math.Min(desk.b.x, 74), Math.Min(desk.b.y, 18));
                var win = new ResourceListWindow(bounds, Editor, resourceId, this) { helpCtx = DialogDesignerMenuBuilder.HcList };
                if (ValidView(win) is ResourceListWindow valid)
                {
                    DeskTop.Insert(valid);
                    _listWindows[resourceId] = valid;
                }
                break;
        }
        _explorer?.SelectResource(resourceId);
    }

    // ── Events ────────────────────────────────────────────────────────────

    public override void HandleEvent(ref TEvent ev)
    {
        // While a menu bar or status line is tried, its commands (cmQuit included, which the
        // program hands to the application even during a modal loop) are only reported.
        if (_try is { IsActive: true } && ev.What == Events.evCommand)
        {
            _try.Report(ev.message.command);
            ClearEvent(ref ev);
            return;
        }
        base.HandleEvent(ref ev);
        if (ev.What != Events.evCommand) return;
        if (Execute(ev.message.command)) ClearEvent(ref ev);
    }

    /// <summary>Carries out a designer command; false when the command is not the designer's.</summary>
    internal bool Execute(ushort command)
    {
        switch (command)
        {
            // File
            case Cmd.NewDocument:   NewDocument(); return true;
            case Cmd.Open:          OpenDocument(); return true;
            case Cmd.ImportSvd:     ImportSvd(); return true;
            case Cmd.Save:          Save(); return true;
            case Cmd.SaveAs:        SaveAs(); return true;
            case Cmd.Reload:        Reload(); return true;
            case Cmd.CloseDocument: CloseDocument(); return true;
            case Cmd.ChangeDir:     ChangeDir(); return true;

            // Edit
            case Cmd.Undo:             Session.Undo(); return true;
            case Cmd.Redo:             Session.Redo(); return true;
            case Cmd.EditSelected:     EditSelected(); return true;
            case Cmd.DialogParameters: EditDialogParameters(); return true;
            case Cmd.SelectAll:        _surface.SelectAll(); return true;
            case Cmd.DeleteSelected:   _surface.DeleteSelected(); return true;
            case Cmd.CopySelected:     _surface.DuplicateSelected(); return true;
            case Cmd.SelectNext:       _surface.CycleSelection(true); return true;
            case Cmd.SelectPrevious:   _surface.CycleSelection(false); return true;
            case Cmd.Constants:        EditConstants(); return true;

            // Resource
            case Cmd.NewResource:
            {
                var kind = ChoiceDialogs.AskResourceKind(this);
                if (kind.HasValue) AddResource(kind.Value);
                return true;
            }
            case Cmd.NewDialog:         AddResource(DesignResourceKind.Dialog); return true;
            case Cmd.NewMenu:           AddResource(DesignResourceKind.Menu); return true;
            case Cmd.NewStatusLine:     AddResource(DesignResourceKind.StatusBar); return true;
            case Cmd.NewStringTable:    AddResource(DesignResourceKind.Strings); return true;
            case Cmd.OpenResource:      WithExplorerSelection(OpenResource); return true;
            case Cmd.RenameResource:    WithExplorerSelection(RenameResource); return true;
            case Cmd.DuplicateResource: WithExplorerSelection(DuplicateResource); return true;
            case Cmd.DeleteResource:    WithExplorerSelection(DeleteResource); return true;

            // Operations
            case Cmd.Try:              TryResource(); return true;
            case Cmd.Order:            EditOrder(); return true;
            case Cmd.CompileResources: CompileResources(); return true;
            case Cmd.CheckDocument:    CheckDocument(); return true;
            case Cmd.ViewSource:       ViewSource(); return true;
            case Cmd.GenerateCSharp:   GenerateCSharp(); return true;

            // Options
            case Cmd.Backups:
            {
                var backup = ChoiceDialogs.AskPreferences(this, Session.CreateBackup);
                if (backup.HasValue) Session.CreateBackup = backup.Value;
                return true;
            }
            case Cmd.ConstantNumbering: EditNumbering(); return true;

            // Window
            case Cmd.ResourceExplorer: ShowExplorer(); return true;
            case Cmd.ShowToolPalette:  _palette.Open(this); return true;
            case Cmd.DesignWindow:
                if (_surface.IsOpen) _surface.Surface.Select();
                else WithExplorerSelection(OpenResource);
                return true;

            // Help
            case Cmd.HelpKeys: ShowHelp(); return true;
            case Cmd.About:
                ShowMessage(CommandLine.ProductName + " " + CommandLine.ToolVersion() +
                            "\n\nVisual editor for .trc resource scripts (" + CommandLine.CommandName + ").",
                            MsgBox.mfInformation | MsgBox.mfOKButton);
                return true;
        }

        if (command is >= Cmd.AddStaticText and <= Cmd.AddLabel)
        {
            ChooseTool(command);
            return true;
        }
        return false;
    }

    // ── File ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Asks what to do with unsaved changes. True when it is fine to go on (saved,
    /// discarded or nothing to save); false when the user cancelled or saving failed.
    /// </summary>
    internal bool ConfirmDiscard()
    {
        if (!Session.IsDirty) return true;
        string name = Session.IsUntitled ? "The new script" : Path.GetFileName(Session.FilePath);
        ushort answer = ShowMessage($"{name} has unsaved changes. Save them?",
                                    MsgBox.mfConfirmation | MsgBox.mfYesNoCancel);
        return answer switch
        {
            Views.cmYes => Save(),
            Views.cmNo  => true,
            _           => false,
        };
    }

    public override bool Valid(ushort command)
    {
        if (command == Views.cmQuit && !ConfirmDiscard()) return false;
        return base.Valid(command);
    }

    internal void NewDocument()
    {
        if (!ConfirmDiscard()) return;
        SetSession(DesignDocumentSession.CreateNew());
        OpenStartupWorkspace();
    }

    internal void CloseDocument()
    {
        if (!ConfirmDiscard()) return;
        SetSession(DesignDocumentSession.CreateEmpty());
        ShowExplorer();
    }

    internal void OpenDocument()
    {
        if (!ConfirmDiscard()) return;
        string path = FileNameHandler("*.trc", "Open Resource Script", true);
        if (path != null) OpenFile(path);
    }

    /// <summary>Opens <paramref name="path"/>; on failure the current script stays open.</summary>
    internal bool OpenFile(string path)
    {
        try
        {
            var session = DesignDocumentSession.Open(path);
            SetSession(session);
            OpenStartupWorkspace();
            return true;
        }
        catch (Exception ex) when (IsDocumentError(ex))
        {
            ShowMessage(DescribeLoadError(path, ex), MsgBox.mfError | MsgBox.mfOKButton);
            return false;
        }
    }

    internal void ImportSvd()
    {
        if (!ConfirmDiscard()) return;
        string path = FileNameHandler("*.svd", "Import Dialog", true);
        if (path == null) return;
        try
        {
            var doc = LegacySvdImporter.Import(path);
            SetSession(DesignDocumentSession.CreateFrom(doc));
            OpenStartupWorkspace();
        }
        catch (Exception ex) when (ex is DesignDocumentFormatException or IOException or UnauthorizedAccessException)
        {
            ShowMessage($"Cannot import '{path}': {ex.Message}", MsgBox.mfError | MsgBox.mfOKButton);
        }
    }

    /// <summary>Saves to the current file (asks for a name when there is none). True when saved.</summary>
    internal bool Save()
    {
        if (Session.IsUntitled) return SaveAs();
        return TrySave(() => Session.Save(), Session.FilePath);
    }

    /// <summary>Asks for a name and saves there; an existing file is replaced only after confirmation.</summary>
    internal bool SaveAs()
    {
        string path = FileNameHandler("*.trc", "Save Resource Script As", false);
        if (path == null) return false;
        if (string.IsNullOrEmpty(Path.GetExtension(path))) path += ".trc";
        bool overwrite = false;
        if (File.Exists(path))
        {
            if (ShowMessage($"'{Path.GetFileName(path)}' already exists. Replace it?",
                            MsgBox.mfConfirmation | MsgBox.mfYesButton | MsgBox.mfNoButton) != Views.cmYes)
                return false;
            overwrite = true;
        }
        return TrySave(() => Session.SaveAs(path, overwrite), path);
    }

    private bool TrySave(Action save, string path)
    {
        try
        {
            save();
            _explorer?.Refresh();
            return true;
        }
        catch (TrcWriteException ex)
        {
            ShowMessage("The script was not saved: " + ex.Message, MsgBox.mfError | MsgBox.mfOKButton);
        }
        catch (Exception ex) when (ex is SafeFileWriteException or IOException or UnauthorizedAccessException)
        {
            ShowMessage($"Cannot save '{path}': {ex.Message}", MsgBox.mfError | MsgBox.mfOKButton);
        }
        return false;
    }

    internal void Reload()
    {
        if (Session.IsUntitled) return;
        if (Session.IsDirty
            && ShowMessage("Discard the unsaved changes and read the file again?",
                           MsgBox.mfConfirmation | MsgBox.mfYesButton | MsgBox.mfNoButton) != Views.cmYes)
            return;
        try
        {
            Session.Reload();
            _surface.Rebuild();
        }
        catch (Exception ex) when (IsDocumentError(ex))
        {
            ShowMessage(DescribeLoadError(Session.FilePath, ex), MsgBox.mfError | MsgBox.mfOKButton);
        }
    }

    private void ChangeDir()
    {
        var dlg = new TChDirDialog(ChDirDialogOptions.cdNormal, 0);
        if (ValidView(dlg) != null) DeskTop.ExecView(dlg);
    }

    private static bool IsDocumentError(Exception ex)
        => ex is TrcLoadException or IOException or UnauthorizedAccessException;

    private static string DescribeLoadError(string path, Exception ex)
    {
        string text = $"Cannot open '{path}': {ex.Message}";
        if (ex is TrcLoadException load && load.Diagnostics.Count > 0)
        {
            var d = load.Diagnostics[0];
            text += $"\n{d.Line}:{d.Column} {d.Message}";
        }
        return text;
    }

    // ── Resources ─────────────────────────────────────────────────────────

    private void WithExplorerSelection(Action<string> action)
    {
        string id = Explorer?.SelectedResourceId;
        if (id != null) action(id);
    }

    internal string AddResource(DesignResourceKind kind)
    {
        try
        {
            string id = Editor.AddResource(kind);
            ShowExplorer();
            OpenResource(id);
            return id;
        }
        catch (DesignEditException ex)
        {
            ShowMessage(ex.Message, MsgBox.mfError | MsgBox.mfOKButton);
            return null;
        }
    }

    internal void RenameResource(string resourceId)
    {
        var resource = Session.Document.FindResource(resourceId);
        if (resource == null) return;
        var (code, value) = MsgBox.InputBox(DeskTop, "Rename Resource", "~N~ew name", resource.Key, 64);
        if (code != Views.cmOK || value == resource.Key) return;
        try
        {
            Editor.RenameResource(resourceId, value.Trim());
        }
        catch (DesignEditException ex)
        {
            ShowMessage(ex.Message, MsgBox.mfError | MsgBox.mfOKButton);
        }
    }

    internal void DuplicateResource(string resourceId)
    {
        string copy = Editor.DuplicateResource(resourceId);
        _explorer?.SelectResource(copy);
    }

    internal void DeleteResource(string resourceId)
    {
        var resource = Session.Document.FindResource(resourceId);
        if (resource == null) return;
        if (ShowMessage($"Delete the {DesignResource.KindDisplayName(resource.Kind).ToLowerInvariant()} \"{resource.Key}\"?\n(Undo restores it.)",
                        MsgBox.mfConfirmation | MsgBox.mfYesButton | MsgBox.mfNoButton) != Views.cmYes)
            return;
        Editor.DeleteResource(resourceId);
    }

    // ── Editing ───────────────────────────────────────────────────────────

    private void EditSelected()
    {
        switch (DeskTop?.current)
        {
            case DesignSurfaceWindow:
                if (_surface.HasSelection) _surface.EditSelected();
                else EditDialogParameters();
                break;
            case ResourceListWindow list:
                list.Execute(ResourceListWindow.CmEditRow);
                break;
            case ResourceExplorerWindow:
                WithExplorerSelection(OpenResource);
                break;
            default:
                if (_surface.HasSelection) _surface.EditSelected();
                break;
        }
    }

    internal void EditControl(string dialogId, string controlId)
    {
        var dialog = Editor.Dialog(dialogId);
        var control = dialog?.FindControl(controlId);
        if (control == null) return;
        var copy = control.Clone();
        // Constants created with the pickers are staged; Cancel drops them, OK commits them
        // with the control as one undo step.
        var stage = new ConstantStage(Editor);
        if (!PropertyDialog.Run(this, PropertySheets.ForControl(copy, dialog, stage, IdentifiersFor(stage)))) return;
        try
        {
            Editor.UpdateControl(dialogId, copy, stage);
        }
        catch (DesignEditException ex)
        {
            ShowMessage(ex.Message, MsgBox.mfError | MsgBox.mfOKButton);
        }
    }

    internal void EditDialogParameters()
    {
        string id = _surface.DialogId;
        var dialog = id == null ? null : Editor.Dialog(id);
        if (dialog == null) return;
        var copy = (DesignDialogData)dialog.Clone();
        var stage = new ConstantStage(Editor);
        if (!PropertyDialog.Run(this, PropertySheets.ForDialog(copy, stage, IdentifiersFor(stage)))) return;
        foreach (var c in copy.Controls)
            c.Bounds = Geometry.Clamped(c.Bounds, copy.Width, copy.Height);
        try
        {
            Editor.ReplaceResource(copy, "Dialog Parameters", stage: stage);
        }
        catch (DesignEditException ex)
        {
            ShowMessage(ex.Message, MsgBox.mfError | MsgBox.mfOKButton);
        }
    }

    /// <summary>
    /// The identifier pickers of one property dialog: the Constants Manager in pick mode on
    /// <paramref name="stage"/>, so a constant created there stays provisional until the
    /// property dialog is confirmed.
    /// </summary>
    internal IdentifierServices IdentifiersFor(ConstantStage stage) => new()
    {
        Pick = (app, category, current) => ConstantsDialog.Pick(app, Editor, category, current, stage: stage),
    };

    private void EditConstants() => ConstantsDialog.Manage(this, Editor);

    // ── C# identifiers ────────────────────────────────────────────────────

    private readonly Dictionary<string, CSharpGeneratorSettings> _generatorSettings = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The generator settings of the current script (defaults until changed in this session).</summary>
    internal CSharpGeneratorSettings GeneratorSettings
    {
        get => _generatorSettings.TryGetValue(Session.FilePath ?? string.Empty, out var s)
            ? s with { NewLine = Session.Source.Style.NewLine }
            : CSharpGeneratorSettings.DefaultFor(Session.FilePath, Session.Source.Style.NewLine);
        set => _generatorSettings[Session.FilePath ?? string.Empty] = value;
    }

    /// <summary>
    /// Operations, Generate C# identifiers: asks for the namespace, class and file, then
    /// writes the file safely. An existing different file is replaced only after a
    /// confirmation; the script is not changed.
    /// </summary>
    internal void GenerateCSharp()
    {
        var settings = GeneratorSettings;
        string ns = settings.Namespace, cls = settings.ClassName, output = settings.OutputPath;
        var sheet = new PropertySheet("Generate C# Identifiers");
        sheet.Text("~N~amespace", () => ns, PropertyParsers.Setter<string>(t =>
        {
            var p = CSharpIdentifierGenerator.CheckSettings(settings with { Namespace = t.Trim(), ClassName = "Ids", OutputPath = "x" });
            return p.Count == 0 ? (true, t.Trim(), null) : (false, null, p[0]);
        }, v => ns = v), 128);
        sheet.Text("~C~lass name", () => cls, PropertyParsers.Setter<string>(t =>
        {
            var p = CSharpIdentifierGenerator.CheckSettings(settings with { Namespace = "N", ClassName = t.Trim(), OutputPath = "x" });
            return p.Count == 0 ? (true, t.Trim(), null) : (false, null, p[0]);
        }, v => cls = v), 64);
        sheet.Text("~O~utput file", () => output, PropertyParsers.Setter<string>(t =>
            string.IsNullOrWhiteSpace(t) ? (false, null, "is required") : (true, t.Trim(), null), v => output = v), 260);
        if (!PropertyDialog.Run(this, sheet)) return;

        settings = settings with { Namespace = ns, ClassName = cls, OutputPath = output };
        GeneratorSettings = settings;
        string path = CSharpIdentifierGenerator.ResolveOutputPath(output, Session.FilePath);
        string text;
        try
        {
            text = CSharpIdentifierGenerator.Generate(Session.Document, settings,
                Session.IsUntitled ? null : Path.GetFileName(Session.FilePath));
        }
        catch (CSharpGenerationException ex)
        {
            ShowMessage(ex.Message, MsgBox.mfError | MsgBox.mfOKButton);
            return;
        }

        try
        {
            var outcome = CSharpIdentifierGenerator.Write(path, text, overwrite: false);
            if (outcome == CSharpWriteOutcome.NeedsConfirmation)
            {
                if (ShowMessage($"'{Path.GetFileName(path)}' already exists with other content. Replace it?",
                                MsgBox.mfConfirmation | MsgBox.mfYesButton | MsgBox.mfNoButton) != Views.cmYes)
                {
                    ShowMessage("Nothing was written.", MsgBox.mfInformation | MsgBox.mfOKButton);
                    return;
                }
                outcome = CSharpIdentifierGenerator.Write(path, text, overwrite: true);
            }
            ShowMessage(outcome == CSharpWriteOutcome.Unchanged
                            ? $"'{path}' is up to date; it was not rewritten."
                            : $"Wrote the identifiers to '{path}'.",
                        MsgBox.mfInformation | MsgBox.mfOKButton);
        }
        catch (SafeFileWriteException ex)
        {
            ShowMessage("The C# file was not written: " + ex.Message, MsgBox.mfError | MsgBox.mfOKButton);
        }
    }

    private void EditOrder()
    {
        string id = _surface.DialogId;
        var dialog = id == null ? null : Editor.Dialog(id);
        if (dialog == null) return;
        var dlg = new TabOrderDialog(dialog.Controls.Select(c => (c.Id, Describe(c))));
        if (ValidView(dlg) == null || DeskTop.ExecView(dlg) != Views.cmOK) return;
        Editor.SetTabOrder(id, dlg.Order);
    }

    private static string Describe(DesignControlData c)
    {
        string text = c switch
        {
            DesignLabelData l       => l.Text,
            DesignStaticTextData s  => s.Text,
            DesignButtonData b      => b.Text,
            DesignClusterData cl    => cl.Items.FirstOrDefault(),
            _                       => null,
        };
        string name = string.IsNullOrEmpty(c.Name) ? DocumentEditor.DisplayName(c.ControlType) : c.Name;
        return string.IsNullOrEmpty(text) ? name : $"{name}  \"{text.Replace("~", string.Empty)}\"";
    }

    private void ChooseTool(ushort command)
    {
        var tool = command switch
        {
            Cmd.AddStaticText      => DesignerTools.Find(DesignControlType.StaticText),
            Cmd.AddInputLine       => DesignerTools.Find(DesignControlType.InputLine),
            Cmd.AddInputLongint    => DesignerTools.Find(DesignControlType.InputLongint),
            Cmd.AddButton          => DesignerTools.Find(DesignControlType.Button),
            Cmd.AddCheckBoxes      => DesignerTools.Find(DesignControlType.CheckBoxes),
            Cmd.AddMultiCheckBoxes => DesignerTools.Find(DesignControlType.MultiCheckBoxes),
            Cmd.AddRadioButtons    => DesignerTools.Find(DesignControlType.RadioButtons),
            Cmd.AddListBox         => DesignerTools.Find(DesignControlType.ListBox),
            Cmd.AddMemo            => DesignerTools.Find(DesignControlType.Memo),
            Cmd.AddHScrollBar      => DesignerTools.Find(DesignControlType.ScrollBar, DesignScrollBarOrientation.Horizontal),
            Cmd.AddVScrollBar      => DesignerTools.Find(DesignControlType.ScrollBar, DesignScrollBarOrientation.Vertical),
            _                      => DesignerTools.Find(DesignControlType.Label),
        };
        if (!_surface.IsOpen) return;
        // Keyboard users get the control right away; it can then be moved with the arrows.
        _surface.PlaceAtFreeSpot(tool);
        _surface.Surface.Select();
    }

    // ── Operations ────────────────────────────────────────────────────────

    /// <summary>The resource "Try" runs: the active design or entry window, else the explorer selection.</summary>
    internal DesignResource TryTarget()
    {
        string id = DeskTop?.current switch
        {
            DesignSurfaceWindow => _surface.DialogId,
            ResourceListWindow list => list.ResourceId,
            _ => Explorer?.SelectedResourceId ?? _surface.DialogId,
        };
        var r = id == null ? null : Session.Document.FindResource(id);
        return r is DesignStringTableData ? null : r;
    }

    private void TryResource()
    {
        if (_try.IsActive) return;   // no Try inside Try
        var target = TryTarget();
        if (target == null) return;
        string text;
        try
        {
            text = Session.RenderText();
        }
        catch (TrcWriteException ex)
        {
            ShowMessage(ex.Message, MsgBox.mfError | MsgBox.mfOKButton);
            return;
        }
        var loaded = RuntimePreview.Load(text, target.Key);
        if (!loaded.Success)
        {
            ShowDiagnostics(loaded.Error, loaded.Diagnostics);
            return;
        }
        switch (loaded.View)
        {
            case TDialog dialog:
                RuntimePreview.RunDialog(this, dialog);
                break;
            case TMenuBar or TStatusLine:
                _try.Run(loaded.View, target.Kind, target.Key);
                break;
            case TView other:
                other.ShutDown();
                break;
        }
    }

    /// <summary>The name of a command for Try reports: a constant of the script or a built-in name.</summary>
    internal string CommandName(ushort command)
    {
        var constant = Session.Document.Constants.FirstOrDefault(c => c.Value == command);
        if (constant != null) return constant.Name;
        return IdentifierCatalog.BuiltinCommands.FirstOrDefault(b => b.Value == command)?.Name ?? "command";
    }

    private void CompileResources()
    {
        string suggested = Session.IsUntitled ? "*.tvr" : Path.ChangeExtension(Session.FilePath, ".tvr");
        string path = FileNameHandler(suggested, "Compile To", false);
        if (path == null) return;
        if (string.IsNullOrEmpty(Path.GetExtension(path))) path += ".tvr";
        if (File.Exists(path)
            && ShowMessage($"'{Path.GetFileName(path)}' already exists. Replace it?",
                           MsgBox.mfConfirmation | MsgBox.mfYesButton | MsgBox.mfNoButton) != Views.cmYes)
            return;
        var result = Session.CompileTo(path);
        if (result.Success)
            ShowMessage($"Compiled {result.ItemsEmitted} resources to '{path}'.", MsgBox.mfInformation | MsgBox.mfOKButton);
        else
            ShowDiagnostics("Compilation failed; no output was written.", result.Diagnostics);
    }

    private void CheckDocument()
    {
        var diagnostics = Session.Validate().ToList();
        // Identifier problems the compiler does not report (a constant used both as a
        // command and as a help context, a built-in name in the wrong kind of field).
        foreach (var p in ConstantRules.CheckReferences(Session.Document))
            if (!diagnostics.Any(d => d.Message.Contains("'" + p.Identifier + "'", StringComparison.Ordinal)))
                diagnostics.Add(new Diagnostic("DSN0001", p.Message, 0, 0));
        if (diagnostics.Count == 0)
            ShowMessage("No problems found.", MsgBox.mfInformation | MsgBox.mfOKButton);
        else
            ShowDiagnostics("Problems found:", diagnostics);
    }

    private void ShowDiagnostics(string heading, IReadOnlyList<Diagnostic> diagnostics)
    {
        if (diagnostics.Count == 0)
        {
            ShowMessage(heading, MsgBox.mfError | MsgBox.mfOKButton);
            return;
        }
        var lines = new List<string> { heading, string.Empty };
        lines.AddRange(diagnostics.Select(d => d.Line > 0 ? $"{d.Line}:{d.Column}  {d.Code}  {d.Message}" : $"{d.Code}  {d.Message}"));
        ShowText("Diagnostics", lines);
        LastMessage = heading;
    }

    private void ViewSource()
    {
        try
        {
            ShowText(Session.IsUntitled ? "Source (untitled)" : "Source - " + Path.GetFileName(Session.FilePath),
                     TextViewWindow.SplitLines(Session.RenderText()));
        }
        catch (TrcWriteException ex)
        {
            ShowMessage(ex.Message, MsgBox.mfError | MsgBox.mfOKButton);
        }
    }

    private void ShowHelp() => ShowText("Keys and Mouse", HelpText.Lines);

    private void ShowText(string title, IReadOnlyList<string> lines)
    {
        if (DeskTop == null) return;
        var desk = DeskTop.GetExtent();
        var win = new TextViewWindow(new TRect(1, 1, Math.Min(desk.b.x - 1, 78), Math.Min(desk.b.y - 1, 21)), title, lines);
        if (ValidView(win) != null) DeskTop.Insert(win);
    }

    internal ushort ShowMessage(string text, ushort options)
    {
        LastMessage = text;
        return MessageBoxHandler(text, options);
    }

    // ── Idle: command availability and status hints ───────────────────────

    internal DesignerState CurrentState()
    {
        var dialog = _surface.DialogId == null ? null : Editor.Dialog(_surface.DialogId);
        var active = DeskTop?.current;
        bool listRow = active is ResourceListWindow list && list.FocusedRow >= 0;
        return new DesignerState
        {
            HasFile = !Session.IsUntitled,
            CanUndo = Session.CanUndo,
            CanRedo = Session.CanRedo,
            DesignOpen = _surface.IsOpen,
            DesignActive = active is DesignSurfaceWindow,
            ControlCount = dialog?.Controls.Count ?? 0,
            HasSelection = _surface.HasSelection,
            HasEditTarget = _surface.IsOpen && active is DesignSurfaceWindow || listRow
                            || active is ResourceExplorerWindow && Explorer?.SelectedResourceId != null
                            || _surface.HasSelection,
            ExplorerSelection = Explorer?.SelectedResourceId != null,
            HasTryTarget = TryTarget() != null,
        };
    }

    internal void UpdateCommandStates()
    {
        foreach (var (command, enabled) in CommandStates.Compute(CurrentState()))
        {
            if (enabled) EnableCommand(command);
            else DisableCommand(command);
        }
    }

    private string ContextHint()
    {
        // The status line asks while the application is still being constructed.
        if (_drag?.ActiveTool is { } tool)
            return _drag.OverTarget
                ? $"Click to place: {tool.Label}  (Esc cancels)"
                : $"Move into the dialog and click: {tool.Label}  (Esc cancels)";
        return null;
    }

    public override void Idle()
    {
        base.Idle();
        // In Try mode the tested resource sees the command set of a fresh program.
        if (_try is { IsActive: true }) return;
        UpdateCommandStates();
        string hint = ContextHint();
        if (hint != _lastHint)
        {
            _lastHint = hint;
            StatusLine?.DrawView();
        }
    }
}
