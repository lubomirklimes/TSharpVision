using TSharpVision.Constants;
namespace TSharpVision;

/// <summary>History button associated with an input line and a shared history ID.</summary>
/// <remarks>
/// An input line that hides its text (<see cref="TInputLine.PasswordChar"/>), or did so once, has no history: its text
/// is never recorded, and the button is drawn disabled and does not open the list. Entries recorded under the same ID by
/// other input lines are kept.
/// </remarks>
public class THistory : TView
{
    /// <summary>Type identifier used to register and restore this object in a stream.</summary>
    public new static readonly string Name = "THistory";

    /// <summary>Associated input line whose text is recorded and restored; the button does not own it.</summary>
    public TInputLine? Link;
    /// <summary>Identifier selecting the shared input-history list.</summary>
    public ushort HistoryId;

    // Whether the linked input can use a history now: it is enabled and its text is no secret. Semantic snapshots use
    // the same answer for the look of the button.
    internal bool LinkAllowsHistory => Link == null || (!Link.GetState(Views.sfDisabled) && !Link.HoldsSecret);

    /// <summary>The open list, while its modal loop runs.</summary>
    private THistoryWindow? _open;

    internal bool IsOpen => _open != null;

    // Whether a click would open the list now.
    internal bool CanOpen => _open == null && Link != null && owner != null && LinkAllowsHistory
        && (state & (Views.sfVisible | Views.sfDisabled)) == Views.sfVisible;

    // The only way text gets from the input line into the shared list.
    private void Record()
    {
        if (Link is { HoldsSecret: false }) THistoryList.Add(HistoryId, Link.Data);
    }

    /// <summary>Text drawn for the history dropdown button.</summary>
    // Use a Unicode cell glyph, not the legacy CP437 control byte 0x19.
    protected static string Icon = " \u2193 ";

    /// <summary>Creates a history button at owner-relative cell bounds linked to an input and history ID.</summary>
    public THistory(TRect bounds, TInputLine aLink, ushort aHistoryId)
        : base(bounds)
    {
        Link = aLink;
        HistoryId = aHistoryId;
        options |= Views.ofPostProcess;
        eventMask |= Events.evBroadcast;
    }

    /// <inheritdoc />
    public override void ShutDown()
    {
        Link = null;
        base.ShutDown();
    }

    /// <inheritdoc />
    public override void Draw()
    {
        Span<TScreenChar> row = stackalloc TScreenChar[size.x > 0 ? size.x : 1];
        var b = new TDrawBuffer(row);
        bool disabled = GetState(Views.sfDisabled) || !LinkAllowsHistory;
        ushort surface = GetColor(disabled ? (ushort)3 : (ushort)1);
        ushort arrow = !disabled && Link?.GetState(Views.sfFocused) == true ? GetColor(2) : surface;
        b.moveChar(0, ' ', surface, size.x);
        b.moveCStr(0, Icon, surface);
        if (size.x > 1) b.putAttribute(1, arrow);
        WriteLine(0, 0, size.x, size.y, b);
    }

    // Same normal, highlighted and disabled button roles as TComboBox.
    private static readonly TPalette _palette = new TPalette("\x0A\x0E\x1F", 3);
    /// <inheritdoc />
    public override TPalette GetPalette() => _palette;

    /// <inheritdoc />
    public override void SetState(ushort aState, bool enable)
    {
        base.SetState(aState, enable);
        if ((aState & Views.sfDisabled) != 0) DrawView();
    }

    private static ushort CtrlToArrow(ushort code) => code;

    /// <inheritdoc />
    public override void HandleEvent(ref TEvent @event)
    {
        base.HandleEvent(ref @event);
        if (@event.What == Events.evBroadcast && ReferenceEquals(@event.message.infoPtr, Link)
            && @event.message.command is Views.cmReceivedFocus or Views.cmReleasedFocus)
            DrawView();
        bool openHistory =
            @event.What == Events.evMouseDown
            || (@event.What == Events.evKeyDown
                && CtrlToArrow(@event.keyDown.keyCode) == Keys.kbDown
                && Link != null && (Link.state & Views.sfFocused) != 0);

        if (openHistory && !GetState(Views.sfDisabled) && LinkAllowsHistory)
        {
            Open();
            ClearEvent(ref @event);
        }
        else if (@event.What == Events.evBroadcast
                 && Link != null
                 && ((@event.message.command == Views.cmReleasedFocus
                       && ReferenceEquals(@event.message.infoPtr, Link))
                  || @event.message.command == Views.cmRecordHistory))
        {
            Record();
        }
    }

    /// <summary>Opens the list as a click does, unless that is not possible (any more).</summary>
    internal void OpenList()
    {
        if (CanOpen) Open();
    }

    private void Open()
    {
        if (Link != null) Link.Select();
        Record();
        if (Link == null || owner == null) return;
        TRect r = Link.GetBounds();
        r.a.x--; r.b.x++;
        r.b.y += 7;
        r.a.y--;
        TRect p = owner.GetExtent();
        r.Intersect(p);
        r.b.y--;
        THistoryWindow hw = InitHistoryWindow(r);
        if (hw == null) return;
        ushort c;
        hw.Opener = this;
        _open = hw;
        try { c = owner.ExecView(hw); }
        finally { _open = null; }
        // The dialog may have been closed while the list was open.
        if (c != Views.cmOK || Link == null) return;
        string sel = hw.GetSelection();
        if (sel == null) return;
        if (sel.Length > Link.MaxLen)
            sel = sel.Substring(0, Link.MaxLen);
        Link.Data = sel;
        Link.SelectAll(true);
        Link.DrawView();
    }

    /// <summary>Creates a history popup at the supplied cell bounds, inheriting the linked input's help context.</summary>
    public virtual THistoryWindow InitHistoryWindow(TRect bounds)
    {
        var w = new THistoryWindow(bounds, HistoryId);
        if (Link != null) w.helpCtx = Link.helpCtx;
        return w;
    }

    // ── Streaming ────────────────────────────────────────────────────────
    // Wire: TView base + WritePointer(link) + WriteShort(historyId).
    /// <summary>Stream registry descriptor and factory for restoring this concrete type.</summary>
    public static readonly TStreamableClass StreamableClassTHistory =
        new TStreamableClass("THistory", () => new THistory(StreamableInit.streamableInit), 0);

    /// <summary>Creates an instance for restoration from a stream without running normal initialization.</summary>
    protected THistory(StreamableInit init) : base(init) { }

    /// <inheritdoc />
    public override void Write(Opstream os)
    {
        base.Write(os);
        os.WritePointer(Link);
        os.WriteShort(HistoryId);
    }

    /// <inheritdoc />
    public override object Read(Ipstream isStream)
    {
        base.Read(isStream);
        Link      = isStream.ReadPointer() as TInputLine;
        HistoryId = isStream.ReadShort();
        return this;
    }

    /// <summary>Creates an instance for stream restoration; its stored state must be read before use.</summary>
    public new static TStreamable Build() => new THistory(StreamableInit.streamableInit);
}
