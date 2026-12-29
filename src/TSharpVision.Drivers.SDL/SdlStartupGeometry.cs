namespace TSharpVision.Drivers.SDL;

/// <summary>
/// The startup window of a bitmap (.tvf) base font. Its cell is the font's native box times whole factors, so
/// the configured columns and rows can need a window larger than the display. Such a grid is reduced to what the
/// display's usable area holds (the window is then created no larger than that) and the reduction is reported once.
/// A TrueType base keeps the earlier behaviour: its window is sized for the configured grid whatever the display.
/// </summary>
internal static class SdlStartupGeometry
{
    /// <summary>Room for the window frame and title bar, which the usable bounds include and the client size does not.</summary>
    internal const int FrameAllowance = 48;

    /// <summary>Room for the left and right window borders, which the usable bounds do not exclude either.</summary>
    internal const int SideAllowance = 16;

    /// <summary>The usable area of the window's display in window coordinates, less the frame; null when SDL cannot say.</summary>
    internal static (int Width, int Height)? UsableWindowArea(IntPtr window)
    {
        uint display = SDL3.SDL.GetDisplayForWindow(window);
        if (display == 0 || !SDL3.SDL.GetDisplayUsableBounds(display, out SDL3.SDL.Rect usable)) return null;
        return (Math.Max(1, usable.W - SideAllowance), Math.Max(1, usable.H - FrameAllowance));
    }

    /// <summary>
    /// Gives the new window the size of its grid, which is known only when the font is loaded. macOS has centred the window
    /// at its provisional size, and it grows to the right and downwards, out of a laptop's display: centred again there.
    /// </summary>
    internal static void ResizeWindow(IntPtr window, int width, int height)
    {
        SDL3.SDL.SetWindowSize(window, width, height);
        if (!OperatingSystem.IsMacOS()) return;
        int centred = (int)SDL3.SDL.WindowPosCenteredDisplay((int)SDL3.SDL.GetDisplayForWindow(window));
        SDL3.SDL.SetWindowPosition(window, centred, centred);
    }

    /// <summary>
    /// The grid to start with: <paramref name="cols"/> x <paramref name="rows"/>, or for a bitmap base font the largest
    /// part of it whose window fits <paramref name="usable"/>. Writes one line to standard error when it reduces.
    /// </summary>
    internal static (ushort Cols, ushort Rows) StartupGrid(bool bitmapBase, ushort cols, ushort rows, SdlCellMetrics metrics,
        in SdlDisplayScale scale, (int Width, int Height)? usable, string source)
    {
        if (!bitmapBase || usable is not { } area) return (cols, rows);
        (int w, int h) = metrics.WindowSizeForGrid(cols, rows, scale);
        if (w <= area.Width && h <= area.Height) return (cols, rows);
        (ushort c, ushort r) = metrics.GridFittingWindow(cols, rows, area.Width, area.Height, scale);
        Console.Error.WriteLine(
            $"[{source}] grid: {cols}x{rows} cells of the bitmap base font need a {w}x{h} window, larger than the display's " +
            $"usable {area.Width}x{area.Height}; starting with {c}x{r}.");
        return (c, r);
    }
}
