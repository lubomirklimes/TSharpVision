using System.Text;
using TSharpVision.Constants;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Views;

/// <summary>A one-column list over a callback. It keeps the stock drawing, so every theme styles it as a list.</summary>
internal sealed class RowList : TListViewer
{
    private readonly Func<int, string> _text;

    public RowList(TRect bounds, TScrollBar? bar, Func<int, string> text) : base(bounds, 1, null, bar) => _text = text;

    /// <summary>The focused row changed.</summary>
    public Action<int>? Focused { get; set; }

    /// <summary>Enter, Space or a double click on a row.</summary>
    public Action<int>? Chosen { get; set; }

    /// <summary>Space or a double click; Enter stays with the dialog.</summary>
    public Action<int>? Toggled { get; set; }

    public void Show(int count, int focus = 0)
    {
        focused = Math.Clamp(focus, 0, Math.Max(0, count - 1));
        topItem = Math.Clamp(topItem, Math.Max(0, focused - Math.Max(1, size.y) + 1), focused);
        SetRange(count);
        if (count > 0) FocusItem(focused);
        DrawView();
    }

    public override string GetText(int item, int maxLen) => item >= 0 && item < range ? _text(item) : "";

    public override void FocusItem(int item)
    {
        base.FocusItem(item);
        Focused?.Invoke(item);
    }

    public override void SelectItem(int item)
    {
        base.SelectItem(item);
        if (item < 0 || item >= range) return;
        Chosen?.Invoke(item);
        Toggled?.Invoke(item);
    }

    public override void HandleEvent(ref TEvent @event)
    {
        if (Chosen != null && @event.What == Events.evKeyDown && @event.keyDown.keyCode == Keys.kbEnter && range > 0
            && (state & Constants.Views.sfSelected) != 0)
        {
            SelectItem(focused);
            ClearEvent(ref @event);
            return;
        }
        base.HandleEvent(ref @event);
    }
}

/// <summary>Radio buttons that report a change.</summary>
internal sealed class ChoiceGroup : TRadioButtons
{
    private readonly Action _changed;

    public ChoiceGroup(TRect bounds, int initial, Action changed, params string[] choices) : base(bounds, Items(choices))
    {
        _changed = changed;
        SetData((ushort)initial);
    }

    public int Choice => (int)value;

    public override void MovedTo(int item)
    {
        uint before = value;
        base.MovedTo(item);
        if (value != before) _changed();
    }

    public override void Press(int item)
    {
        uint before = value;
        base.Press(item);
        if (value != before) _changed();
    }

    private static TSItem Items(string[] choices)
    {
        TSItem? items = null;
        for (int i = choices.Length - 1; i >= 0; i--) items = new TSItem(choices[i], items);
        return items!;
    }
}

/// <summary>One check box that reports a change.</summary>
internal sealed class OptionBox : TCheckBoxes
{
    private readonly Action _changed;

    public OptionBox(TRect bounds, string title, bool on, Action changed) : base(bounds, new TSItem(title, null))
    {
        _changed = changed;
        Set(on);
    }

    public bool On => (value & 1) != 0;

    /// <summary>Sets it without a report.</summary>
    public void Set(bool on)
    {
        SetData((ushort)(on ? 1 : 0));
        DrawView();
    }

    public override void Press(int item)
    {
        base.Press(item);
        _changed();
    }
}

/// <summary>An input line that reports each change of its text.</summary>
internal sealed class WatchedInput(TRect bounds, int capacity, Action changed) : TInputLine(bounds, capacity)
{
    public override void HandleEvent(ref TEvent @event)
    {
        string before = Data;
        base.HandleEvent(ref @event);
        if (Data != before) changed();
    }
}

/// <summary>One position of a preview: a glyph, or none, and what a driver without pixel graphics shows for it.</summary>
internal readonly record struct PreviewGlyph(TvfGlyph? Glyph, string Text)
{
    public static PreviewGlyph[] OfText(TvfFont font, string text)
    {
        var shown = new List<PreviewGlyph>();
        foreach (Rune rune in text.EnumerateRunes()) // a surrogate pair is one character
        {
            TvfGlyph? glyph = font.GetGlyph(rune.Value);
            shown.Add(new PreviewGlyph(glyph, glyph != null ? rune.ToString() : "?"));
        }
        return [.. shown];
    }

    public static PreviewGlyph[] OfCodes(TvfFont font, TvfLegacyMap map, IEnumerable<int> codes) =>
        [.. codes.Select(code => font.GetLegacyGlyph(map.Name, code) is { } glyph
            ? new PreviewGlyph(glyph, $"{code:X2} ")
            : new PreviewGlyph(null, "-- "))];
}

