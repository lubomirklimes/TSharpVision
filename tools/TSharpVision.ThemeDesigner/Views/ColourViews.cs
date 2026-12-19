using System.Globalization;
using TSharpVision.Constants;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Views;

// The picker's and the palette table's own views. Every colour they show is an explicit RGB cell, which no theme or
// cell palette remaps; their plain text is the dialog's static text attribute, which a theme draws as panel text.

/// <summary>
/// One channel as a bar of the colours it would give. A cell is exactly the colour a click on it sets. Left and Right
/// step by 1, PgUp, PgDn and Ctrl with Left or Right by 16, Home and End go to the ends.
/// </summary>
internal sealed class ChannelBar : TView
{
    private const int LargeStep = 16;

    private readonly Func<int, TColorRGB> _colour;
    private readonly Action<int> _changed;
    private int _value;

    /// <param name="bounds">The bar, one row.</param>
    /// <param name="maximum">The channel's largest value.</param>
    /// <param name="colour">The colour at a value and column, as it would be shown.</param>
    /// <param name="changed">Called with the value the user set.</param>
    public ChannelBar(TRect bounds, int maximum, Func<int, TColorRGB> colour, Action<int> changed) : base(bounds)
    {
        Maximum = maximum;
        _colour = colour;
        _changed = changed;
        options |= (ushort)(Tv.ofSelectable | Tv.ofFirstClick);
    }

    public int Maximum { get; }

    public int Value => _value;

    /// <summary>Called when the bar gets the focus.</summary>
    public Action? Entered { get; set; }

    public void Show(int value)
    {
        _value = Math.Clamp(value, 0, Maximum);
        DrawView();
    }

    /// <summary>The value of a column between the end marks.</summary>
    public int ValueAt(int column)
    {
        int last = size.x - 3;
        if (last <= 0) return 0;
        return (Math.Clamp(column - 1, 0, last) * Maximum + last / 2) / last;
    }

    public override void Draw()
    {
        if (size.x < 3) return;
        Span<TScreenChar> row = stackalloc TScreenChar[size.x];
        var buffer = new TDrawBuffer(row);
        ushort plain = GetColor(6);
        buffer.moveChar(0, ' ', plain, size.x);
        bool focused = (state & Tv.sfFocused) != 0;
        int last = size.x - 3, at = last == 0 ? 0 : (_value * last + Maximum / 2) / Maximum;
        for (int i = 0; i <= last; i++)
        {
            TColorRGB colour = _colour(ValueAt(i + 1));
            if (i == at)
            {
                buffer.putChar(i + 1, focused ? '♦' : '│');
                buffer.putRgbColors(i + 1, Colours.InkOn(colour), colour);
            }
            else buffer.putRgbColors(i + 1, null, colour);
        }
        if (focused)
        {
            buffer.putChar(0, '►');
            buffer.putChar(size.x - 1, '◄');
        }
        WriteLine(0, 0, size.x, 1, buffer);
    }

    public override void SetState(ushort aState, bool enable)
    {
        base.SetState(aState, enable);
        if ((aState & Tv.sfFocused) == 0) return;
        DrawView();
        if (enable) Entered?.Invoke();
    }

    public override void HandleEvent(ref TEvent @event)
    {
        base.HandleEvent(ref @event);
        if (@event.What == Events.evMouseDown)
        {
            if ((state & Tv.sfSelected) == 0) Focus();
            do Set(ValueAt(MakeLocal(@event.mouse.where).x)); // the place under the mouse, held at the ends
            while (MouseEvent(ref @event, (ushort)(Events.evMouseMove | Events.evMouseAuto)));
            ClearEvent(ref @event);
            return;
        }
        if (@event.What != Events.evKeyDown || (state & Tv.sfSelected) == 0) return;
        // A letter typed here would press a button of the dialog, OK among them.
        if (KeyText.PrintableText(@event.keyDown).Length > 0)
        {
            ClearEvent(ref @event);
            return;
        }
        int next;
        switch (@event.keyDown.keyCode)
        {
            case Keys.kbLeft: next = _value - 1; break;
            case Keys.kbRight: next = _value + 1; break;
            case Keys.kbCtrlLeft or Keys.kbPgDn: next = _value - LargeStep; break;
            case Keys.kbCtrlRight or Keys.kbPgUp: next = _value + LargeStep; break;
            case Keys.kbHome: next = 0; break;
            case Keys.kbEnd: next = Maximum; break;
            default: return;
        }
        Set(next);
        ClearEvent(ref @event);
    }

    private void Set(int value)
    {
        value = Math.Clamp(value, 0, Maximum);
        if (value == _value) return;
        _value = value;
        DrawView();
        _changed(value);
    }
}

