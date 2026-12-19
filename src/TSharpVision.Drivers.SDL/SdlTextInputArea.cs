namespace TSharpVision.Drivers.SDL;

/// <summary>
/// Tells SDL where the caret cell is, so that the system shows the composition and the candidate window of an input
/// method there and not in the corner of the window. Without a visible caret the last place stays.
/// </summary>
internal sealed class SdlTextInputArea
{
    private (int X, int Y, int W, int H)? _reported;

    /// <summary>The caret cell in window coordinates, which is what SDL_SetTextInputArea takes.</summary>
    internal static (int X, int Y, int W, int H) OfCaret(
        int column, int row, int cellWidth, int cellHeight, float pixelsPerUnitX, float pixelsPerUnitY)
    {
        int x = (int)MathF.Floor(column * cellWidth / pixelsPerUnitX), y = (int)MathF.Floor(row * cellHeight / pixelsPerUnitY);
        int right = (int)MathF.Ceiling((column + 1) * cellWidth / pixelsPerUnitX);
        int bottom = (int)MathF.Ceiling((row + 1) * cellHeight / pixelsPerUnitY);
        return (x, y, Math.Max(1, right - x), Math.Max(1, bottom - y));
    }

    public void Report(IntPtr window, (int X, int Y, int W, int H) area)
    {
        if (window == IntPtr.Zero || _reported == area) return;
        _reported = area;
        var rect = new SDL3.SDL.Rect { X = area.X, Y = area.Y, W = area.W, H = area.H };
        SDL3.SDL.SetTextInputArea(window, in rect, 0);
    }

    /// <summary>Another window, or one somebody else used meanwhile: the next report is sent.</summary>
    public void Forget() => _reported = null;
}
