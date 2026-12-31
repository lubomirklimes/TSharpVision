namespace TSharpVision.Drivers.SDL;

/// <summary>
/// Whether a captured pointer is outside the client area of the window, for both SDL drivers. SDL reports positions beyond the
/// window only while it has the mouse captured, which it does by itself while a button is held; otherwise it moves them to the edge.
/// </summary>
internal sealed class SdlPointerBoundary
{
    /// <summary>The window is open, and SDL reports captured positions as they are.</summary>
    internal bool Reports { get; set; }

    /// <summary>After the window has been created: SDL's video driver and hints are known.</summary>
    internal void WindowOpened() => Reports = CanReport(SDL3.SDL.GetCurrentVideoDriver(),
        SDL3.SDL.GetHintBoolean(SDL3.SDL.Hints.MouseAutoCapture, true));

    // Wayland captures a held button itself and does not look at the hint. The other video drivers of SDL cannot capture.
    internal static bool CanReport(string? videoDriver, bool autoCapture) => videoDriver switch
    {
        "windows" or "cocoa" or "x11" => autoCapture,
        "wayland" => true,
        _ => false,
    };

    /// <summary>
    /// <paramref name="x"/> and <paramref name="y"/> are SDL's window coordinates, the unit of the window size, before they are rounded
    /// to pixels and cells. <paramref name="held"/> are the buttons held before the event, so a release still counts.
    /// </summary>
    internal bool IsOutside(byte held, in SdlDisplayScale scale, float x, float y) =>
        Reports && held != 0 && scale.WindowWidth > 0 && scale.WindowHeight > 0
        && (x < 0 || y < 0 || x >= scale.WindowWidth || y >= scale.WindowHeight);
}
