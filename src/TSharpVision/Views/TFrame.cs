using TSharpVision.Constants;
namespace TSharpVision;

/// <summary>Window border view that renders title controls and handles move, resize, close, and zoom interactions.</summary>
public class TFrame : TView
{
    /// <summary>Type identifier used to register and restore this object in a stream.</summary>
    public new static readonly string Name = "TFrame";

    /// <summary>Border-mask seeds for top, middle, and bottom rows of inactive and active frames.</summary>
    public static readonly byte[] InitFrame =
        { 0x06, 0x0A, 0x0C, 0x05, 0x00, 0x05, 0x03, 0x0A, 0x09,
          0x16, 0x1A, 0x1C, 0x15, 0x00, 0x15, 0x13, 0x1A, 0x19, 0x00 };

    // Box-drawing chars indexed by FrameMask byte. Bit encoding: bit0=UP, bit1=RIGHT, bit2=DOWN, bit3=LEFT,
    // bit4=DOUBLE (0x10). Indices 0-15: single-line; 16-31: double-line.
    //
    // Index derivation (single-line, bits 0-3 = UP,RIGHT,DOWN,LEFT):
    //  0=' '  1=' '  2=' '  3='└'(UP+RIGHT)   4=' '   5='│'(UP+DOWN)
    //  6='┌'(RIGHT+DOWN)  7='├'(U+R+D)  8=' '  9='┘'(UP+LEFT)
    // 10='─'(RIGHT+LEFT) 11='┴'(U+R+L) 12='┐'(DOWN+LEFT) 13='┤'(U+D+L)
    // 14='┬'(R+D+L) 15='┼'(all)
    // Double-line: add 16 → same pattern with ║═╔╚╝╗ etc.
    /// <summary>Box-drawing glyphs indexed by directional connection bits, with bit 4 selecting double lines.</summary>
    public static readonly char[] FrameChars =
        {
            ' ', ' ', ' ', '└', ' ', '│', '┌', '├',
            ' ', '┘', '─', '┴', '┐', '┤', '┬', '┼',
            ' ', ' ', ' ', '╚', ' ', '║', '╔', '╠',
            ' ', '╝', '═', '╩', '╗', '╣', '╦', '╬',
            ' '
        };

    /// <summary>Close-button label with tilde-delimited highlighting markers.</summary>
    public static string CloseIcon  = "[~■~]";
    /// <summary>Zoom-button label used when the window is not zoomed.</summary>
    public static string ZoomIcon   = "[~↑~]";
    /// <summary>Zoom-button label used to restore a zoomed window.</summary>
    public static string UnZoomIcon = "[~↕~]";
    /// <summary>
    /// Minimize-button label, drawn directly left of the zoom button (or in its place without <see cref="Views.wfZoom"/>)
    /// on the active frame of a window that sets <see cref="Views.wfMinimize"/> and sits on a desktop. Three cells wide.
    /// </summary>
    public static string MinimizeIcon = "[~↓~]";
    /// <summary>Glyph sequence marking the frame's resize corner.</summary>
    public static string DragIcon   = "──┘";
    /// <summary>Temporary glyph shown when DrawIcon requests the non-normal button appearance.</summary>
    public static string AnimIcon   = "[~+~]";

    /// <summary>Compatibility animation preference; the current frame implementation does not consult it.</summary>
    public static bool DoAnimation = true;

    private const int ciClose = 0;
    private const int ciZoom  = 1;

    /// <summary>Creates a frame in owner-relative character-cell bounds that grows with its window and receives broadcasts and mouse-up events.</summary>
    public TFrame(TRect bounds) : base(bounds)
    {
        growMode = (byte)(Views.gfGrowHiX | Views.gfGrowHiY);
        eventMask |= Events.evBroadcast | Events.evMouseUp;
    }

