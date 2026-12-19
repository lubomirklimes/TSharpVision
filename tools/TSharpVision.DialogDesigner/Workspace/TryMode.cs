using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Model;

namespace TSharpVision.DialogDesigner.Workspace;

/// <summary>
/// Try mode for menu bars and status lines: the compiled runtime object takes the place
/// of the designer's own menu bar or status line until Esc, the way the program that
/// loads the resource will show it.
/// <para>
/// Lifecycle (one for both kinds):
/// <list type="number">
///   <item>The caller compiles the current script (unsaved edits included) and reads the
///   resource back as a runtime <see cref="TMenuBar"/> or <see cref="TStatusLine"/>
///   (<see cref="RuntimePreview.Load"/>). A compile error stops here; nothing was replaced.</item>
///   <item><see cref="Run"/> saves the designer's command set and replaces it with the set a
///   freshly started program has, so the tested items are enabled or disabled as they
///   would be at run time and the designer's own command states cannot leak in.</item>
///   <item>The tested view is put in the program at the exact z-order position and bounds
///   of the designer's view, which is removed (not shut down) and kept.
///   <see cref="TProgram.MenuBar"/> or <see cref="TProgram.StatusLine"/> points at the
///   tested view, so the program's own event routing (status-line key and mouse
///   pre-filter, help-context hints) applies to it.</item>
///   <item>A small modal <see cref="TryModeWindow"/> runs the event loop. Every command the
///   tested menu or status line produces arrives there (or, for <c>cmQuit</c>, at the
///   application, which hands it over) and is only reported, never executed.</item>
///   <item>Esc ends the loop. In a <c>finally</c> block the designer's views are put back in
///   their positions, the tested view is removed and shut down, the command set is
///   restored and the status line is updated. This runs after a normal exit and after an
///   exception alike; the document is never touched.</item>
/// </list>
/// </para>
/// </summary>
internal sealed class TryMode
{
    /// <summary>Command of the "Esc Return" item of the status line shown while a menu bar is tried.</summary>
    internal const ushort CmTryReturn = 0xFE10;

    private readonly TProgram _app;

    internal TProgram App => _app;
    private readonly Func<ushort, string> _commandName;
    private readonly List<ushort> _commands = new();

    public TryMode(TProgram app, Func<ushort, string> commandName)
    {
        _app = app;
        _commandName = commandName ?? (c => c.ToString());
    }

    /// <summary>True while a menu bar or status line is being tried.</summary>
    public bool IsActive { get; private set; }

    /// <summary>The kind being tried, while <see cref="IsActive"/>.</summary>
    public DesignResourceKind Kind { get; private set; }

    /// <summary>The resource key being tried.</summary>
    public string Key { get; private set; }

    /// <summary>The tested view while <see cref="IsActive"/>.</summary>
    internal TView TestedView { get; private set; }

    /// <summary>The modal window that runs the Try loop, while <see cref="IsActive"/>.</summary>
    internal TryModeWindow Window { get; private set; }

    /// <summary>Commands the tested resource produced during the last Try, in order.</summary>
    public IReadOnlyList<ushort> PreviewCommands => _commands;

    /// <summary>The last report line ("cmOpen (102) - preview only, not executed").</summary>
    public string LastReport { get; private set; }

    /// <summary>Called once the tested view is in place, before the loop runs (tests).</summary>
    internal Action<TryMode> Started { get; set; }

    /// <summary>Called after the Try window has redrawn its lines for a new command or range (tests).</summary>
    internal Action<TryMode> Refreshed { get; set; }

    /// <summary>
    /// Tries a loaded menu bar or status line until Esc. Returns false (and replaces
    /// nothing) when a Try is already running or the object is not a menu bar or status line.
    /// </summary>
    public bool Run(object loaded, DesignResourceKind kind, string key)
    {
        if (IsActive || _app?.DeskTop == null) return false;
        if (kind == DesignResourceKind.Menu && loaded is not TMenuBar) return false;
        if (kind == DesignResourceKind.StatusBar && loaded is not TStatusLine) return false;
        if (kind is not (DesignResourceKind.Menu or DesignResourceKind.StatusBar)) return false;

        var savedCommands = new TCommandSet();
        TView.GetCommands(savedCommands);
        var originalBar = _app.MenuBar;
        var originalStatus = _app.StatusLine;
        TMenuBar testBar = null;
        TStatusLine testStatus = null;
        TryModeWindow window = null;

        _commands.Clear();
        LastReport = null;
        IsActive = true;
        Kind = kind;
        Key = key;
        try
        {
            TView.SetCommands(FreshProgramCommands());

            var full = _app.GetExtent();
            if (kind == DesignResourceKind.Menu)
            {
                testBar = (TMenuBar)loaded;
                var r = originalBar?.GetBounds() ?? new TRect(full.a.x, full.a.y, full.b.x, full.a.y + 1);
                testBar.SetBounds(r);
                testBar.growMode = Views.gfGrowHiX;
                Replace(originalBar, testBar);
                _app.MenuBar = testBar;
                TestedView = testBar;

                // The status line explains how to leave; its F10 opens the tested menu.
                testStatus = new TryStatusLine(StatusBounds(originalStatus, full), ReturnDefs(), () => LastReport ?? $"Trying menu bar \"{key}\"");
            }
            else
            {
                var loadedStatus = (TStatusLine)loaded;
                // The runtime status definitions, in a status line that leaves Esc to Try mode.
                testStatus = new TryStatusLine(StatusBounds(originalStatus, full), loadedStatus.Defs, null);
                loadedStatus.Defs = null;
                loadedStatus.ShutDown();
                TestedView = testStatus;
            }
            Replace(originalStatus, testStatus);
            _app.StatusLine = testStatus;

            window = new TryModeWindow(this, _app.DeskTop.GetExtent(), kind == DesignResourceKind.StatusBar ? testStatus.Defs : null);
            Window = window;
            Started?.Invoke(this);
            _app.DeskTop.ExecView(window);
            return true;
        }
        finally
        {
            Window = null;
            if (window != null)
            {
                if (window.owner != null) window.owner.Remove(window);
                window.ShutDown();
            }
            if (testStatus != null)
            {
                Restore(testStatus, originalStatus);
                _app.StatusLine = originalStatus;
                testStatus.ShutDown();
            }
            if (testBar != null)
            {
                Restore(testBar, originalBar);
                _app.MenuBar = originalBar;
                testBar.ShutDown();
            }
            TestedView = null;
            TView.SetCommands(savedCommands);
            IsActive = false;
            originalStatus?.Update();
            originalStatus?.DrawView();
            originalBar?.DrawView();
        }
    }

