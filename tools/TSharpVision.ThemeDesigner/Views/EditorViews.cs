using TSharpVision.Constants;

namespace TSharpVision.ThemeDesigner.Views;

// The editor's controls are the native ones: each subclass adds behaviour and keeps the base Draw, so the styled
// renderer still recognizes a list as a list and a field as a field. The swatches draw themselves.

/// <summary>A one-column list over a callback, reporting focus moves and Enter / double-click.</summary>
internal sealed class RowList : TListViewer
{
    private readonly Func<int, string> _text;
    private readonly Action<int> _focusChanged;
    private readonly Action<int> _chosen;

    public RowList(TRect bounds, TScrollBar bar, Func<int, string> text, Action<int> focusChanged, Action<int> chosen)
        : base(bounds, 1, null, bar)
    {
        _text = text;
        _focusChanged = focusChanged;
        _chosen = chosen;
    }

    /// <summary>Called when the list gets the focus.</summary>
    public Action? Entered { get; set; }

    /// <summary>Called when the rows may have moved, for a column beside them.</summary>
    public Action? Scrolled { get; set; }

    public override void SetState(ushort aState, bool enable)
    {
        base.SetState(aState, enable);
        if (enable && (aState & Constants.Views.sfFocused) != 0) Entered?.Invoke();
    }

    /// <summary>Shows <paramref name="count"/> rows with <paramref name="focus"/> focused.</summary>
    public void Show(int count, int focus)
    {
        topItem = 0;
        focused = 0;
        SetRange(count);
        if (count > 0) FocusItem(Math.Clamp(focus, 0, count - 1));
        else _focusChanged(-1);
        DrawView();
    }

    /// <summary>The same list as it is now: the focused row and, where they can stay, the rows in sight.</summary>
    public void Refresh(int count, int focus)
    {
        focused = Math.Clamp(focus, 0, Math.Max(0, count - 1));
        topItem = TopFor(count);
        SetRange(count);
        if (count > 0) FocusItem(focused);
        else _focusChanged(-1);
        DrawView();
    }

    public override void ChangeBounds(TRect bounds)
    {
        base.ChangeBounds(bounds);
        if (range <= 0 || size.y <= 0) return;
        int top = TopFor(range);
        if (top == topItem) return;
        topItem = top;
        DrawView();
        Scrolled?.Invoke();
    }

    // The first row in sight that keeps the focused one in sight and leaves no row empty below the last.
    private int TopFor(int count)
    {
        int rows = Math.Max(1, size.y);
        int top = Math.Clamp(topItem, 0, Math.Max(0, count - rows));
        return Math.Max(0, Math.Clamp(top, focused - rows + 1, Math.Max(focused - rows + 1, focused)));
    }

    // TListViewer.Draw fits the text to the column itself, by cells.
    public override string GetText(int item, int maxLen) => item >= 0 && item < range ? _text(item) : "";

    public override void FocusItem(int item)
    {
        base.FocusItem(item);
        _focusChanged(item);
        Scrolled?.Invoke();
    }

    public override void SelectItem(int item)
    {
        base.SelectItem(item);
        if (item >= 0 && item < range) _chosen(item);
    }

    public override void HandleEvent(ref TEvent @event)
    {
        if (@event.What == Events.evKeyDown && @event.keyDown.keyCode == Keys.kbEnter && range > 0
            && (state & Constants.Views.sfSelected) != 0)
        {
            SelectItem(focused);
            ClearEvent(ref @event);
            return;
        }
        base.HandleEvent(ref @event);
    }
}

/// <summary>
/// An input line that reports each change of its text and, optionally, Enter. With <see cref="Pick"/> set it is
/// read-only: Enter, Space, Down or a click asks for the picker, and nothing can be typed, pasted or deleted.
/// </summary>
internal sealed class ReportingInput : TInputLine
{
    private readonly Action<string> _changed;
    private readonly Action? _accepted;
    private (string Text, int Cursor, int First, int Start, int End, int Width)? _place;

    public ReportingInput(TRect bounds, int capacity, Action<string> changed, Action? accepted = null) : base(bounds, capacity)
    {
        _changed = changed;
        _accepted = accepted;
    }

    /// <summary>Called when the field gets the focus.</summary>
    public Action? Entered { get; set; }

    /// <summary>Set while the field shows a value that is picked, not typed.</summary>
    public Action? Pick { get; set; }

    /// <summary>Called when the field loses the focus: what was typed there is finished.</summary>
    public Action? Left { get; set; }

    public override void SetState(ushort aState, bool enable)
    {
        // TInputLine selects all, or goes to the start, whenever its window is activated or left. Switching windows
        // (F6, a click) is no edit and no navigation: cursor and selection come back as they were.
        bool activation = aState == Constants.Views.sfActive;
        if (activation && !enable && (state & Constants.Views.sfActive) != 0)
            _place = (Data, CurPos, FirstPos, SelStart, SelEnd, size.x);
        base.SetState(aState, enable);
        if (activation && enable && _place is { } place)
        {
            _place = null;
            if (place.Text == Data)
            {
                (CurPos, SelStart, SelEnd) = (place.Cursor, place.Start, place.End);
                FirstPos = place.Width == size.x ? place.First : Math.Max(0, place.Cursor - Math.Max(0, size.x - 2));
                DrawView();
            }
        }
        if ((aState & Constants.Views.sfFocused) == 0) return;
        if (enable) Entered?.Invoke();
        else Left?.Invoke();
    }

