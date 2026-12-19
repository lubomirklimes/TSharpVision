using System.Text;
using TSharpVision.Constants;
using TSharpVision.FontDesigner.Dialogs;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.HelpSystem;
using TSharpVision.FontDesigner.Import;
using TSharpVision.FontDesigner.Mapping;
using TSharpVision.FontDesigner.Views;
using TSharpVision.FontDesigner.Wizard;
using TSharpVision.Tvf;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.FontDesigner;

/// <summary>
/// The standalone Font Designer. A Welcome until there is a font, then one font at a time with references to compare
/// and copy from. Every operation that could lose work asks Save, Discard or Cancel, and no file is written unless a
/// save was asked for.
/// </summary>
internal class FontDesignerApp : TApplication
{
    private const byte OpenHistoryId = 90, ImportHistoryId = 91, SaveHistoryId = 92, ProfileHistoryId = 93;
    private const int ReferenceWidth = 40;
    private const int MostReferences = 8;

    private readonly string? _openPath;
    private readonly FontDesignerHelp _help = new();
    private readonly List<ReferenceWindow> _references = [];
    private readonly MappingCatalog _profiles = new();
    private TvfGlyph? _clipboard;
    private int _clipboardBaseline;
    private bool _started;
    private ushort _running;

    public FontDesignerApp(string? openPath = null) => _openPath = openPath;

    internal FontWindow? Editor { get; private set; }

    internal WelcomeWindow? Welcome { get; private set; }

    internal IReadOnlyList<ReferenceWindow> References => _references;

    /// <summary>The reference in front, or the last opened.</summary>
    internal ReferenceWindow? ReferenceFont =>
        DeskTop?.current as ReferenceWindow ?? (_references.Count > 0 ? _references[^1] : null);

    internal FontDesignerHelp Manual => _help;

    internal MappingCatalog Profiles => _profiles;

