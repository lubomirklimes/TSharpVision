using System.Diagnostics;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using TSharpVision.Semantics;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled;

/// <summary>
/// TV20d CPU cost of the modern dialog (measured, not asserted; run alone: <c>--filter Category=StyledPerf</c>):
/// semantic capture, projection (painter order, shadows, text layout with a warm text cache), frame mask, text quads,
/// and the vertex build with theme glyph colours, at 120×37 with 1x and 2x drawable cells. The UI text rasteriser is the
/// fake (deterministic); real SDL_ttf cold-run costs are reported by the native capture test.
/// </summary>
[Collection("SDL initialization")]
[Trait("Category", "StyledPerf")]
public sealed unsafe class ModernDialogPerformanceTests
{
    private readonly ITestOutputHelper _output;
    public ModernDialogPerformanceTests(ITestOutputHelper output) => _output = output;

    private const int Warmup = 200, Samples = 2000;

    private (double P50, double P95, double Bytes) Measure(Action op, Action? between = null)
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
        return (t[Samples / 2], t[Samples * 95 / 100], (double)bytes / Samples);
    }

    private void Report(string name, (double P50, double P95, double Bytes) m) =>
        _output.WriteLine($"{name,-52} p50 {m.P50,8:F1} us  p95 {m.P95,8:F1} us  alloc {m.Bytes,8:F0} B");

    [Fact]
    public void Modern_dialog_cpu_costs_are_measured()
    {
        using var scene = new ModernDialogScene().Populate();
        uint cols = scene.Screen.Width, rows = scene.Screen.Height;
        ScreenBuffer cells = scene.Screen;
        SemanticSnapshotBuilder builder = SemanticCapture.BuilderFor(scene.App);
        SemanticSnapshot a = builder.Capture(scene.App, ScreenGeneration.Current);
        scene.Fonts.FocusItem(3);
        SemanticSnapshot b = builder.Capture(scene.App, ScreenGeneration.Current);
        Assert.False(a.SharesSceneWith(b));
        bool flip = false;

        foreach (int scale in new[] { 1, 2 })
        {
            int cw = StyledClassicParityTests.CellW * scale, ch = StyledClassicParityTests.CellH * scale;
            var state = new TerminalGpuPipeline.StyledCpuState { Text = new StyledTextAtlas(new FakeTextRasterizer()) };
            Report($"[{scale}x] project + mask, changing scene (warm text)", Measure(() =>
            {
                flip = !flip;
                TerminalGpuPipeline.PrepareStyledCpu(flip ? a : b, StyledTheme.Light, cells, cols, rows, cw, ch, scale, -1, -1, 0, state);
            }));
            Report($"[{scale}x] theme switch (re-project, no raster)", Measure(() =>
            {
                flip = !flip;
                TerminalGpuPipeline.PrepareStyledCpu(a, flip ? StyledTheme.Light : StyledTheme.Dark, cells, cols, rows, cw, ch, scale, -1, -1, 0, state);
            }));
            Report($"[{scale}x] frame mask only, shared scene", Measure(() =>
                TerminalGpuPipeline.PrepareStyledCpu(a, StyledTheme.Light, cells, cols, rows, cw, ch, scale, -1, -1, 0, state)));
            var scratch = new TerminalGpuPipeline.GlyphVertex[6 * 64];
            Report($"[{scale}x] text quads -> vertices", Measure(() =>
                TerminalGpuPipeline.BuildStyledTextVertices(state.Batch.Text, (int)cols * cw, (int)rows * ch, ref scratch)));
            _output.WriteLine($"[{scale}x] instances: underlay {state.Batch.UnderlayCount}, overlay {state.Batch.OverlayCount}, " +
                $"text quads {state.Batch.TextCount}; nodes {a.Count}; runs cached {((StyledTextAtlas)state.Text!).Count}; projections {state.Projections}");

            // The fake glyph source rasterises 1x cells only; the vertex build cost does not depend on the cell size.
            if (scale != 1) continue;
            using var atlas = new TerminalAtlas(cw, ch);
            var glyphs = new StyledClassicParityTests.Glyphs();
            var bg = new TerminalGpuPipeline.BgVertex[(cols * rows + 1) * 6];
            var gv = new TerminalGpuPipeline.GlyphVertex[cols * rows * 6];
            uint[] palette = GpuPhysicalPalette.Default.Argb.ToArray();
            TerminalGpuPipeline.PrepareStyledCpu(a, StyledTheme.Light, cells, cols, rows, cw, ch, scale, -1, -1, 0, state);
            byte[] mask = state.FrameMask;
            uint[] colors = state.GlyphColors.ToArray();
            void Build(ReadOnlySpan<byte> m, ReadOnlySpan<uint> c)
            {
                fixed (TerminalGpuPipeline.BgVertex* pb = bg)
                fixed (TerminalGpuPipeline.GlyphVertex* pg = gv)
                    TerminalGpuPipeline.BuildVertices(pb, pg, cells, cols, rows, cw, ch, -1, -1, 0, glyphs, atlas,
                        out _, out _, 3, palette, skipLeads: true, m, c);
            }
            Report($"[{scale}x] vertex build, classic (empty mask)", Measure(() => Build(ReadOnlySpan<byte>.Empty, default)));
            Report($"[{scale}x] vertex build, styled mask + glyph colours", Measure(() => Build(mask, colors)));
        }
        Report("semantic capture, changing tree (core)", Measure(
            () => builder.Capture(scene.App, ScreenGeneration.Current),
            () => { flip = !flip; scene.Fonts.FocusItem(flip ? 2 : 3); }));
        Report("hover target lookup (UI thread, per motion)", Measure(() => SDLGpuDriver.FindStyledHoverTarget(a, 70, 28)));
    }
}
