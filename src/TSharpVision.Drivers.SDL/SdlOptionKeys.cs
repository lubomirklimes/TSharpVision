namespace TSharpVision.Drivers.SDL;

/// <summary>Which Option keys of a Mac are Alt, after SDL's hint <c>SDL_MAC_OPTION_AS_ALT</c>.</summary>
/// <remarks>
/// With the hint SDL gives an Alt chord the text of the key without Option instead of the Option character, and starts no
/// dead accent. It still sends a text event: <see cref="SdlHeldKeyTracker.TakeTextOfShortcut"/> takes that one out.
/// </remarks>
internal static class SdlOptionKeys
{
    /// <summary>
    /// Left Option is Alt and Right Option types, unless the application or the environment has chosen. Only where the
    /// driver starts SDL itself: the hint is valid for the whole process, so in a host's window it is the host's.
    /// </summary>
    internal static void SetDefaultHint()
    {
        if (OperatingSystem.IsMacOS() && string.IsNullOrEmpty(SDL3.SDL.GetHint(SDL3.SDL.Hints.MacOptionAsAlt)))
            SDL3.SDL.SetHintWithPriority(SDL3.SDL.Hints.MacOptionAsAlt, "only_left", SDL3.SDL.HintPriority.Default);
    }

    /// <summary>The modifier bits of the Option keys that are Alt now. SDL takes a change of the hint at any time.</summary>
    internal static ushort Current() => AltKeysOf(SDL3.SDL.GetHint(SDL3.SDL.Hints.MacOptionAsAlt));

    /// <remarks>Without a value, as in a host that says nothing, Left Option is the shortcut key it always was.</remarks>
    internal static ushort AltKeysOf(string? hint) => hint switch
    {
        null or "" or "only_left" => SdlKeyTranslator.SDL_KMOD_LALT,
        "only_right" => SdlKeyTranslator.SDL_KMOD_RALT,
        "both" => SdlKeyTranslator.SDL_KMOD_ALT,
        _ => 0, // "none", and what SDL does not know is "none" to it as well
    };
}
