using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;

namespace TSharpVision.Drivers.SDL.Gpu;

// The embedded surfaces of this driver (a scene with a theme of its own inside a rectangle of the screen).
// The driver only hands immutable frames to the renderer. It never applies their theme and routes no input into them:
// a surface is a picture (TV20-R3a.0).
// TV20-R2c: it also decides a surface theme's grid with the screen's own resolver and gives the cell metrics of that grid.
public partial class SDLGpuDriver
{
    private GpuEmbeddedFrame[] _embedded = [];

    /// <summary>The surfaces of the next submitted frame. UI thread.</summary>
    internal IReadOnlyList<GpuEmbeddedFrame> EmbeddedFrames => _embedded;

    /// <summary>The frame of a surface, or null.</summary>
    internal GpuEmbeddedFrame? EmbeddedFrameOf(GpuEmbeddedLink link)
    {
        foreach (GpuEmbeddedFrame frame in _embedded)
            if (ReferenceEquals(frame.Link, link)) return frame;
        return null;
    }

    /// <summary>Adds, replaces or (null) removes a surface and presents. UI thread; copy on write.</summary>
    internal void SetEmbeddedFrame(GpuEmbeddedLink link, GpuEmbeddedFrame? frame)
    {
        GpuEmbeddedFrame? current = EmbeddedFrameOf(link);
        if (ReferenceEquals(current, frame)) return;
        var next = new List<GpuEmbeddedFrame>(_embedded);
        if (current != null) next.Remove(current);
        if (frame != null) next.Add(frame);
        _embedded = [.. next];
        if (_gpuRenderer != null) _gpuRenderer.EmbeddedFrames = _embedded;
        RequestFullRepaint();
    }

    private void ClearEmbedded()
    {
        _embedded = [];
        if (_gpuRenderer != null) _gpuRenderer.EmbeddedFrames = _embedded;
    }

    // ── TV20-R2c: the grid of a surface's theme ─────────────────────────────────────────────────────────────────

    /// <summary>Late pixel-face answers collected so far (<see cref="ServiceGridState"/>). A surface re-decides when it changes.</summary>
    internal int GridAnswers { get; private set; }

    /// <summary>
    /// The grid an embedded surface showing <paramref name="theme"/> gets: the screen's own resolver and rules
    /// (<c>cellGrid</c>, the cell font, the TrueType pixel-face check and its pending state, the factors nearest to the
    /// base logical cell), with fonts held in memory by a designer snapshot. UI thread. Never applies anything.
    /// </summary>
    internal PreviewGridDecision ResolvePreviewGrid(StyledTheme theme, IReadOnlyDictionary<string, byte[]>? fonts)
    {
        if (PreviewGridForTesting is { } decide) return decide(theme);
        if (theme.Typography.CellGrid != StyledCellGrid.Font) return PreviewGridDecision.Base;
        if (_gpuRenderer is not { } renderer || !renderer.StyledAvailable)
        {
            string why = _gpuRenderer?.StyledUnavailableReason is { } reason
                ? $"the styled presentation is unavailable ({reason}); the base cell is kept"
                : "the styled presentation is unavailable; the base cell is kept";
            return new PreviewGridDecision(null, PreviewGridState.Unavailable, why, "base");
        }
        (int w, int h) = renderer.BaseLogicalCell;
        SdlThemeGridChoice choice = _gridResolver.Resolve(theme, w, h, StartPixelFaceCheck, PixelFaceFirstWait, fonts);
        if (choice.Grid != null) return new PreviewGridDecision(choice.Grid, PreviewGridState.Applied, null, choice.Source);
        bool pending = choice.Reason?.Contains(SdlThemeGridResolver.PendingProblem, StringComparison.Ordinal) == true;
        return new PreviewGridDecision(null, pending ? PreviewGridState.Pending : PreviewGridState.Refused, choice.Reason, choice.Source);
    }

    /// <summary>
    /// The geometry of a surface of <paramref name="columns"/> x <paramref name="rows"/> host cells with
    /// <paramref name="decision"/>'s cell at the screen's current density: the grid's cell, else the base font's cell
    /// (not the screen's, which may be a theme's own). Without a renderer (headless tests) the host's own cell.
    /// </summary>
    internal PreviewGeometry PreviewGeometryFor(int columns, int rows, PreviewGridDecision decision)
    {
        if (_gpuRenderer is not { } renderer)
        {
            SdlCellMetrics own = PreviewCellForTesting?.Invoke(decision) ?? _metrics;
            return PreviewGeometry.Compute(columns, rows, _metrics, own, decision.Grid, null);
        }
        // The host cell the screen's pipeline is drawn with: the same as _metrics, except while a density or grid
        // request the driver has not seen is pending (a layer of another host cell is not composed).
        SdlCellMetrics host = renderer.RequestedMetrics;
        SdlCellMetrics cell = renderer.MetricsFor(host.Density, decision.Grid);
        int? baseline = (decision.Grid ?? renderer.BaseFont.Grid)?.PixelBaseline(cell.Density);
        return PreviewGeometry.Compute(columns, rows, host, cell, decision.Grid, baseline);
    }

    /// <summary>Tests without a renderer: the grid decision of a preview theme instead of the resolver's.</summary>
    internal Func<StyledTheme, PreviewGridDecision>? PreviewGridForTesting { get; set; }

    /// <summary>Tests without a renderer: a preview's cell for a decision (null: the host's).</summary>
    internal Func<PreviewGridDecision, SdlCellMetrics?>? PreviewCellForTesting { get; set; }

    /// <summary>Tests: as after a late pixel-face answer (<see cref="ServiceGridState"/>).</summary>
    internal void GridAnsweredForTesting() => GridAnswers++;

    /// <summary>
    /// What a preview's grid decision depends on besides its theme: whether the styled presentation is available and
    /// the base logical cell the grid factors are nearest to. Part of the preview's layout key. UI thread.
    /// </summary>
    internal (bool Styled, int Width, int Height) PreviewGridInputs => _gpuRenderer is { } r
        ? (r.StyledAvailable, r.BaseLogicalCell.Width, r.BaseLogicalCell.Height)
        : (false, 0, 0);

    /// <summary>The host's drawable cell and density, which a preview's geometry depends on. UI thread.</summary>
    internal (int Width, int Height, float Density) HostCell => _gpuRenderer?.RequestedMetrics is { } host
        ? (host.PixelWidth, host.PixelHeight, host.Density)
        : (_metrics.PixelWidth, _metrics.PixelHeight, _metrics.Density);
}
