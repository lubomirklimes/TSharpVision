namespace TSharpVision.Drivers;

/// <summary>Optional capability of a screen driver: tells whether a captured pointer is outside the client area of its window.</summary>
/// <remarks>
/// <para>Discover it with <c>TDisplay.driver is IPointerBoundaryDriver { ReportsPointerOutside: true }</c>. Both SDL drivers have the
/// interface. The other drivers do not have it, and a driver decorator hides it unless it forwards it.</para>
/// <para>The position itself is in the events: while a mouse button is held, <see cref="Constants.Events.meOutside"/> is set in
/// <see cref="MouseEventType.eventFlags"/> of each <c>evMouseMove</c>, <c>evMouseAuto</c> and <c>evMouseUp</c> outside.
/// The boundary is that of the window's client area, not of the character grid: the unused strip beside the last cells is inside.</para>
/// </remarks>
public interface IPointerBoundaryDriver
{
    /// <summary>
    /// Whether the mouse events of this driver carry <see cref="Constants.Events.meOutside"/> now. If false, its absence says nothing.
    /// </summary>
    /// <remarks>
    /// <para>False before the driver has started and after it has been shut down, in the window of a host, and where the system does not
    /// report a captured pointer beyond the window.</para>
    /// <para>True is no promise that there will be such an event: where the window ends at the edge of the desktop, the pointer cannot
    /// leave it. It says nothing about <see cref="IFileDragDriver"/> either.</para>
    /// </remarks>
    bool ReportsPointerOutside { get; }
}
