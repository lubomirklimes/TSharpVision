using TSharpVision.Config;

namespace TSharpVision.Drivers.SDL.Config;

/// <summary>
/// Typed representation of the <c>[sdl]</c> section in a .cfg file.
/// Contains SDL-specific rendering options (GPU present mode, backend, etc.).
/// Font settings are in <see cref="GraphicsDriverConfiguration"/> (core, <c>[graphics]</c> section).
/// </summary>
public sealed class SdlDriverConfiguration : IConfigurationSection
{
    /// <summary>Configuration section name used to bind SDL options.</summary>
    public string SectionName => "sdl";

    /// <summary>Present mode: "vsync" | "immediate" | "mailbox". Default: immediate.</summary>
    public string? PresentMode { get; private set; }

    /// <summary>GPU backend hint: "metal" | "vulkan" | "direct3d12". Null = auto.</summary>
    public string? Backend { get; private set; }

    /// <summary>Continuous rendering: "1" | "0". Default: off (on-demand).</summary>
    public string? Continuous { get; private set; }

    /// <summary>Allowed frames in flight: "1" | "2" | "3". Null = SDL default.</summary>
    public string? AllowedFrames { get; private set; }

    /// <summary>Diagnostics output: "1" | "verbose". Null/empty = off.</summary>
    public string? Diagnostics { get; private set; }

    /// <summary>Loads SDL option values from the supplied section; missing keys reset their corresponding values to null.</summary>
    public void Bind(IReadOnlyDictionary<string, string> rawValues)
    {
        PresentMode   = rawValues.GetValueOrDefault("presentMode");
        Backend       = rawValues.GetValueOrDefault("backend");
        Continuous    = rawValues.GetValueOrDefault("continuous");
        AllowedFrames = rawValues.GetValueOrDefault("allowedFrames");
        Diagnostics   = rawValues.GetValueOrDefault("diagnostics");
        Style         = rawValues.GetValueOrDefault("style");
        ThemesDirectory = rawValues.GetValueOrDefault("themesDirectory");
    }

    // Styled rendering: "classic" (default) | "modern-light" | "modern-dark" (and aliases). Internal (not part
    // of the public configuration surface) until the styled mode leaves the POC.
    internal string? Style { get; private set; }

    // Folder of external themes (relative = under the application base directory; default "themes"). Internal POC.
    internal string? ThemesDirectory { get; private set; }
}
