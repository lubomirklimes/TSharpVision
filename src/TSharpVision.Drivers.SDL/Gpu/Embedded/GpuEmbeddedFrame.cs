using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Gpu;

/// <summary>
/// What one embedded surface shows, immutable. A new instance means new pixels; the same instance is never
/// rendered twice.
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
    int HoverX,
    int HoverY);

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
/// The identity of one embedded surface and what travels back from it: the pointer, set by the driver on the
/// UI thread, and what went wrong, set by the render thread.
/// </summary>
internal sealed class GpuEmbeddedLink(Action problemChanged)
{
    private volatile string? _failure;
    private volatile string? _fontProblem;

    /// <summary>The hovered cell in surface cells, or -1. UI thread.</summary>
    public int HoverX { get; private set; } = -1;

    public int HoverY { get; private set; } = -1;

    private SDLGpuDriver.StyledHoverTarget _hover;

    /// <summary>Why the surface shows nothing, or null.</summary>
    public string? Failure => _failure;

    /// <summary>Why a font of the theme is not what is shown, or null.</summary>
    public string? FontProblem => _fontProblem;

    /// <summary>UI thread: the pointer's cell. True when what is hovered changed.</summary>
    public bool SetPointer(SemanticSnapshot scene, int x, int y)
    {
        SDLGpuDriver.StyledHoverTarget target = x < 0 || y < 0 ? default : SDLGpuDriver.FindStyledHoverTarget(scene, x, y);
        if (target == _hover) return false;
        _hover = target;
        (HoverX, HoverY) = target.IsNone ? (-1, -1) : (x, y);
        return true;
    }

    /// <summary>Render thread. The callback must be safe to call from there.</summary>
    public void Report(string? failure, string? fontProblem)
    {
        if (failure == _failure && fontProblem == _fontProblem) return;
        _failure = failure;
        _fontProblem = fontProblem;
        problemChanged();
    }
}
