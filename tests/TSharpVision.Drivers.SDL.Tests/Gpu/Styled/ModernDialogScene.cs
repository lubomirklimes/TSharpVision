using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled;

/// <summary>A program with a real menu bar and status line (TV20d dialog scene), no idle wait.</summary>
internal sealed class ModernDialogApp : TProgram
{
    public ModernDialogApp() { Pending = default; }
    protected override int GetIdleWaitTimeout() => 0;

    public static TMenu FileMenu()
    {
        TMenuItem exit = new("E~x~it", Views.cmQuit, Keys.kbAltX, Views.hcNoContext, "Alt+X");
        TMenuItem line2 = TMenuItem.NewLine(); line2.Next = exit;
        TMenuItem prefs = new("~P~references...", 2001, Keys.kbNoKey, Views.hcNoContext, null, line2);
        TMenuItem line1 = TMenuItem.NewLine(); line1.Next = prefs;
        TMenuItem saveAs = new("Save ~a~s...", Views.cmSaveAs, Keys.kbNoKey, Views.hcNoContext, null, line1);
        TMenuItem save = new("~S~ave", Views.cmSave, Keys.kbF2, Views.hcNoContext, "F2", saveAs);
        TMenuItem open = new("~O~pen...", Views.cmOpen, Keys.kbF3, Views.hcNoContext, "F3", save);
        TMenuItem newItem = new("~N~ew", Views.cmNew, Keys.kbCtrlN, Views.hcNoContext, "Ctrl+N", open);
        return new TMenu(newItem);
    }

    public override TMenuBar InitMenuBar(TRect r)
    {
        r.b.y = r.a.y + 1;
        return new OpenMenuBar(r,
            new TSubMenu("~F~ile", Keys.kbAltF) +
                new TMenuItem("~N~ew", Views.cmNew, Keys.kbCtrlN, Views.hcNoContext, "Ctrl+N") +
            new TSubMenu("~E~dit", Keys.kbAltE) +
                new TMenuItem("~U~ndo", Views.cmUndo, Keys.kbCtrlZ, Views.hcNoContext, "Ctrl+Z") +
            new TSubMenu("~V~iew", Keys.kbAltV) +
                new TMenuItem("~Z~oom", Views.cmZoom, Keys.kbF5, Views.hcNoContext, "F5") +
            new TSubMenu("~H~elp", Keys.kbAltH) +
                new TMenuItem("~A~bout", 2002, Keys.kbNoKey));
    }

    public override TStatusLine InitStatusLine(TRect r)
    {
        r.a.y = r.b.y - 1;
        return new TStatusLine(r,
            new TStatusDef(0, 0xFFFF) +
            new TStatusItem("~F1~ Help", Keys.kbF1, Views.cmHelp) +
            new TStatusItem("~F2~ Save", Keys.kbF2, Views.cmSave) +
            new TStatusItem("~F10~ Menu", Keys.kbF10, Views.cmMenu) +
            new TStatusItem("~Alt+X~ Exit", Keys.kbAltX, Views.cmQuit));
    }
}

/// <summary>
/// TV20d-1: the menu bar with a chosen current title, as <see cref="TMenuView"/>'s menu loop leaves it while a title's
/// box is open (drawn, not executed).
/// </summary>
internal sealed class OpenMenuBar(TRect bounds, TSubMenu menu) : TMenuBar(bounds, menu)
{
    public void Show(TMenuItem? current) { Current = current; DrawView(); }
}

/// <summary>A menu box shown with a chosen current item (drawn as the menu loop would show it, without running it).</summary>
internal sealed class OpenMenuBox(TRect bounds, TMenu menu, TMenuView? parent) : TMenuBox(bounds, menu, parent)
{
    public void Show(TMenuItem? current) => Current = current;
}

/// <summary>
/// TV20d: a real settings dialog over two other windows, built from stock controls on the NullDriver (the cell frame
/// the SDL GPU renderer receives in classic and styled mode alike). 120x37 like the TV20c-1/c-2 benchmarks.
/// Disposing restores <see cref="TDisplay.driver"/> and the event queue.
/// </summary>
internal sealed class ModernDialogScene : IDisposable
{
    private readonly IDriver? _previousDriver;
    public readonly NullDriver Driver;
    public readonly ModernDialogApp App;
    public TWindow Recent = null!;
    public TWindow Notes = null!;
    public TDialog Dialog = null!;
    public TInputLine Name = null!;
    public TInputLine Email = null!;
    public TInputLine Password = null!;
    public TCheckBoxes Options = null!;
    public TRadioButtons Theme = null!;
    public TListBox Fonts = null!;
    public TScrollBar FontsBar = null!;
    public TCheckBoxes Sync = null!;
    public TButton Help = null!;
    public TButton Ok = null!;
    public TButton Cancel = null!;
    public TMenuBox? OpenMenu;

    public const string Secret = "hunter2-secret";

    public ModernDialogScene(ushort cols = 120, ushort rows = 37)
    {
        _previousDriver = TDisplay.driver;
        Driver = new NullDriver(cols, rows);
        Driver.Initialize();
        TDisplay.driver = Driver;
        TScreen.ScreenBuffer = Driver.AllocateScreenBuffer();
        StyledTestScene.ResetQueue();
        App = new ModernDialogApp();
    }

