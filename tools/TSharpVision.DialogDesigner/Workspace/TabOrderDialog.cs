using TSharpVision;
using TSharpVision.Constants;

namespace TSharpVision.DialogDesigner.Workspace;

/// <summary>
/// Sets the tab order of a dialog's controls: the controls in their current order, with
/// buttons that move the highlighted control up or down. OK returns the new order.
/// </summary>
internal sealed class TabOrderDialog : TDialog
{
    private const ushort CmUp = 580, CmDown = 581;

    private readonly TListBox _list;
    private readonly List<(string Id, string Text)> _items;

    public TabOrderDialog(IEnumerable<(string Id, string Text)> controls)
        : base(new TRect(0, 0, 60, 18), "Tab Order")
    {
        options |= Views.ofCentered;
        _items = controls.ToList();
        var vsb = new TScrollBar(new TRect(41, 3, 42, 15));
        Insert(vsb);
        _list = new TListBox(new TRect(3, 3, 41, 15), 1, vsb);
        Insert(_list);
        Insert(new TLabel(new TRect(2, 2, 40, 3), "~C~ontrols in tab order", _list));
        Insert(new TButton(new TRect(44, 3, 57, 5), "Move ~u~p", CmUp, ButtonConstants.bfNormal));
        Insert(new TButton(new TRect(44, 5, 57, 7), "Move ~d~own", CmDown, ButtonConstants.bfNormal));
        Insert(new TButton(new TRect(44, 11, 57, 13), "O~K~", Views.cmOK, ButtonConstants.bfDefault));
        Insert(new TButton(new TRect(44, 13, 57, 15), "Cancel", Views.cmCancel, ButtonConstants.bfNormal));
        Insert(new TStaticText(new TRect(3, 16, 57, 17), "Alt+U / Alt+D move the highlighted control."));
        Fill(0);
        _list.Select();
    }

    /// <summary>The control ids in the order chosen.</summary>
    public IReadOnlyList<string> Order => _items.Select(i => i.Id).ToList();

    /// <summary>Moves the highlighted control by <paramref name="direction"/> places.</summary>
    public void MoveFocused(int direction)
    {
        int i = _list.focused, j = i + Math.Sign(direction);
        if (i < 0 || j < 0 || j >= _items.Count) return;
        (_items[i], _items[j]) = (_items[j], _items[i]);
        Fill(j);
    }

    public void FocusRow(int row) => _list.FocusItem(row);

    private void Fill(int focus)
    {
        var items = new TStringCollection();
        for (int i = 0; i < _items.Count; i++) items.Insert($"{i + 1,3}  {_items[i].Text}");
        _list.NewList(items);
        if (_items.Count > 0) _list.FocusItem(Math.Clamp(focus, 0, _items.Count - 1));
        _list.DrawView();
    }

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        if (ev.What == Events.evCommand && ev.message.command is CmUp or CmDown)
        {
            MoveFocused(ev.message.command == CmUp ? -1 : 1);
            ClearEvent(ref ev);
            _list.Select();
        }
    }
}