/// <summary>Glyphs side by side at a whole scale. One without a glyph is a crossed red box; the font is not touched.</summary>
internal sealed class PreviewStrip : BitmapView
{
    private const int MostScale = 4;

    public PreviewStrip(TRect bounds) : base(bounds) => options &= unchecked((ushort)~Constants.Views.ofSelectable);

    public IReadOnlyList<PreviewGlyph> Glyphs { get; private set; } = [];

    /// <summary>What is shown instead of glyphs, or empty.</summary>
    public string Notice { get; private set; } = "";

    private TPoint _cell;

    public void Show(TvfFont? font, IReadOnlyList<PreviewGlyph> glyphs, string message = "")
    {
        _cell = font == null ? default : new TPoint(font.Width, font.Height);
        Glyphs = glyphs;
        Notice = message;
        Invalidate();
    }

    protected override void DrawCells()
    {
        if (size.x <= 0) return;
        Span<TScreenChar> cells = stackalloc TScreenChar[size.x];
        for (int y = 0; y < size.y; y++)
        {
            var buffer = new TDrawBuffer(cells);
            buffer.moveChar(0, ' ', Palette.PaperAttr, size.x, null, Palette.Paper);
            if (y == 0 && Notice.Length > 0)
                buffer.moveStr(1, Notice, Palette.PaperAttr, Palette.LabelUnmapped, Palette.Paper);
            else if (y == 0 && TDisplay.driver is not Drivers.IPixelGraphicsDriver)
                buffer.moveStr(1, string.Concat(Glyphs.Take(size.x).Select(g => g.Text)), Palette.PaperAttr, Palette.Label, Palette.Paper);
            WriteLine(0, y, size.x, 1, buffer);
        }
    }

    protected override void Paint(PixelSheet sheet, int cellWidth, int cellHeight)
    {
        if (Notice.Length > 0 || _cell.x < 1 || Glyphs.Count == 0) return;
        int room = size.x * cellWidth - 8, high = size.y * cellHeight - 2;
        if (room < 1 || high < 1) return;
        // As large as the whole text allows, and never larger than the grid's tiles.
        int scale = Math.Min(MostScale, Math.Min(high / _cell.y, room / Math.Max(1, _cell.x * Glyphs.Count)));
        (int width, int height) = scale >= 1
            ? (_cell.x * scale, _cell.y * scale)
            : PixelSheet.Fitted(_cell.x, _cell.y, _cell.x, high);
        int x = 4, y = 1 + (high - height) / 2;
        foreach (PreviewGlyph shown in Glyphs)
        {
            if (x >= room + 4) break;
            if (shown.Glyph is { } glyph) sheet.Glyph(glyph, x, y, width, height, Palette.Ink);
            else sheet.Missing(x, y, width, height, Palette.Missing);
            x += width;
        }
    }
}

/// <summary>One glyph, fitted into a pane.</summary>
internal sealed class GlyphPane : BitmapView
{
    private TvfGlyph? _glyph;
    private int _baseline;

    public GlyphPane(TRect bounds) : base(bounds) => options &= unchecked((ushort)~Constants.Views.ofSelectable);

    /// <param name="glyph">The glyph, or null for none.</param>
    /// <param name="baseline">Given, the native pixel grid and that baseline are drawn under the ink.</param>
    public void Show(TvfGlyph? glyph, int baseline = 0)
    {
        _glyph = glyph;
        _baseline = baseline;
        Invalidate();
    }

    protected override void DrawCells()
    {
        if (size.x <= 0) return;
        Span<TScreenChar> cells = stackalloc TScreenChar[size.x];
        var buffer = new TDrawBuffer(cells);
        buffer.moveChar(0, ' ', Palette.PaperAttr, size.x, null, Palette.Paper);
        WriteLine(0, 0, size.x, size.y, buffer);
    }

