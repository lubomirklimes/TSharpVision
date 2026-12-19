using TSharpVision.FontDesigner.Views;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.FontDesigner.Dialogs;

/// <summary>A list to choose from, with what the focused entry means. Nothing is chosen by moving the highlight.</summary>
internal sealed class PickDialog : TDialog
{
    private const int DialogWidth = 72;

    private readonly TParamText? _note;

    private PickDialog(string title, ushort help, IReadOnlyList<string> entries, int initial, string heading,
        Func<int, string>? note)
        : base(new TRect(0, 0, DialogWidth, RowsOf(entries.Count) + (note != null ? 14 : 8)), title)
    {
        options |= Tv.ofCentered;
        helpCtx = help;
        int rows = RowsOf(entries.Count), right = DialogWidth - 3;
        Insert(new TStaticText(new TRect(3, 2, right, 3), heading));
        var bar = new TScrollBar(new TRect(right - 1, 3, right, 3 + rows));
        Insert(bar);
        List = new RowList(new TRect(3, 3, right - 1, 3 + rows), bar, i => entries[i])
        {
            Chosen = _ => PutEvent(Constants.Events.evCommand, Tv.cmOK, null),
        };
        if (note != null)
        {
            _note = new TParamText(new TRect(3, 4 + rows, right, 9 + rows), "", 0);
            Insert(_note);
            List.Focused = item => _note.SetText(note(item));
        }
        Insert(List);
        int buttons = size.y - 3;
        Insert(new TButton(new TRect(right - 29, buttons, right - 15, buttons + 2), "~O~K", Tv.cmOK, ButtonConstants.bfDefault));
        Insert(new TButton(new TRect(right - 14, buttons, right, buttons + 2), "~C~ancel", Tv.cmCancel, ButtonConstants.bfNormal));
        List.Show(entries.Count, initial);
        List.Select();
    }

    public RowList List { get; }

    /// <returns>The chosen index, or null.</returns>
    public static int? Ask(TGroup host, string title, ushort help, IReadOnlyList<string> entries, int initial, string heading,
        Func<int, string>? note = null)
    {
        if (entries.Count == 0) return null;
        var dialog = new PickDialog(title, help, entries, initial, heading, note);
        try { return host.ExecView(dialog) == Tv.cmOK ? dialog.List.focused : null; }
        finally { dialog.ShutDown(); }
    }

    private static int RowsOf(int count) => Math.Clamp(count + 1, 3, 12);
}
