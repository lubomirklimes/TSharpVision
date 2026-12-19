using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Gpu;

/// <summary>
/// What one embedded surface shows, immutable. A new instance means new pixels; the same instance is never
/// rendered twice. It carries the geometry it was laid out for (<see cref="Columns"/> x <see cref="Rows"/> are
/// <see cref="PreviewGeometry.Columns"/> x <see cref="PreviewGeometry.Rows"/>), so a scene is never rendered with other
/// metrics than its own, and the grid decision that geometry follows.
/// </summary>
internal sealed record GpuEmbeddedContent(
    ScreenBuffer Cells,
    int Columns,
    int Rows,
    SemanticSnapshot Scene,
    StyledTheme Theme,
    IReadOnlyDictionary<string, byte[]> Fonts,
    int CaretX,
    int CaretY,
    ushort CaretType,
    PreviewGeometry Geometry,
    PreviewGridDecision Grid,
    long Generation);

/// <summary>
/// One embedded surface in one frame of the screen: its content and the screen cells where it is visible.
/// Immutable, and pinned with the cells of that frame.
/// </summary>
/// <param name="Link">Identifies the surface for its lifetime.</param>
/// <param name="Content">What it shows.</param>
/// <param name="X">The screen column of its first column, which may be off screen.</param>
/// <param name="Y">The screen row of its first row.</param>
/// <param name="Visible">The screen cells that show it, not overlapping.</param>
internal sealed record GpuEmbeddedFrame(GpuEmbeddedLink Link, GpuEmbeddedContent Content, int X, int Y, CellRect[] Visible);

/// <summary>
/// The identity of one embedded surface and what travels back from it, set by the renderer: what it was drawn
/// with and what went wrong. No input goes through it.
/// </summary>
internal sealed class GpuEmbeddedLink(Action problemChanged)
{
    private string? _failure;
    private string? _fontProblem;

    /// <summary>Why the surface shows nothing, or null.</summary>
    public string? Failure => _failure;

    /// <summary>Why a font of the theme is not what is shown, or null.</summary>
    public string? FontProblem => _fontProblem;

    /// <summary>Called while a frame is drawn: the callback may post, but not draw or pump.</summary>
    public void Report(string? failure, string? fontProblem)
    {
        if (failure == _failure && fontProblem == _fontProblem) return;
        _failure = failure;
        _fontProblem = fontProblem;
        problemChanged();
    }

    private PreviewTypographyReport? _typography;
    private long _drawnGeneration = -1;

    /// <summary>What the surface was last drawn with, or null before its first picture.</summary>
    public PreviewTypographyReport? Typography => _typography;

    /// <summary>The generation of the content the surface shows now (-1: none).</summary>
    public long DrawnGeneration => _drawnGeneration;

    /// <summary>
    /// After a content was drawn: its generation, and the report when it changed (the callback runs
    /// then, so the view and its tools look again; a colour edit changes only the generation).
    /// </summary>
    public void Drawn(long generation, PreviewTypographyReport report)
    {
        bool changed = !ReferenceEquals(report, _typography);
        _typography = report;
        _drawnGeneration = generation;
        if (changed) problemChanged();
    }
}