    protected override void Paint(PixelSheet sheet, int cellWidth, int cellHeight)
    {
        if (_glyph is not { } glyph) return;
        int boxWidth = size.x * cellWidth, boxHeight = size.y * cellHeight;
        (int width, int height) = PixelSheet.Fitted(glyph.Width, glyph.Height, boxWidth, boxHeight);
        int left = (boxWidth - width) / 2, top = (boxHeight - height) / 2;
        if (_baseline > 0)
        {
            for (int y = 0; y < glyph.Height; y++)
            {
                int upper = top + y * height / glyph.Height, lower = top + (y + 1) * height / glyph.Height;
                for (int x = 0; x < glyph.Width; x++)
                {
                    int from = left + x * width / glyph.Width, to = left + (x + 1) * width / glyph.Width;
                    sheet.Fill(from, upper, to - from, lower - upper, ((x + y) & 1) == 0 ? Palette.PaneCell : Palette.PaneCellAlternate);
                }
            }
        }
        sheet.Glyph(glyph, left, top, width, height, Palette.Ink);
        if (_baseline > 0) sheet.Fill(left - 4, top + _baseline * height / glyph.Height, width + 8, 1, Palette.PaneBaseline);
    }
}

/// <summary>
/// Two cells on one baseline at one scale, nothing cropped: white is ink of both, green of the source, red of the
/// target, amber ink that the target's cell has no room for.
/// </summary>
internal sealed class OverlayPane : BitmapView
{
    private TvfGlyph? _source, _target;
    private TPoint _cell, _offset;
    private int _baseline;

    public OverlayPane(TRect bounds) : base(bounds) => options &= unchecked((ushort)~Constants.Views.ofSelectable);

    public void Show(TvfFont? from, TvfGlyph? source, TvfFont? to, TvfGlyph? target)
    {
        _source = source;
        _target = target;
        _cell = default;
        if (from != null && to != null)
        {
            _cell = new TPoint(to.Width, to.Height);
            (int x, int y) = Editing.FontEdits.Placement(from.Width, from.Baseline, to.Width, to.Baseline);
            _offset = new TPoint(x, y);
            _baseline = to.Baseline;
        }
        Invalidate();
    }

    protected override void DrawCells()
    {
        if (size.x <= 0) return;
        Span<TScreenChar> cells = stackalloc TScreenChar[size.x];
        var buffer = new TDrawBuffer(cells);
        buffer.moveChar(0, ' ', Palette.PaperAttr, size.x, null, Palette.Paper);
        WriteLine(0, 0, size.x, size.y, buffer);
    }

    protected override void Paint(PixelSheet sheet, int cellWidth, int cellHeight)
    {
        if (_cell.x < 1 || (_source == null && _target == null)) return;
        int x0 = 0, y0 = 0, x1 = _cell.x, y1 = _cell.y;
        if (_source is { } moved)
        {
            x0 = Math.Min(0, _offset.x);
            y0 = Math.Min(0, _offset.y);
            x1 = Math.Max(x1, _offset.x + moved.Width);
            y1 = Math.Max(y1, _offset.y + moved.Height);
        }
        int boxWidth = size.x * cellWidth, boxHeight = size.y * cellHeight;
        (int width, int height) = PixelSheet.Fitted(x1 - x0, y1 - y0, boxWidth, boxHeight);
        int left = (boxWidth - width) / 2, top = (boxHeight - height) / 2;
        for (int y = y0; y < y1; y++)
        {
            int upper = top + (y - y0) * height / (y1 - y0), lower = top + (y - y0 + 1) * height / (y1 - y0);
            for (int x = x0; x < x1; x++)
            {
                int from = left + (x - x0) * width / (x1 - x0), to = left + (x - x0 + 1) * width / (x1 - x0);
                bool inside = (uint)x < (uint)_cell.x && (uint)y < (uint)_cell.y;
                bool source = _source?[x - _offset.x, y - _offset.y] == true, target = inside && _target?[x, y] == true;
                uint color = source && !inside ? Palette.CroppedInk
                    : source && target ? Palette.Ink
                    : source ? Palette.SourceInk
                    : target ? Palette.TargetInk
                    : !inside ? Palette.PaneOutside
                    : ((x + y) & 1) == 0 ? Palette.PaneCell : Palette.PaneCellAlternate;
                sheet.Fill(from, upper, to - from, lower - upper, color);
            }
        }
        sheet.Fill(left - 4, top + (_baseline - y0) * height / (y1 - y0), width + 8, 1, Palette.PaneBaseline);
    }
}
