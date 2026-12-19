using System.Diagnostics;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Graphics;
using TSharpVision.Drivers.SDL.Tests.Gpu.Styled;
using TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu;

/// <summary>
/// TV20e-2c on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>; <c>TSHARPVISION_SDLGPU_BACKEND=direct3d12|vulkan</c>):
/// the selected physical palette is applied exactly once to the whole composed frame. The oracle of every check is the
/// Default capture of the same frame run through the CPU reference transform (<see cref="GpuPhysicalPalette.TransformRgba"/>),
/// compared per pixel within <see cref="Tolerance"/>. A double application, an unmapped layer or a stale colour would
/// break that equality. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save <c>{backend}-e2c-{scene}-{palette}.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class GpuPhysicalPaletteNativeTests
{
    /// <summary>Per channel: float32 trilinear interpolation on the GPU vs the CPU reference, then UNORM rounding.</summary>
    private const int Tolerance = 1;

    private static readonly string[] Palettes = ["Amber", "Green", "Grayscale"];

    private readonly ITestOutputHelper _output;
    public GpuPhysicalPaletteNativeTests(ITestOutputHelper output) => _output = output;

    private static GpuPhysicalPalette P(string id) => GpuPhysicalPalette.All.Single(p => p.Id == id);

    private void Save(GpuFrameCapture c, string name)
    {
        string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        SavePng(Path.Combine(dir, $"{c.Backend}-e2c-{name}.png"), c.Width, c.Height, c.Rgba);
    }

    private static readonly (string Name, Func<StyledTheme?> Theme)[] Scenes =
    [
        ("classic", () => null),
        ("modern-light", () => StyledTheme.Light),
        ("modern-dark", () => StyledTheme.Dark),
        ("windows-31", () => PackagedThemes.Windows31),
        ("atari-st-gem", () => PackagedThemes.AtariStGem),
        ("acme-logo", () => StyledThemeCatalog.Discover(Path.Combine(StyledThemeEngineTests.RepositoryRoot(), "themes"))
            .Find("acme-example")!.Theme),
    ];

    private static GpuFrameCapture Shot(NativeThemeSession s, ModernDialogScene scene, StyledTheme? theme, GpuPhysicalPalette palette)
    {
        s.Renderer.PhysicalPalette = palette;
        if (theme != null) s.Renderer.StyledTheme = theme;
        GpuFrameCapture c = s.Capture(scene, styled: theme != null);
        Assert.Equal(theme != null, c.Styled);
        return c;
    }

    /// <summary>Max channel deviation of <paramref name="actual"/> from T(<paramref name="source"/>); alpha must be equal. Counts changed pixels.</summary>
    private static (int MaxDev, int Changed) CompareToReference(GpuFrameCapture source, GpuFrameCapture actual, GpuPhysicalPalette palette)
    {
        Assert.Equal(source.Width, actual.Width);
        Assert.Equal(source.Height, actual.Height);
        byte[] expected = (byte[])source.Rgba.Clone();
        palette.TransformRgba(expected);
        int max = 0, changed = 0;
        for (int i = 0; i < expected.Length; i += 4)
        {
            Assert.Equal(source.Rgba[i + 3], actual.Rgba[i + 3]);
            for (int k = 0; k < 3; k++) max = Math.Max(max, Math.Abs(expected[i + k] - actual.Rgba[i + k]));
            if (expected[i] != source.Rgba[i] || expected[i + 1] != source.Rgba[i + 1] || expected[i + 2] != source.Rgba[i + 2]) changed++;
        }
        return (max, changed);
    }

    // A pixel graphics layer: a fill in a non-VGA colour and a random image, over the top-left of the screen.
    private static PixelGraphicsFrame GraphicsLayer(int lw, int lh)
    {
        var store = new PixelGraphicsLayers();
        PixelImage image = PixelImage.Create(16, 8, px => { new Random(5).NextBytes(px); for (int i = 3; i < px.Length; i += 4) px[i] = 255; });
        store.Set(new object(), [new PixelRect(0, 0, 20 * lw, 4 * lh)],
            [GraphicsPrimitive.FillRect(lw, lh, 6 * lw, 2 * lh, 0x3366CCFF), GraphicsPrimitive.Image(0, 8 * lw, lh, 8 * lw, 2 * lh)],
            [image]);
        return store.Frame;
    }

    [NativeGpuFact]
    public void Every_layer_of_every_scene_is_transformed_once_against_the_cpu_reference()
    {
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new ModernDialogScene().Populate();
        r.GraphicsFrame = GraphicsLayer(r.Metrics.LogicalWidth, r.Metrics.LogicalHeight);
        foreach ((string name, Func<StyledTheme?> themeOf) in Scenes)
        {
            StyledTheme? theme = themeOf();
            GpuFrameCapture def = Shot(session, scene, theme, GpuPhysicalPalette.Default);
            Assert.Equal(GpuPaletteStageKind.None, r.PipelineForTesting!.LastPaletteStage);
            Save(def, $"{name}-Default");
            foreach (string id in Palettes)
            {
                GpuFrameCapture cap = Shot(session, scene, theme, P(id));
                Assert.Equal(GpuPaletteStageKind.FinalFrame, r.PipelineForTesting!.LastPaletteStage);
                (int max, int changed) = CompareToReference(def, cap, P(id));
                _output.WriteLine($"{cap.Backend} {name,-13} {id,-9} maxDev={max} changedPx={changed}/{cap.Width * cap.Height}");
                Assert.True(max <= Tolerance, $"{name} {id}: max deviation {max} from T(Default)");
                // Grayscale leaves already neutral pixels (GEM's black and white) unchanged; the phosphor palettes do not.
                Assert.True(id == "Grayscale" ? changed > 0 : changed > cap.Width * cap.Height / 2, $"{name} {id}: only {changed} pixels recoloured");
                Save(cap, $"{name}-{id}");
            }
        }
        r.GraphicsFrame = PixelGraphicsFrame.Empty;
        r.StyledEnabled = false;
    }

    [NativeGpuFact]
    public void Diagnostic_source_pixels_of_cells_graphics_and_styled_layers_map_to_the_transform_of_their_source_colour()
    {
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        int cw = r.CellWidth, ch = r.CellHeight, lw = r.Metrics.LogicalWidth, lh = r.Metrics.LogicalHeight;
        const uint cols = 20, rows = 4;
        // Full blocks in all 16 colours on row 0; spaces on all 16 backgrounds on row 1; graphics fill over row 2.
        var cells = new ScreenBuffer((ushort)cols, (ushort)rows);
        for (uint x = 0; x < cols; x++)
        {
            cells.SetChar(x, 0, new TScreenChar('█', (TColorAttr)(x % 16)));
            cells.SetChar(x, 1, new TScreenChar(' ', (TColorAttr)((x % 16) << 4)));
            cells.SetChar(x, 2, new TScreenChar(' ', (TColorAttr)0x07));
            cells.SetChar(x, 3, new TScreenChar(' ', (TColorAttr)0x07));
        }
        var store = new PixelGraphicsLayers();
        store.Set(new object(), [new PixelRect(0, 2 * lh, (int)cols * lw, lh)],
            [GraphicsPrimitive.FillRect(0, 2 * lh, (int)cols * lw, lh, 0x3366CCFF)], null);
        r.GraphicsFrame = store.Frame;
        r.StyledEnabled = false;
        foreach (string id in Palettes)
        {
            GpuPhysicalPalette p = P(id);
            r.PhysicalPalette = p;
            GpuFrameCapture c = session.CaptureCells(cells, cols, rows);
            for (int i = 0; i < 16; i++)
            {
                uint expected = p.Argb[i];
                AssertPixel(c, i * cw + cw / 2, ch / 2, expected, $"{id} glyph colour {i}");
                AssertPixel(c, i * cw + cw / 2, ch + ch / 2, expected, $"{id} background {i}");
                // Exactly once: the 1.2 entry run through the transform again would be a different colour.
                if ((p.TransformArgb(expected) & 0xFFFFFF) != (expected & 0xFFFFFF))
                    Assert.NotEqual(Rgb(p.TransformArgb(expected)), Px(c, i * cw + cw / 2, ch / 2));
            }
            AssertPixel(c, 5 * cw, 2 * ch + ch / 2, p.TransformArgb(0xFF3366CC), $"{id} graphics fill");
        }
        r.GraphicsFrame = PixelGraphicsFrame.Empty;
        r.PhysicalPalette = GpuPhysicalPalette.Default;
    }

    private static (byte, byte, byte) Rgb(uint argb) => ((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private static (byte, byte, byte) Px(GpuFrameCapture c, int x, int y)
    {
        int o = (y * c.Width + x) * 4;
        return (c.Rgba[o], c.Rgba[o + 1], c.Rgba[o + 2]);
    }

    private static void AssertPixel(GpuFrameCapture c, int x, int y, uint expectedArgb, string what)
    {
        var (r, g, b) = Px(c, x, y);
        var (er, eg, eb) = Rgb(expectedArgb);
        Assert.True(Math.Abs(r - er) <= Tolerance && Math.Abs(g - eg) <= Tolerance && Math.Abs(b - eb) <= Tolerance,
            $"{what}: ({r},{g},{b}) expected ({er},{eg},{eb})");
    }

    [NativeGpuFact]
    public void Runtime_switching_keeps_cells_state_and_snapshot_and_returns_to_identical_default_pixels()
    {
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new ModernDialogScene().Populate();
        foreach ((string name, Func<StyledTheme?> themeOf) in Scenes.Where(s => s.Name is "classic" or "modern-light" or "windows-31"))
        {
            StyledTheme? theme = themeOf();
            string inputBefore = scene.Name.Data;
            TView? focusBefore = scene.Dialog.current;
            byte[] cellsBefore = CellBytes(scene);
            GpuFrameCapture first = Shot(session, scene, theme, GpuPhysicalPalette.Default);
            var reference = Palettes.ToDictionary(id => id, id => Shot(session, scene, theme, P(id)));
            Shot(session, scene, theme, GpuPhysicalPalette.Default);
            // The owner's sequence: Default → Amber → Green → Grayscale → Default, each frame equal to a fresh one.
            foreach (string id in new[] { "Amber", "Green", "Grayscale" })
            {
                GpuFrameCapture cap = Shot(session, scene, theme, P(id));
                Assert.Equal(reference[id].Rgba, cap.Rgba);
            }
            GpuFrameCapture last = Shot(session, scene, theme, GpuPhysicalPalette.Default);
            Assert.Equal(first.Rgba, last.Rgba);
            Assert.Equal(GpuPaletteStageKind.None, r.PipelineForTesting!.LastPaletteStage);
            Assert.Equal(inputBefore, scene.Name.Data);
            Assert.Same(focusBefore, scene.Dialog.current);
            Assert.Equal(cellsBefore, CellBytes(scene));
            _output.WriteLine($"{first.Backend} {name}: switch cycle OK");
        }
        r.StyledEnabled = false;
    }

    private static byte[] CellBytes(ModernDialogScene scene)
    {
        var bytes = new List<byte>();
        for (uint y = 0; y < scene.Screen.Height; y++)
            for (uint x = 0; x < scene.Screen.Width; x++)
            {
                TScreenChar c = scene.Screen.GetChar(x, y);
                bytes.AddRange(BitConverter.GetBytes(c.Character));
                bytes.AddRange(BitConverter.GetBytes((ushort)c.Attr));
            }
        return bytes.ToArray();
    }

    [NativeGpuFact]
    public void Default_creates_no_palette_resources_and_the_stage_is_released_on_dispose()
    {
        int baseline = GpuPaletteStage.TotalLiveResources;
        using (var session = NativeThemeSession.Open())
        {
            using var scene = new ModernDialogScene().Populate();
            Shot(session, scene, null, GpuPhysicalPalette.Default);
            Shot(session, scene, StyledTheme.Light, GpuPhysicalPalette.Default);
            Assert.Null(session.Renderer.PipelineForTesting!.PaletteStageForTesting);
            Shot(session, scene, StyledTheme.Light, P("Amber"));
            GpuPaletteStage stage = session.Renderer.PipelineForTesting!.PaletteStageForTesting!;
            Assert.Equal(3, stage.LiveResources);    // pipeline, sampler, texture
            Shot(session, scene, StyledTheme.Light, P("Green"));
            Shot(session, scene, null, P("Grayscale"));
            Assert.Equal(3, stage.LiveResources);    // a resize replaces the texture, never adds one
            // Each Shot presents to the hidden window and rerenders at the capture size, so the texture follows two
            // viewport sizes here (as the post-effect texture does); an application window has one.
            _output.WriteLine($"palette texture creations over 3 present+capture pairs: {stage.TextureCreations}");
        }
        Assert.Equal(baseline, GpuPaletteStage.TotalLiveResources);
    }

    [NativeGpuFact]
    public void Effects_run_after_the_palette_in_the_declared_order()
    {
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new ModernDialogScene().Populate();
        float density = r.Metrics.Density;
        foreach (StyledTheme? theme in new[] { null, StyledTheme.Dark })
        {
            r.DisplayEffect = GpuDisplayEffect.Default;
            GpuFrameCapture plain = Shot(session, scene, theme, GpuPhysicalPalette.Default);
            foreach (string id in new[] { "Amber", "Green" })
            {
                GpuPhysicalPalette p = P(id);
                byte[] recoloured = (byte[])plain.Rgba.Clone();
                p.TransformRgba(recoloured);

                // Scanlines: palette, then the strips (drawn in the palette pass).
                r.DisplayEffect = GpuDisplayEffect.Scanlines;
                GpuFrameCapture lined = Shot(session, scene, theme, p);
                Assert.Equal(GpuDisplayEffect.Scanlines, lined.Effect);
                byte[] expectLined = (byte[])recoloured.Clone();
                GpuScanlineGeometry.Apply(expectLined, plain.Width, plain.Height, plain.Width * 4, density);
                int maxLined = MaxDev(expectLined, lined.Rgba);

                // Glow: palette, then the effect pass over the recoloured picture.
                r.DisplayEffect = GpuDisplayEffect.Glow;
                GpuFrameCapture glow = Shot(session, scene, theme, p);
                Assert.Equal(GpuDisplayEffect.Glow, glow.Effect);
                var expectGlow = new byte[recoloured.Length];
                GpuGlow.ApplyReference(recoloured, expectGlow, plain.Width, plain.Height, density);
                int maxGlow = MaxDev(expectGlow, glow.Rgba);

                _output.WriteLine($"{plain.Backend} {(theme == null ? "classic" : "modern-dark")} {id}: Scanlines maxDev={maxLined} Glow maxDev={maxGlow}");
                Assert.True(maxLined <= Tolerance + 1, $"Scanlines after {id}: {maxLined}");
                Assert.True(maxGlow <= 3, $"Glow after {id}: {maxGlow}");   // GpuPostProcessNativeTests tolerance 2, plus the palette's 1
                Save(lined, $"{(theme == null ? "classic" : "modern-dark")}-{id}-Scanlines");
                Save(glow, $"{(theme == null ? "classic" : "modern-dark")}-{id}-Glow");
            }
        }
        r.DisplayEffect = GpuDisplayEffect.Default;
        r.StyledEnabled = false;
    }

    private static int MaxDev(byte[] expected, byte[] actual)
    {
        int max = 0;
        for (int i = 0; i < expected.Length; i++)
            if (i % 4 != 3) max = Math.Max(max, Math.Abs(expected[i] - actual[i]));
        return max;
    }

    [NativeGpuFact]
    public void Double_density_frames_match_the_reference_too()
    {
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new ModernDialogScene(80, 25).Populate();   // 1440x800 at 2x: inside the capture limit
        r.RequestPixelDensity(2f);
        foreach (StyledTheme? theme in new[] { null, StyledTheme.Light, PackagedThemes.AtariStGem })
        {
            GpuFrameCapture def = Shot(session, scene, theme, GpuPhysicalPalette.Default);
            Assert.Equal(2f, r.Metrics.Density);
            GpuFrameCapture amber = Shot(session, scene, theme, P("Amber"));
            (int max, _) = CompareToReference(def, amber, P("Amber"));
            _output.WriteLine($"{def.Backend} 2x {(theme == null ? "classic" : "styled")} {def.Width}x{def.Height} maxDev={max}");
            Assert.True(max <= Tolerance);
        }
        r.StyledEnabled = false;
    }

    [NativeGpuFact]
    public void Unavailable_final_frame_pass_falls_back_to_the_1_2_cell_table_explicitly()
    {
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new ModernDialogScene().Populate();
        r.PipelineForTesting!.SimulatePaletteStageFailureForTesting = true;
        GpuFrameCapture def = Shot(session, scene, null, GpuPhysicalPalette.Default);
        GpuFrameCapture amber = Shot(session, scene, null, P("Amber"));
        Assert.Equal(GpuPaletteStageKind.CellTable, r.PipelineForTesting.LastPaletteStage);
        Assert.NotNull(r.PipelineForTesting.PaletteStageUnavailableReason);
        Assert.NotEqual(def.Rgba, amber.Rgba);   // the palette still shows on classic cells, as in 1.2
        r.PhysicalPalette = GpuPhysicalPalette.Default;
    }

    [NativeGpuFact]
    public void Cpu_composite_fallback_applies_the_same_transform_once_after_graphics_and_before_scanlines()
    {
        SDL3.SDL.SetHint(SDL3.SDL.Hints.QuitOnLastWindowClose, "0");
        Assert.True(SDL3.SDL.Init(SDL3.SDL.InitFlags.Video), SDL3.SDL.GetError());
        IntPtr window = SDL3.SDL.CreateWindow("TSV TV20e-2c cpu fallback", 320, 200, SDL3.SDL.WindowFlags.Hidden);
        var r = new SDLGpuRenderer(window, SDLGpuOptions.FromEnvironment()) { SimulatePipelineFailureForTesting = true };
        try
        {
            r.Initialize();
            Assert.False(r.ShaderPipelineActive);
            r.SetCursor(-1, -1, 0);
            r.StartRenderThread();
            const uint cols = 12, rows = 4;
            var cells = new ScreenBuffer((ushort)cols, (ushort)rows);
            for (uint y = 0; y < rows; y++)
                for (uint x = 0; x < cols; x++)
                    cells.SetChar(x, y, new TScreenChar(y % 2 == 0 ? 'A' : '█', (TColorAttr)(byte)((x % 8) << 4 | (x + y) % 16)));
            r.GraphicsFrame = GraphicsLayer(r.Metrics.LogicalWidth, r.Metrics.LogicalHeight);
            GpuFrameCapture Cap()
            {
                var pending = r.RequestCaptureForTesting((uint)(r.CellWidth * cols), (uint)(r.CellHeight * rows), TimeSpan.FromSeconds(10));
                r.Render(cells, 0, 0, cols, rows);
                Assert.True(pending.Wait(TimeSpan.FromSeconds(20)), "capture timed out");
                Assert.Equal("cpu-composite", pending.Result.Mode);
                return pending.Result;
            }
            r.PhysicalPalette = GpuPhysicalPalette.Default;
            GpuFrameCapture def = Cap();
            foreach (string id in Palettes)
            {
                r.PhysicalPalette = P(id);
                GpuFrameCapture cap = Cap();
                (int max, int changed) = CompareToReference(def, cap, P(id));
                Assert.Equal(0, max);   // the same CPU math: exact
                Assert.True(changed > 0);
                // Scanlines after the palette, exactly as on the shader path.
                r.DisplayEffect = GpuDisplayEffect.Scanlines;
                GpuFrameCapture lined = Cap();
                byte[] expected = (byte[])def.Rgba.Clone();
                P(id).TransformRgba(expected);
                GpuScanlineGeometry.Apply(expected, def.Width, def.Height, def.Width * 4, r.Metrics.Density);
                Assert.Equal(expected, lined.Rgba);
                r.DisplayEffect = GpuDisplayEffect.Default;
                _output.WriteLine($"{cap.Backend} cpu-composite {id}: exact, changedPx={changed}");
            }
        }
        finally
        {
            r.Dispose();
            SDL3.SDL.DestroyWindow(window);
            SDL3.SDL.Quit();
        }
    }

    [NativeGpuFact]
    public void Performance_of_the_palette_pass_is_reported()
    {
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new ModernDialogScene(100, 30).Populate();   // 1800x960 at 2x
        r.RequestPixelDensity(2f);
        foreach (StyledTheme? theme in new[] { null, StyledTheme.Light })
        {
            foreach (GpuPhysicalPalette p in new[] { GpuPhysicalPalette.Default, P("Amber") })
            {
                Shot(session, scene, theme, p);   // warm-up (lazy resources)
                const int n = 20;
                var sw = Stopwatch.StartNew();
                GpuFrameCapture last = null!;
                for (int i = 0; i < n; i++) last = Shot(session, scene, theme, p);
                sw.Stop();
                _output.WriteLine($"{last.Backend} {(theme == null ? "classic" : "modern-light")} {p.Id,-7} {last.Width}x{last.Height}: " +
                    $"capture round trip (record + GPU + readback) {sw.Elapsed.TotalMilliseconds / n:0.00} ms/frame");
            }
        }
        r.StyledEnabled = false;
    }
}
