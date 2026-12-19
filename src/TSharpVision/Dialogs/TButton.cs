using TSharpVision.Constants;
namespace TSharpVision;

/// <summary>A selectable dialog control that emits a configured command when activated by keyboard or mouse.</summary>
public class TButton : TView
{
    /// <summary>Type identifier used to register and restore this object in a stream.</summary>
    public new static readonly string Name = "TButton";

    /// <summary>Displayed label; tilde-delimited characters identify the mnemonic.</summary>
    public string Title { get; protected set; }
    /// <summary>Command identifier emitted when the button is pressed.</summary>
    public ushort Command { get; protected set; }
    /// <summary>ButtonConstants flags controlling label alignment, default status, and command routing.</summary>
    public byte Flags { get; protected set; }
    /// <summary>Whether this button currently serves as the default action, including temporary focus changes.</summary>
    public bool AmDefault { get; protected set; }

    /// <summary>Creates a button at owner-relative cell bounds with a label, command, and presentation flags; disabled commands start disabled.</summary>
    public TButton(TRect bounds, string aTitle, ushort aCommand, ushort aFlags)
        : base(bounds)
    {
        Title = aTitle;
        Command = aCommand;
        Flags = (byte)aFlags;
        AmDefault = (aFlags & ButtonConstants.bfDefault) != 0;
        options |= (ushort)(Views.ofSelectable | Views.ofFirstClick
                          | Views.ofPreProcess | Views.ofPostProcess);
        eventMask |= Events.evBroadcast;
        if (!CommandEnabled(aCommand))
            state |= Views.sfDisabled;
    }

    /// <summary>Finalizer hook; performs no resource cleanup.</summary>
    ~TButton()
    {
    }

    /// <inheritdoc />
    public override void Draw() => DrawState(false);

    private void DrawTitle(TDrawBuffer b, int s, int i, ushort cButton, bool down)
    {
        string theTitle = Title ?? string.Empty;
        int l;
        if ((Flags & ButtonConstants.bfLeftJust) != 0)
            l = 1;
        else
        {
            int titleLen = CellText.HotkeyWidth(theTitle);
            l = (s - titleLen - 1) / 2;
            if (l < 1) l = 1;
        }
        b.moveCStr(i + l, theTitle, cButton);
    }

    // TButton::shadows[] = "\xDC\xDB\xDF".
    // cp437→Unicode:  0xDC=▄ (U+2584 lower half block),
    //                 0xDB=█ (U+2588 full block),
    //                 0xDF=▀ (U+2580 upper half block).
    // shadows[0] — right edge, first body row
    // shadows[1] — right edge, subsequent body rows
    // shadows[2] — fill char for the bottom shadow row
    private static readonly char[] Shadows = { '\u2584', '\u2588', '\u2580' };

    /// <summary>
    /// The <c>down</c> argument of the last <see cref="DrawState"/> call: whether the cells this button last wrote show it
    /// pressed. Every pressed or released appearance goes through <see cref="DrawState"/> (the mouse-tracking loop in
    /// <see cref="HandleEvent"/> and <see cref="Draw"/>), so this is the pressed state as drawn, also while a buffered owner
    /// shows cached cells. Semantic snapshots read it; it is not streamed and changes nothing that is drawn.
    /// </summary>
    internal bool DrawnPressed { get; private set; }

