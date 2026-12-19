using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.DialogDesigner.Workspace;
using Xunit;

namespace TSharpVision.DialogDesigner.Tests;

/// <summary>
/// Try mode for menu bars and status lines: the compiled runtime view replaces the
/// designer's own menu bar or status line until Esc. The tests start Try with the F9
/// command and drive the tested view with real key and mouse events through the
/// application's event loop.
/// </summary>
[Collection("NonParallel")]
public sealed class TryModeTests : DesignerAppFixture
{
    // 503 is also the designer's own Save command: a tested command with that number must
    // only be reported. cmClose is disabled in a program that has just started.
    private const string Script = """
        const cmAbout = 1000;
        const cmSaveAll = 503;

        resource menu "menu.main" {
          submenu "~F~ile" {
            item "~O~pen" command=cmOpen key="F3";
            submenu "~R~ecent" {
              item "~1~ first.txt" command=cmAbout;
            }
            separator;
            item "~C~lose" command=cmClose;
            item "E~x~it" command=cmQuit key="Alt+X";
          }
          submenu "~H~elp" {
            item "~A~bout" command=cmAbout;
            item "~S~ave all" command=cmSaveAll;
          }
        }

        resource statusbar "status.main" {
          range 0 999 {
            item "~F1~ Help"    command=cmHelp  key="F1";
            item "~Alt+X~ Exit" command=cmQuit  key="Alt+X";
          }
          range 1000 1999 {
            item "~F3~ Open"    command=cmOpen  key="F3";
          }
        }

        resource dialog "dialog.main" {
          bounds (0, 0, 30, 8);
          title "Main";
        }
        """;

    private static TempDir _dir;
    private readonly TempDir _ownDir;
    private readonly TMenuBar _designerBar;
    private readonly TStatusLine _designerStatus;
    private readonly List<string> _fileNameRequests = new();

    public TryModeTests() : base(WriteScript())
    {
        _ownDir = _dir;
        _designerBar = _app.MenuBar;
        _designerStatus = _app.StatusLine;
        _app.FileNameHandler = (wildCard, title, open) =>
        {
            _fileNameRequests.Add(title);
            return null;
        };
    }

    private static string WriteScript()
    {
        _dir = new TempDir();
        return _dir.Write("try.trc", Script);
    }

    public override void Dispose()
    {
        base.Dispose();
        _ownDir.Dispose();
    }

    private string Id(string key) => _app.CurrentDocument.Resources.Single(r => r.Key == key).Id;

    /// <summary>Makes <paramref name="key"/> the Try target (its entry editor is the active window).</summary>
    private void Target(string key)
    {
        _app.OpenResource(Id(key));
        Assert.Equal(key, _app.TryTarget().Key);
    }

    private string ScreenRow(int y) => Row(0, y, 80);

    private void AssertDesignerRestored()
    {
        Assert.False(_app.TryMode.IsActive);
        Assert.Same(_designerBar, _app.MenuBar);
        Assert.Same(_designerStatus, _app.StatusLine);
        Assert.Same(_app, _designerBar.owner);
        Assert.Same(_app, _designerStatus.owner);
        var children = new List<TView>();
        _app.ForEachView(v => children.Add(v));
        Assert.Equal(3, children.Count);   // status line, menu bar, desktop: nothing left over
        Assert.Null(_app.TryMode.TestedView);
        Assert.Null(_app.TryMode.Window);
        _app.Redraw();
        Assert.Contains("Operations", ScreenRow(0));
        Assert.Contains("Alt+X Exit", ScreenRow(24));
    }

    // ── Menu bar ──────────────────────────────────────────────────────────

    [Fact]
    public void MenuTry_ReplacesTheApplicationMenuBar_AndEscRestoresIt()
    {
        Target("menu.main");
        string text = _app.Session.RenderText();
        int undo = _app.Session.UndoCount;
        bool dirty = _app.IsModified;
        var current = _app.DeskTop.current;
        TView tested = null;
        string row0 = null, row24 = null;
        _app.TryMode.Started = t =>
        {
            tested = t.TestedView;
            _app.Redraw();
            row0 = ScreenRow(0);
            row24 = ScreenRow(24);
            Assert.Same(tested, _app.MenuBar);
            Assert.Same(_app, tested.owner);
            Assert.Null(_designerBar.owner);
            Assert.Equal(_designerBar.GetBounds(), tested.GetBounds());
        };

        Dispatch(Command(Cmd.Try), Key(Keys.kbEsc));

        Assert.IsType<TMenuBar>(tested);
        Assert.Contains("File", row0);
        Assert.Contains("Help", row0);
        Assert.DoesNotContain("Operations", row0);
        Assert.Contains("Esc Return to designer", row24);
        AssertDesignerRestored();
        Assert.Null(tested.owner);
        Assert.Same(current, _app.DeskTop.current);
        Assert.Equal(text, _app.Session.RenderText());
        Assert.Equal(undo, _app.Session.UndoCount);
        Assert.Equal(dirty, _app.IsModified);
    }

