using System.ComponentModel;
using TSharpVision.Config;

namespace TSharpVision.Drivers.SDL.Config;

/// <summary>
/// The <c>[sdl]</c> settings of both SDL drivers: presentation style, themes, bitmap font scale and GPU options. The
/// font itself is a setting of all graphical drivers, <see cref="GraphicsDriverConfiguration.FontName"/>.
/// </summary>
/// <remarks>
/// <para>In code, put one into <see cref="TSharpVisionConfiguration.DriverSections"/> and give the configuration to
/// <see cref="TSharpVisionRuntime.UseConfiguration"/>. From a <c>.cfg</c> file the drivers fill one themselves. The
/// values are the texts a file has, not case-sensitive; null means that the option is not set. The environment
/// variable of an option, if it has one, comes before the value here.</para>
/// <para>The drivers read it when they start; a later change has no effect on a running driver.</para>
/// </remarks>
/// <example>
/// <code>
/// TSharpVisionRuntime.UseConfiguration(new TSharpVisionConfiguration
/// {
///     Graphics = new GraphicsDriverConfiguration { FontName = "Fonts/vga.tvf" },
///     DriverSections = [new SdlDriverConfiguration { Style = "modern-dark", FontScale = "2" }],
/// });
/// </code>
/// </example>
public sealed class SdlDriverConfiguration : IConfigurationSection
{
    /// <summary>Configuration section name used to bind SDL options.</summary>
    public string SectionName => "sdl";

    /// <summary>
    /// The presentation of <c>SDLGpuDriver</c>: "classic", "modern-light", "modern-dark" or the id of a theme in
    /// <see cref="ThemesDirectory"/>. Default: classic. An unknown id is reported and gives classic.
    /// </summary>
    public string? Style { get; set; }

    /// <summary>
    /// The folder of external themes for <c>SDLGpuDriver</c>; a relative path starts at the application's base
    /// directory. Default: "themes".
    /// </summary>
    public string? ThemesDirectory { get; set; }

    /// <summary>
    /// The whole scale of a <c>.tvf</c> base font: "N" or "NxM" (across x down), 1 to 16. Default: what is nearest to
    /// <see cref="GraphicsDriverConfiguration.FontSize"/>. Both drivers; a TrueType font ignores it.
    /// </summary>
    public string? FontScale { get; set; }

    /// <summary>
    /// Who draws box drawing, blocks and shades (U+2500 to U+259F) with a <c>.tvf</c> base font: "builtIn" (default),
    /// "fontPreferred" or "fontOnly". Both drivers; a TrueType font ignores it.
    /// </summary>
    public string? GraphicGlyphs { get; set; }

    /// <summary>Present mode: "vsync" | "immediate" | "mailbox". Default: immediate.</summary>
    public string? PresentMode { get; set; }

    /// <summary>
    /// GPU backend to use: "metal" | "vulkan" | "direct3d12". Null = auto. One that is set and cannot start ends the
    /// startup; there is no fallback to <see cref="SDLDriver"/> then.
    /// </summary>
    public string? Backend { get; set; }

    /// <summary>Accepted for compatibility and ignored: the drivers always render on demand.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public string? Continuous { get; private set; }

    /// <summary>Allowed frames in flight: "1" | "2" | "3". Null = SDL default.</summary>
    public string? AllowedFrames { get; set; }

    /// <summary>Diagnostics output: "1" | "verbose". Null/empty = off.</summary>
    public string? Diagnostics { get; set; }

    /// <summary>
    /// The icon of the window. Default: none is set, and the window looks as before. Both drivers; a window that belongs to a host is
    /// never changed, and themes have no influence.
    /// </summary>
    /// <remarks>
    /// Only code can set it. An application that reads its settings from a <c>.cfg</c> file sets it there where it is constructed,
    /// before <see cref="TApplication"/>: <c>ScreenDriverFactory.RegisterConfigSection&lt;SdlDriverConfiguration&gt;().WindowIcon = icon;</c>
    /// </remarks>
    public SdlWindowIcon? WindowIcon { get; set; }

    /// <summary>
    /// Loads SDL option values from the supplied section; missing keys reset their corresponding values to null.
    /// <see cref="WindowIcon"/> is no value of a file and stays.
    /// </summary>
    public void Bind(IReadOnlyDictionary<string, string> rawValues)
    {
        PresentMode   = rawValues.GetValueOrDefault("presentMode");
        Backend       = rawValues.GetValueOrDefault("backend");
        Continuous    = rawValues.GetValueOrDefault("continuous");
        AllowedFrames = rawValues.GetValueOrDefault("allowedFrames");
        Diagnostics   = rawValues.GetValueOrDefault("diagnostics");
        Style         = rawValues.GetValueOrDefault("style");
        ThemesDirectory = rawValues.GetValueOrDefault("themesDirectory");
        FontScale     = rawValues.GetValueOrDefault("fontScale");
        GraphicGlyphs = rawValues.GetValueOrDefault("graphicGlyphs");
    }
}