    /// <summary>Draws the button in its pressed or released appearance using its current enabled and default states.</summary>
    public void DrawState(bool down)
    {
        DrawnPressed = down;
        ushort cButton, cShadow;
        char ch = ' ';
        int i;
        Span<TScreenChar> row = stackalloc TScreenChar[size.x > 0 ? size.x : 1];
        var b = new TDrawBuffer(row);

        if ((state & Views.sfDisabled) != 0)
            cButton = GetColor(0x0404);
        else
        {
            cButton = GetColor(0x0501);
            if ((state & Views.sfActive) != 0)
            {
                if ((state & Views.sfSelected) != 0) cButton = GetColor(0x0703);
                else if (AmDefault) cButton = GetColor(0x0602);
            }
        }
        cShadow = GetColor(8);
        // The cells around the face are a shadow cast on the owner's surface: keep the shadow role's foreground and
        // take the background a plain view in the same owner paints (owner entry 1, the frame/surface role). In the
        // standard palettes both backgrounds agree; in a blue or cyan parent this stops the dialog gray from leaking.
        if (owner != null)
            cShadow = (ushort)((cShadow & Colors.fgMask) | (owner.MapColor(1) & Colors.bgMask));
        int s = size.x - 1;
        int T = size.y / 2 - 1;

        for (int y = 0; y <= size.y - 2; y++)
        {
            b.moveChar(0, ' ', cButton, size.x);
            b.putAttribute(0, cShadow);
            if (down)
            {
                b.putAttribute(1, cShadow);
                i = 2;
            }
            else
            {
                b.putAttribute(s, cShadow);
                // Stamp shadow block chars on the right edge (▄ on first row, █ on subsequent rows);
                // bottom row will use ▀ (set via ch below).
                b.putChar(s, y == 0 ? Shadows[0] : Shadows[1]);
                ch = Shadows[2];
                i = 1;
            }
            if (y == T && Title != null)
                DrawTitle(b, s, i, cButton, down);
            WriteLine(0, y, size.x, 1, b);
        }
        b.moveChar(0, ' ', cShadow, 2);
        b.moveChar(2, ch, cShadow, s - 1);
        WriteLine(0, size.y - 1, size.x, 1, b);
    }

    private static readonly TPalette _palette = new TPalette(
        "\x0A\x0B\x0C\x0D\x0E\x0E\x0E\x0F", 8);
    /// <inheritdoc />
    public override TPalette GetPalette() => _palette;

    private static ushort GetAltCode(char c)
    {
        return KeyboardCompatibility.AltCode(c);
    }

    /// <inheritdoc />
    public override void HandleEvent(ref TEvent @event)
    {
        TPoint mouse;
        TRect clickRect = PressRect();
        char c = CellText.Hotkey(Title);
        bool down = false;

        if (@event.What == Events.evMouseDown)
        {
            mouse = MakeLocal(@event.mouse.where);
            if (!clickRect.Contains(mouse)) ClearEvent(ref @event);
        }
        if ((Flags & ButtonConstants.bfGrabFocus) != 0)
            base.HandleEvent(ref @event);

        switch (@event.What)
        {
            case Events.evMouseDown:
                if ((state & Views.sfDisabled) == 0)
                {
                    clickRect.b.x++;
                    TProgram? program = FindProgram();
                    do
                    {
                        mouse = MakeLocal(@event.mouse.where);
                        if (down != clickRect.Contains(mouse))
                        {
                            down = !down;
                            DrawState(down);
                        }
                    } while (MouseEvent(ref @event, Events.evMouseMove));
                    if (down)
                    {
                        if (!ProgramEnds && !HasLeft(program)) Press(); // the button was not released
                        DrawState(false);
                    }
                }
                ClearEvent(ref @event);
                break;

            case Events.evKeyDown:
            {
                ushort altCode = GetAltCode(c);
                bool altMatch = altCode != Keys.kbNoKey
                                && @event.keyDown.keyCode == altCode;
                bool postProcMatch = owner != null
                                     && owner.phase == TView.phaseType.phPostProcess
                                     && c != '\0'
                                     && char.ToUpperInvariant(
                                         KeyText.MnemonicCharacter(@event.keyDown)) == c;
                // kbEnter or Space on a focused button activates it.
                bool focusedActivate = (state & Views.sfFocused) != 0
                                       && (@event.keyDown.charScan.charCode == ' '
                                           || @event.keyDown.keyCode == Keys.kbEnter);
                // Pre- and post-processing reach hidden children too; a hidden button, or one in a hidden group, does not press.
                if ((altMatch || postProcMatch || focusedActivate) && IsShownAndEnabled())
                {
                    Press();
                    ClearEvent(ref @event);
                }
                break;
            }

            case Events.evBroadcast:
                switch (@event.message.command)
                {
                    case Views.cmDefault:
                        // A broadcast reaches hidden children and the children of disabled groups too.
                        if (AmDefault && IsShownAndEnabled())
                        {
                            Press();
                            ClearEvent(ref @event);
                        }
                        break;
                    case Views.cmGrabDefault:
                    case Views.cmReleaseDefault:
                        if ((Flags & ButtonConstants.bfDefault) != 0)
                        {
                            AmDefault = @event.message.command == Views.cmReleaseDefault;
                            DrawView();
                        }
                        break;
                    case Views.cmCommandSetChanged:
                        bool isDisabled = (state & Views.sfDisabled) != 0;
                        bool enabled = CommandEnabled(Command);
                        if (isDisabled == enabled)
                        {
                            SetState(Views.sfDisabled, !enabled);
                            DrawView();
                        }
                        break;
                }
                break;
        }
    }