    public override TMenuBar? InitMenuBar(TRect r)
    {
        r.b.y = r.a.y + 1;
        TMenuItem file = Chain(
            new TMenuItem("~N~ew...", Cmd.New, Keys.kbCtrlN, HelpTopics.Files, "Ctrl+N"),
            new TMenuItem("~O~pen TVF...", Cmd.Open, Keys.kbF3, HelpTopics.Files, "F3"),
            new TMenuItem("~I~mport Font...", Cmd.Import, Keys.kbF9, HelpTopics.Import, "F9"),
            new TMenuItem("~S~ave", Cmd.Save, Keys.kbF2, HelpTopics.Files, "F2"),
            new TMenuItem("Save ~a~s...", Cmd.SaveAs, Keys.kbNoKey, HelpTopics.Files),
            new TMenuItem("Close ~f~ont", Cmd.CloseFont, Keys.kbNoKey, HelpTopics.Files),
            TMenuItem.NewLine(),
            new TMenuItem("~P~roperties...", Cmd.Properties, Keys.kbNoKey, HelpTopics.Files),
            new TMenuItem("~C~ell size...", Cmd.CellSize, Keys.kbNoKey, HelpTopics.Files),
            TMenuItem.NewLine(),
            new TMenuItem("E~x~it", Tv.cmQuit, Keys.kbAltX, HelpTopics.Files, "Alt+X"));
        TMenuItem edit = Chain(
            new TMenuItem("~U~ndo", Cmd.Undo, Keys.kbCtrlZ, HelpTopics.Pixels, "Ctrl+Z"),
            new TMenuItem("~R~edo", Cmd.Redo, Keys.kbCtrlY, HelpTopics.Pixels, "Ctrl+Y"),
            TMenuItem.NewLine(),
            // The keys belong to the grid and the pixels, so that the fields keep their own Ctrl+C and Ctrl+V.
            new TMenuItem("~C~opy glyph", Cmd.CopyGlyph, Keys.kbNoKey, HelpTopics.Grid, "Ctrl+C"),
            new TMenuItem("~P~aste over glyph", Cmd.PasteGlyph, Keys.kbNoKey, HelpTopics.Grid, "Ctrl+V"),
            new TMenuItem("~D~uplicate as new", Cmd.Duplicate, Keys.kbCtrlD, HelpTopics.Grid, "Ctrl+D"),
            new TMenuItem("C~l~ear glyph", Cmd.ClearGlyph, Keys.kbNoKey, HelpTopics.Pixels),
            new TMenuItem("~I~nvert glyph", Cmd.InvertGlyph, Keys.kbNoKey, HelpTopics.Pixels),
            TMenuItem.NewLine(),
            new TMenuItem("~A~dd blank glyph", Cmd.AddGlyph, Keys.kbNoKey, HelpTopics.Grid),
            new TMenuItem("D~e~lete glyph...", Cmd.DeleteGlyph, Keys.kbNoKey, HelpTopics.Grid));
        TMenuItem map = Chain(
            new TMenuItem("Apply Unicode Mapping ~P~rofile...", Cmd.ApplyProfile, Keys.kbShiftF8, HelpTopics.Profiles, "Shift+F8"),
            TMenuItem.NewLine(),
            new TMenuItem("Add ~U~nicode...", Cmd.AddUnicode, Keys.kbCtrlU, HelpTopics.Mappings, "Ctrl+U"),
            new TMenuItem("Add ~c~ode...", Cmd.AddCode, Keys.kbCtrlL, HelpTopics.Mappings, "Ctrl+L"),
            new TMenuItem("~R~emove selected mapping", Cmd.RemoveMapping, Keys.kbNoKey, HelpTopics.Mappings),
            TMenuItem.NewLine(),
            new TMenuItem("~S~elect map...", Cmd.SelectMap, Keys.kbNoKey, HelpTopics.Mappings),
            new TMenuItem("~N~ew map...", Cmd.NewMap, Keys.kbNoKey, HelpTopics.Mappings),
            new TMenuItem("~D~elete map...", Cmd.DeleteMap, Keys.kbNoKey, HelpTopics.Mappings),
            new TMenuItem("~I~nverse for codes 80-FF", Cmd.ToggleInverse, Keys.kbNoKey, HelpTopics.Mappings),
            new TMenuItem("~V~iew by ID or code", Cmd.ToggleView, Keys.kbF4, HelpTopics.Grid, "F4"));
        TMenuItem tools = Chain(
            new TMenuItem("~O~pen reference font...", Cmd.Reference, Keys.kbF7, HelpTopics.Reference, "F7"),
            new TMenuItem("~I~mport reference font...", Cmd.ImportReference, Keys.kbNoKey, HelpTopics.Reference),
            new TMenuItem("~C~ompare / Merge...", Cmd.Compare, Keys.kbShiftF7, HelpTopics.Compare, "Shift+F7"),
            TMenuItem.NewLine(),
            new TMenuItem("~S~witch window", Cmd.SwitchWindow, Keys.kbF6, HelpTopics.Reference, "F6"),
            new TMenuItem("~G~enerate Czech letters...", Cmd.Czech, Keys.kbF8, HelpTopics.Diacritics, "F8"));
        TMenuItem help = Chain(
            new TMenuItem("~G~etting Started", Cmd.GettingStarted, Keys.kbNoKey, HelpTopics.GettingStarted),
            new TMenuItem("~C~ontents", Cmd.HelpContents, Keys.kbNoKey, HelpTopics.Contents),
            new TMenuItem("~I~mporting", Cmd.HelpImport, Keys.kbNoKey, HelpTopics.Import),
            new TMenuItem("~M~aps", Cmd.HelpMaps, Keys.kbNoKey, HelpTopics.Mappings),
            new TMenuItem("~K~eyboard shortcuts", Cmd.Shortcuts, Keys.kbNoKey, HelpTopics.Shortcuts),
            new TMenuItem("~H~elp on this", Tv.cmHelp, Keys.kbF1, HelpTopics.UsingHelp, "F1"));
        return new TMenuBar(r, new TMenu(Chain(
            new TMenuItem("~F~ile", Keys.kbAltF, new TMenu(file), HelpTopics.Files),
            new TMenuItem("~E~dit", Keys.kbAltE, new TMenu(edit), HelpTopics.Pixels),
            new TMenuItem("M~a~p", Keys.kbAltA, new TMenu(map), HelpTopics.Mappings),
            new TMenuItem("~T~ools", Keys.kbAltT, new TMenu(tools), HelpTopics.Reference),
            new TMenuItem("~H~elp", Keys.kbAltH, new TMenu(help), HelpTopics.UsingHelp))));
    }

