using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled;

/// <summary>
/// TV20c-2 CP3 on the real GPU (opt-in, <see cref="NativeGpuFactAttribute"/>; run once per backend with
/// <c>TSHARPVISION_SDLGPU_BACKEND=direct3d12|vulkan</c>). A real dialog (NullDriver program, real controls) is captured
/// into a semantic scene; the production renderer renders its cells classic and styled and the capture seam reads both
/// back. Set <c>TSV_STYLED_CAPTURE_DIR</c> to also save the PNGs.
/// </summary>
[Collection("SDL initialization")]
public sealed class StyledNativeTests
{
    private readonly ITestOutputHelper _output;
    public StyledNativeTests(ITestOutputHelper output) => _output = output;

    private sealed class Session : IDisposable
    {
        public IntPtr Window;
        public SDLGpuRenderer Renderer = null!;

        public static Session Open()
        {
            SDL3.SDL.SetHint(SDL3.SDL.Hints.QuitOnLastWindowClose, "0");
            Assert.True(SDL3.SDL.Init(SDL3.SDL.InitFlags.Video), SDL3.SDL.GetError());
            var s = new Session();
            s.Window = SDL3.SDL.CreateWindow("TSV styled native test", 640, 400, SDL3.SDL.WindowFlags.Hidden);
            Assert.True(s.Window != IntPtr.Zero, SDL3.SDL.GetError());
            s.Renderer = new SDLGpuRenderer(s.Window, SDLGpuOptions.FromEnvironment());
            s.Renderer.Initialize();
            Assert.True(s.Renderer.ShaderPipelineActive);
            s.Renderer.SetCursor(-1, -1, 0);
            s.Renderer.StartRenderThread();
            return s;
        }

        public GpuFrameCapture Capture(ScreenBuffer screen, uint cols, uint rows, SdlCellMetrics? metrics = null)
        {
            int cw = metrics?.PixelWidth ?? Renderer.CellWidth, ch = metrics?.PixelHeight ?? Renderer.CellHeight;
            var pending = Renderer.RequestCaptureForTesting((uint)(cw * cols), (uint)(ch * rows), TimeSpan.FromSeconds(10));
            Renderer.Render(screen, 0, 0, cols, rows);
            Assert.True(pending.Wait(TimeSpan.FromSeconds(20)), "capture timed out");
            return pending.Result;
        }

        public void Dispose()
        {
            Renderer?.Dispose();
            if (Window != IntPtr.Zero) SDL3.SDL.DestroyWindow(Window);
            SDL3.SDL.Quit();
        }
    }

    private static (byte R, byte G, byte B) Px(GpuFrameCapture c, int x, int y)
    {
        int o = (y * c.Width + x) * 4;
        return (c.Rgba[o], c.Rgba[o + 1], c.Rgba[o + 2]);
    }

    private static (byte, byte, byte) Rgb(uint rgba) => ((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8));