    [Fact]
    public void MenuTry_NestedSubmenu_FromTheKeyboard_ReportsTheCommand()
    {
        Target("menu.main");
        Dispatch(Command(Cmd.Try), Key(Keys.kbAltF), Char('r'), Char('1'), Key(Keys.kbEsc));

        Assert.Equal(new ushort[] { 1000 }, _app.TryMode.PreviewCommands);
        Assert.StartsWith("cmAbout (1000)", _app.TryMode.LastReport);
        AssertDesignerRestored();
    }

    [Fact]
    public void MenuTry_ArrowsAndEnter_AndEscClosesTheMenuBeforeLeaving()
    {
        Target("menu.main");
        // F10 opens the bar; Down opens File; Enter on Open; then Alt+H, Down to Save all, Enter.
        // Esc inside an open menu closes the menu: the next Esc leaves Try mode.
        Dispatch(Command(Cmd.Try), Key(Keys.kbF10), Key(Keys.kbDown), Key(Keys.kbEnter),
                 Key(Keys.kbAltH), Key(Keys.kbEsc), Key(Keys.kbEsc));

        Assert.Equal(new ushort[] { Views.cmOpen }, _app.TryMode.PreviewCommands);
        AssertDesignerRestored();
    }

    [Fact]
    public void MenuTry_Accelerators_AreReported_NotExecuted()
    {
        Target("menu.main");
        Dispatch(Command(Cmd.Try), Key(Keys.kbF3), Key(Keys.kbAltX), Key(Keys.kbEsc));

        Assert.Equal(new ushort[] { Views.cmOpen, Views.cmQuit }, _app.TryMode.PreviewCommands);
        // cmQuit did not reach the designer: no unsaved-changes prompt, the program runs on.
        Assert.Empty(_messages);
        Assert.Equal(0, _app.endState);
        AssertDesignerRestored();
    }

    [Fact]
    public void MenuTry_CommandWithADesignerCommandNumber_IsNotExecuted()
    {
        Target("menu.main");
        // Help > Save all has command 503, the designer's own Save.
        Dispatch(Command(Cmd.Try), Key(Keys.kbAltH), Char('s'), Key(Keys.kbEsc));

        Assert.Equal(new ushort[] { 503 }, _app.TryMode.PreviewCommands);
        Assert.StartsWith("cmSaveAll (503)", _app.TryMode.LastReport);
        Assert.Empty(_fileNameRequests);   // Save would have asked for a file name
        AssertDesignerRestored();
    }

    [Fact]
    public void MenuTry_ItemsAreEnabledAsInAFreshProgram()
    {
        Target("menu.main");
        TMenu menu = null;
        _app.TryMode.Started = t =>
        {
            menu = ((TMenuBar)t.TestedView).Menu;
            TMenuView.UpdateMenu(menu);
        };
        // 'c' (Close) is disabled, so it selects nothing; Esc twice: close File, leave Try.
        Dispatch(Command(Cmd.Try), Key(Keys.kbAltF), Char('c'), Key(Keys.kbEsc), Key(Keys.kbEsc));

        var file = menu.Items.SubMenu.Items;
        TMenuItem Find(string name) { for (var p = file; p != null; p = p.Next) if (p.Name == name) return p; return null; }
        Assert.True(Find("~C~lose").Disabled);
        Assert.False(Find("~O~pen").Disabled);
        Assert.False(Find("E~x~it").Disabled);
        Assert.Empty(_app.TryMode.PreviewCommands);
        AssertDesignerRestored();
        // The designer's own command states are back.
        _app.UpdateCommandStates();
        Assert.True(TView.CommandEnabled(Cmd.Try));
    }

