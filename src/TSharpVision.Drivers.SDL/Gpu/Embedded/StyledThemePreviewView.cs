using System.Diagnostics.CodeAnalysis;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Semantics;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.Drivers.SDL.Themes;

/// <summary>
/// A live picture of views of its own (a menu bar, windows, a status line) in a theme of its own, drawn by the SDL GPU
/// driver's styled renderer, while the rest of the screen keeps the active theme.
/// </summary>
/// <remarks>
/// <para>Experimental. UI thread only. The theme is never applied to the driver, listed in a catalog or written.</para>
/// <para>The content is a specimen: a tree of its own with its own command set, laid out and drawn but never operated.
/// It gets no keys, no mouse, no hover and no commands, and this view cannot be focused. Give the content the states to
/// show (focus, selection, an open menu) while composing it. The view itself takes the mouse events over it and does
/// nothing with them, so they reach nothing else; keys stay with the application.</para>
/// <para>Shut the view down when it is done: until then it observes the application's frames.</para>
/// <para>The content has a geometry of its own: the view's rectangle of host cells is a pixel rectangle, and
/// the theme's own cell (its font-owned grid with <c>cellGrid: font</c>, otherwise the base font's cell) is laid out in
/// it in whole cells, anchored top-left, with the remainder left as a margin. The content's root has that many columns
/// and rows. <see cref="Diagnostics"/> tells what was rendered.</para>
/// </remarks>
[Experimental(StyledThemeDocument.DiagnosticId)]
public sealed class StyledThemePreviewView : TView
{
    private const ushort cmProblemChanged = 0xFE24; // posted to this view

    private readonly Action<TGroup> _compose;
    private readonly Action<TProgram> _observer;
    private readonly GpuEmbeddedLink _link;
    private readonly SemanticSnapshotBuilder _builder = new();
    private readonly List<CellRect> _visible = [];
    private readonly List<CellRect> _scratch = [];

    private ContentRoot? _root;
    private StyledThemeSnapshot? _theme;
    private SDLGpuDriver? _driver;
    private GpuEmbeddedContent? _content;
    private GpuEmbeddedFrame? _frame;
    private string? _unavailable;
    private bool _changed = true;
    private bool _shutDown;

    // TV20-R2c: the preview's own geometry, decided for the theme, the view's size and the host's cell.
    private PreviewGridDecision _decision = PreviewGridDecision.Base;
    private PreviewGeometry? _geometry;
    private (TSharpVision.Drivers.SDL.Gpu.Styled.StyledTheme? Theme, object? Fonts, int Columns, int Rows, (int, int, float) Host, int Answers, (bool, int, int) GridInputs)? _layoutKey;
    private long _generation;
    private StyledThemePreviewDiagnostics? _diagnostics;
    private (PreviewTypographyReport?, PreviewGeometry?, PreviewGridDecision, object, bool) _diagnosticsKey;

    // The content's side of the process-wide view statics, and the application's while the content has them.
    private TCommandSet _commands;
    private TCommandSet? _outsideCommands;
    private bool _outsideChanged;
    private TView? _outsideModal; // of the application: a picker over the editor is none of the content's business

    /// <summary>Creates a preview and composes its content.</summary>
    /// <param name="bounds">The view's bounds in its owner.</param>
    /// <param name="compose">
    /// Fills the content's root group, which has this view's size and the standard application palette. It runs again
    /// whenever the size changes, on an empty root.
    /// </param>
    public StyledThemePreviewView(TRect bounds, Action<TGroup> compose) : base(bounds)
    {
        ArgumentNullException.ThrowIfNull(compose);
        _compose = compose;
        eventMask |= Tv.positionalEvents | Events.evMouseWheel; // taken, so that nothing under the picture gets them
        _commands = new TCommandSet(curCommandSet);
        _link = new GpuEmbeddedLink(() => Post(cmProblemChanged));
        _observer = BeforePresent;
        _unavailable = UnavailableReason();
        Relayout();
        Compose();
        PixelGraphicsSynchronization.RegisterSceneObserver(_observer);
    }

    /// <summary>
    /// The theme the content is shown in, or null for none. Setting it only stores it: the next frame shows the
    /// newest one, so a drag costs one preview per frame.
    /// </summary>
    public StyledThemeSnapshot? Theme
    {
        get => _theme;
        set
        {
            if (ReferenceEquals(value, _theme)) return;
            if (value != null && _theme != null && value.Theme.Equals(_theme.Theme)) return; // the same pixels
            bool appears = (value == null) != (_theme == null);
            _theme = value;
            _changed = true;
            // TV20-R2c: another cell is another layout of the content, made now (not in a frame).
            if (Relayout() && !_shutDown) Compose();
            if (appears) DrawView();
            TEventQueue.Wake(); // a pre-present pass
        }
    }

