using TSharpVision.Drivers.SDL.Config;

namespace TSharpVision.Drivers.SDL.Gpu;

/// <summary>
/// Parsed configuration for the SDL_GPU driver.
///
/// Resolution order (highest priority first):
///   1. Environment variables (TSHARPVISION_SDLGPU_*)
///   2. Config file values from <see cref="SdlDriverConfiguration"/> (<c>[sdl]</c> section)
///   3. Built-in defaults listed below
///
/// Environment variables:
///   TSHARPVISION_SDLGPU_DIAGNOSTICS      = 1|verbose  (default: off)
///   TSHARPVISION_SDLGPU_CONTINUOUS       = 1           (default: on-demand rendering)
///   TSHARPVISION_SDLGPU_BACKEND          = metal|vulkan|direct3d12  (default: auto)
///   TSHARPVISION_SDLGPU_ALLOWED_FRAMES   = 1|2|3       (default: SDL_GPU default)
///   TSHARPVISION_SDLGPU_PRESENT_MODE     = vsync|immediate|mailbox  (default: immediate)
///   TSHARPVISION_SDLGPU_STYLE            = classic|modern-light|modern-dark (aliases light, dark, and the ids
///                                          experimental = light, experimental-alt = dark; default: classic; POC,
///                                          also <c>[sdl] style</c>). Or the id of an external theme
///                                          in the themes directory.
///   TSHARPVISION_SDLGPU_THEMES_DIR       = folder of external themes (default: "themes" under the application base
///                                          directory; a relative value is resolved there, never against the current
///                                          directory; also <c>[sdl] themesDirectory</c>). Read only at startup and on
///                                          explicit Rescan / Reload: there is no file watching.
/// </summary>
internal sealed class SDLGpuOptions
{
    /// <summary>The experimental styled theme, or null for classic (the default).</summary>
    public Styled.StyledTheme? Style { get; init; }

    internal const string StyleVariable = "TSHARPVISION_SDLGPU_STYLE";
    internal const string ThemesDirectoryVariable = "TSHARPVISION_SDLGPU_THEMES_DIR";

    /// <summary>The configured style value as written (a built-in, "classic", or an external theme id).</summary>
    public string? StyleId { get; init; }

    /// <summary>The configured themes directory value (null = default).</summary>
    public string? ThemesDirectory { get; init; }

    /// <summary>True when the configured style is neither classic nor a built-in: it may name an external theme.</summary>
    internal bool StyleNamesExternalTheme =>
        !string.IsNullOrWhiteSpace(StyleId) && !StyleId.Trim().Equals("classic", StringComparison.OrdinalIgnoreCase) && Style == null;

    /// <summary>
    /// "classic", empty or null → null (classic); a known experimental id → its theme; anything else → null with a
    /// one-line warning (a config written for a newer driver must not stop this one).
    /// </summary>
    internal static Styled.StyledTheme? ParseStyle(string? value, TextWriter? warnings = null)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Equals("classic", StringComparison.OrdinalIgnoreCase)) return null;
        Styled.StyledTheme? theme = Styled.StyledTheme.FromId(value);
        if (theme == null)
            (warnings ?? Console.Error).WriteLine(
                $"[SDLGpu] Unknown style '{value.Trim()}'; using classic. Supported: classic, modern-light, modern-dark (light, dark, experimental, experimental-alt).");
        return theme;
    }

    public bool DiagnosticsEnabled     { get; init; }
    public bool DiagnosticsVerbose     { get; init; }
    public bool Continuous             { get; init; }
    public string? Backend             { get; init; }
    public uint? AllowedFramesInFlight { get; init; }
    public SDL3.SDL.GPUPresentMode? PresentMode { get; init; }

    /// <summary>
    /// Reads options from environment variables, falling back to
    /// <paramref name="cfg"/> values, then built-in defaults.
    /// </summary>
    public static SDLGpuOptions FromEnvironment(SdlDriverConfiguration? cfg = null)
    {
        string? diagVal =
            Environment.GetEnvironmentVariable("TSHARPVISION_SDLGPU_DIAGNOSTICS")
            ?? cfg?.Diagnostics;
        bool verbose = string.Equals(diagVal, "verbose", StringComparison.OrdinalIgnoreCase);
        bool enabled = diagVal == "1" || verbose;

        return new SDLGpuOptions
        {
            DiagnosticsEnabled    = enabled,
            DiagnosticsVerbose    = verbose,
            Continuous            = ParseBool(
                Environment.GetEnvironmentVariable("TSHARPVISION_SDLGPU_CONTINUOUS")
                ?? cfg?.Continuous,
                defaultValue: false),
            Backend               = NormalizeBackend(
                Environment.GetEnvironmentVariable("TSHARPVISION_SDLGPU_BACKEND")
                ?? cfg?.Backend),
            AllowedFramesInFlight = ParseAllowedFrames(
                Environment.GetEnvironmentVariable("TSHARPVISION_SDLGPU_ALLOWED_FRAMES")
                ?? cfg?.AllowedFrames),
            PresentMode           =
                ParsePresentMode(
                    Environment.GetEnvironmentVariable("TSHARPVISION_SDLGPU_PRESENT_MODE")
                    ?? cfg?.PresentMode)
                ?? SDL3.SDL.GPUPresentMode.Immediate,
            // A non-built-in id may be an external theme: the driver resolves (or warns about) it once the themes
            // directory is known, so parsing here stays silent for it.
            Style                 = ParseStyle(Environment.GetEnvironmentVariable(StyleVariable) ?? cfg?.Style, TextWriter.Null),
            StyleId               = Environment.GetEnvironmentVariable(StyleVariable) ?? cfg?.Style,
            ThemesDirectory       = Environment.GetEnvironmentVariable(ThemesDirectoryVariable) ?? cfg?.ThemesDirectory,
        };
    }

    internal static string? NormalizeBackend(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return value.ToLowerInvariant().Trim();
    }

    internal static uint? ParseAllowedFrames(string? value)
    {
        if (value is null) return null;
        if (uint.TryParse(value, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out uint frames)
            && frames >= 1 && frames <= 3)
            return frames;
        return null;
    }

    internal static SDL3.SDL.GPUPresentMode? ParsePresentMode(string? value)
    {
        if (value is null) return null;
        return value.ToLowerInvariant().Trim() switch
        {
            "vsync"     => SDL3.SDL.GPUPresentMode.VSync,
            "immediate" => SDL3.SDL.GPUPresentMode.Immediate,
            "mailbox"   => SDL3.SDL.GPUPresentMode.Mailbox,
            _           => null,
        };
    }

    internal static bool ParseBool(string? value, bool defaultValue)
    {
        if (string.IsNullOrWhiteSpace(value)) return defaultValue;
        return value.Trim().ToLowerInvariant() switch
        {
            "1" or "on" or "true"   => true,
            "0" or "off" or "false" => false,
            _ => defaultValue,
        };
    }
}
