using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled;

/// <summary>
/// TV20e-2a: a control-rich desktop for the window-chrome checks, built from stock views on the NullDriver (96x33, so a
/// 2x capture stays under the capture limit). Every scroll-bar permutation sits on a real window edge, exactly as Turbo
/// Vision places it (<see cref="TWindow.StandardScrollBar"/>, <see cref="TEditWindow"/>):
/// <list type="bullet">
/// <item><see cref="Editor"/>: a <see cref="TEditWindow"/> with both bars and the indicator, active, on top, overlapping
/// the dialog;</item>
/// <item><see cref="Notes"/>: vertical bar only; <see cref="Log"/>: horizontal bar only;</item>
/// <item><see cref="Themes"/>: a dialog without frame bars, holding a list box with its own bar and a selection (the TVDemo
/// theme selector shape).</item>
/// </list>
/// Disposing restores <see cref="TDisplay.driver"/> and the event queue.
/// </summary>
internal sealed class ChromeScene : IDisposable
{
    private readonly IDriver? _previousDriver;
    public readonly NullDriver Driver;
    public readonly ModernDialogApp App;
    public TEditWindow Editor = null!;
    public TWindow Notes = null!;
    public TWindow Log = null!;
    public TDialog Themes = null!;
    public TListBox ThemeList = null!;
    public TScrollBar ThemeBar = null!;
    public TScrollBar NotesBar = null!;
    public TScrollBar LogBar = null!;

    public ChromeScene(ushort cols = 96, ushort rows = 33)
    {
        _previousDriver = TDisplay.driver;
        Driver = new NullDriver(cols, rows);
        Driver.Initialize();
        TDisplay.driver = Driver;
        TScreen.ScreenBuffer = Driver.AllocateScreenBuffer();
        StyledTestScene.ResetQueue();
        App = new ModernDialogApp();
    }

    public ChromeScene Populate()
    {
        Themes = new TDialog(new TRect(48, 2, 92, 20), "Themes");
        ThemeBar = new TScrollBar(new TRect(28, 3, 29, 13));
        Themes.Insert(ThemeBar);
        ThemeList = new TListBox(new TRect(2, 3, 28, 13), 1, ThemeBar);
        var ids = new TStringCollection();
        foreach (string s in new[] { "classic", "modern-light", "modern-dark", "fixture-bevel", "atari-st-gem", "fixture-brand",
                     "fixture-bevel-child", "square-bevel-fixture", "corporate-blue", "high-contrast", "solarized", "paper" })
            ids.Insert(s);
        ThemeList.NewList(ids);
        Themes.Insert(ThemeList);
        Themes.Insert(new TLabel(new TRect(2, 2, 20, 3), "~T~hemes", ThemeList));
        Themes.Insert(new TButton(new TRect(30, 3, 42, 5), "~A~pply", Views.cmOK, ButtonConstants.bfDefault));
        Themes.Insert(new TButton(new TRect(30, 6, 42, 8), "~C~lose", Views.cmCancel, ButtonConstants.bfNormal));
        ThemeList.FocusItem(3);
        App.DeskTop!.Insert(Themes);

        Log = new TWindow(new TRect(2, 23, 44, 31), "Log", 3);
        LogBar = Log.StandardScrollBar((ushort)(Views.sbHorizontal | Views.sbHandleKeyboard));
        LogBar.SetParams(10, 0, 80, 10, 1);
        Log.Insert(new TStaticText(new TRect(1, 1, 40, 5), "12:00 build started\n12:01 tests passed\n12:02 captures saved"));
        App.DeskTop.Insert(Log);

        Notes = new TWindow(new TRect(54, 21, 94, 31), "Notes", 2);
        NotesBar = Notes.StandardScrollBar((ushort)(Views.sbVertical | Views.sbHandleKeyboard));
        NotesBar.SetParams(3, 0, 20, 7, 1);
        Notes.Insert(new TStaticText(new TRect(2, 1, 37, 6), "Scroll bars seated in the frame.\nFour list edges.\nTitle gadgets aligned."));
        App.DeskTop.Insert(Notes);

        Editor = new TEditWindow(new TRect(2, 2, 56, 22), null, 1);
        App.DeskTop.Insert(Editor);
        Editor.editor!.InsertText(string.Join("\n", Enumerable.Range(1, 40).Select(i =>
            i % 3 == 0 ? $"// line {i}: a long line that runs past the right edge of the editor window to need a horizontal scroll bar" : $"line {i}")));
        App.Redraw();
        return this;
    }

    /// <summary>Makes the theme dialog the active window with its list focused (the editor becomes inactive, its bars hide).</summary>
    public void ActivateThemes()
    {
        Themes.Select();
        Themes.SetCurrent(ThemeList, TView.selectMode.normalSelect);
        App.Redraw();
    }

    /// <summary>
    /// Puts an editor that draws itself (and so keeps its cells in styled frames) in the place of the stock one, with the
    /// same text: the frame rules for such content are tested with it.
    /// </summary>
    public ChromeScene KeepEditorCells()
    {
        TFileEditor stock = Editor.editor!;
        var own = new SelfDrawnEditor(new TRect(stock.origin.x, stock.origin.y, stock.origin.x + stock.size.x, stock.origin.y + stock.size.y),
            stock.hScrollBar, stock.vScrollBar, stock.indicator);
        bool focused = ReferenceEquals(App.DeskTop!.current, Editor);
        Editor.Remove(stock);
        Editor.Insert(own);
        Editor.editor = own;
        own.InsertFrom(Selected(stock));
        if (focused) own.Select();
        App.Redraw();
        return this;

        static TEditor Selected(TEditor editor)
        {
            editor.SetSelect(0, editor.bufLen, false);
            return editor;
        }
    }

    private sealed class SelfDrawnEditor(TRect r, TScrollBar? h, TScrollBar? v, TIndicator? i) : TFileEditor(r, h, v, i, "")
    {
        public override void Draw() => base.Draw();
    }

    public SemanticSnapshot Capture() => SemanticCapture.BuilderFor(App).Capture(App, ScreenGeneration.Current);

    public ScreenBuffer Screen => TScreen.ScreenBuffer!;

    public (int X, int Y, ushort Type) Caret()
    {
        TView? v = App.current;
        while (v is TGroup g && g.current != null) v = g.current;
        if (v == null || (v.state & Views.sfCursorVis) == 0 || (v.state & Views.sfFocused) == 0) return (-1, -1, 0);
        TPoint p = v.MakeGlobal(v.cursor);
        ushort type = (v.state & Views.sfCursorIns) != 0 ? (ushort)100 : (ushort)20;
        return (p.x, p.y, type);
    }

    public void Dispose()
    {
        TDisplay.driver = Driver;
        App.ShutDown();
        StyledTestScene.ResetQueue();
        TDisplay.driver = _previousDriver;
    }
}