    /// <summary>
    /// Why what is shown is not exactly the theme, or null: no SDL GPU styled renderer, a failure to draw it, or a
    /// font of the theme that could not be opened.
    /// </summary>
    public string? Problem => _unavailable ?? _link.Failure ?? _link.FontProblem;

    /// <summary>
    /// The preview's geometry and what the renderer last drew it with (fonts, grid, fallbacks, findings
    /// only the renderer can know), or null before a theme and a GPU driver give it a geometry. Experimental.
    /// </summary>
    public StyledThemePreviewDiagnostics? Diagnostics
    {
        get
        {
            if (_geometry is not { } geometry || _theme == null) return null;
            // Report and generation belong together (GpuEmbeddedLink.Drawn).
            long drawn = _link.DrawnGeneration;
            PreviewTypographyReport? report = _link.Typography;
            // The content published last can still be the theme before the newest edit.
            bool current = report != null && _content is { } content && drawn == content.Generation
                && ReferenceEquals(content.Theme, _theme.Theme) && report.Geometry.Equals(geometry) && report.Decision.Equals(_decision);
            var key = (report, geometry, _decision, (object)_theme.Theme, current);
            if (_diagnostics == null || !_diagnosticsKey.Equals(key))
            {
                // A report of another geometry or grid describes fonts the preview no longer has: only the geometry.
                bool fits = report != null && report.Geometry.Equals(geometry) && report.Decision.Equals(_decision);
                _diagnostics = new StyledThemePreviewDiagnostics(geometry, _decision, _theme.Theme, fits ? report : null, current);
                _diagnosticsKey = key;
            }
            return _diagnostics;
        }
    }

    internal PreviewGeometry? GeometryForTesting => _geometry;

    // What the backdrop cells say: why nothing is composed, or nothing.
    internal string BackdropText => _unavailable ?? _link.Failure ?? (_theme == null ? "Nothing to preview."
        : _geometry is { IsEmpty: true } g ? $"The view is too small for one {g.CellWidth}x{g.CellHeight}-pixel cell of this theme." : "");

    internal PreviewGridDecision DecisionForTesting => _decision;

    internal TGroup? ContentForTesting => _root;

    internal GpuEmbeddedFrame? FrameForTesting => _frame;

    internal GpuEmbeddedLink LinkForTesting => _link;

    /// <inheritdoc />
    public override void Draw()
    {
        // The cells are only a backdrop: the theme's pixels are composed over them.
        string text = BackdropText;
        ushort colour = GetColor(1);
        Span<TScreenChar> row = stackalloc TScreenChar[Math.Max(1, size.x)];
        var buffer = new TDrawBuffer(row);
        int width = Math.Max(1, size.x - 2);
        for (int y = 0; y < size.y; y++)
        {
            buffer.moveChar(0, ' ', colour, size.x);
            int at = (y - 1) * width;
            if (y > 0 && at < text.Length && size.x > 2)
                buffer.moveStr(1, text.Substring(at, Math.Min(width, text.Length - at)), colour);
            WriteLine(0, y, size.x, 1, buffer);
        }
    }

    /// <inheritdoc />
    public override void SetState(ushort aState, bool enable)
    {
        base.SetState(aState, enable);
        // Composing moved the hardware caret before this view was on screen.
        if (enable && aState == Tv.sfExposed) RestoreCaret();
    }

    /// <inheritdoc />
    public override void ChangeBounds(TRect bounds)
    {
        bool resized = bounds.b.x - bounds.a.x != size.x || bounds.b.y - bounds.a.y != size.y;
        SetBounds(bounds);
        bool relaid = Relayout();
        if ((resized || relaid) && !_shutDown) Compose();
        DrawView();
    }

    /// <inheritdoc />
    public override void HandleEvent(ref TEvent @event)
    {
        if (@event.What == Events.evCommand && @event.message.command == cmProblemChanged)
        {
            ClearEvent(ref @event);
            DrawView();
            return;
        }
        base.HandleEvent(ref @event);
        if (IsPositional(@event.What)) ClearEvent(ref @event); // a picture: nothing in it answers
    }

    /// <inheritdoc />
    public override void ShutDown()
    {
        if (!_shutDown)
        {
            _shutDown = true;
            PixelGraphicsSynchronization.UnregisterSceneObserver(_observer);
            Withdraw();
            if (_root is { } root)
            {
                Enter();
                try { root.ShutDown(); }
                finally
                {
                    _root = null;
                    Leave();
                }
                RestoreCaret();
            }
            _content = null;
            _theme = null;
            _diagnostics = null;
        }
        base.ShutDown();
    }