/// <summary>
/// The large preview: the upper half over a neutral checker, the lower over the surface the theme has below. An
/// opaque colour is one block.
/// </summary>
internal sealed class ColourPreview : TView
{
    private string? _colour, _backdrop;
    private string _under = "";

    public ColourPreview(TRect bounds) : base(bounds) { }

    /// <param name="colour">The candidate.</param>
    /// <param name="backdrop">What lies below it.</param>
    /// <param name="under">That surface's name.</param>
    public void Show(string? colour, string? backdrop, string under)
    {
        _colour = colour;
        _backdrop = backdrop;
        _under = under;
        DrawView();
    }

    public override void Draw()
    {
        if (size.x <= 0) return;
        Span<TScreenChar> row = stackalloc TScreenChar[size.x];
        var buffer = new TDrawBuffer(row);
        ushort plain = GetColor(6);
        bool valid = Colours.TryParse(_colour, out _, out byte alpha);
        for (int y = 0; y < size.y; y++)
        {
            int split = (size.y + 1) / 2;
            bool checker = valid && alpha < 255 && y < split;
            buffer.moveChar(0, ' ', plain, size.x);
            string caption = !valid || alpha == 255 ? "" : y == 0 ? " on checker" : y == split ? " on " + _under : "";
            if (caption.Length > 0) buffer.moveStr(0, caption, plain);
            for (int x = 0; valid && x < size.x; x++)
            {
                TColorRGB shown = checker ? Colours.Over(_colour, Colours.Checker(x, y)) : Colours.Shown(_colour, _backdrop)!.Value;
                buffer.putRgbColors(x, x < caption.Length ? Colours.InkOn(shown) : null, shown);
            }
            WriteLine(0, y, size.x, 1, buffer);
        }
    }
}

/// <summary>A caption in panel text, which stays readable, and sample text in the two colours of a pair.</summary>
internal sealed class PairSample : TView
{
    /// <summary>The cells of the caption.</summary>
    public const int CaptionWidth = 7;

    private TColorRGB? _ink, _paper;
    private string _caption = "";

    public PairSample(TRect bounds) : base(bounds) { }

    public TColorRGB? Ink => _ink;

    public TColorRGB? Paper => _paper;

    public void Show(string caption, TColorRGB? ink, TColorRGB? paper)
    {
        (_caption, _ink, _paper) = (caption, ink, paper);
        DrawView();
    }

    public override void Draw()
    {
        if (size.x <= 0) return;
        Span<TScreenChar> row = stackalloc TScreenChar[size.x];
        var buffer = new TDrawBuffer(row);
        buffer.moveChar(0, ' ', GetColor(6), size.x);
        ushort plain = GetColor(6);
        buffer.moveStr(0, _caption, plain);
        if (size.x > CaptionWidth && _caption.Length > 0)
        {
            if (_ink is { } ink && _paper is { } paper)
            {
                buffer.moveStr(CaptionWidth, " Sample text 123", plain);
                buffer.putRgbColors(CaptionWidth, ink, paper, size.x - CaptionWidth);
            }
            else buffer.moveStr(CaptionWidth, "see the ratio", plain);
        }
        WriteLine(0, 0, size.x, size.y, buffer);
    }
}

/// <summary>A sample beside each row of a list of pairs.</summary>
internal sealed class SampleStrip : TView
{
    private readonly RowList _list;
    private readonly Func<int, (TColorRGB Ink, TColorRGB Paper)?> _colours;

    public SampleStrip(TRect bounds, RowList list, Func<int, (TColorRGB Ink, TColorRGB Paper)?> colours) : base(bounds)
    {
        _list = list;
        _colours = colours;
        list.Scrolled = DrawView;
    }

    public override void Draw()
    {
        if (size.x <= 0) return;
        Span<TScreenChar> row = stackalloc TScreenChar[size.x];
        var buffer = new TDrawBuffer(row);
        for (int y = 0; y < size.y; y++)
        {
            buffer.moveChar(0, ' ', GetColor(6), size.x);
            int item = _list.topItem + y;
            if (item < _list.range && _colours(item) is { } pair)
            {
                buffer.moveStr(0, " Aa", GetColor(6));
                buffer.putRgbColors(0, pair.Ink, pair.Paper, size.x);
            }
            WriteLine(0, y, size.x, 1, buffer);
        }
    }
}

/// <summary>What one cell of the palette table shows.</summary>
internal readonly record struct PaletteEntry(string Name, string? Colour, string Marks);

