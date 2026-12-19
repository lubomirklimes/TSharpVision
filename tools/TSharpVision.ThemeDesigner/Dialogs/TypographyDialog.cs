using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.HelpSystem;
using TSharpVision.ThemeDesigner.Views;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Dialogs;

/// <summary>
/// TV20-R2c (Preview, Ctrl+T): what the live preview renders with, as the renderer reports it: the preview's own
/// geometry and cell, the effective cell grid, the fonts and their fallbacks, and the findings only the renderer knows.
/// A list to read with the keyboard (arrows, PgUp, PgDn, Home, End); Enter, Esc or Close ends it. It changes nothing.
/// </summary>
internal sealed class TypographyDialog : CentredDialog
{
    private const int MaxWidth = 100;

    private readonly IReadOnlyList<string> _lines;

    /// <param name="desk">The desktop's size, which bounds the dialog's.</param>
    /// <param name="diagnostics">The preview's report.</param>
    /// <param name="state">The live preview's state line (as saved, unsaved, stale ...).</param>
    public TypographyDialog(TPoint desk, StyledThemePreviewDiagnostics diagnostics, string state)
        : base(Bounds(desk, Lines(diagnostics, state).Count), "Typography details")
    {
        helpCtx = HelpTopics.LivePreview;
        int width = size.x, height = size.y;
        _lines = Wrap(Lines(diagnostics, state), width - 6);
        var bar = new TScrollBar(new TRect(width - 3, 2, width - 2, height - 4));
        Insert(bar);
        List = new RowList(new TRect(2, 2, width - 3, height - 4), bar, i => _lines[i], _ => { },
            _ => PutEvent(Constants.Events.evCommand, Tv.cmOK, null));
        Insert(List);
        Insert(new TButton(new TRect(width - 16, height - 3, width - 2, height - 1), "~C~lose", Tv.cmOK, ButtonConstants.bfDefault));
        List.Show(_lines.Count, 0);
        List.Select();
    }

    public RowList List { get; }

    /// <summary>The rows of the report, header first. Tests.</summary>
    public IReadOnlyList<string> Rows => _lines;

    /// <summary>The report as rows: whether it is current, then the renderer's details.</summary>
    public static IReadOnlyList<string> Lines(StyledThemePreviewDiagnostics diagnostics, string state)
    {
        var lines = new List<string>
        {
            $"Live preview: {(state.Length == 0 ? "-" : state)}",
            diagnostics.IsCurrent ? "Renderer report: current."
                : diagnostics.Rendered ? "Renderer report: the newest edit is not drawn yet; these are the fonts it was last drawn with."
                : "Renderer report: not drawn yet; only the geometry is known.",
            "",
        };
        lines.AddRange(diagnostics.Details);
        if (diagnostics.Findings.Count == 0)
        {
            lines.Add("");
            lines.Add("No renderer findings. The Validation list has the theme's own warnings and notes.");
        }
        return lines;
    }

    // Long renderer lines continue indented under their start, broken at blanks where there are any.
    internal static IReadOnlyList<string> Wrap(IReadOnlyList<string> lines, int width)
    {
        width = Math.Max(20, width);
        var rows = new List<string>();
        foreach (string line in lines)
        {
            string rest = line;
            string indent = new(' ', Math.Min(8, line.Length - line.TrimStart().Length) + 2);
            bool first = true;
            while (Cells.Width(rest) > width)
            {
                int fits = Fitting(rest, width);
                int cut = rest.LastIndexOf(' ', Math.Min(fits, rest.Length - 1));
                if (cut <= indent.Length) cut = fits;
                rows.Add(rest[..cut].TrimEnd());
                rest = indent + rest[cut..].TrimStart();
                first = false;
            }
            if (rest.Trim().Length > 0 || first) rows.Add(rest);
        }
        return rows;
    }

    // How many characters fit in the cells, no pair of surrogates apart; a wide character takes two.
    private static int Fitting(string text, int width)
    {
        int length = Math.Min(text.Length, width);
        while (length > 1 && (Cells.Width(text[..length]) > width || char.IsHighSurrogate(text[length - 1]))) length--;
        return length;
    }

    private static TRect Bounds(TPoint desk, int lines)
    {
        // Never larger than the desk, however small it is.
        int width = Math.Min(Math.Max(1, desk.x), Math.Max(40, Math.Min(MaxWidth, desk.x - 2)));
        int height = Math.Min(Math.Max(1, desk.y), Math.Max(10, Math.Min(desk.y - 2, lines + 7)));
        return new TRect(0, 0, width, height);
    }
}
