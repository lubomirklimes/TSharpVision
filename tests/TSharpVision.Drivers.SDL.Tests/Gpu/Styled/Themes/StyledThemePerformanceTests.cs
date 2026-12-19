using System.Diagnostics;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-1 costs (Release, <c>Category=StyledPerf</c>): render-thread re-projection for switches between built-in,
/// branded (logo) and square/bevel themes, a manager apply (UI thread, in memory), and the explicit disk operations
/// (rescan of the shipped themes, including PNG decoding). Reported, not asserted, apart from steady-state allocations.
/// </summary>
[Collection("SDL initialization")]
[Trait("Category", "StyledPerf")]
public sealed class StyledThemePerformanceTests
{
    private readonly ITestOutputHelper _output;
    public StyledThemePerformanceTests(ITestOutputHelper output) => _output = output;

    private const int Warmup = 200, Samples = 2000;

    private (double P50, double P95, double Bytes) Measure(Action op, int samples = Samples)
    {
        for (int i = 0; i < Math.Min(Warmup, samples); i++) op();
        var t = new double[samples];
        long bytes = 0;
        int counted = 0; // samples that no collection paused
        for (int i = 0; i < samples; i++)
        {
            AllocationMeter meter = AllocationMeter.Start();
            long t0 = Stopwatch.GetTimestamp();
            op();
            long t1 = Stopwatch.GetTimestamp();
            if (meter.TryStop(out long allocations)) (bytes, counted) = (bytes + allocations, counted + 1);
            t[i] = (t1 - t0) * 1e6 / Stopwatch.Frequency;
        }
        Array.Sort(t);
        return (t[samples / 2], t[samples * 95 / 100], (double)bytes / counted);
    }

    private (double P50, double P95, double Bytes) Report(string name, (double P50, double P95, double Bytes) m)
    {
        _output.WriteLine($"{name,-56} p50 {m.P50,9:F1} us  p95 {m.P95,9:F1} us  alloc {m.Bytes,9:F0} B");
        return m;
    }

    [Fact]
    public void Theme_switch_costs_are_measured()
    {
        string themes = PackagedThemes.Directory;
        StyledThemeCatalog catalog = StyledThemeCatalog.Discover(themes);
        StyledTheme acme = catalog.Find("fixture-brand")!.Theme!;
        StyledTheme fixture = catalog.Find("square-bevel-fixture")!.Theme!;

        using var scene = new ModernDialogScene().Populate();
        uint cols = scene.Screen.Width, rows = scene.Screen.Height;
        ScreenBuffer cells = scene.Screen;
        SemanticSnapshot s = scene.Capture();
        int cw = StyledClassicParityTests.CellW, ch = StyledClassicParityTests.CellH;
        var state = new TerminalGpuPipeline.StyledCpuState { Text = new StyledTextAtlas(new FakeTextRasterizer()) };
        bool flip = false;

        foreach ((string name, StyledTheme other) in new[] { ("light <-> dark", StyledTheme.Dark), ("light <-> acme (logo)", acme), ("light <-> square-bevel", fixture),
                     ("light <-> fixture-bevel (TV20e-2)", PackagedThemes.Bevel), ("light <-> fixture-lined (TV20-R3d)", PackagedThemes.Lined) }
                     .Concat(AtariAssets.Among("atari-st-gem").Select(id => ($"light <-> {id} (TV20e-2)", PackagedThemes.Get(id)))))
        {
            var m = Report($"re-project {name}", Measure(() =>
            {
                flip = !flip;
                TerminalGpuPipeline.PrepareStyledCpu(s, flip ? StyledTheme.Light : other, cells, cols, rows, cw, ch, 1f, -1, -1, 0, state);
            }));
            Assert.Equal(0, m.Bytes);                               // a switch allocates nothing in the renderer
        }
        Report("same theme (projection reused, mask only)", Measure(() =>
            TerminalGpuPipeline.PrepareStyledCpu(s, acme, cells, cols, rows, cw, ch, 1f, -1, -1, 0, state)));
        _output.WriteLine($"acme: underlay {state.Batch.UnderlayCount}, overlay {state.Batch.OverlayCount}, text {state.Batch.TextCount}, logo quads {state.Batch.ImageCount}");
        TerminalGpuPipeline.PrepareStyledCpu(s, fixture, cells, cols, rows, cw, ch, 1f, -1, -1, 0, state);
        _output.WriteLine($"fixture: underlay {state.Batch.UnderlayCount}, overlay {state.Batch.OverlayCount}, text {state.Batch.TextCount}");
        foreach (StyledTheme retro in (StyledTheme[])[PackagedThemes.Bevel, .. PackagedThemes.LinedThemes])
        {
            TerminalGpuPipeline.PrepareStyledCpu(s, retro, cells, cols, rows, cw, ch, 1f, -1, -1, 0, state);
            _output.WriteLine($"{retro.Id}: underlay {state.Batch.UnderlayCount}, overlay {state.Batch.OverlayCount}, text {state.Batch.TextCount}");
        }

        var target = new ThemeTestFiles.Target();
        var manager = new StyledThemeManager(target, themes);
        Report("manager.Apply (UI thread, in memory)", Measure(() => { flip = !flip; manager.Apply(flip ? "fixture-brand" : "modern-dark"); }));
        Report("catalog rescan from disk (2 themes, PNG decode)", Measure(() => StyledThemeCatalog.Discover(themes), samples: 200));
        Report("explicit reload of acme (disk, validate, resolve)", Measure(() => { manager.Apply("fixture-brand"); manager.ReloadActive(); }, samples: 200));
    }

