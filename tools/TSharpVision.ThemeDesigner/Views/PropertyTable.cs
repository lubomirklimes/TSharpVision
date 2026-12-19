using TSharpVision.Constants;
using TSharpVision.Text;

namespace TSharpVision.ThemeDesigner.Views;

// The property table is the stock list with one string per row, so that the styled renderer still draws a list. What a
// list row cannot show, explicit background colours, are small views in front of it: one per visible colour cell.

/// <summary>Text measured and cut in cells, as the list and the static texts write it. For display only.</summary>
internal static class Cells
{
    private static bool OnePerUnit => TextLayout.DefaultProfile == TextWidthProfile.Legacy;

    private static TextLayoutOptions Options => TextLayoutOptions.Default with { ZeroWidthAsOne = true };

    public static int Width(string text) => OnePerUnit ? text.Length : TextLayout.Measure(text, Options);

    /// <summary>The text, or as much of its start as fits before an ellipsis. Never half a character.</summary>
    public static string Cut(string text, int width)
    {
        if (width <= 0) return "";
        if (Width(text) <= width) return text;
        int units = OnePerUnit ? width - 1 : TextLayout.Fit(text, width - 1, Options, out _);
        if (units > 0 && char.IsHighSurrogate(text[units - 1])) units--;
        return text[..units] + "…";
    }

    /// <summary>The text cut to a column and filled up to it.</summary>
    public static string Column(string text, int width)
    {
        string cut = Cut(text, width - 1); // the last cell is the gap to the next column
        return cut + new string(' ', Math.Max(0, width - Width(cut)));
    }
}

/// <summary>Where a column's text starts in a row, and its cells with the gap to the next column.</summary>
internal readonly record struct TableColumn(int Start, int Width);

/// <summary>
/// The columns of the Properties table. Every kind of property has the same ones. Name and Value come first: a narrow
/// table, as beside a docked preview, has no Parent column (its width is 0). The editor below shows the parent's value
/// then, and Whole value has it at every width.
/// </summary>
internal readonly record struct TableColumns(TableColumn Status, TableColumn Name, TableColumn Value, TableColumn Parent,
    TableColumn Source)
{
    public static IReadOnlyList<string> Titles { get; } = ["Status", "Name", "Value", "Parent", "Source"];

    private const int StatusWidth = 7; // the title and the gap
    private const int NameWidth = 25;  // the longest label and the gap
    private const int ParentFrom = 66; // from here Value and Parent have a HEX each and Name most labels

    /// <param name="width">The cells that a row's text has.</param>
    public static TableColumns For(int width)
    {
        int source = width >= 110 ? 22 : width >= 84 ? 16 : width >= 70 ? 13 : 10;
        bool hasParent = width >= ParentFrom;
        int least = !hasParent ? 16 : width >= 70 ? 15 : 13; // a swatch and a HEX: with alpha where Parent is not shown
        int rest = width - StatusWidth - source;
        int name = Math.Clamp(rest - (hasParent ? 2 : 1) * least, 8, NameWidth);
        int value = Math.Max(1, hasParent ? (rest - name) / 2 : rest - name);
        int parent = rest - name - value;
        int at = StatusWidth + name;
        return new TableColumns(new(0, StatusWidth), new(StatusWidth, name), new(at, value), new(at + value, parent),
            new(at + value + parent, source));
    }

    public TableColumn this[int index] => index switch
    {
        0 => Status,
        1 => Name,
        2 => Value,
        3 => Parent,
        _ => Source,
    };

    /// <summary>The cells of a swatch, between its two brackets.</summary>
    public int SwatchWidth => (HasParent ? Math.Min(Value.Width, Parent.Width) : Value.Width) >= 14 ? 3 : 2;

    /// <summary>False where the table is too narrow for the Parent column.</summary>
    public bool HasParent => Parent.Width > 0;
}

/// <summary>
/// The swatch in one colour cell of the visible rows. It is explicit RGB, which no theme or cell palette remaps. A
/// translucent colour is over the checker first and, where there is room, over the surface below it last.
/// </summary>
internal sealed class RowSwatch : TView
{
    private readonly RowList _list;
    private readonly Action<RowSwatch> _clicked;
    private string? _colour, _backdrop;

    /// <param name="list">The table, which gets the wheel.</param>
    /// <param name="line">The visible row.</param>
    /// <param name="ofParent">True in the Parent column.</param>
    /// <param name="clicked">Called on a click.</param>
    public RowSwatch(RowList list, int line, bool ofParent, Action<RowSwatch> clicked) : base(new TRect(1, 1, 2, 2))
    {
        _list = list;
        Line = line;
        OfParent = ofParent;
        _clicked = clicked;
        eventMask |= Events.evMouseWheel;
        Hide();
    }

    public int Line { get; }

    public bool OfParent { get; }

    /// <summary>The property the swatch is in.</summary>
    public string? Key { get; private set; }

    public void Set(string key, string colour, string? backdrop)
    {
        Key = key;
        if (colour == _colour && backdrop == _backdrop) return;
        (_colour, _backdrop) = (colour, backdrop);
        DrawView();
    }

    /// <summary>The colour that a column of the swatch shows.</summary>
    public TColorRGB? ColourAt(int x)
    {
        if (!Colours.TryParse(_colour, out _, out byte alpha)) return null;
        return alpha < 255 && x < 2
            ? Colours.Over(_colour, Colours.Checker(2 * x, 0))
            : Colours.Shown(_colour, _backdrop);
    }

    public override void Draw()
    {
        if (size.x <= 0) return;
        Span<TScreenChar> row = stackalloc TScreenChar[size.x];
        var buffer = new TDrawBuffer(row);
        buffer.moveChar(0, ' ', GetColor(6), size.x);
        for (int x = 0; x < size.x; x++)
            if (ColourAt(x) is { } colour) buffer.putRgbColors(x, null, colour);
        WriteLine(0, 0, size.x, 1, buffer);
    }

    public override void HandleEvent(ref TEvent @event)
    {
        base.HandleEvent(ref @event);
        if (@event.What == Events.evMouseWheel) _list.HandleEvent(ref @event);
        else if (@event.What == Events.evMouseDown)
        {
            ClearEvent(ref @event);
            _clicked(this);
        }
    }
}