    /// <inheritdoc />
    public override void Draw()
    {
        ushort cFrame, cTitle;
        int f, i, l, width;
        Span<TScreenChar> row = stackalloc TScreenChar[size.x > 0 ? size.x : 1];
        TDrawBuffer b = new TDrawBuffer(row);

        if ((state & Views.sfActive) == 0) { cFrame = 0x0101; cTitle = 0x0002; f = 0; }
        else if ((state & Views.sfDragging) != 0) { cFrame = 0x0505; cTitle = 0x0005; f = 0; }
        else { cFrame = 0x0503; cTitle = 0x0004; f = 9; }

        cFrame = GetColor(cFrame);
        cTitle = GetColor(cTitle);

        width = size.x;
        l = width - 10;

        var win = owner as TWindow;
        if (win != null && (win.flags & (Views.wfClose | Views.wfZoom)) != 0)
            l -= 6;

        FrameLine(b, 0, f, (byte)cFrame);

        if (win != null && (win.flags & Views.wfMinimize) != 0)
            l = MinimizeTitleLayout(b, win, width);
        else if (win != null && win.number != Views.wnNoNumber)
        {
            l -= 4;
            i = ((win.flags & Views.wfZoom) != 0) ? 7 : 3;
            int n = win.number;
            if (n > 10)   i++;
            if (n > 100)  i++;
            if (n > 1000) i++;
            string num = n.ToString();
            for (int j = 0; j < num.Length; j++)
                b.putChar(width - i + j, num[j]);
        }

        // l is the title budget left between the buttons and the number; it reaches zero or below on narrow
        // frames (16 columns with close and zoom), where no title is drawn.
        if (owner != null && l > 0)
        {
            string? title = win?.GetTitle((short)l);
            if (!string.IsNullOrEmpty(title))
            {
                // Cells of the title (UTF-16 units under the legacy profile).
                int ls = CellText.Measure(title);
                if (ls > l)
                {
                    // " .." followed by the longest tail of the title that fits l - 2 cells, cut at a cluster
                    // boundary; a budget under two cannot hold the marker.
                    if (l >= 2)
                    {
                        int start = CellText.TailStart(title, l - 2);
                        i = (width - l) >> 1;
                        b.moveBuf(i - 1, " ..", cTitle, 3);
                        b.moveChar(i + 2, ' ', cTitle, l - 2);
                        b.moveBuf(i + 2, title.AsSpan(start), cTitle, l);
                        b.putChar(i + l, ' ');
                        b.putChar(i + l + 1, ' ');
                    }
                }
                else
                {
                    l = ls;
                    i = (width - l) >> 1;
                    b.putChar(i - 1, ' ');
                    b.moveBuf(i, title.AsSpan(), cTitle, l);
                    b.putChar(i + l, ' ');
                }
            }
        }

        if ((state & Views.sfActive) != 0 && win != null)
        {
            if ((win.flags & Views.wfClose) != 0)
                b.moveCStr(2, CloseIcon, cFrame);
            if ((win.flags & Views.wfZoom) != 0)
            {
                TPoint minSize = default, maxSize = default;
                win.SizeLimits(ref minSize, ref maxSize);
                b.moveCStr(width - 5,
                    win.size == maxSize ? UnZoomIcon : ZoomIcon, cFrame);
            }
            // Drawn exactly where InMinimizeZone acts (an eligible wfMinimize window whose slot fits).
            int minimizeX = MinimizeZoneX();
            if (minimizeX >= 0)
                b.moveCStr(minimizeX, MinimizeIcon, cFrame);
        }

        WriteLine(0, 0, size.x, 1, b);
        for (i = 1; i <= size.y - 2; i++)
        {
            FrameLine(b, i, f + 3, (byte)cFrame);
            WriteLine(0, i, size.x, 1, b);
        }
        FrameLine(b, size.y - 1, f + 6, (byte)cFrame);
        if ((state & Views.sfActive) != 0 && win != null
            && (win.flags & Views.wfGrow) != 0)
            // DragIcon is 3 chars; place at width-3 so the rightmost '┘'
            // lands at width-1 (the last column). Upstream C++ uses a 2-char
            // icon at width-2, but our C# DragIcon includes the corner glyph.
            b.moveCStr(width - 3, DragIcon, cFrame);
        WriteLine(0, size.y - 1, size.x, 1, b);
    }

    /// <summary>
    /// The attribute <see cref="Draw"/> fills the frame's interior rows with (the low byte of its frame colour
    /// for the current active / dragging state), i.e. the window's own background in the classic presentation.
    /// </summary>
    internal byte InteriorColor()
    {
        ushort cFrame = (state & Views.sfActive) == 0 ? (ushort)0x0101
            : (state & Views.sfDragging) != 0 ? (ushort)0x0505 : (ushort)0x0503;
        return (byte)GetColor(cFrame);
    }

    // Static palette for cpFrame.
    private static readonly TPalette _palette = new TPalette("\x01\x01\x02\x02\x03", 5);
    /// <inheritdoc />
    public override TPalette GetPalette() => _palette;

    /// <summary>Drags or resizes the owning window within its parent's cell extent and clears the triggering event; does nothing without both owners.</summary>
    public void DragWindow(ref TEvent ev, byte mode)
    {
        if (owner == null || owner.owner == null) return;
        TRect limits = owner.owner.GetExtent();
        TPoint min = default, max = default;
        owner.SizeLimits(ref min, ref max);
        owner.DragView(ev, (byte)(owner.dragMode | mode), ref limits, min, max);
        ClearEvent(ref ev);
    }