    // ── The content's world ──────────────────────────────────────────────────────────────────────────────────────

    // The statics are swapped by reference: nothing is copied, and the application gets exactly its own set back.
    private void Enter()
    {
        _outsideCommands = curCommandSet;
        _outsideChanged = commandSetChanged;
        _outsideModal = ModalTopView;
        ModalTopView = null; // the content has no loop of its own
        curCommandSet = _commands;
        commandSetChanged = false;
    }

    private void Leave()
    {
        try
        {
            // What Idle does for a program: the buttons and bars follow the commands.
            if (commandSetChanged && _root != null) Message(_root, Events.evBroadcast, Tv.cmCommandSetChanged, null);
        }
        finally
        {
            ModalTopView = _outsideModal;
            _outsideModal = null;
            _commands = curCommandSet;
            curCommandSet = _outsideCommands!;
            commandSetChanged = _outsideChanged;
            _outsideCommands = null;
        }
    }

    private void Compose()
    {
        _changed = true;
        _content = null;
        Enter();
        try
        {
            _root?.ShutDown();
            _root = null;
            (int columns, int rows) = ContentSize;
            if (columns <= 0 || rows <= 0) return;
            _root = new ContentRoot(columns, rows);
            _compose(_root);
            _root.Redraw();
        }
        finally { Leave(); }
        RestoreCaret();
    }

    // ── TV20-R2c: geometry ───────────────────────────────────────────────────────────────────────────────────────

    // The content root's columns and rows: the preview grid, or the view's cells without a GPU driver.
    private (int Columns, int Rows) ContentSize => _geometry is { } g ? (g.Columns, g.Rows) : (size.x, size.y);

    /// <summary>
    /// Decides the grid and the geometry again when the theme, the view's size, the host's cell or a late pixel-face
    /// answer changed. True when the content's columns or rows changed (the content is composed again).
    /// </summary>
    private bool Relayout()
    {
        if (TDisplay.driver is not SDLGpuDriver driver)
        {
            bool had = _geometry != null;
            (_geometry, _decision, _layoutKey) = (null, PreviewGridDecision.Base, null);
            return had && (_root == null || _root.size.x != size.x || _root.size.y != size.y);
        }
        var key = (_theme?.Theme, (object?)_theme?.Fonts, size.x, size.y, driver.HostCell, driver.GridAnswers, driver.PreviewGridInputs);
        if (_layoutKey is { } known && known.Equals(key)) return false; // no boxing: idle passes allocate nothing
        PreviewGridDecision decision = _theme is { } theme ? driver.ResolvePreviewGrid(theme.Theme, theme.Fonts) : PreviewGridDecision.Base;
        PreviewGeometry geometry = driver.PreviewGeometryFor(size.x, size.y, decision);
        _layoutKey = key;
        (int columns, int rows) before = ContentSize;
        _decision = decision;
        if (!geometry.Equals(_geometry))
        {
            bool emptied = geometry.IsEmpty != (_geometry?.IsEmpty ?? false);
            _geometry = geometry;
            _changed = true;
            if (emptied) Post(cmProblemChanged); // the backdrop's text changed; drawn outside a pre-present pass
        }
        (int Columns, int Rows) after = ContentSize;
        return after != before || (_root == null && after.Columns > 0 && after.Rows > 0)
            || (_root != null && (_root.size.x != after.Columns || _root.size.y != after.Rows));
    }

    private static bool IsPositional(ushort what) =>
        (what & Tv.positionalEvents) != 0 || what == Events.evMouseWheel || what == Events.evMouseUp
        || what == Events.evMouseMove || what == Events.evMouseAuto;

    // Views of the content position the hardware caret in content coordinates. It is hidden first: an application whose
    // window has no focused view (this preview's own) sets none, and the content's would stay on the screen.
    private void RestoreCaret()
    {
        TDisplay.SetCursorType(0);
        Screen()?.ResetCursor();
    }

    private TProgram? Screen()
    {
        TGroup? top = owner;
        while (top?.owner != null) top = top.owner;
        return top as TProgram;
    }

    // ── One frame ────────────────────────────────────────────────────────────────────────────────────────────────

    private static string? UnavailableReason() => TDisplay.driver is SDLGpuDriver driver
        ? driver.StyledThemeUnavailableReason
        : "Live preview needs the SDL GPU driver.";

