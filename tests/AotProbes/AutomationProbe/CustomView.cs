using TSharpVision;
using TSharpVision.Constants;

namespace AutomationProbe;

/// <summary>A control of the application that the framework knows nothing of: a level between marks.</summary>
internal class Gauge : TView
{
    private readonly List<(string Key, int Level)> _marks = [("low", 10), ("half", 50), ("full", 100)];

    public Gauge(TRect bounds) : base(bounds) => options |= Views.ofSelectable;

    public int Level { get; private set; }
    public IReadOnlyList<(string Key, int Level)> Marks => _marks;

    public void SetLevel(int level)
    {
        Level = level;
        DrawView();
    }

    public void ReverseMarks() => _marks.Reverse();

    public override void Draw()
    {
        var line = new TDrawBuffer();
        line.moveChar(0, ' ', GetColor(1), size.x);
        line.moveStr(0, $"{Level}%", GetColor(1));
        WriteLine(0, 0, size.x, size.y, line);
    }
}

/// <summary>It has no provider of its own and gets that of its base class.</summary>
internal sealed class FineGauge(TRect bounds) : Gauge(bounds);

/// <summary>A view whose provider misbehaves on request.</summary>
internal sealed class Troublemaker(TRect bounds) : TView(bounds);

/// <summary>A list of orders; its rows are known by the number of the order.</summary>
internal sealed class OrderList(TRect bounds) : TListViewer(bounds, 1, null, null)
{
    public readonly List<Order> Orders = [new("4711", "Smith"), new("4712", "Smith"), new("4713", "Jones")];
    public Action<Order>? Open;

    public Order? Current => focused < Orders.Count ? Orders[focused] : null;

    public void Changed()
    {
        SetRange(Orders.Count);
        DrawView();
    }

    public override string GetText(int item, int maxLen) => (uint)item < (uint)Orders.Count ? Orders[item].Customer : "";

    public override void SelectItem(int item) => Open?.Invoke(Orders[item]);
}

internal sealed class Order(string id, string customer)
{
    public readonly string Id = id;
    public string Customer = customer;
}

/// <summary>A masked field whose validator quotes the text when it fails.</summary>
internal sealed class QuotingValidator : TValidator
{
    public override bool IsValidInput(string? s, bool suppressFill) =>
        s != "break" ? true : throw new FormatException("cannot check " + Field?.Data);

    public TInputLine? Field;
}

/// <summary>A history button that shows its entries in a window of the application's own make.</summary>
internal sealed class NestedHistory(TRect bounds, TInputLine line, ushort id) : THistory(bounds, line, id)
{
    public override THistoryWindow InitHistoryWindow(TRect bounds) => new NestedHistoryWindow(bounds, HistoryId);
}

/// <summary>The list lies in a group of a group of the window.</summary>
internal sealed class NestedHistoryWindow : THistoryWindow
{
    public TGroup? Outer, Inner;

    public NestedHistoryWindow(TRect bounds, ushort id) : base(bounds, id)
    {
        TRect r = GetExtent();
        r.Grow(-1, -1);
        var inside = new TRect(0, 0, r.b.x - r.a.x, r.b.y - r.a.y);
        Outer = new TGroup(r);
        Inner = new TGroup(inside);
        Outer.options |= Views.ofSelectable;
        Inner.options |= Views.ofSelectable;
        Insert(Outer);
        Outer.Insert(Inner);
        Viewer = new THistoryViewer(inside, null, null, id);
        Inner.Insert(Viewer);
    }

    // The base class asks for the list while it is constructed; this window makes its own afterwards.
    public override THistoryViewer InitViewer(TRect r, TWindow win, ushort historyId) => null!;
}
