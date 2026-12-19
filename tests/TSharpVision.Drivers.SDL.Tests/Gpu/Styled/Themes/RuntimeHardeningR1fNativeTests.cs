using System.Diagnostics;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R1f.1 on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>, the backend from
/// <c>TSHARPVISION_SDLGPU_BACKEND</c>): a styled failure after a font-owned grid draws classic cells, and giving the
/// base cell back (what the driver does, <see cref="SDLGpuDriver.ServiceGridState"/>) restores the classic base frame
/// byte for byte, repeatedly; a pixel-face check answers in the call, and once the renderer is closed it says so
/// without touching SDL_ttf.
/// </summary>
[Collection("SDL initialization")]
public sealed class RuntimeHardeningR1fNativeTests
{
    private readonly ITestOutputHelper _output;

    public RuntimeHardeningR1fNativeTests(ITestOutputHelper output) => _output = output;

    private static StyledTheme Theme(string? font) => StyledTheme.Light with
    {
        CellFace = font == null ? null : new StyledCellFace(font),
        Typography = StyledTheme.Light.Typography with
        {
            CellGrid = font == null ? StyledCellGrid.Base : StyledCellGrid.Font,
            PixelScaling = StyledPixelScaling.Uniform,
        },
    };

    [NativeGpuFact]
    public void A_styled_failure_after_a_font_grid_returns_to_the_classic_base_frame()
    {
        using var files = new ThemeTestFiles();
        string path = Path.Combine(files.Root, "cell8x10.tvf");
        File.WriteAllBytes(path, PixelFontFixture.Of(8, 10, 8).TvfBytes());
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new GraphicGlyphsR1e1Scene();
        (int bw, int bh) = r.BaseLogicalCell;
        SdlBitmapGrid grid = SdlBitmapGrid.Nearest(8, 10, 8, bw, bh, independent: false);

        GpuFrameCapture classicBase = session.Capture(scene.Root, styled: false);
        var previous = Console.Error;
        using var stderr = new StringWriter();
        Console.SetError(stderr);
        TerminalGpuPipeline.SimulateStyledFailureForTesting = true;
        try
        {
            for (int round = 0; round < 3; round++)
            {
                r.RequestGrid(grid);
                r.StyledTheme = Theme(path);
                GpuFrameCapture failed = session.Capture(scene.Root, styled: true);
                Assert.False(failed.Styled);
                Assert.False(r.StyledAvailable);
                Assert.Equal(grid, r.ActiveGridForTesting);       // the stale theme geometry the driver gives back

                r.RequestGrid(null);                               // the driver's ApplyThemeGrid after the failure
                GpuFrameCapture back = session.Capture(scene.Root, styled: true);
                Assert.False(back.Styled);
                Assert.Null(r.ActiveGridForTesting);
                Assert.Equal((classicBase.Width, classicBase.Height), (back.Width, back.Height));
                Assert.True(classicBase.Rgba.AsSpan().SequenceEqual(back.Rgba), $"round {round}: not the classic base frame");
            }
        }
        finally
        {
            TerminalGpuPipeline.SimulateStyledFailureForTesting = false;
            Console.SetError(previous);
        }
        _output.WriteLine($"3 failure rounds: grid rebuilds {r.GridRebuilds}");
    }

    [NativeGpuFact]
    public void A_pixel_face_check_answers_in_the_call_and_after_the_renderer_is_closed()
    {
        PixelFont pixel = PixelFontFixture.Of(8, 8, 7);
        SDLGpuRenderer closed;
        using (var session = NativeThemeSession.Open())
        {
            closed = session.Renderer;
            var sw = Stopwatch.StartNew();
            Assert.Equal((7, (string?)null), closed.CheckPixelFace(pixel.TtfBytes(), 8, 8));
            _output.WriteLine($"pixel-face check: {sw.Elapsed.TotalMilliseconds:0.0} ms");
            // From another thread it is refused before SDL_ttf is touched, and the owner can still use it.
            var thread = new Thread(() => Assert.Throws<InvalidOperationException>(() => closed.CheckPixelFace(pixel.TtfBytes(), 8, 8)));
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
            Assert.Equal((7, (string?)null), closed.CheckPixelFace(pixel.TtfBytes(), 8, 8));
        }
        Assert.Equal((0, SDLGpuRenderer.PixelFaceCheckClosed), closed.CheckPixelFace(pixel.TtfBytes(), 8, 8));
    }
}
