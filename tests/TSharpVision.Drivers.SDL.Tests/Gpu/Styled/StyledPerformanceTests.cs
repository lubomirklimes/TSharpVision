using System.Diagnostics;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using TSharpVision.Semantics;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled;

/// <summary>
/// TV20c-2 CPU cost of the styled render-thread work, measured, not asserted (run alone:
/// <c>--filter Category=StyledPerf</c>). 120×37 POC dialog with an overlapping window. Changing frames re-project the
/// scene; unchanged frames (shared scene data, e.g. an input-driven re-present) only copy the mask and apply the frame
/// rules. The vertex build is timed classic (empty mask) and masked.
/// </summary>
[Collection("SDL initialization")]
[Trait("Category", "StyledPerf")]
public sealed unsafe class StyledPerformanceTests
{
    private readonly ITestOutputHelper _output;
    public StyledPerformanceTests(ITestOutputHelper output) => _output = output;

    private const int Warmup = 200, Samples = 2000;

    private (double P50, double P95, double Mean, double Bytes) Measure(Action op, Action? between = null)
    {
        for (int i = 0; i < Warmup; i++) { between?.Invoke(); op(); }
        var t = new double[Samples];
        long bytes = 0;
        for (int i = 0; i < Samples; i++)
        {
            between?.Invoke();
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            long t0 = Stopwatch.GetTimestamp();
            op();
            long t1 = Stopwatch.GetTimestamp();
            bytes += GC.GetAllocatedBytesForCurrentThread() - a0;
            t[i] = (t1 - t0) * 1e6 / Stopwatch.Frequency;
        }
        Array.Sort(t);
        return (t[Samples / 2], t[Samples * 95 / 100], t.Average(), (double)bytes / Samples);
    }

    private void Report(string name, (double P50, double P95, double Mean, double Bytes) m) =>
        _output.WriteLine($"{name,-48} p50 {m.P50,8:F1} us  p95 {m.P95,8:F1} us  mean {m.Mean,8:F1} us  alloc {m.Bytes,8:F0} B");

    [Fact]
    public void Styled_cpu_costs_are_measured()
    {
        using var scene = new StyledTestScene(120, 37).Populate();
        uint cols = 120, rows = 37;
        const int cw = StyledClassicParityTests.CellW, ch = StyledClassicParityTests.CellH;
        ScreenBuffer cells = scene.Screen;
        SemanticSnapshotBuilder builder = SemanticCapture.BuilderFor(scene.App);
        SemanticSnapshot a = builder.Capture(scene.App, ScreenGeneration.Current);
        scene.List.FocusItem(2);
        SemanticSnapshot b = builder.Capture(scene.App, ScreenGeneration.Current);
        Assert.False(a.SharesSceneWith(b));
        var state = new TerminalGpuPipeline.StyledCpuState();
        bool flip = false;

        Report("project + mask, changing scene", Measure(() =>
        {
            flip = !flip;
            TerminalGpuPipeline.PrepareStyledCpu(flip ? a : b, StyledTheme.Light, cells, cols, rows, cw, ch, 1f, -1, -1, 0, state);
        }));
        Report("frame mask only, shared scene", Measure(() =>
            TerminalGpuPipeline.PrepareStyledCpu(a, StyledTheme.Light, cells, cols, rows, cw, ch, 1f, -1, -1, 0, state)));
        _output.WriteLine($"instances: underlay {state.Batch.UnderlayCount}, overlay {state.Batch.OverlayCount}; nodes {a.Count}");

        using var atlas = new TerminalAtlas(cw, ch);
        var glyphs = new StyledClassicParityTests.Glyphs();
        var bg = new TerminalGpuPipeline.BgVertex[(cols * rows + 1) * 6];
        var gv = new TerminalGpuPipeline.GlyphVertex[cols * rows * 6];
        uint[] palette = GpuPhysicalPalette.Default.Argb.ToArray();
        TerminalGpuPipeline.PrepareStyledCpu(a, StyledTheme.Light, cells, cols, rows, cw, ch, 1f, -1, -1, 0, state);
        byte[] mask = state.FrameMask;
        void Build(ReadOnlySpan<byte> m)
        {
            fixed (TerminalGpuPipeline.BgVertex* pb = bg)
            fixed (TerminalGpuPipeline.GlyphVertex* pg = gv)
                TerminalGpuPipeline.BuildVertices(pb, pg, cells, cols, rows, cw, ch, -1, -1, 0, glyphs, atlas,
                    out _, out _, 3, palette, skipLeads: true, m);
        }
        Report("vertex build, classic (empty mask)", Measure(() => Build(ReadOnlySpan<byte>.Empty)));
        Report("vertex build, styled mask", Measure(() => Build(mask)));
        Report("semantic capture, changing tree (core, TV20c-1)", Measure(
            () => builder.Capture(scene.App, ScreenGeneration.Current),
            () => { flip = !flip; scene.List.FocusItem(flip ? 1 : 2); }));
    }
}
