using TSharpVision.Constants;
namespace TSharpVision;

/// <summary>A framed group with a title, optional selection number, and configurable move, resize, close, and zoom actions.</summary>
public class TWindow : TGroup
{
    /// <summary>Type identifier used to register and restore this object in a stream.</summary>
    public new static readonly string Name = "TWindow";

    /// <summary>Default minimum window width and height in character cells: 16 by 6.</summary>
    public static readonly TPoint MinWinSize = new TPoint(16, 6);

    /// <summary>wf-prefixed flags enabling window movement, resizing, closure, and zoom.</summary>
    public byte flags;
    /// <summary>Saved owner-relative cell bounds restored when leaving the zoomed size.</summary>
    public TRect zoomRect;
    /// <summary>Alt+number selection identifier; zero leaves the window unnumbered.</summary>
    public ushort number;
    /// <summary>wp-prefixed selector for the window's blue, cyan, or gray palette mapping.</summary>
    public short palette;
    /// <summary>Frame child owned by this window, or null after shutdown.</summary>
    public TFrame? frame;
    /// <summary>Text displayed in the window frame.</summary>
    public string? title;
    private bool _closeInProgress;
    private bool _closeCompleted;
    private bool _shutDownCompleted;
    // Minimized implies hidden (sfVisible clear); hidden does not imply minimized. Cleared by any real show and by
    // ShutDown. Session state only: never streamed (see Write).
    private bool _minimized;
    // The owner's size when zoomRect was saved; (0, 0) when it is not known (a new or streamed window).
    private TPoint _zoomOwner;

    /// <summary>Creates a framed window at owner-relative cell bounds with a title and selection number; move, grow, close, and zoom are initially enabled.</summary>
    public TWindow(TRect bounds, string? aTitle, ushort aNumber) : base(bounds)
    {
        flags = (byte)(Views.wfMove | Views.wfGrow | Views.wfClose | Views.wfZoom);
        zoomRect = GetBounds();
        number = aNumber;
        palette = (short)Views.wpBlueWindow;
        title = aTitle;

        state |= Views.sfShadow;
        options |= (ushort)(Views.ofSelectable | Views.ofTopSelect);
        growMode = (byte)(Views.gfGrowAll | Views.gfGrowRel);
        eventMask |= Events.evMouseUp;

        frame = InitFrame(GetExtent());
        if (frame != null) Insert(frame);
    }

    /// <summary>Finalizer hook; window detachment and child shutdown require deterministic lifecycle calls.</summary>
    ~TWindow() { }

    /// <summary>Validates the close command, queues a closing notification, and shuts down the window and its owned children exactly once.</summary>
    public virtual void Close()
    {
        if (_closeInProgress || _closeCompleted) return;
        _closeInProgress = true;
        try
        {
            if (!Valid(Views.cmClose)) return;
            TEvent notification = default;
            notification.What = Events.evBroadcast;
            notification.message.command = Views.cmClosingWindow;
            notification.message.infoPtr = this;
            PutEvent(ref notification);
            ShutDown();
        }
        finally { _closeInProgress = false; }
    }

    /// <inheritdoc />
    /// <remarks>Shuts down owned children and clears the frame reference before detaching the window.</remarks>
    public override void ShutDown()
    {
        if (_shutDownCompleted) return;
        _shutDownCompleted = true;
        _minimized = false;
        frame = null;
        base.ShutDown();
        _closeCompleted = true;
    }

    // Entries 1-8 are the classic window roles (frame passive/active/icons, scrollbar page/controls, scroller normal/
    // selected, reserved). Entries 9-32 give the dialog controls (TButton, TCluster, TInputLine, THistory, TListViewer,
    // TComboBox, ...) the same role numbers they have in TDialog, so they resolve inside a plain window instead of
    // falling out of range to errorAttr. They reuse existing application roles chosen for the window's surface, as in
    // Turbo Vision 2.0's blue and cyan dialogs: an input field is black on gray on blue, a cluster black on gray on cyan.
    // Only 63 application entries are standard (applications append their own from 65), so no new ones are introduced.
    //   9 label shortcut, 10-15 button normal/default/selected/disabled/shortcut/shadow, 16-18 cluster normal/selected/
    //   shortcut, 19-21 input normal/selected/arrows, 22-23 history arrow/sides, 24-25 history scrollbar, 26-29 list
    //   normal/focused/selected/divider, 30 info pane, 31 cluster disabled, 32 reserved.
    private static readonly TPalette _blue = new TPalette(
        "\x08\x09\x0A\x0B\x0C\x0D\x0E\x0F" +
        "\x0D\x29\x2A\x2B\x2C\x2D\x2E\x2F\x30\x31\x1D\x33\x1A\x35\x0A\x37\x38\x39\x3A\x3B\x3C\x3D\x3E\x3F", 32);
    private static readonly TPalette _cyan = new TPalette(
        "\x10\x11\x12\x13\x14\x15\x16\x17" +
        "\x15\x29\x2A\x2B\x2C\x2D\x2E\x1D\x19\x28\x32\x33\x34\x35\x12\x37\x38\x1D\x3A\x28\x0E\x3D\x2C\x3F", 32);
    private static readonly TPalette _gray = new TPalette(
        "\x18\x19\x1A\x1B\x1C\x1D\x1E\x1F" +
        "\x28\x29\x2A\x2B\x2C\x2D\x2E\x2F\x30\x31\x32\x33\x34\x35\x36\x37\x38\x39\x3A\x3B\x3C\x3D\x3E\x3F", 32);
    /// <inheritdoc />
    public override TPalette GetPalette()
    {
        return palette switch
        {
            (short)Views.wpCyanWindow => _cyan,
            (short)Views.wpGrayWindow => _gray,
            _ => _blue,
        };
    }