    public override void HandleEvent(ref TEvent @event)
    {
        if (Pick is { } pick)
        {
            // Not handed to the base: every editing key, command and text event would change the text. Tab, Esc and
            // the function keys stay unhandled, for the dialog and the menus.
            if (@event.What == Events.evMouseDown)
            {
                Focus();
                ClearEvent(ref @event);
                pick();
            }
            else if (@event.What == Events.evKeyDown && (state & Constants.Views.sfSelected) != 0)
            {
                string typed = KeyText.PrintableText(@event.keyDown);
                bool open = @event.keyDown.keyCode is Keys.kbEnter or Keys.kbDown || typed == " ";
                // A typed character is consumed here, or it would press the dialog's hotkeys (Parent, the labels).
                if (open || typed.Length > 0) ClearEvent(ref @event);
                if (open) pick();
            }
            return;
        }
        bool enter = _accepted != null && @event.What == Events.evKeyDown && @event.keyDown.keyCode == Keys.kbEnter
            && (state & Constants.Views.sfSelected) != 0;
        if (enter)
        {
            ClearEvent(ref @event);
            _accepted!();
            return;
        }
        string before = Data;
        base.HandleEvent(ref @event);
        if (Data != before) _changed(Data);
    }
}

/// <summary>
/// A block of one colour (explicit RGB cells, which no theme or cell palette remaps). With <see cref="Clicked"/> set
/// it says so on itself and a click opens the picker.
/// </summary>
internal sealed class Swatch : TView
{
    private const string Action = "Pick…";

    private TColorRGB? _colour;

    public Swatch(TRect bounds) : base(bounds) { }

    /// <summary>What a click does while there is a colour.</summary>
    public System.Action? Clicked { get; set; }

    public TColorRGB? Colour
    {
        get => _colour;
        set
        {
            if (_colour == value) return;
            _colour = value;
            DrawView();
        }
    }

    public override void Draw()
    {
        if (size.x <= 0) return;
        Span<TScreenChar> row = stackalloc TScreenChar[size.x];
        var buffer = new TDrawBuffer(row);
        buffer.moveChar(0, ' ', GetColor(6), size.x);
        if (_colour is { } colour)
        {
            bool clickable = Clicked != null && size.x >= Action.Length;
            if (clickable) buffer.moveStr((size.x - Action.Length) / 2, Action, GetColor(6));
            buffer.putRgbColors(0, clickable ? Colours.InkOn(colour) : null, colour, size.x);
        }
        WriteLine(0, 0, size.x, size.y, buffer);
    }

    public override void HandleEvent(ref TEvent @event)
    {
        base.HandleEvent(ref @event);
        if (@event.What != Events.evMouseDown || Clicked == null || _colour == null) return;
        ClearEvent(ref @event);
        Clicked();
    }
}

/// <summary>
/// The details' heading: the key on a plate, in the dialog's field attribute (bright on blue). A styled theme draws
/// those cells through its cell palette, where that pair is checked for contrast, so it stands out in every look.
/// </summary>
internal sealed class Heading : TView
{
    private const int PanelText = 6, Plate = 19; // the dialog's entries

    private bool _plate;

    public Heading(TRect bounds) : base(bounds) => eventMask = 0;

    public string Caption { get; private set; } = "";

    /// <param name="text">The key, or why there is none.</param>
    /// <param name="plate">False for what is no key.</param>
    public void Show(string text, bool plate = true)
    {
        if (text == Caption && plate == _plate) return;
        (Caption, _plate) = (text, plate);
        DrawView();
    }

    public override void Draw()
    {
        if (size.x <= 0) return;
        Span<TScreenChar> row = stackalloc TScreenChar[size.x];
        var buffer = new TDrawBuffer(row);
        ushort ink = GetColor(PanelText);
        buffer.moveChar(0, ' ', ink, size.x);
        if (_plate)
        {
            ink = GetColor(Plate);
            buffer.moveChar(0, ' ', ink, Math.Min(size.x, Cells.Width(Caption) + 2)); // a blank each side
        }
        buffer.moveStr(1, Cells.Cut(Caption, size.x - 1), ink);
        WriteLine(0, 0, size.x, size.y, buffer);
    }
}

/// <summary>A line of text that a click acts on. It keeps the static text's drawing.</summary>
internal sealed class ClickText(TRect bounds, Action clicked) : TParamText(bounds, "", 0)
{
    public override void HandleEvent(ref TEvent @event)
    {
        base.HandleEvent(ref @event);
        if (@event.What != Events.evMouseDown) return;
        ClearEvent(ref @event);
        clicked();
    }
}