/// <summary>The 16 cell colours in four rows of four, each with its index, name, colour and HEX.</summary>
internal sealed class PaletteGrid : TView
{
    public const int Columns = 4;
    public const int Count = 16;
    public const int RowHeight = 2;

    private readonly Func<int, PaletteEntry> _entry;
    private readonly Action<int> _focusChanged;
    private readonly Action<int> _chosen;

    public PaletteGrid(TRect bounds, Func<int, PaletteEntry> entry, Action<int> focusChanged, Action<int> chosen) : base(bounds)
    {
        _entry = entry;
        _focusChanged = focusChanged;
        _chosen = chosen;
        options |= (ushort)(Tv.ofSelectable | Tv.ofFirstClick);
    }

    public int Focused { get; private set; }

    private int CellWidth => size.x / Columns;

    /// <summary>A cell of the swatch of <paramref name="index"/>, local to the grid.</summary>
    public TPoint SwatchOf(int index) => new(index % Columns * CellWidth + 2, index / Columns * RowHeight + 1);

    public void FocusEntry(int index)
    {
        Focused = Math.Clamp(index, 0, Count - 1);
        DrawView();
        _focusChanged(Focused);
    }

    public override void Draw()
    {
        if (size.x < Columns * 4) return;
        Span<TScreenChar> row = stackalloc TScreenChar[size.x];
        var buffer = new TDrawBuffer(row);
        ushort plain = GetColor(6);
        int width = CellWidth;
        bool active = (state & Tv.sfFocused) != 0;
        for (int y = 0; y < size.y; y++)
        {
            buffer.moveChar(0, ' ', plain, size.x);
            for (int column = 0; column < Columns; column++)
            {
                int index = y / RowHeight * Columns + column, x = column * width;
                if (index >= Count) break;
                PaletteEntry entry = _entry(index);
                if (index == Focused) buffer.moveStr(x, y % RowHeight == 0 ? (active ? "►" : "·") : " ", plain);
                if (y % RowHeight == 0)
                {
                    string name = string.Create(CultureInfo.InvariantCulture, $"{index,2} {entry.Name}");
                    buffer.moveStr(x + 1, name.Length < width ? name : name[..(width - 1)], plain);
                    continue;
                }
                const int swatch = 5;
                TColorRGB? colour = Colours.Shown(entry.Colour, null);
                if (colour is { } shown)
                {
                    // The chosen one has a mark on the colour itself.
                    if (index == Focused)
                    {
                        buffer.moveStr(x + 3, active ? "♦" : "·", plain);
                        buffer.putRgbColors(x + 1, Colours.InkOn(shown), shown, swatch);
                    }
                    else buffer.putRgbColors(x + 1, null, shown, swatch);
                }
                string value = $" {entry.Colour ?? "-"}{entry.Marks}";
                buffer.moveStr(x + 1 + swatch, value, plain);
            }
            WriteLine(0, y, size.x, 1, buffer);
        }
        SetCursor(Focused % Columns * width, Focused / Columns * RowHeight);
    }

    public override void SetState(ushort aState, bool enable)
    {
        base.SetState(aState, enable);
        if ((aState & Tv.sfFocused) != 0) DrawView();
    }

    public override void HandleEvent(ref TEvent @event)
    {
        base.HandleEvent(ref @event);
        if (@event.What == Events.evMouseDown)
        {
            TPoint at = MakeLocal(@event.mouse.where);
            int column = at.x / CellWidth, index = at.y / RowHeight * Columns + column;
            bool twice = @event.mouse.doubleClick;
            ClearEvent(ref @event);
            if (column >= Columns || index is < 0 or >= Count) return;
            if ((state & Tv.sfSelected) == 0) Focus();
            FocusEntry(index);
            if (twice) _chosen(index);
            return;
        }
        if (@event.What != Events.evKeyDown || (state & Tv.sfSelected) == 0) return;
        if (KeyText.PrintableText(@event.keyDown).Length > 0)
        {
            ClearEvent(ref @event);
            return;
        }
        int next = Focused;
        switch (@event.keyDown.keyCode)
        {
            case Keys.kbLeft: if (next > 0) next--; break;
            case Keys.kbRight: if (next < Count - 1) next++; break;
            case Keys.kbUp: if (next >= Columns) next -= Columns; break;
            case Keys.kbDown: if (next < Count - Columns) next += Columns; break;
            case Keys.kbHome: next = 0; break;
            case Keys.kbEnd: next = Count - 1; break;
            case Keys.kbEnter:
                ClearEvent(ref @event);
                _chosen(Focused);
                return;
            default: return;
        }
        ClearEvent(ref @event);
        if (next != Focused) FocusEntry(next);
    }
}
