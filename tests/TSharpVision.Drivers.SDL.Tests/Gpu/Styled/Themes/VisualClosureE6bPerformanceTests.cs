using System.Diagnostics;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Samples.TVDemo;
using TSharpVision.Semantics;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-6b costs (Release, <c>Category=StyledPerf</c>), measured like <see cref="ControlsE6aPerformanceTests"/>: the
/// UI-thread semantic capture and the render-thread styled CPU preparation (<see cref="TerminalGpuPipeline.PrepareStyledCpu"/>)
/// for the help window (link selection moving), the outline (focus moving), Tetris (the falling piece moving: a new frame
/// of cells under the same scene) and idle frames; plus the per-frame panel-surface rule alone. CPU only. Reported, not
/// asserted, apart from idle frames and the surface rule allocating nothing.
/// </summary>
[Collection("SDL initialization")]
[Trait("Category", "StyledPerf")]
public sealed class VisualClosureE6bPerformanceTests
{
    private readonly ITestOutputHelper _output;
    public VisualClosureE6bPerformanceTests(ITestOutputHelper output) => _output = output;

    private const int Warmup = 100, Samples = 1000;

    private static (double P50, double P95, double Bytes) Measure(Action op, int samples = Samples)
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
        return (t[samples / 2], t[samples * 95 / 100], (double)bytes / counted); // NaN, which equals no number, without a counted sample
    }

    private (double P50, double P95, double Bytes) Report(string name, (double P50, double P95, double Bytes) m)
    {
        _output.WriteLine($"{name,-64} p50 {m.P50,9:F1} us  p95 {m.P95,9:F1} us  alloc {m.Bytes,9:F0} B");
        return m;
    }

    [Fact]
    public void TV20e_6b_capture_and_projection_costs_are_measured()
    {
        int cw = StyledClassicParityTests.CellW, ch = StyledClassicParityTests.CellH;
        var state = new TerminalGpuPipeline.StyledCpuState { Text = new StyledTextAtlas(new FakeTextRasterizer()) };
        StyledTheme[] themes = [StyledTheme.Light, PackagedThemes.Bevel];
        using var scene = new VisualClosureE6bScene();
        uint cols = scene.Screen.Width, rows = scene.Screen.Height;

        scene.Show(scene.HelpWindow());
        Report("help: UI capture (unchanged tree)", Measure(() => scene.Capture()));
        foreach (StyledTheme t in themes)
            Report($"help: Tab + capture + project ({t.Id})", Measure(() =>
            {
                scene.Key(Keys.kbTab);
                TerminalGpuPipeline.PrepareStyledCpu(scene.Capture(), t, scene.Screen, cols, rows, cw, ch, 1f, -1, -1, 0, state);
            }, 300));
        SemanticSnapshot help = scene.Capture();
        Assert.Equal(0, Report("help: idle frame (Light)", Measure(() =>
            TerminalGpuPipeline.PrepareStyledCpu(help, StyledTheme.Light, scene.Screen, cols, rows, cw, ch, 1f, -1, -1, 0, state))).Bytes);

        scene.Show(VisualClosureE6bScene.OutlineWindow(out _));
        int n = 0;
        foreach (StyledTheme t in themes)
            Report($"outline: focus move + capture + project ({t.Id})", Measure(() =>
            {
                scene.Key(++n % 30 < 15 ? Keys.kbDown : Keys.kbUp);
                TerminalGpuPipeline.PrepareStyledCpu(scene.Capture(), t, scene.Screen, cols, rows, cw, ch, 1f, -1, -1, 0, state);
            }, 300));

        TTetrisWindow tetris = VisualClosureE6bScene.Tetris();
        scene.Show(tetris);
        SemanticSnapshot s = scene.Capture();
        var board = new byte[20, 10];
        board[19, 0] = 1;
        int y = 0;
        foreach (StyledTheme t in themes)
            Report($"tetris: piece moves (redraw, same scene) + project ({t.Id})", Measure(() =>
            {
                tetris.Game.LoadState(board, 2, 0, 4, y = (y + 1) % 15, 1, paused: false, gameOver: false);
                tetris.Game.DrawView();
                TerminalGpuPipeline.PrepareStyledCpu(s, t, scene.Screen, cols, rows, cw, ch, 1f, -1, -1, 0, state);
            }));
        var mask = new byte[cols * rows];
        CellTreatmentMask.BuildStyled(s, mask, textAvailable: true);
        var work = new byte[mask.Length];
        var surface = Report("tetris: panel-surface rule alone (80x25)", Measure(() =>
        {
            mask.CopyTo(work, 0);
            CellTreatmentMask.ApplyPanelSurface(work, s, scene.Screen, cols, rows);
        }));
        Assert.Equal(0, surface.Bytes);
        _output.WriteLine($"tetris: surface cells per frame {CellTreatmentMask.ApplyPanelSurface((byte[])mask.Clone(), s, scene.Screen, cols, rows)}");
        tetris.Game.StopTimer();
    }
}
