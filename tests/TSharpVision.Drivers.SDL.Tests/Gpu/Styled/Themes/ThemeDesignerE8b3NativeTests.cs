using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using TSharpVision.ThemeDesigner.Tests;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8b-3 on the real GPU (opt-in): a small smoke of the saved preview of a logo and of the new screens. Set
/// <c>TSV_STYLED_CAPTURE_DIR</c> to save <c>{backend}-e8b3-{state}-{density}x.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class ThemeDesignerE8b3NativeTests
{
    private readonly ITestOutputHelper _output;

    public ThemeDesignerE8b3NativeTests(ITestOutputHelper output) => _output = output;

    // A capture holds at most 16 MiB: the default 120x37 fits at 1x, 96x30 at 2x.
    private static (ushort Columns, ushort Rows) Grid(float density) => density == 1f ? ((ushort)120, (ushort)37) : ((ushort)96, (ushort)30);

    [NativeGpuFact]
    public void A_saved_logo_shows_in_the_preview_where_and_as_solid_as_set()
    {
        foreach (float density in new[] { 1f, 2f })
        {
            using var native = NativeThemeSession.Open();
            if (density != 1f) native.Renderer.RequestPixelDensity(density);
            var corner = Preview(native, density, "corner", "");
            var left = Preview(native, density, "left", """, "placement": "top-left" """);
            var faint = Preview(native, density, "faint", """, "opacity": 0.05 """);
            var none = Preview(native, density, "none", options: null);

            _output.WriteLine($"{density}x: corner {corner.Count} at {corner.X:0}, top-left {left.Count} at {left.X:0}, "
                + $"faint {faint.Count}, none {none.Count}");
            Assert.True(corner.Count > 100, $"corner {corner.Count}");
            Assert.InRange(left.Count, corner.Count * 0.8, corner.Count * 1.2);
            Assert.True(left.X < corner.X, $"left {left.X}, corner {corner.X}");
            Assert.Equal(0, faint.Count);
            Assert.Equal(0, none.Count);
        }
    }

    private static (long Count, double X) Preview(NativeThemeSession native, float density, string state, string? options)
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(Path.Combine(files.Root, "staging"));
        (ushort columns, ushort rows) = Grid(density);
        SDLGpuDriver driver = ThemeDesignerE8aTests.AttachedDriver(columns, rows);
        string folder = Path.Combine("themes", "marked");
        files.WriteFile(folder, "mark.png", ThemeTestFiles.Png(32, 16, 0xFF00FFFF));
        string extra = options == null ? "" : $$""" "assets": { "logo": { "path": "mark.png"{{options}} } } """;
        string file = Path.Combine(files.Theme(folder, ThemeTestFiles.Json("marked", extra: extra)), "theme.json");
        using var h = new DesignerHarness(files.Root, () => driver, file, columns, rows);

        long count = 0;
        double sum = 0;
        h.Key(Keys.kbShiftF9).Do(() =>
        {
            GpuFrameCapture c = Capture(native, h, driver.Themes.ActiveTheme!, "preview-" + state, density);
            for (int i = 0; i < c.Rgba.Length; i += 4)
            {
                // Not the magenta of the palette sample: that one is softened by the theme.
                if (c.Rgba[i] < 250 || c.Rgba[i + 1] > 5 || c.Rgba[i + 2] < 250) continue;
                count++;
                sum += i / 4 % c.Width;
            }
        }).Key(Keys.kbF8).Alt('X').Run();
        return (count, count == 0 ? 0 : sum / count);
    }

    [NativeGpuFact]
    public void The_new_screens_render_at_both_sizes_and_densities()
    {
        int frames = 0;
        foreach (float density in new[] { 1f, 2f })
        {
            using var native = NativeThemeSession.Open();
            if (density != 1f) native.Renderer.RequestPixelDensity(density);
            (ushort wide, ushort tall) = Grid(density);
            frames += Screens(native, density, wide, tall, "modern-light", "");
            frames += Screens(native, density, 80, 25, "modern-dark", "-80x25");
        }
        Assert.Equal(4 * 5, frames);
    }

    private static int Screens(NativeThemeSession native, float density, ushort columns, ushort rows, string look, string suffix)
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(Path.Combine(files.Root, "staging"));
        SDLGpuDriver driver = ThemeDesignerE8aTests.AttachedDriver(columns, rows);
        Assert.True(((IPresentationThemeService)driver).Apply(look).Success);
        string folder = Path.Combine("themes", "brand");
        files.WriteFile(folder, "logo.png", ThemeTestFiles.Png(32, 16));
        string file = Path.Combine(files.Theme(folder, ThemeTestFiles.Json("brand", extra:
            """ "colors": { "hotkey": "#9AA4B0", "link": "#FFFFF0" }, "assets": { "logo": { "path": "logo.png" } } """)), "theme.json");
        using var h = new DesignerHarness(files.Root, () => driver, file, columns, rows);
        int frames = 0;

        h.Alt('O').Key(Keys.kbCtrlPgUp);
        Shot("validation");
        E8b1Script.Select(h, "assets.logo.opacity");
        Shot("assets");
        E8b1Script.Select(h, "assets.logo.path").Key(Keys.kbEnter);
        Shot("logo");
        h.Key(Keys.kbEsc);
        E8b1Script.Select(h, "colors.hotkey").Key(Keys.kbShiftF1);
        Shot("explain");
        h.Key(Keys.kbEsc).Alt('E');
        Shot("edit-menu");
        h.Key(Keys.kbEsc).Alt('X').Run();
        return frames;

        void Shot(string state) => h.Do(() =>
        {
            Capture(native, h, driver.Themes.ActiveTheme!, state + suffix, density);
            frames++;
        }, state);
    }

    private static GpuFrameCapture Capture(NativeThemeSession native, DesignerHarness h, StyledTheme theme, string state, float density)
    {
        SDLGpuRenderer r = native.Renderer;
        ScreenBuffer screen = TScreen.ScreenBuffer!;
        uint columns = screen.Width, rows = screen.Height;
        var cells = new ScreenBuffer((ushort)columns, (ushort)rows);
        for (uint y = 0; y < rows; y++)
            for (uint x = 0; x < columns; x++) cells.SetChar(x, y, screen.GetChar(x, y));
        r.SetCursor(-1, -1, 0);
        r.StyledEnabled = true;
        r.StyledTheme = theme;
        r.SetStyledHover(-1, -1);
        r.SceneFrame = SemanticCapture.BuilderFor(h.App).Capture(h.App, ScreenGeneration.Current);
        GpuFrameCapture capture = native.CaptureCells(cells, columns, rows);
        Assert.True(capture.Styled, r.StyledUnavailableReason ?? "not styled");

        if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            SavePng(Path.Combine(directory, $"{capture.Backend}-e8b3-{state}-{density:0}x.png"), capture.Width, capture.Height, capture.Rgba);
        }
        return capture;
    }
}