    /// <summary>Notes a command of the tested resource. It is never executed.</summary>
    internal void Report(ushort command)
    {
        _commands.Add(command);
        LastReport = $"{_commandName(command)} ({command}) - preview only, not executed";
        _app.StatusLine?.DrawView();
        Window?.Refresh();
    }

    /// <summary>The command set of a program that has just started (no window open).</summary>
    internal static TCommandSet FreshProgramCommands()
    {
        var set = new TCommandSet();
        set.EnableAll();
        foreach (ushort c in new[] { Views.cmZoom, Views.cmClose, Views.cmResize, Views.cmNext, Views.cmPrev, Views.cmMinimize })
            set.DisableCmd(c);
        return set;
    }

    private static TRect StatusBounds(TStatusLine original, TRect full)
        => original?.GetBounds() ?? new TRect(full.a.x, full.b.y - 1, full.b.x, full.b.y);

    private static TStatusDef ReturnDefs()
        => new(0, 0xFFFF,
               new TStatusItem("~Esc~ Return to designer", Keys.kbEsc, CmTryReturn,
               new TStatusItem("~F10~ Menu", Keys.kbF10, Views.cmMenu, null)), null);

    /// <summary>Puts <paramref name="replacement"/> where <paramref name="original"/> is, and takes the original out.</summary>
    private void Replace(TView original, TView replacement)
    {
        if (original?.owner == _app)
        {
            _app.InsertBefore(replacement, original);
            _app.Remove(original);
        }
        else
        {
            _app.Insert(replacement);
        }
    }

    /// <summary>Puts <paramref name="original"/> back where <paramref name="replacement"/> is, and takes the replacement out.</summary>
    private void Restore(TView replacement, TView original)
    {
        if (replacement.owner == _app)
        {
            if (original != null && original.owner == null) _app.InsertBefore(original, replacement);
            _app.Remove(replacement);
        }
        else if (original != null && original.owner == null)
        {
            _app.Insert(original);
        }
    }
}

/// <summary>
/// A status line for Try mode. It behaves like <see cref="TStatusLine"/> except that it
/// leaves Esc alone, so Esc always ends Try mode (a tested <c>Esc</c> item still works
/// with the mouse).
/// </summary>
internal sealed class TryStatusLine : TStatusLine
{
    private readonly Func<string> _hint;

    public TryStatusLine(TRect bounds, TStatusDef defs, Func<string> hint) : base(bounds, defs)
    {
        _hint = hint;
    }

    public override void HandleEvent(ref TEvent ev)
    {
        if (ev.What == Events.evKeyDown && ev.keyDown.keyCode == Keys.kbEsc) return;
        base.HandleEvent(ref ev);
    }

    public override string Hint(ushort aHelpCtx) => _hint?.Invoke() ?? string.Empty;
}

/// <summary>
/// The small modal window that runs Try mode: it explains what is tried, shows the last
/// command the tested resource produced, and routes input to the tested menu bar. For a
/// status line, PgUp and PgDn switch between its help-context ranges.
/// </summary>
internal sealed class TryModeWindow : TWindow
{
    private readonly TryMode _mode;
    private readonly List<(ushort Min, ushort Max)> _ranges = new();
    private readonly TryInfoView _info;
    private int _range;

    public TryModeWindow(TryMode mode, TRect desktop, TStatusDef defs)
        : base(Bounds(desktop), "Try", Views.wnNoNumber)
    {
        _mode = mode;
        flags = 0;
        palette = (short)Views.wpGrayWindow;
        for (var d = defs; d != null; d = d.Next)
            _ranges.Add((d.Min, d.Max));
        if (_ranges.Count > 0) helpCtx = _ranges[0].Min;
        _info = new TryInfoView(new TRect(1, 1, size.x - 1, size.y - 1), Lines);
        Insert(_info);
    }