    /// <summary>Returns the current title; the base implementation does not truncate it to maxSize.</summary>
    public virtual string? GetTitle(short maxSize) => title;

    /// <inheritdoc />
    public override void HandleEvent(ref TEvent @event)
    {
        // A minimized window and its children take no part in keyboard dispatch, not even in the pre- or post-process
        // phase. Commands and broadcasts still arrive (cmClose sent to it, Alt+number, close-all loops).
        if (_minimized && @event.What == Events.evKeyDown) return;

        base.HandleEvent(ref @event);

        if (@event.What == Events.evCommand)
        {
            switch (@event.message.command)
            {
                case Views.cmResize:
                    if ((flags & (Views.wfMove | Views.wfGrow)) != 0 && owner != null)
                    {
                        TRect limits = owner.GetExtent();
                        TPoint min = default, max = default;
                        SizeLimits(ref min, ref max);
                        DragView(@event,
                            (byte)(dragMode | (flags & (Views.wfMove | Views.wfGrow))),
                            ref limits, min, max);
                        ClearEvent(ref @event);
                    }
                    break;
                case Views.cmClose:
                    if ((flags & Views.wfClose) != 0
                        && (@event.message.infoPtr == null
                            || ReferenceEquals(@event.message.infoPtr, this)))
                    {
                        if ((state & Views.sfModal) == 0)
                            Close();
                        else
                        {
                            @event.What = Events.evCommand;
                            @event.message.command = Views.cmCancel;
                            PutEvent(ref @event);
                        }
                        ClearEvent(ref @event);
                    }
                    break;
                case Views.cmZoom:
                    if ((flags & Views.wfZoom) != 0
                        && (@event.message.infoPtr == null
                            || ReferenceEquals(@event.message.infoPtr, this)))
                    {
                        Zoom();
                        ClearEvent(ref @event);
                    }
                    break;
                case Views.cmMinimize:
                    if ((flags & Views.wfMinimize) != 0
                        && (@event.message.infoPtr == null
                            || ReferenceEquals(@event.message.infoPtr, this)))
                    {
                        // A refused request (modal, nested, ...) is consumed too, so it does not travel further.
                        Minimize();
                        ClearEvent(ref @event);
                    }
                    break;
            }
        }
        else if (@event.What == Events.evKeyDown)
        {
            switch (@event.keyDown.keyCode)
            {
                // Focus, not select: a current view marked ofValidate may refuse to be left.
                case Keys.kbTab:
                case Keys.kbDown:
                case Keys.kbRight:
                    FocusNext(false);
                    ClearEvent(ref @event);
                    break;
                case Keys.kbShiftTab:
                case Keys.kbUp:
                case Keys.kbLeft:
                    FocusNext(true);
                    ClearEvent(ref @event);
                    break;
            }
        }
        else if (@event.What == Events.evBroadcast
                 && @event.message.command == Views.cmSelectWindowNum
                 && @event.message.infoInt == number
                 && (options & Views.ofSelectable) != 0)
        {
            // Alt+number brings a minimized window back: one more keyboard path besides a window list.
            if (_minimized) Restore();
            else Select();
            ClearEvent(ref @event);
        }
    }

    /// <summary>
    /// Whether this window may be minimized now: <see cref="Views.wfMinimize"/> is set, it is a top-level window
    /// directly on a <see cref="TDeskTop"/>, it is not modal, no modal view other than the application is executing,
    /// and it has not been shut down. Independent of whether it is currently minimized.
    /// </summary>
    /// <remarks>Override to refuse minimization in more cases; returning true where the base returns false is not supported.</remarks>
    public virtual bool CanMinimize =>
        (flags & Views.wfMinimize) != 0
        && !_shutDownCompleted
        && owner is TDeskTop
        && (state & Views.sfModal) == 0
        && (ModalTopView == null || ModalTopView is TProgram);

