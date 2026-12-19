namespace TSharpVision.Drivers;

/// <summary>
/// A process-wide count of the changes core sends to the display driver, so an opted-in consumer can tell
/// whether the frame a driver is about to present differs from the one it last described.
/// </summary>
/// <remarks>
/// <para>It advances on every path through which core changes what a driver presents: cells written to the screen
/// (<see cref="TScreen.ScreenWrite"/>, the only path <c>TVWrite</c> uses), a screen clear
/// (<see cref="TDisplay.ClearScreen"/>), and a caret move or caret-shape change that differs from the last one core
/// sent (<see cref="TDisplay.SetCursorType"/> and <see cref="TView.ResetCursor"/>). Identical caret requests, which
/// event loops repeat, do not advance it, so an idle loop leaves it unchanged.</para>
/// <para>It never decreases and never repeats a value, so "the value I saw is the current value" means "nothing was
/// sent since". It is process-wide: a write by another program in the same process advances it too, which can only
/// cause an unneeded recapture, never a missed one. A host that writes to <see cref="TDisplay.driver"/> directly,
/// bypassing core, is not seen; such a host must invalidate its consumer itself.</para>
/// <para>Classic cost: one interlocked increment per screen row written, and two integer compares per caret
/// request. No semantic code runs.</para>
/// </remarks>
internal static class ScreenGeneration
{
    private static long s_value;
    private static int s_caretX = int.MinValue, s_caretY = int.MinValue;
    private static int s_cursorType = -1;

    /// <summary>The current generation. Starts at 0; any thread may read it.</summary>
    public static long Current => Interlocked.Read(ref s_value);

    /// <summary>Cells or a screen clear were sent to the driver.</summary>
    public static void Advance() => Interlocked.Increment(ref s_value);

    /// <summary>A caret position was sent to the driver; advances only when it differs from the last one.</summary>
    public static void NoteCaret(int x, int y)
    {
        if (x == s_caretX && y == s_caretY) return;
        s_caretX = x;
        s_caretY = y;
        Advance();
    }

    /// <summary>A caret shape was sent to the driver; advances only when it differs from the last one.</summary>
    public static void NoteCursorType(ushort cursorType)
    {
        if (cursorType == s_cursorType) return;
        s_cursorType = cursorType;
        Advance();
    }
}
