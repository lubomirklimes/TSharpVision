using TSharpVision.Constants;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>TV20e-8d-1b on the real GPU (opt-in): the details under the Properties table.</summary>
[Collection("SDL initialization")]
public sealed class ThemeDetailsE8d1bNativeTests
{
    [NativeGpuTheory]
    [InlineData("modern-light", 120, 37)]
    [InlineData("modern-dark", 120, 37)]
    [InlineData("fixture-computer", 120, 37)]
    [AtariInlineData("atari-8", 120, 37)]
    [InlineData("classic", 120, 37)]
    [InlineData("modern-light", 160, 50)]
    public void Details_are_captured(string look, ushort columns, ushort rows)
    {
        using var rig = new DesignerCaptureRig("e8d1b", look, columns, rows,
            """ "colors": { "focusRing": "#FF000080" } """);
        var h = rig.H;
        E8b1Script.Select(h, "cellPalette.magenta");
        rig.Take("magenta");
        E8b1Script.Select(h, "metrics.horizontalScrollBarThickness");
        rig.Take("metric");
        E8b1Script.Select(h, "colors.focusRing");
        rig.Take("alpha");
        E8b1Script.Select(h, "typography.uiFont");
        rig.Take("font");
        E8b1Script.Select(h, "assets.logo.opacity");
        rig.Take("asset");
        E8b1Script.Select(h, "metrics.shadowOffset").Key(Keys.kbEnter).Type("99");
        rig.Take("invalid");
        h.Key(Keys.kbEsc).Alt('X').Run();
    }
}