    public override TStatusLine? InitStatusLine(TRect r)
    {
        r.a.y = r.b.y - 1;
        // By help context: the editor, the Welcome, the modal workflows, the help window.
        var items = new TStatusDef(0, HelpTopics.GettingStarted - 1)
            + new TStatusItem("~F1~ Help", Keys.kbF1, Tv.cmHelp)
            + new TStatusItem("~F2~ Save", Keys.kbF2, Cmd.Save)
            + new TStatusItem("~F3~ Open", Keys.kbF3, Cmd.Open)
            + new TStatusItem("~F4~ IDs/Codes", Keys.kbF4, Cmd.ToggleView)
            + new TStatusItem("~F6~ Switch", Keys.kbF6, Cmd.SwitchWindow)
            + new TStatusItem("~F7~ Reference", Keys.kbF7, Cmd.Reference)
            + new TStatusItem("~F8~ Czech", Keys.kbF8, Cmd.Czech)
            + new TStatusItem("~F9~ Import", Keys.kbF9, Cmd.Import)
            + new TStatusItem("~Alt+X~ Exit", Keys.kbAltX, Tv.cmQuit)
            + new TStatusItem(null, Keys.kbShiftF7, Cmd.Compare)
            + new TStatusItem(null, Keys.kbShiftF8, Cmd.ApplyProfile)
            + new TStatusItem(null, Keys.kbCtrlZ, Cmd.Undo)
            + new TStatusItem(null, Keys.kbCtrlY, Cmd.Redo)
            + new TStatusItem(null, Keys.kbF10, Tv.cmMenu)
            + new TStatusItem(null, Keys.kbF5, Tv.cmZoom);
        var welcome = new TStatusDef(HelpTopics.GettingStarted, HelpTopics.GettingStarted)
            + new TStatusItem("~F1~ Help", Keys.kbF1, Tv.cmHelp)
            + new TStatusItem("~Ctrl+N~ New", Keys.kbCtrlN, Cmd.New)
            + new TStatusItem("~F9~ Import", Keys.kbF9, Cmd.Import)
            + new TStatusItem("~F3~ Open", Keys.kbF3, Cmd.Open)
            + new TStatusItem("~F10~ Menu", Keys.kbF10, Tv.cmMenu)
            + new TStatusItem("~Alt+X~ Exit", Keys.kbAltX, Tv.cmQuit);
        var workflow = new TStatusDef(HelpTopics.ImportSource, HelpTopics.MapApply)
            + new TStatusItem("~F1~ Help", Keys.kbF1, Tv.cmHelp)
            + new TStatusItem("~Tab~ Next control", Keys.kbNoKey, Tv.cmValid)
            + new TStatusItem("~Esc~ Cancel", Keys.kbNoKey, Tv.cmCancel)
            + new TStatusItem("~Alt+X~ Exit", Keys.kbAltX, Tv.cmQuit)
            + new TStatusItem(null, Keys.kbCtrlZ, Cmd.Undo)
            + new TStatusItem(null, Keys.kbCtrlY, Cmd.Redo);
        var manual = new TStatusDef(HelpTopics.HelpWindow, ushort.MaxValue)
            + new TStatusItem("~Esc~ Close", Keys.kbNoKey, Tv.cmClose)
            + new TStatusItem("~Backspace~ Back", Keys.kbNoKey, Tv.cmHelpBack)
            + new TStatusItem("~Alt+I~ Index", Keys.kbNoKey, Tv.cmHelpIndex)
            + new TStatusItem("~Alt+S~ Search", Keys.kbNoKey, Tv.cmHelpSearch)
            + new TStatusItem(null, Keys.kbAltX, Tv.cmQuit)
            + new TStatusItem(null, Keys.kbAltF3, Tv.cmClose);
        items.Next = welcome;
        welcome.Next = workflow;
        workflow.Next = manual;
        return new TStatusLine(r, items);
    }

    public override void Idle()
    {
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
        // The drivers report Ctrl+Shift+Z as Ctrl+Z with Shift held.
        if (@event.What != Events.evKeyDown || @event.keyDown.keyCode != Keys.kbCtrlZ) return;
        if ((@event.keyDown.controlKeyState & Keys.kbShift) == 0) return;
        @event.keyDown.keyCode = Keys.kbCtrlY;
        @event.keyDown.charScan = new CharScanType(Keys.kbCtrlY);
    }

    // A modal loop hands no unhandled command to the program, so help for dialogs is taken where every loop reads.
    public override void GetEvent(ref TEvent @event)
    {
        base.GetEvent(ref @event);
        if (@event.What != Events.evCommand || @event.message.command != Tv.cmHelp || DeskTop is not { } desk) return;
        if (current is TMenuView menu && (menu.state & Tv.sfModal) != 0) return;
        if (desk.current is not { } top || (top.state & Tv.sfModal) == 0) return;
        ClearEvent(ref @event);
        ShowHelp(Tv.cmHelp);
    }

    public override void HandleEvent(ref TEvent @event)
    {
        if (DeskTop != null && @event.What == Events.evCommand && @event.message.command
                is Tv.cmHelp or Cmd.HelpContents or Cmd.HelpImport or Cmd.HelpMaps or Cmd.Shortcuts or Cmd.GettingStarted)
        {
            ushort asked = @event.message.command;
            ClearEvent(ref @event);
            ShowHelp(asked);
            return;
        }
        base.HandleEvent(ref @event);
        if (@event.What != Events.evCommand || DeskTop == null || !Cmd.IsOperation(@event.message.command)) return;
        ushort command = @event.message.command;
        ClearEvent(ref @event); // the operations run modal loops of their own
        Guarded(command, () => Run(command));
    }

    public override void ShutDown()
    {
        base.ShutDown();
        _help.Dispose();
    }

    // The user's mistakes are messages. Nothing has changed when one is reported.
    private void Guarded(ushort command, Action work)
    {
        ushort outer = _running;
        _running = command;
        try { work(); }
        catch (Exception ex) when (ex is FontEditException or FontImportException or TvfException)
        {
            Error(ex.Message);
        }
        finally { _running = outer; }
    }

