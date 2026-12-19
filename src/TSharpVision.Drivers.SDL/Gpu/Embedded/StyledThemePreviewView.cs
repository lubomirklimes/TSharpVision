using System.Diagnostics.CodeAnalysis;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Semantics;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.Drivers.SDL.Themes;

/// <summary>
/// A rectangle of the screen that shows views of its own (a menu bar, windows, a status line) in a theme of its own,
/// drawn by the SDL GPU driver's styled renderer, while the rest of the screen keeps the active theme.
/// </summary>
/// <remarks>
/// <para>Experimental. UI thread only. The theme is never applied to the driver, listed in a catalog or written.</para>
/// <para>The content is a tree of its own with its own command set: what it enables, disables or sends does not reach
/// the application. It gets the mouse and, while this view is focused, the keys except Esc. <c>cmClose</c> and
/// <c>cmQuit</c> are ignored there, so the content cannot close itself.</para>
/// <para>Shut the view down when it is done: until then it observes the application's frames.</para>
/// </remarks>
[Experimental(StyledThemeDocument.DiagnosticId)]
public sealed class StyledThemePreviewView : TView
{
    private const ushort cmProblemChanged = 0xFE24; // posted to this view
    private const int MaxFollowUpEvents = 8;

    private readonly Action<TGroup> _compose;
    private readonly Action<TProgram> _observer;
    private readonly GpuEmbeddedLink _link;
    private readonly SemanticSnapshotBuilder _builder = new();
    private readonly List<CellRect> _visible = [];
    private readonly List<CellRect> _scratch = [];
    private readonly List<TEvent> _forApplication = []; // commands a loop of the content read on its behalf

    private ContentRoot? _root;
    private StyledThemeSnapshot? _theme;
    private SDLGpuDriver? _driver;
    private GpuEmbeddedContent? _content;
    private GpuEmbeddedFrame? _frame;
    private string? _unavailable;
    private bool _changed = true;
    private bool _shutDown;

