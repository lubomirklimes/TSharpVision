using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.HelpSystem;
using TSharpVision.ThemeDesigner.Views;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Dialogs;

/// <summary>
/// TV20-R2d-B (Edit, Ctrl+L): one finding of the Validation list, wrapped, however long it is. Rows to read with the
/// arrow and page keys or the wheel; Enter, Esc or Close ends it. It changes nothing.
/// </summary>
internal sealed class MessageDialog : CentredDialog
{
    private const int MaxWidth = 76;

    /// <param name="room">The cells there are.</param>
    /// <param name="problem">The finding.</param>
    public MessageDialog(TPoint room, Problem problem)
        : base(Bounds(room, problem), problem.IsError ? "Validation error" : problem.IsNote ? "Validation note" : "Validation warning")
    {
        helpCtx = HelpTopics.Validation;
        int width = size.x, height = size.y;
        Rows = Wrapped(problem, width);
        var bar = new TScrollBar(new TRect(width - 3, 2, width - 2, height - 4));
        Insert(bar);
        List = new RowList(new TRect(2, 2, width - 3, height - 4), bar, i => Rows[i], _ => { },
            _ => PutEvent(Constants.Events.evCommand, Tv.cmOK, null));
        Insert(List);
        Insert(new TButton(new TRect(width - 16, height - 3, width - 2, height - 1), "~C~lose", Tv.cmOK, ButtonConstants.bfDefault));
        List.Show(Rows.Count, 0);
        List.Select();
    }

    public RowList List { get; }

    /// <summary>The whole message in rows. Tests.</summary>
    public IReadOnlyList<string> Rows { get; }

    // One blank and the frame at each side, the scroll bar, and the blank a list row starts with.
    private static IReadOnlyList<string> Wrapped(Problem problem, int width) =>
        TypographyDialog.Wrap(problem.Text.ReplaceLineEndings("\n").Split('\n'), width - 6);

    private static TRect Bounds(TPoint room, Problem problem)
    {
        int width = Math.Max(1, Math.Min(MaxWidth, room.x - 2));
        int height = Math.Max(1, Math.Min(room.y, Math.Max(10, Wrapped(problem, width).Count + 6)));
        return new TRect(0, 0, width, height);
    }
}
