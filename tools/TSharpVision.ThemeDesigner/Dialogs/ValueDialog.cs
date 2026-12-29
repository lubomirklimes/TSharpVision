using TSharpVision.Constants;
using TSharpVision.ThemeDesigner.Views;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Dialogs;

/// <summary>
/// A value with nothing cut off: in a field and wrapped below it. It either edits a text, which only OK sets and only
/// when it is valid, or shows a value and its parent's to read and copy.
/// </summary>
internal sealed class ValueDialog : CentredDialog
{
    private const int MaxWidth = 96;
    private const int MinWidth = 64;
    private const int Capacity = 4096; // eight font references of 256
    private const int LongTextRows = 7; // of a 512 character description
    private const int ShortTextRows = 2; // of an id or a name

    private readonly Func<string, string?>? _apply;

    private ValueDialog(string title, string value, string? parent, Func<string, string?>? apply, TPoint room, int? editRows)
        : base(BoundsFor(value, parent, editRows, room, out int valueRows, out int parentRows), title)
    {
        _apply = apply;
        int right = size.x - 3, y = 1;

        TParamText? whole = null;
        Input = apply != null
            ? new ReportingInput(new TRect(2, y + 1, right, y + 2), Capacity, text => whole?.SetText(text))
            : new CopyField(new TRect(2, y + 1, right, y + 2), Capacity);
        Input.SetData(value);
        Insert(new TLabel(new TRect(1, y, right, y + 1), "~V~alue", Input));
        Insert(Input);
        whole = new TParamText(new TRect(3, y + 2, right, y + 2 + valueRows), value, 0);
        Insert(whole);
        y += 2 + valueRows;

        if (parent != null)
        {
            ParentInput = new CopyField(new TRect(2, y + 1, right, y + 2), Capacity);
            ParentInput.SetData(parent);
            Insert(new TLabel(new TRect(1, y, right, y + 1), "Pa~r~ent", ParentInput));
            Insert(ParentInput);
            Insert(new TParamText(new TRect(3, y + 2, right, y + 2 + parentRows), parent, 0));
        }

        int buttons = size.y - 3;
        if (apply != null)
        {
            Insert(new TButton(new TRect(right - 29, buttons, right - 15, buttons + 2), "~O~K", Tv.cmOK, ButtonConstants.bfDefault));
            Insert(new TButton(new TRect(right - 14, buttons, right, buttons + 2), "~C~ancel", Tv.cmCancel, ButtonConstants.bfNormal));
        }
        else
        {
            Insert(new TButton(new TRect(2, buttons, 18, buttons + 2), "~C~opy value", Cmd.CopyValue, ButtonConstants.bfNormal));
            if (parent != null)
                Insert(new TButton(new TRect(19, buttons, 36, buttons + 2), "Copy ~p~arent", Cmd.CopyParent, ButtonConstants.bfNormal));
            Insert(new TButton(new TRect(right - 13, buttons, right, buttons + 2), "Close", Tv.cmCancel, ButtonConstants.bfDefault));
        }
        Input.Select();
    }

    public TInputLine Input { get; }

    public TInputLine? ParentInput { get; }

    /// <summary>A text to edit.</summary>
    /// <param name="title">The dialog's title.</param>
    /// <param name="value">The text as it is.</param>
    /// <param name="apply">Sets it as one step; returns why not, or null.</param>
    /// <param name="room">The cells there are.</param>
    /// <param name="isLong">True for a description.</param>
    public static ValueDialog Edit(string title, string value, Func<string, string?> apply, TPoint room, bool isLong) =>
        new(title, value, null, apply, room, isLong ? LongTextRows : ShortTextRows);

    /// <summary>A value to read and copy, with the parent's where there is one.</summary>
    public static ValueDialog Show(string title, string value, string? parent, TPoint room) =>
        new(title, value, parent, null, room, null);

    public override void HandleEvent(ref TEvent @event)
    {
        if (@event.What == Events.evCommand && @event.message.command is Cmd.CopyValue or Cmd.CopyParent)
        {
            TInputLine? from = @event.message.command == Cmd.CopyValue ? Input : ParentInput;
            if (from != null) ClipboardService.Current.SetText(from.Data);
            ClearEvent(ref @event);
            return;
        }
        base.HandleEvent(ref @event);
    }

    public override bool Valid(ushort command)
    {
        if (command != Tv.cmOK || _apply is not { } apply) return base.Valid(command);
        if (apply(Input.Data) is not { } error) return true;
        if (owner != null) MsgBox.MessageBox(owner, error, (ushort)(MsgBox.mfError | MsgBox.mfOKButton));
        return false;
    }

    private static TRect BoundsFor(string value, string? parent, int? editRows, TPoint room, out int valueRows, out int parentRows)
    {
        int width = Math.Clamp(room.x - 4, MinWidth, MaxWidth), inner = width - 6;
        valueRows = editRows ?? Wrapped(value, inner);
        parentRows = parent == null ? 0 : Wrapped(parent, inner);
        // Two borders, label and field for each, a blank row and the buttons.
        int others = parent == null ? 7 : 9, free = Math.Max(2, room.y - others);
        while (valueRows + parentRows > free)
        {
            if (valueRows >= parentRows) valueRows--;
            else parentRows--;
        }
        return new TRect(0, 0, width, others + valueRows + parentRows);
    }

    // Word wrapping can waste a part of every row.
    private static int Wrapped(string text, int width) => Math.Min(12, 1 + Cells.Width(text) / Math.Max(1, width * 3 / 4));

    /// <summary>A field to select and copy in. Whatever would change its text is taken back.</summary>
    private sealed class CopyField(TRect bounds, int capacity) : TInputLine(bounds, capacity)
    {
        public override void HandleEvent(ref TEvent @event)
        {
            (string text, int cursor, int first, int start, int end) = (Data, CurPos, FirstPos, SelStart, SelEnd);
            base.HandleEvent(ref @event);
            if (Data == text) return;
            (Data, CurPos, FirstPos, SelStart, SelEnd) = (text, cursor, first, start, end);
            DrawView();
        }
    }
}
