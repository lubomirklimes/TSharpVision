namespace TSharpVision.Drivers.SDL;

/// <summary>
/// Names the native calls that have an owner (the window, its swapchain and command buffers, SDL_ttf) at
/// their own call sites, so that a test can see on which native thread each one really runs. Nothing observes them in
/// use: a call then costs one null test.
/// </summary>
internal static class SdlNativeCalls
{
    /// <summary>Told the name of each such call, on the calling thread, right before it. Tests only.</summary>
    internal static Action<string>? ObserverForTesting { get; set; }

    internal static void Record(string call) => ObserverForTesting?.Invoke(call);
}
