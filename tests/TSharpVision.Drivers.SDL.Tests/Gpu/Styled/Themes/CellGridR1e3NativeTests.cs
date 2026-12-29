using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R1e.3b on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>, the backend from
/// <c>TSHARPVISION_SDLGPU_BACKEND</c>): a theme cell font that owns the cell. The renderer draws each frame with the
/// cell it was laid out for; the font's glyphs are read back from the framebuffer at whole factors; a TrueType pixel
/// face is checked by the renderer; switching back gives the base frame byte for byte, and repeated switching
/// neither grows the atlas nor rebuilds anything per frame. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save
/// <c>{backend}-r1e3-grid-{name}.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class CellGridR1e3NativeTests
{
    private readonly ITestOutputHelper _output;

    public CellGridR1e3NativeTests(ITestOutputHelper output) => _output = output;

    private static StyledTheme Theme(string? font, StyledPixelScaling scaling = StyledPixelScaling.Uniform, int? gridW = null, int? gridH = null) =>
        StyledTheme.Light with
        {
            CellFace = font == null ? null : new StyledCellFace(font),
            Typography = StyledTheme.Light.Typography with
            {
                CellGrid = font == null ? StyledCellGrid.Base : StyledCellGrid.Font,
                GraphicGlyphs = StyledGraphicGlyphs.FontPreferred,
                PixelScaling = scaling,
                PixelGridWidth = gridW,
                PixelGridHeight = gridH,
            },
        };

    private static void Save(GpuFrameCapture frame, string name)
    {
        if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        SavePng(Path.Combine(directory, $"{frame.Backend}-r1e3-grid-{name}.png"), frame.Width, frame.Height, frame.Rgba);
    }

    [NativeGpuFact]
    public void A_font_owned_cell_draws_the_font_at_whole_factors() => Draw(1f);

    [NativeGpuFact]
    public void A_font_owned_cell_draws_the_font_at_whole_factors_at_2x() => Draw(2f);

    private void Draw(float density)
    {
        using var files = new ThemeTestFiles();
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        if (density != 1f) r.RequestPixelDensity(density);
        using var scene = new GraphicGlyphsR1e1Scene();
        ScreenBuffer screen = scene.Root.Screen;
        (int bw, int bh) = r.BaseLogicalCell;

        foreach ((PixelFont pixel, string format, StyledPixelScaling scaling) in new[]
                 {
                     (PixelFontFixture.Default, "tvf", StyledPixelScaling.Uniform),
                     (PixelFontFixture.Of(8, 8, 7), "tvf", StyledPixelScaling.Independent),
                     (PixelFontFixture.Of(8, 10, 8), "tvf", StyledPixelScaling.Fit),
                     (PixelFontFixture.Default, "ttf", StyledPixelScaling.Uniform),
                 })
        {
            string path = Path.Combine(files.Root, $"cell{pixel.Width}x{pixel.Height}.{format}");
            File.WriteAllBytes(path, format == "tvf" ? pixel.TvfBytes() : pixel.TtfBytes());
            int baseline = pixel.Baseline;
            if (format == "ttf")
            {
                (int checkedBaseline, string? problem) = r.CheckPixelFace(pixel.TtfBytes(), pixel.Width, pixel.Height);
                Assert.Null(problem);
                baseline = checkedBaseline;
            }
            // At 2x the logical factor is 1 (whole device factor 2): the frame stays inside the 16 MiB capture limit.
            SdlBitmapGrid grid = density == 1f
                ? SdlBitmapGrid.Nearest(pixel.Width, pixel.Height, baseline, bw, bh, scaling == StyledPixelScaling.Independent)
                : SdlBitmapGrid.Create(pixel.Width, pixel.Height, baseline, 1, 1);
            SdlCellMetrics expected = r.RequestGrid(grid);
            r.StyledTheme = Theme(path, scaling, format == "ttf" ? pixel.Width : null, format == "ttf" ? pixel.Height : null);
            GpuFrameCapture frame = session.Capture(scene.Root, styled: true);
            // The capture size is asked for with the cell before the change: when only the height changed, the first
            // capture has the old height. The next one is laid out for the new cell.
            if (frame.Height != r.CellHeight * GraphicGlyphsR1e1Scene.Rows) frame = session.Capture(scene.Root, styled: true);
            Assert.Equal(r.CellHeight * GraphicGlyphsR1e1Scene.Rows, frame.Height);
            Assert.True(frame.Styled, r.StyledUnavailableReason ?? "not styled");
            Assert.Null(r.CellFontFallbackReason);
            Assert.Equal((expected.PixelWidth, expected.PixelHeight), (r.CellWidth, r.CellHeight));
            Assert.Equal(grid, r.ActiveGridForTesting);
            (int kx, int ky) = grid.PixelFactors(density);
            Assert.Equal((pixel.Width * kx, pixel.Height * ky), (r.CellWidth, r.CellHeight));
            string name = $"{format}-{pixel.Width}x{pixel.Height}-{kx}x{ky}";
            Save(frame, name);

            IGpuGlyphSource source = r.CellSourceForTesting!;
            int verified = 0;
            for (uint y = 2; y < 18; y++)  // the specimen view: below the menu bar and the window frame
                for (uint x = 3; x < 61; x++)
                {
                    char ch = screen.GetChar(x, y).Character;
                    if (ch == ' ' || pixel.Bitmap(ch) == null || CellGlyphRepertoire.IsGraphic(ch)) continue;
                    byte[] mask = source.GetAlpha(source.CreateKey(ch, GlyphPhase.Zero))!;
                    for (int py = 0; py < r.CellHeight; py++)
                        for (int px = 0; px < r.CellWidth; px++)
                            Assert.True((mask[py * r.CellWidth + px] == 255) == pixel.Bitmap(ch)![px / kx, py / ky],
                                $"{name} '{ch}': mask is not the glyph at {kx}x{ky} ({px},{py})");
                    AssertCellIsMask(frame, (int)x, (int)y, r.CellWidth, r.CellHeight, mask, $"{name} '{ch}' at {x},{y}");
                    verified++;
                }
            Assert.True(verified > 150, $"{name}: only {verified} cells verified");
            _output.WriteLine($"{frame.Backend} {density}x {name}: cell {r.CellWidth}x{r.CellHeight}, {verified} cells verified, " +
                $"grid rebuilds {r.GridRebuilds}");
        }
    }

    [NativeGpuFact]
    public void Switching_back_is_exact_and_repeated_switching_holds_its_resources()
    {
        using var files = new ThemeTestFiles();
        string path = Path.Combine(files.Root, "cell8x10.tvf");
        File.WriteAllBytes(path, PixelFontFixture.Of(8, 10, 8).TvfBytes());
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new GraphicGlyphsR1e1Scene();
        (int bw, int bh) = r.BaseLogicalCell;
        SdlBitmapGrid grid = SdlBitmapGrid.Nearest(8, 10, 8, bw, bh, independent: false);

        r.StyledTheme = Theme(null);
        GpuFrameCapture before = session.Capture(scene.Root, styled: true);
        int atlas = 0, rebuilds = r.GridRebuilds;
        for (int i = 0; i < 6; i++)
        {
            r.RequestGrid(grid);
            r.StyledTheme = Theme(path);
            GpuFrameCapture owned = session.Capture(scene.Root, styled: true);
            Assert.Equal(grid.Metrics(1f).PixelWidth * GraphicGlyphsR1e1Scene.Columns, owned.Width);
            // Equal frames do not rebuild: a second capture with the same grid keeps everything.
            int builds = r.GridRebuilds;
            session.Capture(scene.Root, styled: true);
            Assert.Equal(builds, r.GridRebuilds);

            r.RequestGrid(null);
            r.StyledTheme = Theme(null);
            GpuFrameCapture back = session.Capture(scene.Root, styled: true);
            Assert.Equal((before.Width, before.Height), (back.Width, back.Height));
            Assert.True(before.Rgba.AsSpan().SequenceEqual(back.Rgba), $"switch {i}: the base frame differs after switching back");
            int size = r.PipelineForTesting!.AtlasSize;
            if (i == 0) atlas = size;
            else Assert.Equal(atlas, size);
        }
        Assert.Equal(rebuilds + 12, r.GridRebuilds);
        _output.WriteLine($"6 switches there and back: {r.GridRebuilds - rebuilds} grid rebuilds, atlas {atlas}px");
    }

    [NativeGpuFact]
    public void The_render_thread_checks_pixel_faces()
    {
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        PixelFont pixel = PixelFontFixture.Of(8, 8, 7);
        Assert.Equal((7, (string?)null), r.CheckPixelFace(pixel.TtfBytes(), 8, 8));
        (int _, string? problem) = r.CheckPixelFace(pixel.TtfBytes(), 8, 9);
        Assert.NotNull(problem);
        (_, problem) = r.CheckPixelFace([1, 2, 3], 8, 8);
        Assert.NotNull(problem);
        _output.WriteLine($"refused: {problem}");
    }

    // Two colours only, the ink exactly where the mask is inked.
    private static void AssertCellIsMask(GpuFrameCapture frame, int cx, int cy, int cw, int ch, byte[] mask, string what)
    {
        uint? ink = null, paper = null;
        for (int y = 0; y < ch; y++)
            for (int x = 0; x < cw; x++)
            {
                byte a = mask[y * cw + x];
                Assert.True(a is 0 or 255, $"{what}: mask {x},{y} is {a}");
                int at = ((cy * ch + y) * frame.Width + cx * cw + x) * 4;
                uint rgba = BitConverter.ToUInt32(frame.Rgba, at);
                uint expected = a == 255 ? ink ??= rgba : paper ??= rgba;
                Assert.True(expected == rgba, $"{what}: pixel {x},{y} (mask {a}) is {rgba:X8}, not {expected:X8}");
            }
        if (ink != null && paper != null) Assert.NotEqual(ink, paper);
    }
}
