using System.Diagnostics;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-7 costs (Release, <c>Category=StyledPerf</c>): what moving four themes from C# to data costs. Disk work happens
/// only on explicit commands (startup with a configured external style, the first theme list, Rescan, Reload); the render
/// path sees the same immutable record as before, so switching and idle rendering are unchanged and allocation-free.
/// Reported, not asserted, apart from steady-state allocations.
/// </summary>
[Collection("SDL initialization")]
[Trait("Category", "StyledPerf")]
public sealed class ThemePackagingE7PerformanceTests
{
    private readonly ITestOutputHelper _output;
    public ThemePackagingE7PerformanceTests(ITestOutputHelper output) => _output = output;

    private (double P50, double P95, double Bytes) Measure(string name, Action op, int samples, int warmup = 20)
    {
        for (int i = 0; i < warmup; i++) op();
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
        var m = (t[samples / 2], t[samples * 95 / 100], (double)bytes / counted);
        _output.WriteLine($"{name,-60} p50 {m.Item1,10:F1} us  p95 {m.Item2,10:F1} us  alloc {m.Item3,10:F0} B");
        return m;
    }

    [Fact]
    public void Catalog_discovery_apply_rescan_switch_and_idle_costs_are_measured()
    {
        using var files = new ThemeTestFiles();
        string empty = files.Folder("empty");
        string absent = Path.Combine(files.Root, "absent");
        string four = files.Folder("four");
        foreach (string id in PackagedThemes.ShippedIds)
        {
            string target = Path.Combine(four, id);
            Directory.CreateDirectory(target);
            File.Copy(Path.Combine(PackagedThemes.Directory, id, StyledThemeLoader.FileName), Path.Combine(target, StyledThemeLoader.FileName));
        }

        Measure("catalog: built-ins only (no disk)", () => StyledThemeCatalog.BuiltInOnly(), 2000);
        Measure("catalog: absent themes directory", () => StyledThemeCatalog.Discover(absent), 2000);
        Measure("catalog: empty themes directory", () => StyledThemeCatalog.Discover(empty), 2000);
        Measure("catalog: the four data themes", () => StyledThemeCatalog.Discover(four), 200);
        Measure("catalog: full repository folder (4 data + 4 examples)", () => StyledThemeCatalog.Discover(PackagedThemes.Directory), 100);
        Measure("load one data theme (fixture-bevel, parse + validate)", () => StyledThemeLoader.Load(Path.Combine(four, "fixture-bevel")), 500);

        var target4 = new ThemeTestFiles.Target();
        var manager = new StyledThemeManager(target4, four);
        bool flip = false;
        Measure("manager: Apply fixture-bevel <-> fixture-lights-dark (in memory)", () =>
        {
            flip = !flip;
            manager.Apply(flip ? "fixture-bevel" : "fixture-lights-dark");
        }, 2000);
        Measure("manager: Apply modern-light <-> modern-dark (built-in)", () =>
        {
            flip = !flip;
            manager.Apply(flip ? "modern-light" : "modern-dark");
        }, 2000);
        Measure("manager: Rescan (four data themes)", () => manager.Rescan(), 200);
        manager.Apply("fixture-bevel");
        Measure("manager: ReloadActive fixture-bevel (unchanged)", () => manager.ReloadActive(), 200);
        Assert.EndsWith("(unchanged).", manager.Status);

        // Render side: identical records, so the existing allocation-free switch and idle paths hold for data themes.
        using var scene = new ModernDialogScene().Populate();
        uint cols = scene.Screen.Width, rows = scene.Screen.Height;
        ScreenBuffer cells = scene.Screen;
        SemanticSnapshot s = scene.Capture();
        int cw = StyledClassicParityTests.CellW, ch = StyledClassicParityTests.CellH;
        var state = new TerminalGpuPipeline.StyledCpuState { Text = new StyledTextAtlas(new FakeTextRasterizer()) };
        foreach (string id in PackagedThemes.Ids)
        {
            StyledTheme data = PackagedThemes.Get(id);
            var sw = Measure($"re-project light <-> {id} (data)", () =>
            {
                flip = !flip;
                TerminalGpuPipeline.PrepareStyledCpu(s, flip ? StyledTheme.Light : data, cells, cols, rows, cw, ch, 1f, -1, -1, 0, state);
            }, 1000, warmup: 100);
            Assert.Equal(0, sw.Bytes);
            var idle = Measure($"idle frame, {id} (projection reused)", () =>
                TerminalGpuPipeline.PrepareStyledCpu(s, data, cells, cols, rows, cw, ch, 1f, -1, -1, 0, state), 1000, warmup: 100);
            Assert.Equal(0, idle.Bytes);
        }
    }
}