    /// <summary>
    /// Redraws the lines. The window is a buffered group, so its own DrawView only copies
    /// the cached picture: the line view has to draw itself.
    /// </summary>
    internal void Refresh()
    {
        _info.DrawView();
        _mode.Refreshed?.Invoke(_mode);
    }

    private static TRect Bounds(TRect desk)
    {
        // 76 columns: the longest fixed line plus a resource key fit on an 80-column screen.
        int w = Math.Min(desk.b.x - desk.a.x, 76), h = Math.Min(desk.b.y - desk.a.y, 7);
        int x = desk.a.x + Math.Max(0, (desk.b.x - desk.a.x - w) / 2);
        int y = desk.a.y + Math.Max(0, Math.Min(3, desk.b.y - desk.a.y - h));
        return new TRect(x, y, x + w, y + h);
    }

    /// <summary>The help-context range selected for a tried status line (index into its definitions).</summary>
    internal int RangeIndex => _range;

    internal IReadOnlyList<string> Lines()
    {
        var lines = new List<string>();
        if (_mode.Kind == DesignResourceKind.Menu)
        {
            lines.Add($"Trying menu bar \"{_mode.Key}\" in the program's menu bar.");
            lines.Add("F10, Alt+letter or the mouse open its menus. Esc returns.");
        }
        else
        {
            lines.Add($"Trying status line \"{_mode.Key}\" in the program's status line.");
            lines.Add(_ranges.Count > 1
                ? $"Help context {helpCtx} (range {_range + 1} of {_ranges.Count}: {_ranges[_range].Min}..{_ranges[_range].Max}). PgUp/PgDn"
                : "Press the item keys or click the items. Esc returns.");
        }
        lines.Add(_mode.LastReport != null ? "Last command: " + _mode.LastReport : "No command chosen yet.");
        return lines;
    }

    public override void HandleEvent(ref TEvent ev)
    {
        var app = _mode.App;
        var bar = _mode.Kind == DesignResourceKind.Menu ? app?.MenuBar : null;
        switch (ev.What)
        {
            case Events.evKeyDown:
                if (ev.keyDown.keyCode == Keys.kbEsc)
                {
                    EndModal(Views.cmCancel);
                }
                else if (_mode.Kind == DesignResourceKind.StatusBar && ev.keyDown.keyCode is Keys.kbPgUp or Keys.kbPgDn)
                {
                    SelectRange(_range + (ev.keyDown.keyCode == Keys.kbPgDn ? 1 : -1));
                }
                else if (bar != null)
                {
                    if (ev.keyDown.keyCode == Keys.kbF10) OpenMenu(bar);
                    else bar.HandleEvent(ref ev);
                }
                ClearEvent(ref ev);
                return;

            case Events.evMouseDown:
                if (bar != null && bar.MouseInView(ev.mouse.where))
                    bar.HandleEvent(ref ev);
                ClearEvent(ref ev);
                return;

            case Events.evCommand:
                if (ev.message.command == TryMode.CmTryReturn)
                    EndModal(Views.cmCancel);
                else if (bar != null && ev.message.command == Views.cmMenu)
                    OpenMenu(bar);
                else
                    _mode.Report(ev.message.command);
                ClearEvent(ref ev);
                return;
        }
        base.HandleEvent(ref ev);
    }

    private static void OpenMenu(TMenuBar bar)
    {
        var e = new TEvent { What = Events.evCommand };
        e.message.command = Views.cmMenu;
        bar.HandleEvent(ref e);
    }

    internal void SelectRange(int index)
    {
        if (_ranges.Count == 0) return;
        _range = (index % _ranges.Count + _ranges.Count) % _ranges.Count;
        helpCtx = _ranges[_range].Min;
        _mode.App.StatusLine?.Update();
        Refresh();
    }

    // Esc and the close box are handled above; nothing else may end Try mode.
    public override void Close()
    {
    }
}

/// <summary>Draws the lines of the Try window.</summary>
internal sealed class TryInfoView : TView
{
    private readonly Func<IReadOnlyList<string>> _lines;

    public TryInfoView(TRect bounds, Func<IReadOnlyList<string>> lines) : base(bounds)
    {
        _lines = lines;
        growMode = Views.gfGrowHiX | Views.gfGrowHiY;
    }

    public override void Draw()
    {
        var lines = _lines();
        ushort color = GetColor(1);
        for (int y = 0; y < size.y; y++)
        {
            var b = new TDrawBuffer();
            b.moveChar(0, ' ', color, size.x);
            int index = y - 1;
            if (index >= 0 && index < lines.Count)
                b.moveStr(1, lines[index].Length > size.x - 2 ? lines[index][..(size.x - 2)] : lines[index], color);
            WriteLine(0, y, size.x, 1, b);
        }
    }

    private static readonly TPalette Palette = new("\x06", 1);
    public override TPalette GetPalette() => Palette;
}
