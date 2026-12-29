using System.Runtime.InteropServices;
using TSharpVision.Config;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R1e.3a on real renderers (opt-in <see cref="NativeGpuFactAttribute"/>): the project-authored
/// <see cref="PixelFontFixture"/> as the base font of the SDL GPU renderer (the backend that
/// <c>TSHARPVISION_SDLGPU_BACKEND</c> selects: D3D12, Vulkan) and of the classic SDL_Renderer. The framebuffer is read
/// back and every text cell must be its glyph at whole factors: the ink colour exactly where the source bitmap is inked,
/// the paper colour elsewhere. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save <c>{backend}-r1e3-{name}.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class BaseFontR1e3NativeTests
{
    private readonly ITestOutputHelper _output;

    public BaseFontR1e3NativeTests(ITestOutputHelper output) => _output = output;

    private const string Text = "TSharpVision 0123 ~ ČšΩ€ ";
    private const uint Rows = 3;

    private static ScreenBuffer Screen()
    {
        var screen = new ScreenBuffer((ushort)Text.Length, (ushort)Rows);
        byte[] attrs = [0x1F, 0x70, 0x4E];
        for (uint row = 0; row < Rows; row++)
            for (int i = 0; i < Text.Length; i++)
                screen.SetChar((uint)i, row, new TScreenChar(Text[i], (TColorAttr)attrs[row]));
        return screen;
    }

    // The source bitmap at whole factors (the drawable cell is exactly native x factors).
    private static bool Inked(PixelFont font, char ch, int x, int y, int kx, int ky) => font.Bitmap(ch)![x / kx, y / ky];

    // Two colours only: the ink exactly where the glyph is inked.
    private static int VerifyCells(byte[] rgba, int width, int cw, int ch, PixelFont font, int kx, int ky, string what)
    {
        int verified = 0;
        for (int row = 0; row < Rows; row++)
            for (int col = 0; col < Text.Length; col++)
            {
                char c = Text[col];
                uint? ink = null, paper = null;
                for (int y = 0; y < ch; y++)
                    for (int x = 0; x < cw; x++)
                    {
                        int at = ((row * ch + y) * width + col * cw + x) * 4;
                        uint rgb = BitConverter.ToUInt32(rgba, at) & 0x00FFFFFF;
                        uint expected = Inked(font, c, x, y, kx, ky) ? ink ??= rgb : paper ??= rgb;
                        Assert.True(expected == rgb, $"{what} '{c}' at {col},{row} pixel {x},{y}: {rgb:X6}, not {expected:X6}");
                    }
                if (ink != null && paper != null) Assert.NotEqual(ink, paper);
                verified++;
            }
        return verified;
    }

    private static void Save(string backend, string name, int width, int height, byte[] rgba)
    {
        if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        Unicode.UnicodeTestText.SavePng(Path.Combine(directory, $"{backend}-r1e3-{name}.png"), width, height, rgba);
    }

    // ── SDL GPU ─────────────────────────────────────────────────────────

    [NativeGpuFact]
    public void Gpu_draws_a_bitmap_base_font_at_whole_factors()
    {
        using var files = new ThemeTestFiles();
        foreach ((int w, int h, int b, (int, int)? scale, float density) in new (int, int, int, (int, int)?, float)[]
                 {
                     (8, 16, 13, null, 1f), (8, 16, 13, null, 2f), (8, 8, 7, null, 1f), (8, 10, 8, (2, 3), 1f),
                     (6, 6, 5, null, 1.5f),
                 })
        {
            PixelFont font = PixelFontFixture.Of(w, h, b);
            string path = Path.Combine(files.Root, $"base{w}x{h}.tvf");
            File.WriteAllBytes(path, font.TvfBytes());

            SDL3.SDL.SetHint(SDL3.SDL.Hints.QuitOnLastWindowClose, "0");
            Assert.True(SDL3.SDL.Init(SDL3.SDL.InitFlags.Video), SDL3.SDL.GetError());
            IntPtr window = SDL3.SDL.CreateWindow("TSV R1e.3a native test", 640, 400, SDL3.SDL.WindowFlags.Hidden);
            Assert.True(window != IntPtr.Zero, SDL3.SDL.GetError());
            var r = new SDLGpuRenderer(window, SDLGpuOptions.FromEnvironment(), new SdlBaseFontOptions(path, 20, scale), FontFitMode.Condense);
            try
            {
                r.Initialize();
                Assert.True(r.ShaderPipelineActive);
                Assert.True(r.BaseFont.IsBitmap, r.BaseFont.Problem);
                r.SetCursor(-1, -1, 0);
                if (density != 1f) r.RequestPixelDensity(density);

                ScreenBuffer screen = Screen();
                GpuFrameCapture frame = Capture(r, screen);
                (int kx, int ky) = r.BaseFont.Grid!.Value.PixelFactors(density);
                string name = $"{w}x{h}-{kx}x{ky}";
                Save(frame.Backend, name, frame.Width, frame.Height, frame.Rgba);
                Assert.Equal((w * kx, h * ky), (r.CellWidth, r.CellHeight));
                int verified = VerifyCells(frame.Rgba, frame.Width, r.CellWidth, r.CellHeight, font, kx, ky, $"{frame.Backend} {name}");
                _output.WriteLine($"{frame.Backend} {name} at {density}x: cell {r.CellWidth}x{r.CellHeight}, {verified} cells verified");
            }
            finally
            {
                r.Dispose();
                SDL3.SDL.DestroyWindow(window);
                SDL3.SDL.Quit();
            }
        }
    }

    private static GpuFrameCapture Capture(SDLGpuRenderer r, ScreenBuffer screen)
    {
        uint cols = screen.Width, rows = screen.Height;
        Task<GpuFrameCapture> pending = r.RequestCaptureForTesting((uint)(r.CellWidth * cols), (uint)(r.CellHeight * rows),
            TimeSpan.FromSeconds(10));
        r.Render(screen, 0, 0, cols, rows);
        Assert.True(r.Completes(pending), "capture timed out");
        // A density change applies when the frame is drawn: capture again at the new size.
        return pending.Result.Width != r.CellWidth * cols ? Capture(r, screen) : pending.Result;
    }

    // ── Classic SDL_Renderer ────────────────────────────────────────────

    [NativeGpuFact]
    public void Classic_renderer_draws_a_bitmap_base_font_at_whole_factors()
    {
        using var files = new ThemeTestFiles();
        foreach ((int w, int h, int b, float density) in new[] { (8, 16, 13, 1f), (8, 8, 7, 1f), (8, 10, 8, 2f) })
        {
            PixelFont font = PixelFontFixture.Of(w, h, b);
            string path = Path.Combine(files.Root, $"base{w}x{h}.tvf");
            File.WriteAllBytes(path, font.TvfBytes());

            SDL3.SDL.SetHint(SDL3.SDL.Hints.QuitOnLastWindowClose, "0");
            Assert.True(SDL3.SDL.Init(SDL3.SDL.InitFlags.Video), SDL3.SDL.GetError());
            IntPtr window = SDL3.SDL.CreateWindow("TSV R1e.3a classic native test", 1280, 400, SDL3.SDL.WindowFlags.Hidden);
            Assert.True(window != IntPtr.Zero, SDL3.SDL.GetError());
            IntPtr handle = SDL3.SDL.CreateRenderer(window, null);
            Assert.True(handle != IntPtr.Zero, SDL3.SDL.GetError());
            SDLRenderer? r = null;
            try
            {
                r = new SDLRenderer(handle, new SdlBaseFontOptions(path, 20), FontFitMode.Condense, density);
                Assert.True(r.BaseFont.IsBitmap, r.BaseFont.Problem);
                r.SetCursor(-1, -1, 0);
                (int kx, int ky) = r.BaseFont.Grid!.Value.PixelFactors(density);
                Assert.Equal((w * kx, h * ky), (r.CellWidth, r.CellHeight));

                ScreenBuffer screen = Screen();
                (int width, int height, byte[] rgba)? read = null;
                r.BeforePresentForTesting = h2 => read = ReadBack(h2);
                r.Render(screen, 0, 0, screen.Width, screen.Height);
                Assert.NotNull(read);
                string backend = "classic-" + (SDL3.SDL.GetRendererName(handle) ?? "unknown");
                string name = $"{w}x{h}-{kx}x{ky}";
                Save(backend, name, read.Value.width, read.Value.height, read.Value.rgba);
                int verified = VerifyCells(read.Value.rgba, read.Value.width, r.CellWidth, r.CellHeight, font, kx, ky, $"{backend} {name}");
                _output.WriteLine($"{backend} {name} at {density}x: cell {r.CellWidth}x{r.CellHeight}, {verified} cells verified");
            }
            finally
            {
                r?.Dispose();
                SDL3.SDL.DestroyRenderer(handle);
                SDL3.SDL.DestroyWindow(window);
                SDL3.SDL.Quit();
            }
        }
    }

    private static (int, int, byte[]) ReadBack(IntPtr handle)
    {
        IntPtr surface = SDL3.SDL.RenderReadPixels(handle, null);
        Assert.True(surface != IntPtr.Zero, SDL3.SDL.GetError());
        try
        {
            IntPtr converted = SDL3.SDL.ConvertSurface(surface, SDL3.SDL.PixelFormat.ABGR8888);
            Assert.True(converted != IntPtr.Zero, SDL3.SDL.GetError());
            try
            {
                var s = Marshal.PtrToStructure<SDL3.SDL.Surface>(converted);
                var rgba = new byte[s.Width * s.Height * 4];
                for (int y = 0; y < s.Height; y++) Marshal.Copy(s.Pixels + y * s.Pitch, rgba, y * s.Width * 4, s.Width * 4);
                return (s.Width, s.Height, rgba);
            }
            finally { SDL3.SDL.DestroySurface(converted); }
        }
        finally { SDL3.SDL.DestroySurface(surface); }
    }
}
