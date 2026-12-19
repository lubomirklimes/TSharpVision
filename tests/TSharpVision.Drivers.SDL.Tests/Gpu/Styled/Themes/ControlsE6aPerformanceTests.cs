using System.Diagnostics;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-6a costs (Release, <c>Category=StyledPerf</c>), measured the same way before and after the phase: the UI-thread
/// semantic capture and the render-thread styled CPU preparation (<see cref="TerminalGpuPipeline.PrepareStyledCpu"/>:
/// mask, projection, text runs) for the hotkey scene, a progress bar whose value changes every frame, an editor whose
/// caret moves every frame (indicator), the open history popup, and idle frames (unchanged snapshot). CPU only: GPU time
/// is not measured here. Reported, not asserted, apart from the idle frame allocating nothing.
/// </summary>
[Collection("SDL initialization")]
[Trait("Category", "StyledPerf")]
public sealed class ControlsE6aPerformanceTests
{
    private readonly ITestOutputHelper _output;
    public ControlsE6aPerformanceTests(ITestOutputHelper output) => _output = output;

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
        return (t[samples / 2], t[samples * 95 / 100], (double)bytes / counted);
    }

    private (double P50, double P95, double Bytes) Report(string name, (double P50, double P95, double Bytes) m)
    {
        _output.WriteLine($"{name,-64} p50 {m.P50,9:F1} us  p95 {m.P95,9:F1} us  alloc {m.Bytes,9:F0} B");
        return m;
    }

    // Two equal theme instances in turn: the projection is never reused (a full re-projection of an unchanged scene).
    private static readonly Dictionary<string, StyledTheme[]> s_pairs = new();
    private static int s_flip;
    private static StyledTheme Fresh(StyledTheme t)
    {
        if (!s_pairs.TryGetValue(t.Id, out StyledTheme[]? pair)) s_pairs[t.Id] = pair = [t, t with { }];
        return pair[++s_flip & 1];
    }

    [Fact]
    public void TV20e_6a_capture_and_projection_costs_are_measured()
    {
        int cw = StyledClassicParityTests.CellW, ch = StyledClassicParityTests.CellH;
        var state = new TerminalGpuPipeline.StyledCpuState { Text = new StyledTextAtlas(new FakeTextRasterizer()) };
        StyledTheme[] themes = [StyledTheme.Light, PackagedThemes.Bevel];

        using (var menu = new MenuComboScene().WithComboDialog())
        {
            menu.OpenFileMenu();
            SemanticSnapshot s = menu.Capture();
            uint cols = menu.Screen.Width, rows = menu.Screen.Height;
            foreach (StyledTheme t in themes)
            {
                Report($"hotkeys: project menu + combo dialog ({t.Id})", Measure(() =>
                    TerminalGpuPipeline.PrepareStyledCpu(s, Fresh(t), menu.Screen, cols, rows, cw, ch, 1f, -1, -1, 0, state)));
                Report($"hotkeys: idle frame, unchanged snapshot ({t.Id})", Measure(() =>
                    TerminalGpuPipeline.PrepareStyledCpu(s, t, menu.Screen, cols, rows, cw, ch, 1f, -1, -1, 0, state)));
            }
            Report("hotkeys: UI capture (unchanged tree)", Measure(() => menu.Capture()));
        }

        using var scene = new ControlsE6aScene();
        {
            scene.ShowProgress(40, 5);
            uint cols = scene.Screen.Width, rows = scene.Screen.Height;
            TProgressBar bar = scene.Bars[0], activity = scene.Bars[1];
            long step = bar.Maximum / 997;
            Report("progress: UI value change + capture", Measure(() =>
            {
                bar.Value = bar.Value + step > bar.Maximum ? 0 : bar.Value + step;
                activity.Advance();
                scene.Capture();
            }));
            foreach (StyledTheme t in themes)
                Report($"progress: value change + capture + project ({t.Id})", Measure(() =>
                {
                    bar.Value = bar.Value + step > bar.Maximum ? 0 : bar.Value + step;
                    activity.Advance();
                    TerminalGpuPipeline.PrepareStyledCpu(scene.Capture(), t, scene.Screen, cols, rows, cw, ch, 1f, -1, -1, 0, state);
                }));
            SemanticSnapshot idle = scene.Capture();
            Report("progress: idle frame (Light)", Measure(() =>
                TerminalGpuPipeline.PrepareStyledCpu(idle, StyledTheme.Light, scene.Screen, cols, rows, cw, ch, 1f, -1, -1, 0, state)));
        }
        {
            scene.ShowEditor(12, 5);
            uint cols = scene.Screen.Width, rows = scene.Screen.Height;
            TIndicator ind = scene.Indicator!;
            int n = 0;
            foreach (StyledTheme t in themes)
                Report($"indicator: caret move + capture + project ({t.Id})", Measure(() =>
                {
                    n++;
                    ind.SetValue(new TPoint(n % 80, n % 5000), (n & 1) != 0);
                    TerminalGpuPipeline.PrepareStyledCpu(scene.Capture(), t, scene.Screen, cols, rows, cw, ch, 1f, -1, -1, 0, state);
                }));
        }
        {
            scene.ShowFileDialog(1, history: true);
            uint cols = scene.Screen.Width, rows = scene.Screen.Height;
            SemanticSnapshot s = scene.Capture();
            foreach (StyledTheme t in themes)
                Report($"history popup + file dialog: project ({t.Id})", Measure(() =>
                    TerminalGpuPipeline.PrepareStyledCpu(s, Fresh(t), scene.Screen, cols, rows, cw, ch, 1f, -1, -1, 0, state)));
            Report("history popup + file dialog: UI capture", Measure(() => scene.Capture()));
            var m = Report("history popup: idle frame (Light)", Measure(() =>
                TerminalGpuPipeline.PrepareStyledCpu(s, StyledTheme.Light, scene.Screen, cols, rows, cw, ch, 1f, -1, -1, 0, state)));
            _output.WriteLine($"history (Light): underlay {state.Batch.UnderlayCount}, overlay {state.Batch.OverlayCount}, text {state.Batch.TextCount}");
            Assert.Equal(0, m.Bytes);
        }
    }
}