    /// <summary>
    /// Whether this window is minimized: removed from drawing, pointer hit testing, selection and keyboard dispatch
    /// while it stays in its desktop with its contents, bounds and zoom state intact. A minimized window is always
    /// hidden; a window hidden by <see cref="TView.Hide"/> is not minimized.
    /// </summary>
    public bool IsMinimized => _minimized;

    /// <summary>
    /// Minimizes the window when <see cref="CanMinimize"/> allows it and it is shown. The window is hidden without
    /// closing it; the front-most remaining visible window becomes current, or none. Returns true when the window is
    /// minimized afterwards (also when it already was), false when the request was refused and nothing changed.
    /// </summary>
    public virtual bool Minimize()
    {
        if (_minimized) return true;
        if (!CanMinimize || (state & Views.sfVisible) == 0) return false;
        _minimized = true;
        SetState(Views.sfVisible, false);
        if ((state & Views.sfVisible) != 0) { _minimized = false; return false; }
        return true;
    }

    /// <summary>
    /// Restores a minimized window: it is shown again with its previous bounds (a zoomed window stays zoomed), brought
    /// to the front and selected. Returns false, changing nothing, when the window is not minimized. Only reverses
    /// <see cref="Minimize"/>; it never changes the zoom state.
    /// </summary>
    public virtual bool Restore()
    {
        if (!_minimized || _shutDownCompleted) return false;
        TGroup? desktop = owner;
        if (desktop != null)
        {
            // Relink in front while still hidden (no drawing), so the window is drawn once, on top.
            if ((options & Views.ofTopSelect) != 0) MakeFirst();
        }
        SetState(Views.sfVisible, true); // clears _minimized
        if (desktop != null && ReferenceEquals(owner, desktop)) Select();
        return true;
    }

    /// <summary>Creates a frame occupying the supplied window-local cell bounds.</summary>
    public static TFrame InitFrame(TRect r) => new TFrame(r);

    /// <inheritdoc />
    /// <remarks>Selection also updates the active frame and enables or disables standard window commands.</remarks>
    public override void SetState(ushort aState, bool enable)
    {
        // Any real show ends minimization, whoever asks for it, so the two facts can never disagree.
        if ((aState & Views.sfVisible) != 0 && enable) _minimized = false;
        base.SetState(aState, enable);
        if ((aState & Views.sfSelected) != 0)
        {
            SetState(Views.sfActive, enable);
            if (frame != null) frame.SetState(Views.sfActive, enable);

            void C(ushort cmd) { if (enable) EnableCommand(cmd); else DisableCommand(cmd); }
            C(Views.cmNext);
            C(Views.cmPrev);
            if ((flags & (Views.wfGrow | Views.wfMove)) != 0) C(Views.cmResize);
            if ((flags & Views.wfClose) != 0) C(Views.cmClose);
            if ((flags & Views.wfZoom)  != 0) C(Views.cmZoom);
            // Selection of a window that may not be minimized now (modal, nested) leaves cmMinimize as it was.
            if ((flags & Views.wfMinimize) != 0 && (!enable || CanMinimize)) C(Views.cmMinimize);
        }
    }

    /// <summary>Creates and inserts a scrollbar along the window frame, optionally enabling keyboard post-processing.</summary>
    public TScrollBar StandardScrollBar(ushort aOptions)
    {
        TRect r = GetExtent();
        if ((aOptions & Views.sbVertical) != 0)
            r = new TRect(r.b.x - 1, r.a.y + 1, r.b.x, r.b.y - 1);
        else
            r = new TRect(r.a.x + 2, r.b.y - 1, r.b.x - 2, r.b.y);
        var s = new TScrollBar(r);
        Insert(s);
        if ((aOptions & Views.sbHandleKeyboard) != 0)
            s.options |= Views.ofPostProcess;
        return s;
    }

    /// <inheritdoc />
    public override void SizeLimits(ref TPoint min, ref TPoint max)
    {
        base.SizeLimits(ref min, ref max);
        min = MinWinSize;
    }

