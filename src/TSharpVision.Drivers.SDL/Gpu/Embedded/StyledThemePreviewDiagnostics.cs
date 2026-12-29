using System.Diagnostics.CodeAnalysis;
using TSharpVision.Drivers.SDL.Gpu;

namespace TSharpVision.Drivers.SDL.Themes;

/// <summary>
/// What an embedded preview actually rendered with: its geometry, the effective cell grid, the fonts and the
/// warnings only the renderer can know. Immutable; a new instance whenever any of it changes.
/// </summary>
/// <remarks>
/// <para>Experimental, like <see cref="StyledThemePreviewView"/>: this is a diagnostics view for tools, not a stable
/// model. The texts are for people; their wording may change.</para>
/// <para>The geometry is the preview's own: the view keeps its rectangle of host cells, and the theme's cells (its
/// font-owned grid included) are laid out in that rectangle in whole cells, anchored top-left, with any remainder left
/// as a margin.</para>
/// </remarks>
[Experimental(StyledThemeDocument.DiagnosticId)]
public sealed class StyledThemePreviewDiagnostics
{
    internal StyledThemePreviewDiagnostics(PreviewGeometry geometry, PreviewGridDecision decision,
        TSharpVision.Drivers.SDL.Gpu.Styled.StyledTheme theme, PreviewTypographyReport? report, bool current)
    {
        IsCurrent = current;
        Columns = geometry.Columns;
        Rows = geometry.Rows;
        CellWidth = geometry.CellWidth;
        CellHeight = geometry.CellHeight;
        HostCellWidth = geometry.HostCellWidth;
        HostCellHeight = geometry.HostCellHeight;
        PixelWidth = geometry.Width;
        PixelHeight = geometry.Height;
        GridState = decision.State switch
        {
            PreviewGridState.Applied => "applied",
            PreviewGridState.Pending => "pending",
            PreviewGridState.Refused => "refused",
            PreviewGridState.Unavailable => "unavailable",
            _ => "not requested",
        };
        GridReason = decision.Reason;
        Rendered = report != null;
        // A copy: callers never reach the renderer's report.
        Details = Array.AsReadOnly((report?.Lines ?? PreviewTypographyReport.GeometryLines(geometry, decision)).ToArray());
        Findings = (report?.Findings ?? PreviewTypographyReport.DecisionFindings(decision, theme))
            .Select(f => new StyledThemePreviewFinding(f.Rule, f.Property, f.IsNote, f.Text)).ToArray();
    }

    /// <summary>
    /// True when this describes the content the view shows now. False while the renderer has not drawn the newest
    /// edit yet: the geometry is already the new one, the fonts may still be the previous theme's.
    /// </summary>
    public bool IsCurrent { get; }

    /// <summary>True when the renderer has drawn the preview at least once with these fonts (else only the geometry is known).</summary>
    public bool Rendered { get; }

    /// <summary>Whole preview cells across.</summary>
    public int Columns { get; }

    /// <summary>Whole preview cells down.</summary>
    public int Rows { get; }

    /// <summary>The preview's cell in device pixels.</summary>
    public int CellWidth { get; }

    /// <summary>The preview's cell height in device pixels.</summary>
    public int CellHeight { get; }

    /// <summary>The host screen's cell in device pixels, which places the view.</summary>
    public int HostCellWidth { get; }

    /// <summary>The host screen's cell height in device pixels.</summary>
    public int HostCellHeight { get; }

    /// <summary>The view's width in device pixels.</summary>
    public int PixelWidth { get; }

    /// <summary>The view's height in device pixels.</summary>
    public int PixelHeight { get; }

    /// <summary>
    /// What became of the theme's <c>cellGrid</c>: <c>not requested</c> (base), <c>applied</c>, <c>pending</c> (a
    /// TrueType pixel-face check has not answered), <c>refused</c> or <c>unavailable</c>.
    /// </summary>
    public string GridState { get; }

    /// <summary>Why the base cell is kept although the theme asked for its font's, or null.</summary>
    public string? GridReason { get; }

    /// <summary>The effective typography in lines for people: geometry, grid, cell font, UI fonts, fallbacks.</summary>
    public IReadOnlyList<string> Details { get; }

    /// <summary>Warnings and notes only the renderer can know, each linked to a property.</summary>
    public IReadOnlyList<StyledThemePreviewFinding> Findings { get; }
}

/// <summary>One renderer-backed finding of a preview.</summary>
[Experimental(StyledThemeDocument.DiagnosticId)]
public sealed class StyledThemePreviewFinding
{
    internal StyledThemePreviewFinding(string rule, string property, bool isNote, string text) =>
        (Rule, Property, IsNote, Text) = (rule, property, isNote, text);

    /// <summary>A stable short id (RW01 ...).</summary>
    public string Rule { get; }

    /// <summary>The property key it is about, such as <c>typography.cellGrid</c>.</summary>
    public string Property { get; }

    /// <summary>True for a note (expected behaviour worth knowing), false for a warning.</summary>
    public bool IsNote { get; }

    /// <summary>One line for people that starts with the property key.</summary>
    public string Text { get; }
}
