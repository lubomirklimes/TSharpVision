using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-7 one-off exporter (opt-in): with <c>TSV_EXPORT_E7_THEMES=&lt;themes dir&gt;</c> it writes the four former
/// built-ins of <see cref="LegacyThemeOracle"/> as <c>&lt;dir&gt;/&lt;id&gt;/theme.json</c>. It produced the shipped
/// files; it is kept so the export can be reproduced and audited. Without the variable it does nothing.
/// TV20e-8b-2: GEM's font value is the bundled file; the font itself is never exported.
/// </summary>
public sealed class ThemeExportE7
{
    internal const string Variable = "TSV_EXPORT_E7_THEMES";

    /// <summary>(id, base, uiFont) of each exported theme: the font list is the former FirstSystemFont(...) order.</summary>
    internal static readonly (string Id, string Base, object? UiFont)[] Exports =
    [
        ("windows-31", "modern-light", new[] { "system:micross.ttf", "system:arial.ttf", "system:LiberationSans-Regular.ttf", "system:DejaVuSans.ttf" }),
        ("atari-st-gem", "modern-light", "SF Atarian System.ttf"),
        ("macos-light", "modern-light", null),
        ("macos-dark", "modern-dark", null),
    ];

    [Fact]
    public void Export_the_former_built_ins_when_requested()
    {
        string? dir = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrWhiteSpace(dir)) return;
        foreach ((string id, string b, object? font) in Exports)
        {
            string folder = Path.Combine(dir, id);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, StyledThemeLoader.FileName), ThemeJsonWriter.Write(LegacyThemeOracle.ById[id], b, font));
        }
    }
}