    /// <summary>Draws a frame button: nonzero bNormal selects the normal glyph, zero the animation glyph; ciType zero selects close, otherwise zoom.</summary>
    public void DrawIcon(int bNormal, int ciType)
    {
        int x = ciType == ciClose ? 2 : size.x - 5;
        if (x < 0 || x + 3 > size.x || size.y == 0) return;
        string glyph = AnimIcon;
        if (bNormal != 0)
        {
            glyph = CloseIcon;
            if (ciType != ciClose)
            {
                if (owner == null) return;
                TPoint minimum = default, maximum = default;
                owner.SizeLimits(ref minimum, ref maximum);
                glyph = owner.size == maximum ? UnZoomIcon : ZoomIcon;
            }
        }
        ushort palette = (state & Views.sfActive) == 0 ? (ushort)0x0101
            : (state & Views.sfDragging) != 0 ? (ushort)0x0505 : (ushort)0x0503;
        Span<TScreenChar> cells = stackalloc TScreenChar[3];
        cells.Clear();
        new TDrawBuffer(cells).moveCStr(0, glyph, GetColor(palette));
        WriteLine(x, 0, 3, 1, cells);
    }

    /// <inheritdoc />
    public override void HandleEvent(ref TEvent @event)
    {
        base.HandleEvent(ref @event);
        bool pressed = @event.What == Events.evMouseDown;
        if ((!pressed && @event.What != Events.evMouseUp)
            || owner is not TWindow window
            || (state & Views.sfActive) == 0
            || ((state | window.state) & Views.sfDisabled) != 0) return;

        TPoint point = MakeLocal(@event.mouse.where);
        if (point.x < 0 || point.x >= size.x || point.y < 0 || point.y >= size.y) return;
        bool title = point.y == 0;
        bool close = InCloseZone(point);
        bool zoom = InZoomZone(point);
        // The drawn minimize gadget, while the window may minimize now (else its cells act as title).
        bool minimize = !close && InMinimizeZone(point) && window.CanMinimize;
        ushort command = close && (window.flags & Views.wfClose) != 0 ? Views.cmClose
            : minimize ? Views.cmMinimize
            : title && (zoom || @event.mouse.doubleClick) && (window.flags & Views.wfZoom) != 0
                ? Views.cmZoom : (ushort)0;
        if (command != 0)
        {
            if (!CommandEnabled(command)) return;
            if (!pressed || (command == Views.cmZoom && @event.mouse.doubleClick))
                PutEvent(Events.evCommand, command, window);
            ClearEvent(ref @event);
            return;
        }

        byte mode = title && (window.flags & Views.wfMove) != 0 ? Views.dmDragMove
            : InGrowZone(point) && (window.flags & Views.wfGrow) != 0
                ? Views.dmDragGrow : (byte)0;
        if (pressed && mode != 0) DragWindow(ref @event, mode);
    }

    /// <summary>Geometric mouse zones of a frame, before the window flags decide what each one does.</summary>
    internal enum FrameZone : byte
    {
        /// <summary>Outside the frame.</summary>
        None,
        /// <summary>Row 0 outside the icon zones.</summary>
        Title,
        /// <summary>Row 0, columns 2..4.</summary>
        Close,
        /// <summary>Row 0, columns size.x-5 .. size.x-3.</summary>
        Zoom,
        /// <summary>Bottom row, the last two columns.</summary>
        GrowCorner,
        /// <summary>Any other frame cell.</summary>
        Border,
        /// <summary>
        /// Row 0, the three cells of the minimize gadget (<see cref="MinimizeZoneX"/>); only on the frame of an
        /// eligible <see cref="Views.wfMinimize"/> window whose slot fits.
        /// </summary>
        Minimize,
    }

    // The frame's hit zones (local cells, inside the extent). HandleEvent and ZoneAt both use these predicates.
    internal static bool InCloseZone(TPoint point) => point.y == 0 && point.x >= 2 && point.x < 5;
    internal bool InZoomZone(TPoint point) => point.y == 0 && point.x >= size.x - 5 && point.x < size.x - 2;
    internal bool InGrowZone(TPoint point) => point.y == size.y - 1 && point.x >= size.x - 2;

    internal bool InMinimizeZone(TPoint point)
    {
        if (point.y != 0) return false;
        int x = MinimizeZoneX();
        return x >= 0 && point.x >= x && point.x < x + 3;
    }

    // The first column of the minimize slot of a wfMinimize window (directly left of the zoom gadget, or in
    // the zoom gadget's columns without wfZoom), or -1. Layout only: it never depends on activity or modality, so the
    // title and number of a minimizable window keep their columns. Hidden (-1) when the slot would reach column 5,
    // the frame cell after the close gadget (frames narrower than 14 columns with zoom, 11 without).
    private int MinimizeSlotX()
    {
        if (owner is not TWindow window || (window.flags & Views.wfMinimize) == 0 || size.y <= 0) return -1;
        int x = (window.flags & Views.wfZoom) != 0 ? size.x - 8 : size.x - 5;
        return x >= 6 ? x : -1;
    }