    /// <summary>Changes temporary default-button status and broadcasts the change to sibling buttons.</summary>
    public void MakeDefault(bool enable)
    {
        if ((Flags & ButtonConstants.bfDefault) == 0)
        {
            owner?.Message(
                Events.evBroadcast,
                enable ? Views.cmGrabDefault : Views.cmReleaseDefault,
                this as IInfo);
            AmDefault = enable;
            DrawView();
        }
    }

    /// <inheritdoc />
    public override void SetState(ushort aState, bool enable)
    {
        base.SetState(aState, enable);
        if ((aState & (Views.sfSelected | Views.sfActive)) != 0)
        {
            if (!enable)
            {
                state &= unchecked((ushort)~Views.sfFocused);
                MakeDefault(false);
            }
            DrawView();
        }
        if ((aState & Views.sfFocused) != 0)
            MakeDefault(enable);
    }

    /// <summary>Requests history recording, then broadcasts or queues the configured command according to the button flags.</summary>
    public virtual void Press()
    {
        Func<bool>? mayGoOn = _mayGoOn;
        _mayGoOn = null;                    // a handler of the broadcast may press this button too; that press is its own
        owner?.Message(Events.evBroadcast, Views.cmRecordHistory, null);
        if (mayGoOn != null && !mayGoOn()) return;
        if ((Flags & ButtonConstants.bfBroadcast) != 0)
            owner?.Message(Events.evBroadcast, Command, this as IInfo);
        else
        {
            TEvent e = default;
            e.What = Events.evCommand;
            e.message.command = Command;
            e.message.infoPtr = this as IInfo;
            PutEvent(ref e);
        }
    }

    private Func<bool>? _mayGoOn;

    /// <summary>
    /// <see cref="Press()"/> for automation: recording the history runs application code, so <paramref name="mayGoOn"/> is
    /// asked between that and the command.
    /// </summary>
    internal void Press(Func<bool> mayGoOn)
    {
        _mayGoOn = mayGoOn;
        try { Press(); }
        finally { _mayGoOn = null; }
    }

    /// <summary>
    /// The local cells where a mouse press starts: the extent without the left column, the right shadow column and the
    /// bottom shadow row. <see cref="HandleEvent"/> and semantic snapshots both use it.
    /// </summary>
    internal TRect PressRect()
    {
        TRect r = GetExtent();
        r.a.x++;
        r.b.x--;
        r.b.y--;
        return r;
    }

    private TRect GetActiveRect()
    {
        TRect r = GetExtent();
        r.b.x--;
        return r;
    }

    /// <summary>Stream registry descriptor and factory for restoring this concrete type.</summary>
    public static readonly TStreamableClass StreamableClassTButton =
        new TStreamableClass("TButton", () => new TButton(StreamableInit.streamableInit), 0);

    /// <summary>Creates an instance for restoration from a stream without running normal initialization.</summary>
    protected TButton(StreamableInit init) : base(init) { Title = string.Empty; }

    /// <inheritdoc />
    public override void Write(Opstream os)
    {
        base.Write(os);
        os.WriteString(Title);
        os.WriteShort(Command);
        os.WriteByte(Flags);
        os.WriteInt(AmDefault ? 1u : 0u);
    }

    /// <inheritdoc />
    public override object Read(Ipstream isStream)
    {
        base.Read(isStream);
        Title = isStream.ReadString() ?? string.Empty;
        Command = isStream.ReadShort();
        Flags = (byte)isStream.ReadByte();
        AmDefault = isStream.ReadInt() != 0;
        return this;
    }

    /// <summary>Creates an instance for stream restoration; its stored state must be read before use.</summary>
    public new static TStreamable Build() => new TButton(StreamableInit.streamableInit);
}