    [Fact]
    public void MenuTry_WithTheMouse_OpensTheTestedMenuInTheMenuBar()
    {
        Target("menu.main");
        _app.TryMode.Started = t =>
        {
            _app.Redraw();
            int help = ScreenRow(0).IndexOf("Help", StringComparison.Ordinal);
            Assert.True(help > 0);
            var title = new TPoint(help, 0);
            // Press and release on "Help", then click "About" in the box that opens
            // under it (frame on row 1, first item on row 2).
            var about = new TPoint(help + 1, 2);
            TEventQueue.Enqueue(Down(title));
            TEventQueue.Enqueue(Up(title));
            TEventQueue.Enqueue(Down(about));
            TEventQueue.Enqueue(Up(about));
            TEventQueue.Enqueue(Key(Keys.kbEsc));
        };

        Dispatch(Command(Cmd.Try));

        Assert.Equal(new ushort[] { 1000 }, _app.TryMode.PreviewCommands);
        AssertDesignerRestored();
    }

    // ── Status line ───────────────────────────────────────────────────────

    [Fact]
    public void StatusTry_ReplacesTheApplicationStatusLine_AndEscRestoresIt()
    {
        Target("status.main");
        string text = _app.Session.RenderText();
        TView tested = null;
        string row24 = null, row0 = null;
        _app.TryMode.Started = t =>
        {
            tested = t.TestedView;
            _app.Redraw();
            row24 = ScreenRow(24);
            row0 = ScreenRow(0);
            Assert.Same(tested, _app.StatusLine);
            Assert.Equal(_designerStatus.GetBounds(), tested.GetBounds());
            Assert.Null(_designerStatus.owner);
        };

        Dispatch(Command(Cmd.Try), Key(Keys.kbEsc));

        Assert.IsAssignableFrom<TStatusLine>(tested);
        Assert.Contains("F1 Help", row24);
        Assert.Contains("Alt+X Exit", row24);
        Assert.DoesNotContain("Ctrl+F9", row24);
        Assert.Contains("Operations", row0);   // the designer's menu bar stays
        AssertDesignerRestored();
        Assert.Null(tested.owner);
        Assert.Equal(text, _app.Session.RenderText());
        // The restored status line shows the designer's hints again.
        Assert.NotEmpty(((TStatusLine)_app.StatusLine).Hint(Cmd.Save));
    }

    [Fact]
    public void StatusTry_KeysAndHelpContextRanges()
    {
        Target("status.main");
        // F3 is only in the second range (help contexts 1000..1999): nothing at first.
        Dispatch(Command(Cmd.Try), Key(Keys.kbF3), Key(Keys.kbPgDn), Key(Keys.kbF3),
                 Key(Keys.kbPgUp), Key(Keys.kbF1), Key(Keys.kbAltX), Key(Keys.kbEsc));

        Assert.Equal(new ushort[] { Views.cmOpen, Views.cmHelp, Views.cmQuit }, _app.TryMode.PreviewCommands);
        Assert.Empty(_messages);   // cmQuit was only reported
        AssertDesignerRestored();
    }

    private string ScreenText()
    {
        var rows = new List<string>();
        for (int y = 0; y < 25; y++) rows.Add(ScreenRow(y));
        return string.Join("\n", rows);
    }

    // RD15-08 acceptance: the Try window kept showing range 1 and "No command chosen yet"
    // after PgDn and a key, because only its buffered group was redrawn. The screen is read
    // right after each change, without a full redraw.
    [Fact]
    public void StatusTry_TheTryWindowShowsTheNewRangeAndCommandOnScreen()
    {
        Target("status.main");
        var seen = new List<string>();
        _app.TryMode.Refreshed = _ => seen.Add(ScreenText());

        Dispatch(Command(Cmd.Try), Key(Keys.kbPgDn), Key(Keys.kbF3), Key(Keys.kbEsc));

        Assert.Equal(2, seen.Count);
        Assert.Contains("range 2 of 2: 1000..1999", seen[0]);
        Assert.Contains("No command chosen yet.", seen[0]);
        Assert.Contains("Last command: cmOpen", seen[1]);
        Assert.DoesNotContain("No command chosen yet.", seen[1]);
        // The whole first line fits on an 80-column screen.
        Assert.Contains("Trying status line \"status.main\" in the program's status line.", seen[0]);
        AssertDesignerRestored();
    }

