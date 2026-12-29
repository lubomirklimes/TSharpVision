namespace TSharpVision.Drivers.SDL;

/// <summary>
/// One more frame shortly after the window's last size change, for both SDL drivers on macOS.
/// </summary>
/// <remarks>
/// While the user drags a window edge, Cocoa runs its own loop inside SDL's event call, so the size events of the whole drag
/// arrive together when the button is released. A frame presented within the next few milliseconds is accepted without an
/// error but often never reaches the screen, and the window stays black until something else changes. The same frame a moment
/// later is shown. A hosted interface draws once more too, and its host presents that as any other new picture.
/// </remarks>
internal sealed class SdlResizeRepaint
{
    /// <summary>30 ms were enough in every measured case; this leaves room for a busy machine.</summary>
    internal const int DelayMilliseconds = 100;

    private readonly bool _needed;
    private readonly Func<long> _milliseconds;
    private long? _due;

    internal SdlResizeRepaint() : this(OperatingSystem.IsMacOS(), () => Environment.TickCount64) { }

    internal SdlResizeRepaint(bool needed, Func<long> milliseconds) => (_needed, _milliseconds) = (needed, milliseconds);

    /// <summary>The window's size or density changed; a repaint that is already due later starts its pause again.</summary>
    internal void SizeChanged()
    {
        if (_needed) _due = _milliseconds() + DelayMilliseconds;
    }

    /// <summary>True once when the pause after the last change is over.</summary>
    internal bool TakeDue()
    {
        if (_due is not { } due || _milliseconds() < due) return false;
        _due = null;
        return true;
    }

    /// <summary>The wait the application asked for (negative: without limit), shortened so that the repaint is on time.</summary>
    internal int Limit(int timeoutMilliseconds)
    {
        if (_due is not { } due) return timeoutMilliseconds;
        int left = (int)Math.Max(0, due - _milliseconds());
        return timeoutMilliseconds < 0 ? left : Math.Min(timeoutMilliseconds, left);
    }
}