    private void Run(ushort command)
    {
        if (command == Cmd.Startup)
        {
            Start();
            return;
        }
        switch (command)
        {
            case Cmd.New: NewFont(); return;
            case Cmd.Open: OpenFont(); return;
            case Cmd.Import: ImportFont(ImportDestination.NewDocument); return;
        }
        if (Editor is not { } editor)
        {
            Information("There is no font yet. Choose New Font, Import Font or Open TVF.");
            return;
        }
        FontSession session = editor.Session;
        TvfFont font = session.Current;
        switch (command)
        {
            case Cmd.Save: Save(editor); break;
            case Cmd.SaveAs: SaveAs(editor); break;
            case Cmd.CloseFont: CloseFont(); break;
            case Cmd.ImportReference: ImportFont(ImportDestination.Reference); break;
            case Cmd.Compare: CompareFonts(editor); break;
            case Cmd.Properties: EditProperties(editor); break;
            case Cmd.CellSize: EditCellSize(editor); break;
            case Cmd.Undo: editor.SetStatus(session.Undo() ? "Undone." : "Nothing to undo."); break;
            case Cmd.Redo: editor.SetStatus(session.Redo() ? "Redone." : "Nothing to redo."); break;
            case Cmd.CopyGlyph: CopyGlyph(editor); break;
            case Cmd.PasteGlyph: PasteGlyph(editor); break;
            case Cmd.Duplicate:
            {
                int from = Selected(editor);
                (TvfFont next, int id) = FontEdits.Duplicate(font, from);
                session.Apply(next);
                editor.SelectGlyph(id);
                editor.SetStatus($"Glyph {from} duplicated as {id}. The copy has no mappings.");
                break;
            }
            case Cmd.ClearGlyph: session.Apply(FontEdits.Clear(font, Selected(editor))); break;
            case Cmd.InvertGlyph: session.Apply(FontEdits.Invert(font, Selected(editor))); break;
            case Cmd.AddGlyph:
            {
                (TvfFont next, int id) = FontEdits.Add(font, TvfGlyph.Blank(font.Width, font.Height));
                session.Apply(next);
                editor.SelectGlyph(id);
                editor.SetStatus($"Blank glyph {id} added.");
                break;
            }
            case Cmd.DeleteGlyph: DeleteGlyph(editor); break;
            case Cmd.AddUnicode: AddUnicode(editor); break;
            case Cmd.ApplyProfile: ApplyProfile(editor); break;
            case Cmd.AddCode: AddCode(editor); break;
            case Cmd.RemoveMapping:
            {
                MappingRow row = editor.SelectedMapping ?? throw new FontEditException("This glyph has no mapping to remove.");
                session.Apply(row.Map is { } name
                    ? FontEdits.UnmapCode(font, name, row.Value)
                    : FontEdits.UnmapScalar(font, row.Value));
                editor.SetStatus($"{row} removed.");
                break;
            }
            case Cmd.SelectMap: SelectMap(editor); break;
            case Cmd.NewMap: NewMap(editor); break;
            case Cmd.DeleteMap:
            {
                string name = CurrentMap(editor);
                if (!Confirm($"Delete map '{name}' and its entries? The glyphs stay.")) break;
                session.Apply(FontEdits.RemoveMap(font, name));
                break;
            }
            case Cmd.ToggleInverse: session.Apply(FontEdits.ToggleInverse(font, CurrentMap(editor))); break;
            case Cmd.ToggleView:
                if (!editor.ToggleView()) editor.SetStatus("There is no legacy map. Map > New map creates one.");
                break;
            case Cmd.Reference: OpenReference(); break;
            case Cmd.SwitchWindow:
                SwitchWindow(editor);
                break;
            case Cmd.Czech: GenerateCzech(editor); break;
        }
    }

    // ── Documents ────────────────────────────────────────────────────────────

    private void Start()
    {
        ShowWelcome();
        if (_openPath is { } path) OpenPath(path);
    }

    private void ShowWelcome()
    {
        if (Welcome != null) return;
        Welcome = new WelcomeWindow();
        DeskTop!.Insert(Welcome);
    }

    internal void OpenPath(string path) => Guarded(Cmd.Open, () =>
    {
        // Validated before the question: a bad file never costs the current font anything.
        FontSession opened = FontSession.Open(path);
        bool wasDirty = Editor?.Session.IsDirty == true;
        if (!ConfirmLoss()) return;
        if (wasDirty) opened = FontSession.Open(path); // saving may have written this very file
        ShowDocument(opened);
        Editor!.SetStatus($"Opened {Path.GetFileName(path)}. It changes only on Save.");
    });

    internal void ShowDocument(FontSession session)
    {
        if (Editor is { } old)
        {
            DeskTop!.Remove(old);
            old.ShutDown();
        }
        var window = new FontWindow(DeskTop!.GetExtent(), session, ConfirmLoss);
        window.Grid.Clipboard = paste => CopyOrPaste(window, paste);
        window.Pixels.Clipboard = paste => CopyOrPaste(window, paste);
        Editor = window;
        DeskTop.Insert(window);
        window.Select();
        if (Welcome is { } welcome)
        {
            Welcome = null;
            DeskTop.Remove(welcome);
            welcome.ShutDown();
        }
    }