    // Pre-present, UI thread: publishes what changed since the last pass, and only that. It draws nothing.
    private void BeforePresent(TProgram presenting)
    {
        if (_shutDown || _outsideCommands != null) return; // or presented by a loop started while composing
        TProgram? screen = Screen();
        if (screen == null)
        {
            Withdraw();
            return;
        }
        if (!ReferenceEquals(screen, presenting)) return;

        // A density change or a pixel-face check that answered since: the same rules as an edit, outside the frame's draw.
        if (Relayout()) Compose();
        string? unavailable = UnavailableReason();
        if (unavailable != _unavailable)
        {
            _unavailable = unavailable;
            Post(cmProblemChanged);
        }
        if (TDisplay.driver is not SDLGpuDriver driver || _root is not { } root || _theme is not { } theme
            || _geometry is not { IsEmpty: false } geometry)
        {
            Withdraw();
            return;
        }
        // In the classic look a shadow is cells, so they stay; a styled look draws its shadows over the surface.
        TPoint at = MakeGlobal(new TPoint(0, 0));
        bool shown = ComputeVisible(at, shadowsCover: driver.StyledTheme == null);
        if (_visible.Count == 0)
        {
            // Covered, for example by a window that was brought to the front: the surface is kept as it is and
            // nothing of it is composed. Hidden, it is released.
            if (shown && _frame is { } last && ReferenceEquals(driver, _driver))
            {
                if (last.Visible.Length > 0) _frame = last with { Visible = [] };
                driver.SetEmbeddedFrame(_link, _frame);
            }
            else Withdraw();
            return;
        }
        if (!ReferenceEquals(driver, _driver))
        {
            Withdraw();
            _driver = driver;
        }
        if (_changed || _content == null || !ReferenceEquals(_content.Geometry, geometry))
            UpdateContent(root, theme, geometry);

        GpuEmbeddedFrame? frame = _frame;
        if (frame == null || !ReferenceEquals(frame.Content, _content) || frame.X != at.x || frame.Y != at.y
            || !System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_visible).SequenceEqual(frame.Visible))
            _frame = frame = new GpuEmbeddedFrame(_link, _content!, at.x, at.y, [.. _visible]);
        driver.SetEmbeddedFrame(_link, frame);
    }

    private void UpdateContent(ContentRoot root, StyledThemeSnapshot theme, PreviewGeometry geometry)
    {
        Enter(); // adapters ask which commands are enabled
        SemanticSnapshot scene;
        try { scene = _builder.Capture(root); }
        finally { Leave(); }
        _changed = false;

        (int x, int y, ushort type) = Caret(root);
        ScreenBuffer cells = root.buffer!;
        if (_content is { } last && ReferenceEquals(last.Theme, theme.Theme) && ReferenceEquals(last.Geometry, geometry)
            && last.Grid.Equals(_decision) && last.Scene.SharesSceneWith(scene)
            && last.CaretX == x && last.CaretY == y && last.CaretType == type
            && last.Scene.ShadowUnder.SequenceEqual(scene.ShadowUnder) && last.Scene.CoverUnder.SequenceEqual(scene.CoverUnder)
            && last.Cells.Data.SequenceEqual(cells.Data))
            return;
        var copy = new ScreenBuffer((uint)root.size.x, (uint)root.size.y);
        cells.Data.CopyTo(copy.Data);
        _content = new GpuEmbeddedContent(copy, root.size.x, root.size.y, scene, theme.Theme, theme.Fonts,
            x, y, type, geometry, _decision, ++_generation);
    }

    private static (int X, int Y, ushort Type) Caret(ContentRoot root)
    {
        TView focus = root;
        while (focus is TGroup { current: { } child }) focus = child;
        const ushort shown = Tv.sfVisible | Tv.sfFocused | Tv.sfCursorVis;
        if ((focus.state & shown) != shown || (uint)focus.cursor.x >= (uint)focus.size.x || (uint)focus.cursor.y >= (uint)focus.size.y)
            return (-1, -1, 0);
        TPoint at = focus.MakeGlobal(focus.cursor);
        ushort lines = (focus.state & Tv.sfCursorIns) != 0 ? (ushort)100 : TScreen.CursorLines;
        return (at.x, at.y, lines != 0 ? CursorShape.Normalize(lines) : CursorShape.Line);
    }

    private void Withdraw()
    {
        _driver?.SetEmbeddedFrame(_link, null);
        _driver = null;
        _frame = null;
    }

    // The cells TVWrite lets this view write: at every level inside the owner's child clip, less the siblings above.
    // False when the view is hidden or empty; true with no cell when it is only covered.
    private bool ComputeVisible(TPoint at, bool shadowsCover)
    {
        _visible.Clear();
        if (size.x <= 0 || size.y <= 0) return false;
        for (TView? view = this; view != null; view = view.owner)
            if ((view.state & Tv.sfVisible) == 0) return false;
        _visible.Add(new CellRect(at.x, at.y, size.x, size.y));
        int x = at.x - origin.x, y = at.y - origin.y; // the owner's
        TPoint shadow = shadowSize;
        for (TView child = this; child.owner is { } group; child = group)
        {
            // The persistent boundary: clip itself narrows while a group redraws a part of itself.
            TRect clip = group is TGroupBox ? group.ChildClip : group.GetExtent();
            var limit = new CellRect(x + clip.a.x, y + clip.a.y, clip.b.x - clip.a.x, clip.b.y - clip.a.y);
            for (int i = _visible.Count - 1; i >= 0; i--)
            {
                CellRect inside = _visible[i].Intersect(limit);
                if (inside.IsEmpty) _visible.RemoveAt(i);
                else _visible[i] = inside;
            }
            for (TView? above = group.First(); above != null && !ReferenceEquals(above, child); above = above.NextView())
            {
                if ((above.state & Tv.sfVisible) == 0) continue;
                var body = new CellRect(x + above.origin.x, y + above.origin.y, above.size.x, above.size.y);
                Subtract(body);
                if (!shadowsCover || (above.state & Tv.sfShadow) == 0) continue;
                Subtract(new CellRect(body.Right, body.Y + shadow.y, shadow.x, body.Height - shadow.y));
                Subtract(new CellRect(body.X + shadow.x, body.Bottom, body.Width, shadow.y));
            }
            if (_visible.Count == 0) return true;
            x -= group.origin.x;
            y -= group.origin.y;
        }
        return true;
    }

    private void Subtract(CellRect cut)
    {
        if (cut.IsEmpty) return;
        _scratch.Clear();
        foreach (CellRect rect in _visible)
        {
            CellRect hit = rect.Intersect(cut);
            if (hit.IsEmpty)
            {
                _scratch.Add(rect);
                continue;
            }
            if (hit.Y > rect.Y) _scratch.Add(new CellRect(rect.X, rect.Y, rect.Width, hit.Y - rect.Y));
            if (hit.X > rect.X) _scratch.Add(new CellRect(rect.X, hit.Y, hit.X - rect.X, hit.Height));
            if (hit.Right < rect.Right) _scratch.Add(new CellRect(hit.Right, hit.Y, rect.Right - hit.Right, hit.Height));
            if (hit.Bottom < rect.Bottom) _scratch.Add(new CellRect(rect.X, hit.Bottom, rect.Width, rect.Bottom - hit.Bottom));
        }
        _visible.Clear();
        foreach (CellRect rect in _scratch) _visible.Add(rect);
    }

    /// <summary>
    /// The content's root: what a program is to its views (palette, buffer, focus), without being one. It is only drawn:
    /// nothing of it reaches the screen or the application's queue, and it has no events to give.
    /// </summary>
    private sealed class ContentRoot : TGroup
    {
        private static readonly TPalette s_palette = new(TProgram.cpColor, TProgram.cpColor.Length);

        public ContentRoot(int width, int height) : base(new TRect(0, 0, width, height))
        {
            options = 0; // the buffer is this group's screen, as a program's is the driver's
            state = Tv.sfVisible | Tv.sfExposed | Tv.sfSelected | Tv.sfFocused | Tv.sfModal;
            buffer = new ScreenBuffer((uint)width, (uint)height);
        }

        public override TPalette GetPalette() => s_palette;

        public override void PutEvent(ref TEvent ev) { }

        private const int MaxReads = 256;
        private int _reads;

        // A view that starts a loop of its own while the content is composed is told to end it: cancel for a modal view,
        // a released button for a drag, Esc for a wait for a key. A loop that takes none of them is an error, not a hang.
        public override void GetEvent(ref TEvent @event)
        {
            if (++_reads > MaxReads)
                throw new InvalidOperationException("The content of a theme preview is a picture; it cannot run an event loop.");
            @event = default;
            switch (_reads % 3)
            {
                case 1:
                    @event.What = Events.evCommand;
                    @event.message.command = Tv.cmCancel;
                    break;
                case 2:
                    @event.What = Events.evMouseUp;
                    break;
                default:
                    @event.What = Events.evKeyDown;
                    @event.keyDown.keyCode = Keys.kbEsc;
                    break;
            }
        }
    }
}