    private void Save(GpuFrameCapture c, string name)
    {
        string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
        _output.WriteLine($"{name}: backend={c.Backend} format={c.NativeFormat} mode={c.Mode} styled={c.Styled} {c.Width}x{c.Height}");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, $"{c.Backend}-{name}.png");
        SavePng(path, c.Width, c.Height, c.Rgba);
        _output.WriteLine($"saved {path}");
    }

    // A classic pixel blended from vgaBg towards vgaFg, redone between themeBg and themeFg with the same coverage.
    private static (byte R, byte G, byte B) Recolour((byte R, byte G, byte B) p, uint vgaBg, uint vgaFg, uint themeBg, uint themeFg)
    {
        static int Ch(uint c, int shift) => (int)(c >> shift) & 0xFF;
        int best = 16, span = 0;
        foreach (int s in new[] { 16, 8, 0 })
            if (Math.Abs(Ch(vgaFg, s) - Ch(vgaBg, s)) > Math.Abs(span)) { best = s; span = Ch(vgaFg, s) - Ch(vgaBg, s); }
        int v = best == 16 ? p.R : best == 8 ? p.G : p.B;
        double a = span == 0 ? 0 : Math.Clamp((v - Ch(vgaBg, best)) / (double)span, 0, 1);
        byte Mix(int s) => (byte)Math.Round(Ch(themeBg, s) + a * (Ch(themeFg, s) - Ch(themeBg, s)));
        return (Mix(16), Mix(8), Mix(0));
    }
    private static ScreenBuffer Copy(ScreenBuffer s)
    {
        var copy = new ScreenBuffer((ushort)s.Width, (ushort)s.Height);
        for (uint y = 0; y < s.Height; y++)
            for (uint x = 0; x < s.Width; x++) copy.SetChar(x, y, s.GetChar(x, y));
        return copy;
    }

    [NativeGpuFact]
    public void Styled_scene_uses_the_underlay_rounded_primitives_and_suppresses_replaced_cells_classic_stays_unchanged()
    {
        using var scene = new StyledTestScene().Populate();
        using var session = Session.Open();
        SDLGpuRenderer r = session.Renderer;
        uint cols = scene.Screen.Width, rows = scene.Screen.Height;
        ScreenBuffer cells = Copy(scene.Screen);
        SemanticSnapshot snapshot = SemanticCapture.BuilderFor(scene.App).Capture(scene.App, ScreenGeneration.Current);
        int cw = r.CellWidth, ch = r.CellHeight;

        GpuFrameCapture classic = session.Capture(cells, cols, rows);
        Assert.False(classic.Styled);
        Assert.False(r.PipelineForTesting!.StyledPipelineCreated);       // classic creates nothing
        Save(classic, "classic");

        r.StyledEnabled = true;
        r.SceneFrame = snapshot;
        GpuFrameCapture styled = session.Capture(cells, cols, rows);
        Assert.True(styled.Styled, r.StyledUnavailableReason ?? "not styled");
        Assert.Null(r.StyledUnavailableReason);
        Assert.True(r.PipelineForTesting.StyledPipelineCreated);
        Save(styled, "styled");
        TerminalGpuPipeline p = r.PipelineForTesting;
        _output.WriteLine($"underlay={p.LastStyledUnderlayCount} overlay={p.LastStyledOverlayCount} build={p.LastStyledBuild.TotalMicroseconds:F1}us");
        Assert.NotEqual(classic.Rgba, styled.Rgba);

        // Model ownership and the styled frame mask of this frame.
        var owners = new int[cols * rows];
        CellTreatmentMask.BuildModel(snapshot, new byte[owners.Length], owners);
        byte[] mask = p.LastStyledMaskForTesting.ToArray();
        var shadowCells = new HashSet<(int, int)>();
        foreach (SemanticNode n in snapshot.Nodes)
            foreach (CellRect sr in snapshot.ShadowOf(n))
                for (int y = sr.Y; y < sr.Bottom; y++) for (int x = sr.X; x < sr.Right; x++) shadowCells.Add((x, y));
        // TV20d: a window's soft shadow is an overlay over the lower cells around it (its spread reaches beyond the
        // classic shadow cells, and darkens Keep cells below it too, like any lower content).
        foreach (StyledShapeInstance i in p.StyledCpuForTesting.Batch.Overlay)
            if (i.ShapeKind == StyledShapeKind.Shadow)
                for (int y = (int)i.ClipY0 / ch; y < (int)i.ClipY1 / ch; y++)
                    for (int x = (int)i.ClipX0 / cw; x < (int)i.ClipX1 / cw; x++) shadowCells.Add((x, y));

        // 1. Desktop background cells (classic: the ░ pattern) are one flat styled colour: the shade glyph is suppressed.
        var desktop = Rgb(StyledTheme.Light.Desktop);
        int flatCells = 0;
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
            {
                int o = owners[y * cols + x];
                if (o < 0 || snapshot.Nodes[o].Role != SemanticRole.Background || shadowCells.Contains((x, y))) continue;
                for (int py = 0; py < ch; py++)
                    for (int px = 0; px < cw; px++)
                        Assert.True(Px(styled, x * cw + px, y * ch + py) == desktop, $"background cell {x},{y} pixel {px},{py}");
                flatCells++;
            }
        Assert.True(flatCells > 100, $"{flatCells} background cells checked");

        // 2. Keep cells (the custom view) are the classic cells recoloured by the theme's cell palette (TV20e-6a-1): the
        //    styled scene never covers them, the glyph coverage is the classic one, and each pixel is the classic blend
        //    of the cell's ink over its background redone with the theme's colours for the same indices.
        int keepCells = 0;
        ReadOnlySpan<uint> vga = GpuPhysicalPalette.Default.ArgbSpan, themed = StyledTheme.Light.CellPalette.ArgbSpan;
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
            {
                if (mask[y * cols + x] != CellTreatmentMask.Keep || shadowCells.Contains((x, y))) continue;
                byte attr = (byte)cells.GetChar((uint)x, (uint)y).Attr;
                for (int py = 0; py < ch; py++)
                    for (int px = 0; px < cw; px++)
                    {
                        var expected = Recolour(Px(classic, x * cw + px, y * ch + py), vga[attr >> 4 & 15], vga[attr & 15],
                            themed[attr >> 4 & 15], themed[attr & 15]);
                        var actual = Px(styled, x * cw + px, y * ch + py);
                        Assert.True(Math.Abs(expected.R - actual.R) <= 3 && Math.Abs(expected.G - actual.G) <= 3 && Math.Abs(expected.B - actual.B) <= 3,
                            $"Keep cell {x},{y} at {px},{py}: {actual}, expected the classic pixel in theme colours {expected}");
                    }
                keepCells++;
            }
        // The custom view (20 cells) less the column the overlapping window's soft shadow reaches (TV20d).
        Assert.True(keepCells >= 16, $"{keepCells} Keep cells");

        // 3. No bleed: blanking every Replace cell's glyph and colour changes nothing in the styled frame.
        ScreenBuffer blanked = Copy(cells);
        for (int i = 0; i < mask.Length; i++)
            if (mask[i] == CellTreatmentMask.Replace)
                blanked.SetChar((uint)(i % cols), (uint)(i / cols), new TScreenChar(' ', (TColorAttr)0x00));
        GpuFrameCapture styledBlank = session.Capture(blanked, cols, rows);
        Assert.True(styledBlank.Styled);
        Assert.Equal(styled.Rgba, styledBlank.Rgba);

        // 4. Anti-aliased rounded panel: the dialog's top-left corner cell holds blended pixels (neither desktop nor panel).
        SemanticNode dialog = snapshot.Nodes.ToArray().First(n => n.Role == SemanticRole.Dialog);
        var panel = Rgb(StyledTheme.Light.Panel);
        var border = Rgb(StyledTheme.Light.PanelBorder);
        int blended = 0;
        for (int py = 0; py < ch; py++)
            for (int px = 0; px < cw; px++)
            {
                var c = Px(styled, dialog.Bounds.X * cw + px, dialog.Bounds.Y * ch + py);
                if (c != desktop && c != panel && c != border && c != Rgb(StyledTheme.Light.TitleActive)) blended++;
            }
        Assert.True(blended > 0, "no anti-aliased pixel in the rounded corner");

        // 5. Theme switch rebuilds the scene's instances; classic again equals the first classic frame exactly.
        r.StyledTheme = StyledTheme.Dark;
        GpuFrameCapture warm = session.Capture(cells, cols, rows);
        Save(warm, "styled-alt");
        Assert.True(Px(warm, 0, ch * 2) == Rgb(StyledTheme.Dark.Desktop) || owners[2 * cols] < 0
            || snapshot.Nodes[owners[2 * cols]].Role != SemanticRole.Background);
        r.StyledEnabled = false;
        GpuFrameCapture classicAgain = session.Capture(cells, cols, rows);
        Assert.False(classicAgain.Styled);
        Assert.Equal(classic.Rgba, classicAgain.Rgba);

        // 6. A stale scene (generation moved) renders the whole frame classic.
        r.StyledEnabled = true;
        r.StyledTheme = StyledTheme.Light;
        ScreenGeneration.Advance();
        GpuFrameCapture stale = session.Capture(cells, cols, rows);
        Assert.False(stale.Styled);
        Assert.Equal(classic.Rgba, stale.Rgba);
        Assert.Equal(StyledPinResult.GenerationMismatch, r.LastPinResult);
    }

    [NativeGpuFact]
    public void Styled_scene_follows_a_density_change()
    {
        using var scene = new StyledTestScene().Populate();
        using var session = Session.Open();
        SDLGpuRenderer r = session.Renderer;
        uint cols = scene.Screen.Width, rows = scene.Screen.Height;
        SemanticSnapshot snapshot = SemanticCapture.BuilderFor(scene.App).Capture(scene.App, ScreenGeneration.Current);
        SdlCellMetrics next = r.RequestPixelDensity(2f);
        r.StyledEnabled = true;
        r.SceneFrame = snapshot;
        GpuFrameCapture styled = session.Capture(Copy(scene.Screen), cols, rows, next);
        Save(styled, "styled-2x");
        Assert.True(styled.Styled);
        Assert.Equal(next.PixelWidth, r.CellWidth);
        var owners = new int[cols * rows];
        CellTreatmentMask.BuildModel(snapshot, new byte[owners.Length], owners);
        // The top-left background cell (row 1, below the menu line) is flat desktop at 2x too.
        int bgCell = Enumerable.Range(0, owners.Length).First(i => owners[i] >= 0 && snapshot.Nodes[owners[i]].Role == SemanticRole.Background);
        int bx = bgCell % (int)cols, by = bgCell / (int)cols;
        for (int py = 0; py < next.PixelHeight; py++)
            for (int px = 0; px < next.PixelWidth; px++)
                Assert.True(Px(styled, bx * next.PixelWidth + px, by * next.PixelHeight + py) == Rgb(StyledTheme.Light.Desktop));
    }

    [NativeGpuFact]
    public void Unavailable_styled_pipeline_renders_classic_says_so_once_and_stops_wanting_scenes()
    {
        using var scene = new StyledTestScene().Populate();
        using var session = Session.Open();
        SDLGpuRenderer r = session.Renderer;
        uint cols = scene.Screen.Width, rows = scene.Screen.Height;
        ScreenBuffer cells = Copy(scene.Screen);
        GpuFrameCapture classic = session.Capture(cells, cols, rows);

        var previous = Console.Error;
        using var stderr = new StringWriter();
        Console.SetError(stderr);
        TerminalGpuPipeline.SimulateStyledFailureForTesting = true;
        GpuFrameCapture first, second;
        try
        {
            r.StyledEnabled = true;
            r.SceneFrame = SemanticCapture.BuilderFor(scene.App).Capture(scene.App, ScreenGeneration.Current);
            first = session.Capture(cells, cols, rows);
            second = session.Capture(cells, cols, rows);
        }
        finally
        {
            TerminalGpuPipeline.SimulateStyledFailureForTesting = false;
            Console.SetError(previous);
        }
        Assert.False(first.Styled);
        Assert.Equal(classic.Rgba, first.Rgba);
        Assert.Equal(classic.Rgba, second.Rgba);
        Assert.NotNull(r.StyledUnavailableReason);
        Assert.False(r.StyledAvailable);
        Assert.True(r.ShaderPipelineActive);                       // never a GPU → SDL_Renderer fallback
        string log = stderr.ToString();
        int idx = log.IndexOf("Styled rendering unavailable", StringComparison.Ordinal);
        Assert.True(idx >= 0, log);
        Assert.Equal(-1, log.IndexOf("Styled rendering unavailable", idx + 1, StringComparison.Ordinal));
    }
}