    // The content's side of the process-wide view statics, and the application's while the content has them.
    private TCommandSet _commands;
    private TCommandSet? _outsideCommands;
    private bool _outsideChanged;
    private TView? _modal;        // of the content: an open menu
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
        options |= Tv.ofSelectable | Tv.ofFirstClick;
        eventMask |= Events.evMouseWheel;
        _commands = new TCommandSet(curCommandSet);
        _link = new GpuEmbeddedLink(() => Post(cmProblemChanged));
        _observer = BeforePresent;
        _unavailable = UnavailableReason();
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
            if (appears) DrawView();
            TEventQueue.Wake(); // a pre-present pass
        }
    }

    /// <summary>
    /// Why what is shown is not exactly the theme, or null: no SDL GPU styled renderer, a failure to draw it, or a
    /// font of the theme that could not be opened.
    /// </summary>
    public string? Problem => _unavailable ?? _link.Failure ?? _link.FontProblem;

    internal TGroup? ContentForTesting => _root;

    internal GpuEmbeddedFrame? FrameForTesting => _frame;

    internal GpuEmbeddedLink LinkForTesting => _link;

    /// <inheritdoc />
    public override void Draw()
    {
        // The cells are only a backdrop: the theme's pixels are composed over them.
        string text = _unavailable ?? _link.Failure ?? (_theme == null ? "Nothing to preview." : "");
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
        if (resized && !_shutDown) Compose();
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
        if (_root == null || _shutDown || (state & Tv.sfDisabled) != 0) return;

        if (@event.What == Events.evKeyDown)
        {
            if ((state & Tv.sfFocused) == 0 || @event.keyDown.keyCode == Keys.kbEsc) return;
            TEvent key = @event;
            if (Deliver(ref key)) ClearEvent(ref @event);
        }
        else if (IsPositional(@event.What))
        {
            TEvent pointer = @event;
            pointer.mouse.where -= MakeGlobal(new TPoint(0, 0));
            Deliver(ref pointer);
            ClearEvent(ref @event);
        }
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
        }
        base.ShutDown();
    }

    // ── The content's world ──────────────────────────────────────────────────────────────────────────────────────

    private bool Inside => _outsideCommands != null;

    // The statics are swapped by reference: nothing is copied, and the application gets exactly its own set back.
    private void Enter()
    {
        _outsideCommands = curCommandSet;
        _outsideChanged = commandSetChanged;
        _outsideModal = ModalTopView;
        ModalTopView = _modal;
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
            _modal = ModalTopView;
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
            if (size.x <= 0 || size.y <= 0) return;
            _root = new ContentRoot(this, size.x, size.y);
            _compose(_root);
            _root.Redraw();
        }
        finally { Leave(); }
        RestoreCaret();
    }

    private bool Deliver(ref TEvent @event)
    {
        if (_root is not { } root || Inside) return false;
        bool handled;
        Enter();
        try
        {
            root.HandleEvent(ref @event);
            handled = @event.What == Events.evNothing;
            // What the views put back (a button's command, Enter's default broadcast), as a program's loop would.
            for (int i = 0; i < MaxFollowUpEvents && root.TakePending(out TEvent next); i++)
            {
                if (next.What == Events.evCommand && next.message.command is Tv.cmClose or Tv.cmQuit) continue;
                root.HandleEvent(ref next);
            }
        }
        finally
        {
            Leave();
            _changed = true;
            foreach (TEvent command in _forApplication) TEventQueue.Enqueue(command);
            _forApplication.Clear();
        }
        RestoreCaret();
        return handled;
    }

    // A modal loop of the content (a menu, mouse tracking) reads the application's input through this view.
    private void ReadForContent(ref TEvent @event)
    {
        @event = default;
        if (_shutDown || Screen() == null)
        {
            @event.What = Events.evCommand; // ends the loop
            @event.message.command = Tv.cmCancel;
            return;
        }
        _changed = true;
        bool inside = Inside;
        if (inside) Leave();
        TView? outside = ModalTopView;
        try
        {
            // While the application reads for it, the content's loop is the innermost one: quitting has to end it.
            if (_modal != null) ModalTopView = _modal;
            RestoreCaret();
            GetEvent(ref @event);
            // The application's menu keys (F8, F2, ...) work over the content's loop too. Here its commands count.
            if (@event.What == Events.evKeyDown && @event.keyDown.keyCode != Keys.kbNoKey
                && Screen()?.MenuBar?.HotKey(@event.keyDown.keyCode) is { } item && CommandEnabled(item.Command))
            {
                @event = default;
                @event.What = Events.evCommand;
                @event.message.command = item.Command;
            }
        }
        finally
        {
            ModalTopView = outside;
            if (inside) Enter();
        }
        if (IsPositional(@event.What)) @event.mouse.where -= MakeGlobal(new TPoint(0, 0));
        else if (@event.What == Events.evCommand && @event.message.command != Tv.cmCancel)
        {
            // A resize, F8, a shortcut: the application's. The content's loop ends and the application gets it.
            _forApplication.Add(@event);
            @event = default;
            @event.What = Events.evCommand;
            @event.message.command = Tv.cmCancel;
        }
    }

    private static bool IsPositional(ushort what) =>
        (what & Tv.positionalEvents) != 0 || what == Events.evMouseWheel || what == Events.evMouseUp
        || what == Events.evMouseMove || what == Events.evMouseAuto;

    // Views of the content position the hardware caret in content coordinates: the application's focus sets it again.
    private void RestoreCaret() => Screen()?.ResetCursor();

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
        if (_shutDown) return;
        TProgram? screen = Screen();
        if (screen == null)
        {
            Withdraw();
            return;
        }
        if (!ReferenceEquals(screen, presenting)) return;

        string? unavailable = UnavailableReason();
        if (unavailable != _unavailable)
        {
            _unavailable = unavailable;
            Post(cmProblemChanged);
        }
        if (TDisplay.driver is not SDLGpuDriver driver || _root is not { } root || _theme is not { } theme)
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
        if (_changed || _content == null || _content.HoverX != _link.HoverX || _content.HoverY != _link.HoverY)
            UpdateContent(root, theme);

        GpuEmbeddedFrame? frame = _frame;
        if (frame == null || !ReferenceEquals(frame.Content, _content) || frame.X != at.x || frame.Y != at.y
            || !System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_visible).SequenceEqual(frame.Visible))
            _frame = frame = new GpuEmbeddedFrame(_link, _content!, at.x, at.y, [.. _visible]);
        driver.SetEmbeddedFrame(_link, frame);
    }

    private void UpdateContent(ContentRoot root, StyledThemeSnapshot theme)
    {
        bool outside = !Inside;
        if (outside) Enter(); // adapters ask which commands are enabled
        SemanticSnapshot scene;
        try { scene = _builder.Capture(root); }
        finally
        {
            if (outside) Leave();
        }
        _changed = false;

        (int x, int y, ushort type) = Caret(root);
        ScreenBuffer cells = root.buffer!;
        if (_content is { } last && ReferenceEquals(last.Theme, theme.Theme) && last.Scene.SharesSceneWith(scene)
            && last.CaretX == x && last.CaretY == y && last.CaretType == type
            && last.HoverX == _link.HoverX && last.HoverY == _link.HoverY
            && last.Scene.ShadowUnder.SequenceEqual(scene.ShadowUnder) && last.Scene.CoverUnder.SequenceEqual(scene.CoverUnder)
            && last.Cells.Data.SequenceEqual(cells.Data))
            return;
        var copy = new ScreenBuffer((uint)root.size.x, (uint)root.size.y);
        cells.Data.CopyTo(copy.Data);
        _content = new GpuEmbeddedContent(copy, root.size.x, root.size.y, scene, theme.Theme, theme.Fonts,
            x, y, type, _link.HoverX, _link.HoverY);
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
        return (at.x, at.y, lines != 0 ? lines : (ushort)0x0C0D);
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
    /// The content's root: what a program is to its views (palette, buffer, focus, event source), without being one.
    /// Nothing of it reaches the screen or the application's queue.
    /// </summary>
    private sealed class ContentRoot : TGroup
    {
        private static readonly TPalette s_palette = new(TProgram.cpColor, TProgram.cpColor.Length);

        private readonly StyledThemePreviewView _host;
        private TEvent _pending;

        public ContentRoot(StyledThemePreviewView host, int width, int height) : base(new TRect(0, 0, width, height))
        {
            _host = host;
            options = 0; // the buffer is this group's screen, as a program's is the driver's
            state = Tv.sfVisible | Tv.sfExposed | Tv.sfSelected | Tv.sfFocused | Tv.sfModal;
            buffer = new ScreenBuffer((uint)width, (uint)height);
        }

        public override TPalette GetPalette() => s_palette;

        public override void PutEvent(ref TEvent ev) => _pending = ev;

        public bool TakePending(out TEvent @event)
        {
            @event = _pending;
            _pending = default;
            return @event.What != Events.evNothing;
        }

        public override void GetEvent(ref TEvent @event)
        {
            if (TakePending(out TEvent own)) @event = own;
            else _host.ReadForContent(ref @event);
        }
    }
}