    private void CloseFont()
    {
        if (!ConfirmLoss() || Editor is not { } editor) return;
        foreach (ReferenceWindow reference in _references.ToArray())
        {
            DeskTop!.Remove(reference);
            reference.ShutDown();
        }
        Editor = null;
        DeskTop!.Remove(editor);
        editor.ShutDown();
        ShowWelcome();
    }

    private void CopyOrPaste(FontWindow editor, bool paste) =>
        Guarded(paste ? Cmd.PasteGlyph : Cmd.CopyGlyph, () =>
        {
            if (paste) PasteGlyph(editor);
            else CopyGlyph(editor);
        });

    private void NewFont()
    {
        TvfFont? made = null;
        int setup = 0;
        bool asked = FormDialog.Ask(DeskTop!, "New font", HelpTopics.Files,
            [new("~W~idth", "8"), new("~H~eight", "8"), new("~B~aseline", "7"), new("~G~lyphs", "128"), new("~F~amily name", "Untitled", 128)],
            "Glyph IDs are numbers. Only the setup you choose maps them.",
            form =>
            {
                setup = form.Choice;
                made = FontEdits.New(form.Number(0, "Width"), form.Number(1, "Height"), form.Number(2, "Baseline"),
                    form.Number(3, "Glyphs"), form.Value(4));
                made = setup switch
                {
                    1 => FontEdits.MapPrintableAscii(made),
                    2 => FontEdits.AddMap(made, BitmapImport.RawMap),
                    _ => made,
                };
            },
            "~N~o mappings", "Map U+0020-007E ~t~o glyphs 0-94, still blank", "An ~e~mpty legacy map named raw");
        if (!asked || made is not { } font || !ConfirmLoss()) return;
        ShowDocument(new FontSession(font, unsaved: true));
        Editor!.SetStatus(setup == 1
            ? "Created. Text uses these blank glyphs until you draw them."
            : "Created. Enter edits pixels, Space paints, Ctrl+U maps a character.");
    }

    private void OpenFont()
    {
        if (AskFile("*.tvf", "Open font", OpenHistoryId, HelpTopics.Files) is { } path) OpenPath(path);
    }

    private void ImportFont(ImportDestination preferred) =>
        ImportWizard.Run(DeskTop!, preferred, hasDocument: Editor != null,
            () => AskFile("*.*", "Import font", ImportHistoryId, HelpTopics.ImportSource), Commit);

    /// <summary>The wizard's Finish: the only place where an import reaches the application.</summary>
    private bool Commit(ImportDraft draft)
    {
        if (draft.Accepted is not { Result: { } made }) return false;
        if (draft.Destination == ImportDestination.Reference)
        {
            if (!AddReference(made.Font, draft.Source!.Name)) return false;
            Editor?.SetStatus("Imported as a reference. Shift+F7 compares; nothing was merged.");
            return true;
        }
        if (!ConfirmLoss()) return false;
        ShowDocument(new FontSession(made.Font, unsaved: true));
        Editor!.SetStatus($"Imported {made.Font.Glyphs.Count} glyphs. " + (made.Font.Unicode.IsEmpty
            ? "No mappings present: Shift+F8 assigns Unicode."
            : "Next: review mappings and preview, then Save As."));
        return true;
    }

    private bool Save(FontWindow editor)
    {
        FontSession session = editor.Session;
        if (session.FilePath == null) return SaveAs(editor);
        if (!session.IsDirty)
        {
            editor.SetStatus("No changes to save.");
            return true;
        }
        try { session.Save(); }
        catch (TvfException ex)
        {
            Error($"Not saved: {ex.Message}");
            return false;
        }
        editor.SetStatus($"Saved: {session.FilePath}");
        return true;
    }

    private bool SaveAs(FontWindow editor)
    {
        FontSession session = editor.Session;
        if (AskFile("*.tvf", "Save font as", SaveHistoryId, HelpTopics.Files, session.FilePath) is not { } path) return false;
        if (Path.GetExtension(path).Length == 0) path += TvfFormat.Extension;
        if (File.Exists(path) && !Confirm($"Replace this file?\n{path}")) return false;
        try { session.SaveAs(path); }
        catch (TvfException ex)
        {
            Error($"Not saved: {ex.Message}");
            return false;
        }
        editor.SetStatus($"Saved: {session.FilePath}");
        return true;
    }

    private bool ConfirmLoss()
    {
        if (Editor is not { } editor || !editor.Session.IsDirty || DeskTop == null) return true;
        ushort answer = MsgBox.MessageBox(DeskTop, $"Save the changes of '{editor.Session.Current.Metadata.Family}'?",
            (ushort)(MsgBox.mfWarning | MsgBox.mfYesNoCancel));
        return answer == Tv.cmNo || (answer == Tv.cmYes && Save(editor));
    }

