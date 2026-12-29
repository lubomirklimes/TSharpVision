using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-6a-1 on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>; <c>TSHARPVISION_SDLGPU_BACKEND</c>) with the
/// <see cref="ColorModelE6a1Scene"/>: for Classic and every built-in theme at density 1 and 2, the pixel at the centre of
/// each probe cell is the expected colour — palette channels from the frame's table (VGA in Classic, the theme's cell
/// palette in Styled), explicit channels exact in every theme — the grid hues stay apart, an RGB-only change repaints,
/// and a physical palette transforms both sources in the final frame. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save
/// <c>{backend}-e6a1-{state}-{theme}-{d}x.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class ColorModelE6a1NativeTests
{
    private const int Tolerance = 1;
    private readonly ITestOutputHelper _output;
    public ColorModelE6a1NativeTests(ITestOutputHelper output) => _output = output;

    internal static readonly (string Name, StyledTheme? Theme)[] Themes = MenuComboNativeCaptureTests.Themes;

    private static (byte R, byte G, byte B) Pixel(GpuFrameCapture c, SDLGpuRenderer r, TPoint cell)
    {
        int x = cell.x * r.CellWidth + r.CellWidth / 2, y = cell.y * r.CellHeight + r.CellHeight / 2;
        int i = (y * c.Width + x) * 4;
        return (c.Rgba[i], c.Rgba[i + 1], c.Rgba[i + 2]);
    }

    private static (byte, byte, byte) Rgb(uint argb) => ((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    private static (byte, byte, byte) Rgb(TColorRGB c) => (c.R, c.G, c.B);

    private static void Near((byte, byte, byte) expected, (byte R, byte G, byte B) actual, string what, int tolerance = Tolerance)
    {
        (byte er, byte eg, byte eb) = expected;
        Assert.True(Math.Abs(er - actual.R) <= tolerance && Math.Abs(eg - actual.G) <= tolerance && Math.Abs(eb - actual.B) <= tolerance,
            $"{what}: expected #{er:X2}{eg:X2}{eb:X2}, got #{actual.R:X2}{actual.G:X2}{actual.B:X2}");
    }

    private GpuFrameCapture Shot(NativeThemeSession s, ColorModelE6a1Scene scene, StyledTheme? theme, string state, float density)
    {
        GpuFrameCapture c = ControlsE6aNativeCaptureTests.Capture(s, scene.Screen, (-1, -1, 0), theme, theme != null ? scene.Capture() : null);
        Assert.Equal(theme != null, c.Styled);
        string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
            SavePng(Path.Combine(dir, $"{c.Backend}-e6a1-{state}-{theme?.Id ?? "classic"}-{density:0}x.png"), c.Width, c.Height, c.Rgba);
        }
        return c;
    }

    [NativeGpuFact]
    public void Palette_and_explicit_rgb_cells_draw_their_colours_in_every_theme()
    {
        int frames = 0;
        foreach (float density in new[] { 1f, 2f })
        {
            using var session = NativeThemeSession.Open();
            SDLGpuRenderer r = session.Renderer;
            using var scene = new ColorModelE6a1Scene();
            if (density != 1f) { r.RequestPixelDensity(density); Shot(session, scene, null, "warmup", density); }
            foreach ((string name, StyledTheme? theme) in Themes)
            {
                uint[] t = (theme?.CellPalette ?? StyledCellPalette.Vga).ArgbSpan.ToArray();
                GpuFrameCapture c = Shot(session, scene, theme, "probes", density);
                frames++;
                string at = $"{name} {density}x";
                Near(Rgb(t[1]), Pixel(c, r, scene.ScreenCell(40, ColorModelE6a1Scene.BlankRow)), $"{at}: palette background (index 1)");
                Near(Rgb(ColorModelE6a1Scene.FixedBg), Pixel(c, r, scene.ScreenCell(0, ColorModelE6a1Scene.FixedRow)), $"{at}: fixed RGB background");
                Near(Rgb(ColorModelE6a1Scene.FixedFg), Pixel(c, r, scene.ScreenCell(ColorModelE6a1Scene.FixedCol, ColorModelE6a1Scene.FixedRow)), $"{at}: fixed RGB foreground");
                Near(Rgb(ColorModelE6a1Scene.ExplicitFg), Pixel(c, r, scene.ScreenCell(ColorModelE6a1Scene.MixedRgbFgCol + 1, ColorModelE6a1Scene.MixedRow)), $"{at}: explicit FG");
                Near(Rgb(t[1]), Pixel(c, r, scene.ScreenCell(ColorModelE6a1Scene.MixedPaletteBgCol + 1, ColorModelE6a1Scene.MixedRow)), $"{at}: palette BG beside explicit FG");
                Near(Rgb(t[14]), Pixel(c, r, scene.ScreenCell(ColorModelE6a1Scene.MixedPaletteFgCol + 1, ColorModelE6a1Scene.MixedRow)), $"{at}: palette FG over explicit BG");
                Near(Rgb(ColorModelE6a1Scene.ExplicitBg), Pixel(c, r, scene.ScreenCell(ColorModelE6a1Scene.MixedRgbBgCol + 1, ColorModelE6a1Scene.MixedRow)), $"{at}: explicit BG");
                Near(Rgb(t[3]), Pixel(c, r, scene.ScreenCell(40, ColorModelE6a1Scene.HelpRow + 1)), $"{at}: help panel (index 3)");

                // The grid: every piece is its index's table colour, and the pieces stay apart.
                var seen = new List<(byte R, byte G, byte B)>();
                for (int i = 0; i < ColorModelE6a1Scene.GridIndices.Length; i++)
                {
                    int y = ColorModelE6a1Scene.GridRow + ((i % 3 == 0) ? 1 : 0);   // a row where piece i is drawn
                    (byte R, byte G, byte B) p = Pixel(c, r, scene.ScreenCell(1 + i * 2, y));
                    Near(Rgb(t[ColorModelE6a1Scene.GridIndices[i]]), p, $"{at}: grid piece {i}");
                    foreach (var q in seen)
                        Assert.True(Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) >= 40, $"{at}: grid piece {i} too close to another");
                    seen.Add(p);
                }
            }

            // RGB-only change: same glyphs, same attributes, new background colour — the next frame shows it.
            var changed = new TColorRGB(0x2050A0);
            foreach ((string name, StyledTheme? theme) in new[] { Themes[0], Themes[1] })
            {
                scene.View.FixedBackground = changed;
                scene.View.DrawView();
                GpuFrameCapture c = Shot(session, scene, theme, "rgb-changed", density);
                Near(Rgb(changed), Pixel(c, r, scene.ScreenCell(0, ColorModelE6a1Scene.FixedRow)), $"{name}: RGB-only change repainted");
                scene.View.FixedBackground = ColorModelE6a1Scene.FixedBg;
                scene.View.DrawView();
                c = Shot(session, scene, theme, "rgb-restored", density);
                Near(Rgb(ColorModelE6a1Scene.FixedBg), Pixel(c, r, scene.ScreenCell(0, ColorModelE6a1Scene.FixedRow)), $"{name}: RGB-only change back");
                frames += 2;
            }

            // Overlapping window: captured for review (its shadow is drawn by the theme over the fixed region).
            scene.ShowOverlap();
            foreach ((string _, StyledTheme? theme) in Themes) { Shot(session, scene, theme, "overlap", density); frames++; }
        }
        _output.WriteLine($"frames: {frames}");
        Assert.Equal(2 * (Themes.Length * 2 + 4), frames);
    }

    [NativeGpuFact]
    public void A_physical_palette_transforms_palette_and_explicit_cells_in_the_final_frame()
    {
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new ColorModelE6a1Scene();
        foreach (string id in new[] { "Amber", "Grayscale" })
        {
            GpuPhysicalPalette palette = GpuPhysicalPalette.All.Single(p => p.Id == id);
            foreach ((string name, StyledTheme? theme) in new[] { Themes[0], Themes[2] })
            {
                r.PhysicalPalette = palette;
                GpuFrameCapture c = Shot(session, scene, theme, $"physical-{id}", 1f);
                Assert.Equal(GpuPaletteStageKind.FinalFrame, r.PipelineForTesting!.LastPaletteStage);
                uint[] t = (theme?.CellPalette ?? StyledCellPalette.Vga).ArgbSpan.ToArray();
                // Both sources go through the one final-frame transform (this is the physical palette, not theme remapping).
                Near(Rgb(palette.TransformArgb(t[1])), Pixel(c, r, scene.ScreenCell(40, ColorModelE6a1Scene.BlankRow)), $"{id} {name}: palette cell", 2);
                Near(Rgb(palette.TransformArgb(0xFF000000u | ColorModelE6a1Scene.FixedBg.Rgb)),
                    Pixel(c, r, scene.ScreenCell(0, ColorModelE6a1Scene.FixedRow)), $"{id} {name}: explicit RGB cell", 2);
            }
        }
        r.PhysicalPalette = GpuPhysicalPalette.Default;
    }
}