    public ModernDialogScene Populate()
    {
        Recent = new TWindow(new TRect(3, 2, 44, 22), "Recent files", 1);
        var recentBar = new TScrollBar(new TRect(39, 1, 40, 19));
        Recent.Insert(recentBar);
        var recentList = new TListBox(new TRect(1, 1, 39, 19), 1, recentBar);
        var files = new TStringCollection();
        foreach (string s in new[] { "report-2026.md", "budget.xlsx", "notes.txt", "Program.cs", "TView.cs", "README.md",
                     "design-tokens.json", "screenshot.png", "TV20d-plan.md" })
            files.Insert(s);
        recentList.NewList(files);
        Recent.Insert(recentList);
        App.DeskTop!.Insert(Recent);

        Notes = new TWindow(new TRect(86, 3, 117, 15), "Notes", 2);
        Notes.Insert(new TStaticText(new TRect(2, 2, 29, 6), "Ship the TV20d POC.\nReview captures.\nThemes: light + dark."));
        App.DeskTop.Insert(Notes);

        Dialog = new TDialog(new TRect(28, 6, 94, 31), "Preferences");
        Name = new TInputLine(new TRect(15, 2, 50, 3), 64) { Data = "Ada Lovelace" };
        Dialog.Insert(Name);
        Dialog.Insert(new TLabel(new TRect(3, 2, 14, 3), "~N~ame", Name));
        Email = new TInputLine(new TRect(15, 4, 50, 5), 64) { Data = "ada@example.org" };
        Dialog.Insert(Email);
        Dialog.Insert(new TLabel(new TRect(3, 4, 14, 5), "~E~mail", Email));
        Password = new TInputLine(new TRect(15, 6, 50, 7), 64) { Data = Secret, PasswordChar = '•' };
        Dialog.Insert(Password);
        Dialog.Insert(new TLabel(new TRect(3, 6, 14, 7), "Pass~w~ord", Password));

        Options = new TCheckBoxes(new TRect(3, 9, 31, 12),
            new TSItem("~A~uto save", new TSItem("Show line ~n~umbers", new TSItem("~W~ord wrap", null))));
        Options.value = 0b001;
        Dialog.Insert(Options);
        Dialog.Insert(new TLabel(new TRect(3, 8, 20, 9), "~O~ptions", Options));
        Theme = new TRadioButtons(new TRect(34, 9, 63, 12),
            new TSItem("~L~ight", new TSItem("~D~ark", new TSItem("S~y~stem default", null))));
        Dialog.Insert(Theme);
        Dialog.Insert(new TLabel(new TRect(34, 8, 50, 9), "~T~heme", Theme));

        FontsBar = new TScrollBar(new TRect(37, 14, 38, 20));
        Dialog.Insert(FontsBar);
        Fonts = new TListBox(new TRect(3, 14, 37, 20), 1, FontsBar);
        var fonts = new TStringCollection();
        foreach (string s in new[] { "Cascadia Mono", "Consolas", "DejaVu Sans Mono", "Fira Code", "IBM Plex Mono",
                     "JetBrains Mono", "Menlo", "Source Code Pro", "Ubuntu Mono" })
            fonts.Insert(s);
        Fonts.NewList(fonts);
        Dialog.Insert(Fonts);
        Dialog.Insert(new TLabel(new TRect(3, 13, 20, 14), "~F~ont", Fonts));

        Dialog.Insert(new TLabel(new TRect(41, 13, 60, 14), "Preview", null));
        Dialog.Insert(new TStaticText(new TRect(41, 14, 63, 15), "漢字 ok \U0001F600 Ünïcödé"));
        Sync = new TCheckBoxes(new TRect(41, 16, 63, 17), new TSItem("Cloud ~s~ync", null));
        Sync.SetState(Views.sfDisabled, true);
        Dialog.Insert(Sync);

        Help = new TButton(new TRect(3, 21, 15, 23), "~H~elp", Views.cmHelp, ButtonConstants.bfNormal);
        Dialog.Insert(Help);
        Ok = new TButton(new TRect(38, 21, 50, 23), "O~K~", Views.cmOK, ButtonConstants.bfDefault);
        Dialog.Insert(Ok);
        Cancel = new TButton(new TRect(51, 21, 63, 23), "Cancel", Views.cmCancel, ButtonConstants.bfNormal);
        Dialog.Insert(Cancel);
        Dialog.SetCurrent(Name, TView.selectMode.normalSelect);
        App.DeskTop.Insert(Dialog);
        App.Redraw();
        return this;
    }

    /// <summary>
    /// Opens the File menu as a box under the menu bar (drawn, not executed), current item "Save"; the bar's "File"
    /// title is current, as while the real menu loop runs (TV20d-1: TV20d left the bar title unset).
    /// </summary>
    public void OpenFileMenu()
    {
        if (App.MenuBar is OpenMenuBar bar) bar.Show(bar.Menu?.Items);
        TMenu menu = ModernDialogApp.FileMenu();
        var box = new OpenMenuBox(new TRect(1, 1, 30, 12), menu, App.MenuBar);
        box.Show(menu.Items?.Next?.Next);
        OpenMenu = box;
        App.Insert(OpenMenu);
        App.Redraw();
    }

    /// <summary>The caret cell and cursor type of the focused view, as the driver would show it, or (-1, -1, 0).</summary>
    public (int X, int Y, ushort Type) Caret()
    {
        TView? v = App.current;
        while (v is TGroup g && g.current != null) v = g.current;
        if (v == null || (v.state & Views.sfCursorVis) == 0 || (v.state & Views.sfFocused) == 0) return (-1, -1, 0);
        TPoint p = v.MakeGlobal(v.cursor);
        ushort type = (v.state & Views.sfCursorIns) != 0 ? (ushort)100 : (ushort)20;
        return (p.x, p.y, type);
    }

    public SemanticSnapshot Capture() => SemanticCapture.BuilderFor(App).Capture(App, ScreenGeneration.Current);

    public ScreenBuffer Screen => TScreen.ScreenBuffer!;

    public void Dispose()
    {
        TDisplay.driver = Driver;
        App.ShutDown();
        StyledTestScene.ResetQueue();
        TDisplay.driver = _previousDriver;
    }
}