    private string? AskFile(string wildcard, string title, byte history, ushort help, string? start = null)
    {
        var dialog = new TFileDialog(wildcard, title, "~N~ame", FileDialogOptions.fdOpenButton, history) { helpCtx = help };
        try
        {
            if (start != null) dialog.SetData(start);
            if (DeskTop!.ExecView(dialog) is not (Tv.cmFileOpen or Tv.cmOK)) return null;
            dialog.GetFileName(out string chosen);
            return chosen;
        }
        finally { dialog.ShutDown(); }
    }

    private void EditProperties(FontWindow editor)
    {
        TvfFont font = editor.Session.Current;
        TvfMetadata was = font.Metadata;
        TvfFont? next = null;
        bool asked = FormDialog.Ask(DeskTop!, "Font properties", HelpTopics.Files,
            [
                new("~F~amily name", was.Family, 256), new("~D~escription", OneLine(was.Description), 4096),
                new("~S~ource", OneLine(was.Source), 4096), new("~A~ttribution", OneLine(was.Attribution), 1024),
            ],
            $"{font.Width}x{font.Height}, {font.Glyphs.Count} glyphs, {font.Unicode.Count} Unicode mappings.",
            form => next = FontEdits.SetMetadata(font, new TvfMetadata(form.Value(0),
                Kept(form.Value(1), was.Description), Kept(form.Value(2), was.Source), Kept(form.Value(3), was.Attribution))));
        if (asked && next != null) editor.Session.Apply(next);

        static string OneLine(string text) => text.Replace('\n', ' ');

        // A field has one line: text that was not edited keeps its line breaks.
        static string Kept(string entered, string original) => entered == OneLine(original) ? original : entered;
    }

    private void EditCellSize(FontWindow editor)
    {
        TvfFont font = editor.Session.Current;
        TvfFont? next = null;
        bool asked = FormDialog.Ask(DeskTop!, "Cell size", HelpTopics.Files,
            [new("~W~idth", $"{font.Width}"), new("~H~eight", $"{font.Height}"), new("~B~aseline", $"{font.Baseline}")],
            "Pixels are never scaled. Glyphs move on the baseline, centered across. A size that would crop ink is refused.",
            form => next = FontEdits.Resize(font, form.Number(0, "Width"), form.Number(1, "Height"), form.Number(2, "Baseline")));
        if (asked && next != null) editor.Session.Apply(next);
    }

    // ── Glyphs and maps ──────────────────────────────────────────────────────

    private static int Selected(FontWindow editor) =>
        editor.GlyphId ?? throw new FontEditException("This slot is empty. Press F4 and select a glyph by ID.");

    private static string CurrentMap(FontWindow editor) =>
        editor.CurrentMap ?? throw new FontEditException("There is no legacy map. Map > New map creates one.");

    private void CopyGlyph(FontWindow editor)
    {
        TvfFont font = editor.Session.Current;
        int id = Selected(editor);
        TvfGlyph glyph = font.Glyphs[id];
        bool inverse = editor.Grid.IsInverse;
        _clipboard = inverse ? glyph.Inverted() : glyph;
        _clipboardBaseline = font.Baseline;
        editor.SetStatus(inverse ? $"Glyph {id} copied, inverse as shown." : $"Glyph {id} copied.");
    }

    private void PasteGlyph(FontWindow editor)
    {
        TvfGlyph copied = _clipboard ?? throw new FontEditException("No glyph has been copied.");
        TvfFont font = editor.Session.Current;
        int id = Selected(editor);
        TvfGlyph fitted = FontEdits.Fit(copied, _clipboardBaseline, font.Width, font.Height, font.Baseline);
        editor.Session.Apply(FontEdits.SetGlyph(font, id, fitted));
        editor.SetStatus($"Pasted over glyph {id}. Ctrl+Z restores it.");
    }

    private void DeleteGlyph(FontWindow editor)
    {
        int id = Selected(editor);
        TvfFont font = editor.Session.Current;
        int used = editor.Rows.Count;
        if (used > 0 && !Confirm($"Delete glyph {id} and the {used} mapping(s) that name it?")) return;
        editor.Session.Apply(FontEdits.Delete(font, id));
        editor.SetStatus($"Glyph {id} deleted. The other IDs stay.");
    }

    private void AddUnicode(FontWindow editor)
    {
        int id = Selected(editor), scalar = 0;
        bool asked = FormDialog.Ask(DeskTop!, $"Map a character to glyph {id}", HelpTopics.Mappings,
            [new("C~h~aracter", "", 32)], "A character, or a code point such as U+010D. A glyph may have several.",
            form => scalar = FontEdits.ParseScalar(form.Value(0)));
        if (!asked) return;
        TvfFont font = editor.Session.Current;
        if (font.Unicode.TryGetValue(scalar, out int old) && old != id
            && !Confirm($"U+{scalar:X4} shows glyph {old}. Show glyph {id} instead?"))
            return;
        editor.Session.Apply(FontEdits.MapScalar(font, scalar, id));
        editor.SelectMapping(new MappingRow(null, scalar));
        editor.SetStatus($"U+{scalar:X4} {(Rune.IsControl(new Rune(scalar)) ? "" : new Rune(scalar).ToString())} shows glyph {id}.");
    }

