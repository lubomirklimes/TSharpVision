using System.Diagnostics;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-1 on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>; run per backend with
/// <c>TSHARPVISION_SDLGPU_BACKEND=direct3d12|vulkan</c>): the production renderer draws the TV20d dialog in classic,
/// modern-light, modern-dark, the brand fixture (brand colours, Verdana UI font, logo) and the square/bevel
/// fixture, switching at runtime on one renderer. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save
/// <c>{backend}-e1-{state}-{theme}.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class StyledThemeNativeTests
{
    private readonly ITestOutputHelper _output;
    public StyledThemeNativeTests(ITestOutputHelper output) => _output = output;

    private sealed class Session : IDisposable
    {
        public IntPtr Window;
        public SDLGpuRenderer Renderer = null!;

        public static Session Open()
        {
            SDL3.SDL.SetHint(SDL3.SDL.Hints.QuitOnLastWindowClose, "0");
            Assert.True(SDL3.SDL.Init(SDL3.SDL.InitFlags.Video), SDL3.SDL.GetError());
            var s = new Session();
            s.Window = SDL3.SDL.CreateWindow("TSV TV20e-1 native test", 640, 400, SDL3.SDL.WindowFlags.Hidden);
            Assert.True(s.Window != IntPtr.Zero, SDL3.SDL.GetError());
            s.Renderer = new SDLGpuRenderer(s.Window, SDLGpuOptions.FromEnvironment());
            s.Renderer.Initialize();
            Assert.True(s.Renderer.ShaderPipelineActive);
            s.Renderer.SetCursor(-1, -1, 0);
            return s;
        }

        public Task<GpuFrameCapture> Start(uint cols, uint rows) =>
            Renderer.RequestCaptureForTesting((uint)(Renderer.CellWidth * cols), (uint)(Renderer.CellHeight * rows), TimeSpan.FromSeconds(10));

        public GpuFrameCapture Capture(ScreenBuffer screen, uint cols, uint rows)
        {
            Task<GpuFrameCapture> pending = Start(cols, rows);
            Renderer.Render(screen, 0, 0, cols, rows);
            Assert.True(Renderer.Completes(pending), "capture timed out");
            return pending.Result;
        }

        public void Dispose()
        {
            Renderer?.Dispose();
            if (Window != IntPtr.Zero) SDL3.SDL.DestroyWindow(Window);
            SDL3.SDL.Quit();
        }
    }

    private static ScreenBuffer Copy(ScreenBuffer s)
    {
        var copy = new ScreenBuffer((ushort)s.Width, (ushort)s.Height);
        for (uint y = 0; y < s.Height; y++)
            for (uint x = 0; x < s.Width; x++) copy.SetChar(x, y, s.GetChar(x, y));
        return copy;
    }

    private void Save(GpuFrameCapture c, string name)
    {
        string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
        _output.WriteLine($"{name}: backend={c.Backend} styled={c.Styled} {c.Width}x{c.Height}");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        SavePng(Path.Combine(dir, $"{c.Backend}-e1-{name}.png"), c.Width, c.Height, c.Rgba);
    }

    private static int CountNear(GpuFrameCapture c, int x0, int y0, int x1, int y1, (int R, int G, int B) color, int tolerance)
    {
        int n = 0;
        for (int y = Math.Max(0, y0); y < Math.Min(c.Height, y1); y++)
            for (int x = Math.Max(0, x0); x < Math.Min(c.Width, x1); x++)
            {
                int i = (y * c.Width + x) * 4;
                if (Math.Abs(c.Rgba[i] - color.R) + Math.Abs(c.Rgba[i + 1] - color.G) + Math.Abs(c.Rgba[i + 2] - color.B) <= tolerance) n++;
            }
        return n;
    }

    [NativeGpuFact]
    public void Runtime_theme_switching_renders_built_in_external_and_fixture_themes_with_correct_resource_lifetimes()
    {
        StyledThemeCatalog catalog = StyledThemeCatalog.Discover(PackagedThemes.Directory);
        StyledTheme acme = catalog.Find("fixture-brand")!.Theme!;
        StyledTheme fixture = catalog.Find("square-bevel-fixture")!.Theme!;

        using var scene = new ModernDialogScene().Populate();
        using var session = Session.Open();
        SDLGpuRenderer r = session.Renderer;
        uint cols = scene.Screen.Width, rows = scene.Screen.Height;
        ScreenBuffer cells = Copy(scene.Screen);
        (int cx, int cy, ushort ct) = scene.Caret();
        r.SetCursor(cx, cy, ct);
        SemanticSnapshot snapshot = scene.Capture();
        int cw = r.CellWidth, ch = r.CellHeight;

        r.StyledEnabled = false;
        GpuFrameCapture classicBefore = session.Capture(cells, cols, rows);
        Assert.False(classicBefore.Styled);
        Save(classicBefore, "default-classic");

        r.StyledEnabled = true;
        r.SceneFrame = snapshot;
        var shots = new Dictionary<string, GpuFrameCapture>();
        var timings = new List<string>();
        var uiFonts = new Dictionary<string, string>();
        foreach ((string name, StyledTheme theme) in new[]
                 { ("modern-light", StyledTheme.Light), ("modern-dark", StyledTheme.Dark), ("fixture-brand", acme), ("square-bevel-fixture", fixture) })
        {
            int fontResets = r.PipelineForTesting!.StyledTextResetsForFonts;
            int rebuilds = r.UiTypographyRebuilds;
            r.StyledTheme = theme;
            var sw = Stopwatch.StartNew();
            GpuFrameCapture cap = session.Capture(cells, cols, rows);
            sw.Stop();
            Assert.True(cap.Styled, r.StyledUnavailableReason ?? "not styled");
            TerminalGpuPipeline p = r.PipelineForTesting!;
            timings.Add($"{name}: switch+frame {sw.Elapsed.TotalMilliseconds:F1} ms, build {p.LastStyledBuild.TotalMicroseconds:F0} us, " +
                $"fontRebuilds +{r.UiTypographyRebuilds - rebuilds}, atlasResets +{p.StyledTextResetsForFonts - fontResets}, " +
                $"logoQuads {p.LastStyledLogoQuads}, ui={Path.GetFileName(r.UiTextForTesting?.RegularPath)}");
            shots[name] = cap;
            uiFonts[name] = Path.GetFileName(r.UiTextForTesting?.RegularPath) ?? "";
            Save(cap, $"default-{name}");
        }
        timings.ForEach(_output.WriteLine);

        // Every theme is visibly different, and the shipped logo is drawn (the brand plum in the desktop's bottom-right area).
        string[] names = shots.Keys.ToArray();
        for (int i = 0; i < names.Length; i++)
            for (int j = i + 1; j < names.Length; j++) Assert.NotEqual(shots[names[i]].Rgba, shots[names[j]].Rgba);
        GpuFrameCapture a = shots["fixture-brand"];
        // Logo plum #7C2E6B at 90 % opacity over the brand desktop #E7DCE4 ≈ (135, 63, 119).
        (int, int, int) logoPlum = (135, 63, 119);
        Assert.True(CountNear(a, a.Width - 30 * cw, a.Height - 9 * ch, a.Width, a.Height - ch, logoPlum, 12) > 50, "brand logo plum not found");
        Assert.Equal(0, CountNear(shots["modern-light"], a.Width - 30 * cw, a.Height - 9 * ch, a.Width, a.Height - ch, logoPlum, 12));
        Assert.Equal(1, r.PipelineForTesting!.LogoTexturesCreated);
        if (StyledThemePaths.FindSystemFont("verdana.ttf") != null)
            Assert.Equal("verdana.ttf", uiFonts["fixture-brand"], ignoreCase: true);           // the theme's system font
        Assert.Equal(uiFonts["modern-light"], uiFonts["square-bevel-fixture"]);           // back to the system UI font

        // Back to modern-light: the same pixels as the first modern-light frame (no residue of fonts, logo, geometry).
        r.StyledTheme = StyledTheme.Light;
        GpuFrameCapture lightAgain = session.Capture(cells, cols, rows);
        Assert.Equal(shots["modern-light"].Rgba, lightAgain.Rgba);
        // A colour-only switch (light → dark) never resets the text atlas.
        int resets = r.PipelineForTesting!.StyledTextResetsForFonts;
        r.StyledTheme = StyledTheme.Dark;
        Assert.Equal(shots["modern-dark"].Rgba, session.Capture(cells, cols, rows).Rgba);
        Assert.Equal(resets, r.PipelineForTesting!.StyledTextResetsForFonts);

        // TV20-R2b (R2A-N08): leaving the brand theme for themes without a logo released its texture; the brand theme again creates one.
        Assert.False(r.PipelineForTesting!.LogoResident);
        Assert.Equal(1, r.PipelineForTesting!.LogoTexturesReleased);
        r.StyledTheme = acme;
        Assert.Equal(a.Rgba, session.Capture(cells, cols, rows).Rgba);
        Assert.Equal(2, r.PipelineForTesting!.LogoTexturesCreated);

        // Re-applying the brand theme (an equal theme from a fresh reload) while it is active reuses the logo texture.
        StyledTheme reloaded = StyledThemeCatalog.Discover(PackagedThemes.Directory).Find("fixture-brand")!.Theme!;
        Assert.Equal(acme, reloaded);
        r.StyledTheme = reloaded;
        Assert.Equal(a.Rgba, session.Capture(cells, cols, rows).Rgba);
        Assert.Equal(2, r.PipelineForTesting!.LogoTexturesCreated);

        // Switch mid-present: the frame keeps the theme pinned at submit, the next one gets the new theme.
        r.StyledTheme = fixture;
        Task<GpuFrameCapture> pending = session.Start(cols, rows);
        r.Render(cells, 0, 0, cols, rows);
        r.StyledTheme = StyledTheme.Dark;                          // after the submit, before the frame is drawn
        Assert.True(session.Renderer.Completes(pending));
        Assert.Equal(shots["square-bevel-fixture"].Rgba, pending.Result.Rgba);

        // Classic after the whole cycle: byte-identical to classic before it.
        r.StyledEnabled = false;
        GpuFrameCapture classicAfter = session.Capture(cells, cols, rows);
        Assert.Equal(classicBefore.Rgba, classicAfter.Rgba);

        // Interaction states for owner review: menu open and a pressed button, per theme.
        r.StyledEnabled = true;
        scene.Ok.DrawState(true);
        TPoint cancel = scene.Cancel.MakeGlobal(new TPoint(4, 0));
        r.SetStyledHover(cancel.x, cancel.y);
        CaptureThemes(session, scene, "pressed-hover", acme, fixture);
        scene.Ok.DrawState(false);
        r.SetStyledHover(-1, -1);
        scene.OpenFileMenu();
        CaptureThemes(session, scene, "menu", acme, fixture);
        r.StyledEnabled = false;
    }

    private void CaptureThemes(Session session, ModernDialogScene scene, string state, StyledTheme acme, StyledTheme fixture)
    {
        SDLGpuRenderer r = session.Renderer;
        uint cols = scene.Screen.Width, rows = scene.Screen.Height;
        ScreenBuffer cells = Copy(scene.Screen);
        r.SceneFrame = scene.Capture();
        foreach ((string name, StyledTheme theme) in new[]
                 { ("modern-light", StyledTheme.Light), ("modern-dark", StyledTheme.Dark), ("fixture-brand", acme), ("square-bevel-fixture", fixture) })
        {
            r.StyledTheme = theme;
            GpuFrameCapture cap = session.Capture(cells, cols, rows);
            Assert.True(cap.Styled);
            Save(cap, $"{state}-{name}");
        }
    }
}