    [Fact]
    public void StatusTry_ClickOnAnItem_IsReported()
    {
        Target("status.main");
        _app.TryMode.Started = t =>
        {
            _app.Redraw();
            int help = ScreenRow(24).IndexOf("Help", StringComparison.Ordinal);
            TEventQueue.Enqueue(Down(new TPoint(help, 24)));
            TEventQueue.Enqueue(Up(new TPoint(help, 24)));
            TEventQueue.Enqueue(Key(Keys.kbEsc));
        };

        Dispatch(Command(Cmd.Try));

        Assert.Equal(new ushort[] { Views.cmHelp }, _app.TryMode.PreviewCommands);
        AssertDesignerRestored();
    }

    // ── Lifecycle and safety ──────────────────────────────────────────────

    [Fact]
    public void Try_UsesUnsavedEdits()
    {
        _app.Execute(Cmd.NewMenu);   // unsaved: ~F~ile / E~x~it
        string key = _app.TryTarget().Key;
        Assert.NotEqual("menu.main", key);
        string text = _app.Session.RenderText();
        string row0 = null;
        _app.TryMode.Started = t =>
        {
            _app.Redraw();
            row0 = ScreenRow(0);
        };

        Dispatch(Command(Cmd.Try), Key(Keys.kbAltF), Char('x'), Key(Keys.kbEsc));

        Assert.Contains("File", row0);
        Assert.DoesNotContain("Help", row0);
        Assert.Equal(new ushort[] { Views.cmQuit }, _app.TryMode.PreviewCommands);
        Assert.True(_app.IsModified);
        Assert.Equal(text, _app.Session.RenderText());
        AssertDesignerRestored();
    }

    [Fact]
    public void Try_CannotStartInsideTry()
    {
        Target("menu.main");
        int started = 0;
        bool nested = true;
        _app.TryMode.Started = t =>
        {
            started++;
            nested = t.Run(new TMenuBar(new TRect(0, 0, 80, 1), (TMenu)null), DesignResourceKind.Menu, "again");
            _app.Execute(Cmd.Try);   // F9 inside Try does nothing either
        };

        Dispatch(Command(Cmd.Try), Key(Keys.kbEsc));

        Assert.Equal(1, started);
        Assert.False(nested);
        AssertDesignerRestored();
    }

    [Fact]
    public void Try_ExceptionInsideTry_RestoresTheDesigner()
    {
        Target("status.main");
        var commands = new TCommandSet();
        _app.UpdateCommandStates();
        TView.GetCommands(commands);
        _app.TryMode.Started = _ => throw new InvalidOperationException("boom");

        Assert.Throws<InvalidOperationException>(() => _app.Execute(Cmd.Try));

        AssertDesignerRestored();
        var after = new TCommandSet();
        TView.GetCommands(after);
        Assert.True(commands.Equals(after));
    }

    [Fact]
    public void Try_CompileError_ReplacesNothing_AndReports()
    {
        // A menu item whose command is not declared: the script loads, but does not compile.
        string path = _ownDir.Write("broken.trc", """
            resource menu "menu.bad" {
              submenu "~F~ile" {
                item "~O~pen" command=cmNotDeclared;
              }
            }
            """);
        Assert.True(_app.OpenFile(path));
        bool started = false;
        _app.TryMode.Started = _ => started = true;
        _app.Explorer.SelectResource(_app.CurrentDocument.Resources.Single().Id);
        _app.Explorer.Select();

        _app.Execute(Cmd.Try);

        Assert.False(started);
        Assert.NotNull(_app.LastMessage);
        AssertDesignerRestored();
    }

    [Fact]
    public void Try_KeepsWindowOrderAndFocus()
    {
        Target("menu.main");
        var order = new List<TView>();
        _app.DeskTop.ForEachView(v => order.Add(v));
        var current = _app.DeskTop.current;

        Dispatch(Command(Cmd.Try), Key(Keys.kbAltF), Key(Keys.kbEsc), Key(Keys.kbEsc));

        var after = new List<TView>();
        _app.DeskTop.ForEachView(v => after.Add(v));
        Assert.Equal(order, after);
        Assert.Same(current, _app.DeskTop.current);
        Assert.True(current.GetState(Views.sfSelected));
        AssertDesignerRestored();
    }

    [Fact]
    public void DialogTry_StillRunsTheDialog()
    {
        Target("dialog.main");
        // The dialog itself runs modally; Esc closes it. No menu or status line is replaced.
        Dispatch(Command(Cmd.Try), Key(Keys.kbEsc));
        Assert.False(_app.TryMode.IsActive);
        Assert.Empty(_app.TryMode.PreviewCommands);
        AssertDesignerRestored();
    }
}
