namespace TSharpVision;

// ClipboardService is a static facade that holds the active
// IClipboardService used by the editor and other consumers. Hosts opt in
// to a real OS implementation at startup:
//
//   ClipboardService.Current = new Win32ClipboardService();
//

/// <summary>
/// Static provider for the active <see cref="IClipboardService"/>.
/// </summary>
/// <remarks>
/// A screen driver installs the clipboard of its system when it starts, and takes it back when it is shut down. A service the
/// application assigns, before or while a driver runs, comes first: no driver replaces or removes it, also in later runs, until the
/// application assigns another one or calls <see cref="Reset"/>.
/// </remarks>
public static class ClipboardService
{
    // One instance, so that "nobody has chosen a service" can be told from a NullClipboardService an application assigns.
    private static readonly IClipboardService s_default = new NullClipboardService();
    private static IClipboardService _current = s_default;
    private static IClipboardService? s_ofDriver; // installed by a driver, not chosen by the application

    /// <summary>
    /// Currently active clipboard service. Assigning <c>null</c> is <see cref="Reset"/> rather than an error.
    /// </summary>
    public static IClipboardService Current
    {
        get => _current;
        set => _current = value ?? s_default;
    }

    /// <summary>
    /// Restores the default service, which has no clipboard (<see cref="NullClipboardService"/>). The next driver that starts installs
    /// its own again.
    /// </summary>
    public static void Reset() => _current = s_default;

    /// <summary>For a driver that starts: <paramref name="service"/> becomes the active one, unless the application has chosen one.</summary>
    internal static void InstallForDriver(IClipboardService service)
    {
        if (!ReferenceEquals(_current, s_default) && !ReferenceEquals(_current, s_ofDriver)) return;
        _current = s_ofDriver = service;
    }

    /// <summary>For a driver that ends: back to the default, if <paramref name="service"/> is still the active one. Null does nothing.</summary>
    internal static void RemoveForDriver(IClipboardService? service)
    {
        if (service == null) return;
        if (ReferenceEquals(_current, service)) _current = s_default;
        if (ReferenceEquals(s_ofDriver, service)) s_ofDriver = null;
    }
}
