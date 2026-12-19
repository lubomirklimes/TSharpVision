namespace TSharpVision.Drivers.SDL.Gpu;

// The embedded surfaces of this driver (a scene with a theme of its own inside a rectangle of the screen).
// The driver only hands immutable frames to the renderer and routes the pointer's hover. It never applies their theme.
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

    /// <summary>The hover inside the surfaces, for the screen cell under the pointer (-1: it left).</summary>
    internal void UpdateEmbeddedPointer(int x, int y)
    {
        bool changed = false;
        foreach (GpuEmbeddedFrame frame in _embedded)
        {
            int localX = -1, localY = -1;
            foreach (Semantics.CellRect visible in frame.Visible)
            {
                if (!visible.Contains(x, y)) continue;
                (localX, localY) = (x - frame.X, y - frame.Y);
                break;
            }
            changed |= frame.Link.SetPointer(frame.Content.Scene, localX, localY);
        }
        if (!changed) return;
        RequestFullRepaint();
        TEventQueue.Wake(); // the view publishes at the next pre-present pass
    }

    // Where the pointer is, in cells, also in the classic look (which has no styled hover of its own).
    private void UpdateEmbeddedPointerAt(int pixelX, int pixelY)
    {
        if (_embedded.Length == 0) return;
        int x = pixelX, y = pixelY;
        DrawablePixelToSource(ref x, ref y);
        TPoint cell = SdlMouseTranslator.PixelToCell(x, y, _metrics.PixelWidth, _metrics.PixelHeight);
        UpdateEmbeddedPointer(cell.x, cell.y);
    }

    private void ClearEmbedded()
    {
        _embedded = [];
        if (_gpuRenderer != null) _gpuRenderer.EmbeddedFrames = _embedded;
    }
}