    private void ApplyProfile(FontWindow editor)
    {
        FontSession session = editor.Session;
        MappingWizard.Run(DeskTop!, session.Current, _profiles,
            () => AskFile("*.json", "Open mapping profile", ProfileHistoryId, HelpTopics.ProfileFiles),
            (proposal, mapped) =>
            {
                int added = proposal.Additions, repointed = proposal.Repoints;
                int open = proposal.Count(MappingState.Unresolved);
                session.Apply(mapped); // one step, whatever its size
                editor.SetStatus($"{added} mapped"
                    + (repointed > 0 ? $", {repointed} repointed" : "")
                    + (open > 0 ? $", {open} unresolved" : "")
                    + ". Ctrl+U maps others; F2 saves.");
            });
    }

    private void AddCode(FontWindow editor)
    {
        int id = Selected(editor), code = 0;
        string name = CurrentMap(editor);
        TvfFont font = editor.Session.Current;
        bool asked = FormDialog.Ask(DeskTop!, $"Map a code of {name} to glyph {id}", HelpTopics.Mappings,
            [new("Co~d~e, hex", "", 4)], "A byte of this map only. It gives no character to Unicode text.",
            form =>
            {
                code = FontEdits.ParseCode(form.Value(0));
                FontEdits.MapCode(font, name, code, id); // refused here, while the dialog is still open
            });
        if (!asked) return;
        if (font.Maps[name].Entries.TryGetValue(code, out int old) && old != id
            && !Confirm($"{name} {code:X2} shows glyph {old}. Show glyph {id} instead?"))
            return;
        editor.Session.Apply(FontEdits.MapCode(font, name, code, id));
        editor.SelectMapping(new MappingRow(name, code));
        editor.SetStatus($"{name} {code:X2} shows glyph {id}.");
    }

    private void SelectMap(FontWindow editor)
    {
        string[] names = [.. editor.Session.Current.Maps.Keys];
        if (names.Length == 0) throw new FontEditException("There is no legacy map. Map > New map creates one.");
        int? chosen = PickDialog.Ask(DeskTop!, "Select legacy map", HelpTopics.Mappings, names,
            Math.Max(0, Array.IndexOf(names, editor.CurrentMap)), "The map of the byte preview and of the view by code:");
        if (chosen is { } index) editor.UseMap(names[index]);
    }

    private void NewMap(FontWindow editor)
    {
        TvfFont font = editor.Session.Current;
        TvfFont? next = null;
        string name = "";
        bool asked = FormDialog.Ask(DeskTop!, "New legacy map", HelpTopics.Mappings, [new("~N~ame", "", TvfFormat.MaxMapName)],
            "For example raw, or the name of a code page you know. A new map is empty: a name fills in nothing.",
            form =>
            {
                name = form.Value(0);
                next = FontEdits.AddMap(font, name);
            });
        if (!asked || next == null) return;
        editor.Session.Apply(next);
        editor.UseMap(name);
    }

    // ── Reference and authoring ──────────────────────────────────────────────

    private void OpenReference()
    {
        if (AskFile("*.tvf", "Open reference font", OpenHistoryId, HelpTopics.Reference) is { } path) OpenReferencePath(path);
    }

    internal void OpenReferencePath(string path) => AddReference(TvfReader.ReadFile(path), Path.GetFileName(path));

    private bool AddReference(TvfFont font, string name)
    {
        if (_references.Count >= MostReferences)
        {
            Information($"{MostReferences} reference fonts are open. Close one first.");
            return false;
        }
        TPoint room = DeskTop!.size;
        var bounds = new TRect(Math.Max(0, room.x - ReferenceWidth), 0, room.x, room.y);
        var window = new ReferenceWindow(bounds, font, name, CopyFromReference, closed => _references.Remove(closed));
        _references.Add(window);
        DeskTop.Insert(window);
        window.Select();
        return true;
    }

    private void SwitchWindow(FontWindow editor)
    {
        if (_references.Count == 0)
        {
            editor.SetStatus("No reference font. F7 opens one.");
            return;
        }
        // The editor, then each reference, then the editor again.
        int next = DeskTop!.current is ReferenceWindow front ? _references.IndexOf(front) + 1 : 0;
        if (next < _references.Count) _references[next].Select();
        else editor.Select();
    }