    [Fact]
    public void TV20e_4_inactive_lights_and_public_theme_service_costs_are_measured()
    {
        using var scene = new ModernDialogScene().Populate();
        uint cols = scene.Screen.Width, rows = scene.Screen.Height;
        SemanticSnapshot s = scene.Capture();
        int inactive = 0;
        foreach (SemanticNode n in s.Nodes)
            if (n.Role == SemanticRole.Frame && (n.State & SemanticState.Active) == 0) inactive++;
        int cw = StyledClassicParityTests.CellW, ch = StyledClassicParityTests.CellH;
        var state = new TerminalGpuPipeline.StyledCpuState { Text = new StyledTextAtlas(new FakeTextRasterizer()) };
        bool flip = false;
        var m = Report($"re-project modern-light <-> fixture-lights ({inactive} inactive frames)", Measure(() =>
        {
            flip = !flip;
            TerminalGpuPipeline.PrepareStyledCpu(s, flip ? StyledTheme.Light : PackagedThemes.Lights, scene.Screen, cols, rows, cw, ch, 1f, -1, -1, 0, state);
        }));
        Assert.Equal(0, m.Bytes);                                   // inert lights allocate nothing in the renderer
        TerminalGpuPipeline.PrepareStyledCpu(s, PackagedThemes.Lights, scene.Screen, cols, rows, cw, ch, 1f, -1, -1, 0, state);
        _output.WriteLine($"fixture-lights: underlay {state.Batch.UnderlayCount}, overlay {state.Batch.OverlayCount}, text {state.Batch.TextCount}");

        foreach (StyledTheme theme in new[] { StyledTheme.Light, PackagedThemes.Lights })
        {
            var map = new StyledChromeHitMap();
            int w = 0;
            Report($"hit map rebuild ({theme.Id})", Measure(() => { w++; map.Update(s, theme, cw + (w & 1), ch, 1f); }, samples: 500));
        }

        using var files = new ThemeTestFiles();
        string? saved = Environment.GetEnvironmentVariable(SDLGpuOptions.ThemesDirectoryVariable);
        Environment.SetEnvironmentVariable(SDLGpuOptions.ThemesDirectoryVariable, files.Root);
        try
        {
            var driver = new SDLGpuDriver();
            driver.AttachForTest(SdlCellMetrics.ForDensity(cw, ch, 1f), SdlDisplayScale.Identity, (ushort)cols, (ushort)rows);
            IPresentationThemeService service = driver;
            Report("IPresentationThemeService.Apply (UI thread, in memory)", Measure(() => { flip = !flip; service.Apply(flip ? "fixture-lights" : "modern-dark"); }));
            Report("IPresentationThemeService.Themes (cached per scan)", Measure(() => _ = service.Themes));
        }
        finally { Environment.SetEnvironmentVariable(SDLGpuOptions.ThemesDirectoryVariable, saved); }
    }
}