    /// <summary>
    /// The first column of the drawn, clickable minimize gadget, or -1: the slot of a <see cref="Views.wfMinimize"/>
    /// window that sits directly on a <see cref="TDeskTop"/> and is not modal (eligible to minimize at all). Whether it
    /// may minimize at this moment (<see cref="TWindow.CanMinimize"/>, modal scope) is checked when it is clicked.
    /// </summary>
    internal int MinimizeZoneX()
    {
        int x = MinimizeSlotX();
        if (x < 0 || owner is not TWindow window || window.owner is not TDeskTop || (window.state & Views.sfModal) != 0) return -1;
        return x;
    }

    // The title row of a wfMinimize window (legacy windows never take this path). The number ends one frame cell
    // before the leftmost right-hand gadget and is hidden when it would start before column 6; the title budget starts
    // at the legacy budget minus the three minimize cells and shrinks until the title, including the two trailing spaces
    // a truncated title writes, ends one frame cell before the number (or gadget) and starts at column 6 or later.
    // Draws the number; returns the title budget.
    private int MinimizeTitleLayout(TDrawBuffer b, TWindow win, int width)
    {
        bool zoom = (win.flags & Views.wfZoom) != 0;
        int slot = MinimizeSlotX();
        int right = slot >= 0 ? slot : zoom ? width - 5 : width - 1;
        int l = width - 10 - 6 - 3;
        int limit = right - 2;
        if (win.number != Views.wnNoNumber)
        {
            l -= 4;
            string num = win.number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            int x = right - 1 - num.Length;
            if (x >= 6)
            {
                for (int j = 0; j < num.Length; j++) b.putChar(x + j, num[j]);
                limit = x - 2;
            }
        }
        while (l > 0)
        {
            int i = (width - l) >> 1;
            if (i - 1 >= 6 && i + l + 1 <= limit) break;
            l--;
        }
        return l;
    }

    /// <summary>
    /// The zone of a local cell, from the same predicates <see cref="HandleEvent"/> uses: the single source of frame
    /// hit geometry for internal geometry queries. Where zones overlap on a very small frame the first of close, minimize,
    /// zoom, title, grow wins; mouse handling still applies the window flags to each predicate separately.
    /// </summary>
    internal FrameZone ZoneAt(TPoint point)
    {
        if (point.x < 0 || point.x >= size.x || point.y < 0 || point.y >= size.y) return FrameZone.None;
        if (InCloseZone(point)) return FrameZone.Close;
        if (InMinimizeZone(point)) return FrameZone.Minimize;
        if (InZoomZone(point)) return FrameZone.Zoom;
        if (point.y == 0) return FrameZone.Title;
        if (InGrowZone(point)) return FrameZone.GrowCorner;
        return FrameZone.Border;
    }
    /// <inheritdoc />
    public override void SetState(ushort aState, bool enable)
    {
        base.SetState(aState, enable);
        if ((aState & (Views.sfActive | Views.sfDragging)) != 0)
            DrawView();
    }

    // Frame-line glyph computation.
    // NOTE: This is the simplified port — we ignore the FrameMask interleave
    // with overlapping ofFramed subviews.
    private void FrameLine(TDrawBuffer frameBuf, int y, int n, byte color)
    {
        int dx = size.x;
        int len = dx;
        char left  = FrameChars[InitFrame[n]];
        char mid   = FrameChars[InitFrame[n + 1]];
        char right = FrameChars[InitFrame[n + 2]];

        // Build the line into a transient char buffer then push via moveBuf.
        char[] row = new char[Math.Max(1, len)];
        row[0] = left;
        for (int i = 1; i < len - 1; i++) row[i] = mid;
        if (len > 1) row[len - 1] = right;
        frameBuf.moveBuf(0, row, color, len);
    }

    // TFrame has no own persistent fields beyond TView.
    // Only build() is defined upstream;
    // Write/Read delegate entirely to the TView base.

    /// <summary>Stream registry descriptor and factory for restoring this concrete type.</summary>
    public static readonly TStreamableClass StreamableClassTFrame =
        new TStreamableClass("TFrame", () => new TFrame(StreamableInit.streamableInit), 0);

    /// <summary>Creates an instance for restoration from a stream without running normal initialization.</summary>
    protected TFrame(StreamableInit init) : base(init) { }

    /// <inheritdoc />
    public override void Write(Opstream os) { base.Write(os); }

    /// <inheritdoc />
    public override object Read(Ipstream isStream) { base.Read(isStream); return this; }

    /// <summary>Creates an instance for stream restoration; its stored state must be read before use.</summary>
    public new static TStreamable Build() { return new TFrame(StreamableInit.streamableInit); }
    /// <inheritdoc />
    public override string StreamableName() { return Name; }
}