    private void CompareFonts(FontWindow editor)
    {
        if (_references.Count == 0)
        {
            Information("Load a font to compare with first: F7 opens a TVF, Tools > Import reference font converts another file.");
            return;
        }
        ReferenceWindow? reference = DeskTop!.current as ReferenceWindow;
        if (reference == null && _references.Count == 1) reference = _references[0];
        if (reference == null)
        {
            int? chosen = PickDialog.Ask(DeskTop, "Compare with", HelpTopics.Compare,
                [.. _references.Select((window, i) => $"{i + 1}. {window.SourceName}, {window.Font.Width}x{window.Font.Height}")],
                _references.Count - 1, "The reference to compare the edited font with:");
            if (chosen is not { } index) return;
            reference = _references[index];
        }
        TvfFont before = editor.Session.Current;
        var dialog = new CompareDialog(DeskTop.size, reference.Font, reference.SourceName, editor.Session, editor.CurrentMap);
        try
        {
            DeskTop.ExecView(dialog);
            if (ReferenceEquals(before, editor.Session.Current)) return;
            editor.Select();
            if (dialog.ChangedGlyph is { } id && editor.Session.Current.Glyphs.ContainsKey(id)) editor.SelectGlyph(id);
            editor.SetStatus("Font changed. Review and preview, then Save. Ctrl+Z undoes a merge whole.");
        }
        finally { dialog.ShutDown(); }
    }

    private void CopyFromReference(ReferenceWindow reference, ushort command) => Guarded(command, () =>
    {
        if (Editor is not { } editor || reference.Grid.GlyphId is not { } from) return;
        (TvfFont next, int id, int mapped, int skipped) = FontEdits.CopyFrom(editor.Session.Current, reference.Font, from,
            withUnicode: command == Cmd.CopyWithUnicode);
        editor.Session.Apply(next);
        editor.SelectGlyph(id);
        TvfFont given = reference.Font;
        bool moved = given.Width != next.Width || given.Height != next.Height || given.Baseline != next.Baseline;
        editor.SetStatus($"Copied as glyph {id}; {mapped} Unicode mapping(s)"
            + (skipped > 0 ? $", {skipped} already used here" : "")
            + (moved ? $"; padded from {given.Width}x{given.Height}." : "."));
    });

    private void GenerateCzech(FontWindow editor)
    {
        TvfFont font = editor.Session.Current;
        IReadOnlyList<DiacriticCandidate> candidates = CzechDiacritics.Propose(font);
        if (candidates.Count == 0)
        {
            Information("Nothing to propose. Map the base letters to their glyphs first; a Czech letter that is already mapped is left alone.");
            return;
        }
        var dialog = new CandidatesDialog(font, candidates);
        try
        {
            if (DeskTop!.ExecView(dialog) != Tv.cmOK) return;
            DiacriticCandidate[] accepted = [.. dialog.Accepted];
            if (accepted.Length == 0) return;
            TvfFont next = CzechDiacritics.Accept(font, accepted);
            editor.Session.Apply(next);
            editor.SelectGlyph(next.Unicode[accepted[0].Scalar]);
            editor.SetStatus($"{accepted.Length} new glyph(s). Edit them in Pixels; Ctrl+Z removes all.");
        }
        finally { dialog.ShutDown(); }
    }

    // ── Help and messages ────────────────────────────────────────────────────

    private void ShowHelp(ushort command)
    {
        ushort topic = command switch
        {
            Cmd.HelpContents => HelpTopics.Contents,
            Cmd.HelpImport => HelpTopics.Import,
            Cmd.HelpMaps => HelpTopics.Mappings,
            Cmd.Shortcuts => HelpTopics.Shortcuts,
            Cmd.GettingStarted => HelpTopics.GettingStarted,
            _ when _help.Window != null => HelpTopics.UsingHelp,
            _ => FocusTopic(),
        };
        _help.Show(DeskTop!, topic);
    }

    private ushort FocusTopic()
    {
        ushort context = DeskTop!.current?.GetHelpCtx() ?? Tv.hcNoContext;
        if (context != Tv.hcNoContext) return context;
        // A question or message has no topic of its own: it belongs to what is being done.
        return _running switch
        {
            Cmd.Import or Cmd.ImportReference => HelpTopics.Import,
            Cmd.Compare => HelpTopics.Compare,
            Cmd.ApplyProfile => HelpTopics.Profiles,
            Cmd.Open or Cmd.Save or Cmd.SaveAs or Cmd.New => HelpTopics.Files,
            Cmd.AddCode or Cmd.AddUnicode or Cmd.RemoveMapping or Cmd.DeleteMap => HelpTopics.Mappings,
            Cmd.Czech => HelpTopics.Diacritics,
            _ => Editor == null ? HelpTopics.GettingStarted : HelpTopics.Overview,
        };
    }

    private bool Confirm(string question) =>
        MsgBox.MessageBox(DeskTop!, question, (ushort)(MsgBox.mfConfirmation | MsgBox.mfOKCancel)) == Tv.cmOK;

    private void Information(string message) =>
        MsgBox.MessageBox(DeskTop!, message, (ushort)(MsgBox.mfInformation | MsgBox.mfOKButton));

    private void Error(string message) =>
        MsgBox.MessageBox(DeskTop!, message, (ushort)(MsgBox.mfError | MsgBox.mfOKButton));

    private static TMenuItem Chain(params TMenuItem[] items)
    {
        for (int i = 0; i + 1 < items.Length; i++) items[i].Next = items[i + 1];
        return items[0];
    }
}
