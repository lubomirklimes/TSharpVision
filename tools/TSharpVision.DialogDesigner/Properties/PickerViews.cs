using TSharpVision;
using TSharpVision.Constants;

namespace TSharpVision.DialogDesigner.Properties;

/// <summary>
/// A field whose value is chosen, not typed (flags): it looks like an input line and
/// shows a readable form of the value. Space, Down or a click opens the picker.
/// </summary>
internal sealed class ValueBox : TView
{
    private static readonly TPalette Palette = new("\x13\x13\x14\x15", 4);   // the input line's colors

    private readonly Func<string, string> _display;
    private string _value = string.Empty;

    /// <summary>Raised to open the picker.</summary>
    public Action Activate { get; set; }

    public ValueBox(TRect bounds, Func<string, string> display) : base(bounds)
    {
        _display = display ?? (s => s);
        options |= (ushort)(Views.ofSelectable | Views.ofFirstClick);
    }

    /// <summary>The stored value (for flags: the number as text, empty when absent).</summary>
    public string Value
    {
        get => _value;
        set
        {
            _value = value ?? string.Empty;
            DrawView();
        }
    }

    /// <summary>The text the box shows for its value.</summary>
    public string Text
    {
        get
        {
            string text = _display(_value);
            return string.IsNullOrEmpty(text) ? "(default)" : text;
        }
    }

    public override TPalette GetPalette() => Palette;

    public override void Draw()
    {
        Span<TScreenChar> row = stackalloc TScreenChar[Math.Max(1, size.x)];
        var b = new TDrawBuffer(row);
        ushort color = GetColor(GetState(Views.sfFocused) ? (ushort)2 : (ushort)1);
        b.moveChar(0, ' ', color, size.x);
        string text = Text;
        if (text.Length > size.x - 2)
        {
            b.moveStr(1, text[..Math.Max(0, size.x - 3)], color);
            b.moveChar(size.x - 2, '\u2192', GetColor(4), 1);
        }
        else
        {
            b.moveStr(1, text, color);
        }
        WriteLine(0, 0, size.x, 1, b);
    }

    public override void SetState(ushort aState, bool enable)
    {
        base.SetState(aState, enable);
        if ((aState & Views.sfFocused) != 0) DrawView();
    }

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        bool open = ev.What == Events.evMouseDown
                    || ev.What == Events.evKeyDown
                       && (ev.keyDown.keyCode is Keys.kbDown or Keys.kbF4 || ev.keyDown.charScan.charCode == ' ');
        if (!open) return;
        if (ev.What == Events.evMouseDown) Select();
        ClearEvent(ref ev);
        Activate?.Invoke();
    }
}

/// <summary>
/// The small <c> ↓ </c> button beside a field that opens its picker, drawn like the
/// history button of an input line. A click opens the picker; so does Down while the
/// linked field has the focus.
/// </summary>
internal sealed class PickerButton : TView
{
    private static readonly TPalette Palette = new("\x0A\x0E\x1F", 3);   // the history button's colors

    private readonly TView _link;

    public Action Activate { get; set; }

    public PickerButton(TRect bounds, TView link) : base(bounds)
    {
        _link = link;
        options |= Views.ofPostProcess;
        eventMask |= Events.evBroadcast;
    }

    public override TPalette GetPalette() => Palette;

    public override void Draw()
    {
        Span<TScreenChar> row = stackalloc TScreenChar[Math.Max(1, size.x)];
        var b = new TDrawBuffer(row);
        ushort surface = GetColor(1);
        ushort arrow = _link?.GetState(Views.sfFocused) == true ? GetColor(2) : surface;
        b.moveChar(0, ' ', surface, size.x);
        b.moveCStr(0, " \u2193 ", surface);
        if (size.x > 1) b.putAttribute(1, arrow);
        WriteLine(0, 0, size.x, size.y, b);
    }

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        if (ev.What == Events.evBroadcast && ReferenceEquals(ev.message.infoPtr, _link)
            && ev.message.command is Views.cmReceivedFocus or Views.cmReleasedFocus)
        {
            DrawView();
            return;
        }
        bool open = ev.What == Events.evMouseDown
                    || ev.What == Events.evKeyDown && ev.keyDown.keyCode == Keys.kbDown
                       && _link != null && _link.GetState(Views.sfFocused);
        if (!open) return;
        _link?.Select();
        ClearEvent(ref ev);
        Activate?.Invoke();
    }
}

/// <summary>A line of text a dialog can change while it is open (value read-outs, hints).</summary>
internal sealed class InfoLine : TView
{
    private static readonly TPalette Palette = new("\x06", 1);   // static text color

    private string _text;

    public InfoLine(TRect bounds, string text = "") : base(bounds) => _text = text ?? string.Empty;

    public string Text
    {
        get => _text;
        set
        {
            value ??= string.Empty;
            if (value == _text) return;
            _text = value;
            DrawView();
        }
    }

    public override TPalette GetPalette() => Palette;

    public override void Draw()
    {
        Span<TScreenChar> row = stackalloc TScreenChar[Math.Max(1, size.x)];
        var b = new TDrawBuffer(row);
        ushort color = GetColor(1);
        var lines = Wrap(_text, size.x);
        for (int y = 0; y < size.y; y++)
        {
            b.moveChar(0, ' ', color, size.x);
            if (y < lines.Count)
            {
                string line = lines[y];
                b.moveStr(0, line.Length > size.x ? line[..size.x] : line, color);
            }
            WriteLine(0, y, size.x, 1, b);
        }
    }

    /// <summary>
    /// The rows to show: each line of <paramref name="text"/>, broken at spaces where it is
    /// wider than <paramref name="width"/> (a word wider than a row is cut), so a message
    /// that does not fit one row continues on the next instead of being cut off.
    /// </summary>
    internal static List<string> Wrap(string text, int width)
    {
        var rows = new List<string>();
        foreach (string line in (text ?? string.Empty).Split('\n'))
        {
            string rest = line;
            while (width > 0 && rest.Length > width)
            {
                int cut = rest.LastIndexOf(' ', width);
                if (cut <= 0) cut = width;
                rows.Add(rest[..cut].TrimEnd());
                rest = rest[cut..].TrimStart();
            }
            rows.Add(rest);
        }
        return rows;
    }
}