    /// <summary>Toggles between the maximum permitted size and saved owner-relative bounds.</summary>
    public virtual void Zoom()
    {
        TPoint minSize = default, maxSize = default;
        SizeLimits(ref minSize, ref maxSize);
        if (size != maxSize)
        {
            zoomRect = GetBounds();
            _zoomOwner = owner?.size ?? default;
            TRect r = new TRect(0, 0, maxSize.x, maxSize.y);
            Locate(r);
        }
        else
        {
            TRect r = zoomRect;
            // The owner became smaller while the window was zoomed: its old place may lie outside. A window read from a
            // stream does not know the old size; it is moved only when its place is not in the owner at all.
            TPoint before = _zoomOwner != default ? _zoomOwner
                : owner != null && (r.a.x >= owner.size.x || r.a.y >= owner.size.y) ? new TPoint(int.MaxValue, int.MaxValue) : default;
            if (owner != null && before != default && before != owner.size)
            {
                r.b.x = r.a.x + Math.Clamp(r.b.x - r.a.x, minSize.x, Math.Max(minSize.x, maxSize.x));
                r.b.y = r.a.y + Math.Clamp(r.b.y - r.a.y, minSize.y, Math.Max(minSize.y, maxSize.y));
                KeepInReach(ref r, zoomRect, before, owner.size);
            }
            Locate(r);
        }
    }

    // A window that ends up beyond the right or bottom edge of a smaller owner could not be reached any more, and a modal
    // dialog there would block the program. It is moved back by as much as needed. A window that already stood partly
    // outside keeps that much outside; one that is larger than its owner keeps its top left corner in sight. An owner
    // that did not become smaller leaves the window where its grow mode puts it.
    internal override void KeepInReach(ref TRect bounds, TRect start, TPoint from, TPoint now)
    {
        int x = now.x >= from.x ? bounds.a.x : Reach(bounds.a.x, bounds.b.x - bounds.a.x, now.x + Math.Max(0, start.b.x - from.x));
        int y = now.y >= from.y ? bounds.a.y : Reach(bounds.a.y, bounds.b.y - bounds.a.y, now.y + Math.Max(0, start.b.y - from.y));
        bounds.Move(x - bounds.a.x, y - bounds.a.y);

        static int Reach(int at, int length, int end) => at + length <= end ? at : Math.Max(Math.Min(at, 0), end - length);
    }

    // Wire layout (after TGroup base):
    //   flags    (1B WriteByte)
    //   zoomRect (16B WriteTRect)
    //   number   (2B WriteShort — ushort)
    //   palette  (2B WriteShort — signed short)
    //   frame    (pointer — ptIndexed since it is already in child list)
    //   title    (WriteString)
    //
    // Frame pointer identity: TGroup.Write writes the TFrame as one of the
    // children (ptObject). TWindow.Write then writes os.WritePointer(frame)
    // which emits ptIndexed referencing the already-registered TFrame object.
    // On Read: TGroup.Read restores children first (registering TFrame),
    // then ReadPointer for frame returns the same TFrame reference.

    /// <summary>Stream registry descriptor and factory for restoring this concrete type.</summary>
    public static readonly TStreamableClass StreamableClassTWindow =
        new TStreamableClass("TWindow", () => new TWindow(StreamableInit.streamableInit), 0);

    /// <summary>Creates an instance for restoration from a stream without running normal initialization.</summary>
    protected TWindow(StreamableInit init) : base(init) { }

    /// <inheritdoc />
    public override void Write(Opstream os)
    {
        // Minimization is session state and the stream format has no place for it: a minimized window is written as
        // the shown window it will be when restored, so reading it back never yields an unreachable hidden window.
        // The flag alone is set for the write; nothing is drawn and selection is untouched.
        bool writeAsShown = _minimized && (state & Views.sfVisible) == 0;
        if (writeAsShown) state |= Views.sfVisible;
        try { base.Write(os); } // TGroup.Write: TView fields + children + currentIndex
        finally { if (writeAsShown) state = (ushort)(state & ~Views.sfVisible); }
        os.WriteByte(flags);
        os.WriteTRect(zoomRect);
        os.WriteShort(number);
        os.WriteShort((ushort)palette);
        os.WritePointer(frame);  // ptIndexed — frame already written in child list
        os.WriteString(title);
    }

    /// <inheritdoc />
    public override object Read(Ipstream isStream)
    {
        base.Read(isStream);     // TGroup.Read: restores children (including TFrame)
        flags    = isStream.ReadByte();
        zoomRect = isStream.ReadTRect();
        number   = isStream.ReadShort();
        palette  = (short)isStream.ReadShort();
        frame    = isStream.ReadPointer() as TFrame;
        title    = isStream.ReadString();
        // intlTitle (RHIDE i18n) has no C# equivalent; nothing to restore.
        return this;
    }

    /// <summary>Creates an instance for stream restoration; its stored state must be read before use.</summary>
    public new static TStreamable Build() { return new TWindow(StreamableInit.streamableInit); }
    /// <inheritdoc />
    public override string StreamableName() { return Name; }
}
