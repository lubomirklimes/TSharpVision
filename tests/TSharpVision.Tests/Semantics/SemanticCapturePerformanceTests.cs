// TV20c-1: measured, not asserted. Per-capture wall-clock percentiles, thread CPU time, allocation and GC counts for
// the two TV20b trees, for an unchanged and a changing tree, and for the opted-in publisher on idle and redrawn
// frames. Written only against API that TV20b already had, so the same file measures the TV20b baseline too.
// Run alone (the numbers are noise when other tests share the process):
//   dotnet test tests/TSharpVision.Tests -c Release --filter "Category=SemanticPerf"
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Semantics;
using TSharpVision.Tests.Dialogs;
using TSharpVision.Tests.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace TSharpVision.Tests.Semantics;

[Collection("NonParallel")]
public sealed class SemanticCapturePerformanceTests
{
    private const int Warmup = 200;
    private const int Samples = 2000;
    private const int QuietSamples = 300;

    private readonly ITestOutputHelper _output;

    public SemanticCapturePerformanceTests(ITestOutputHelper output) => _output = output;

    [Theory]
    [InlineData(120, 37, 1)]
    [InlineData(240, 67, 12)]
    [Trait("Category", "SemanticPerf")]
    [Trait("Category", "Performance")]
    public void Capture_cost_unchanged_and_changing_tree(int columns, int rows, int windows)
    {
        Run(columns, rows, windows, (app, lists) =>
        {
            SemanticSnapshotBuilder builder = SemanticCapture.BuilderFor(app);
            for (int i = 0; i < Warmup; i++) builder.Capture(app);
            Report($"{columns}x{rows} w={windows} capture/unchanged", Measure(() => builder.Capture(app), null));

            // A real change every iteration: the focused item of the first list moves between two rows. Only the
            // capture is timed; the redraw the change causes is not.
            int k = 0;
            Report($"{columns}x{rows} w={windows} capture/changing", Measure(() => builder.Capture(app),
                () => lists[0].FocusItem(++k & 1)));
            SemanticSnapshot s = builder.Capture(app);
            Assert.True(s.Count > 10 * windows);
        });
    }

    [Theory]
    [InlineData(120, 37, 1)]
    [InlineData(240, 67, 12)]
    [Trait("Category", "SemanticPerf")]
    [Trait("Category", "Performance")]
    public void Publisher_cost_idle_and_redrawn_frames(int columns, int rows, int windows)
    {
        Run(columns, rows, windows, (app, lists) =>
        {
            // The pre-present pass with nothing registered: the classic-mode baseline.
            for (int i = 0; i < Warmup; i++) PixelGraphicsSynchronization.BeforePresent(app);
            Report($"{columns}x{rows} w={windows} present/no-publisher", Measure(() => PixelGraphicsSynchronization.BeforePresent(app), null));

            using var publisher = new SemanticFramePublisher(app);
            for (int i = 0; i < Warmup; i++) PixelGraphicsSynchronization.BeforePresent(app);
            long before = publisher.Published;
            Report($"{columns}x{rows} w={windows} present/publisher idle", Measure(() => PixelGraphicsSynchronization.BeforePresent(app), null),
                $"published={publisher.Published - before}/{Samples + QuietSamples} passes");

            int k = 0;
            before = publisher.Published;
            Report($"{columns}x{rows} w={windows} present/publisher redrawn", Measure(() => PixelGraphicsSynchronization.BeforePresent(app),
                () => lists[0].FocusItem(++k & 1)), $"published={publisher.Published - before}/{Samples + QuietSamples} passes");
        });
    }

    // Which objects a capture allocates: the runtime's allocation-tick samples (one per ~100 KB allocated, with the type
    // of the object that crossed the threshold) over many captures of an unchanged and of a changing tree.
    [Theory]
    [InlineData(120, 37, 1)]
    [InlineData(240, 67, 12)]
    [Trait("Category", "SemanticPerf")]
    [Trait("Category", "Performance")]
    public void Capture_allocations_by_type(int columns, int rows, int windows)
    {
        Run(columns, rows, windows, (app, lists) =>
        {
            SemanticSnapshotBuilder builder = SemanticCapture.BuilderFor(app);
            for (int i = 0; i < Warmup; i++) builder.Capture(app);
            foreach (bool changing in new[] { false, true })
            {
                int k = 0;
                using var listener = new AllocationTickListener();
                long a = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 20_000; i++)
                {
                    if (changing) lists[0].FocusItem(++k & 1);
                    builder.Capture(app);
                }
                a = GC.GetAllocatedBytesForCurrentThread() - a;
                string types = string.Join(", ", listener.ByType().Take(12).Select(p => $"{p.Key}×{p.Value}"));
                string line = string.Create(CultureInfo.InvariantCulture,
                    $"{columns}x{rows} w={windows} alloc-by-type/{(changing ? "changing" : "unchanged")}: {a / 20_000} B/op incl. change; ticks: {types}");
                _output.WriteLine(line);
                File.AppendAllText(OutputPath, line + Environment.NewLine);
            }
        });
    }

    private sealed class AllocationTickListener : System.Diagnostics.Tracing.EventListener
    {
        private readonly Dictionary<string, int> _ticks = new();
        private readonly object _lock = new();
        private readonly int _thread = Environment.CurrentManagedThreadId;

        protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
        {
            if (source.Name == "Microsoft-Windows-DotNETRuntime")
                EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Verbose, (System.Diagnostics.Tracing.EventKeywords)0x1);
        }

        protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs e)
        {
            if (e.EventName == null || !e.EventName.StartsWith("GCAllocationTick", StringComparison.Ordinal) || e.Payload == null) return;
            int i = e.PayloadNames!.IndexOf("TypeName");
            string type = i >= 0 ? e.Payload[i] as string ?? "?" : "?";
            lock (_lock) _ticks[type] = _ticks.GetValueOrDefault(type) + 1;
        }

        public IEnumerable<KeyValuePair<string, int>> ByType()
        {
            lock (_lock) return _ticks.OrderByDescending(p => p.Value).ToArray();
        }
    }

    private static string OutputPath => Environment.GetEnvironmentVariable("TV20C_BENCH_OUT") is { Length: > 0 } p
        ? p : Path.Combine(Path.GetTempPath(), "tv20c1-semantic-bench.txt");

    // ── Harness ────────────────────────────────────────────────────────────

    private void Run(int columns, int rows, int windows, Action<ComboApp, List<TListBox>> body)
    {
        using var driver = new DriverScope(checked((ushort)columns), checked((ushort)rows));
        ComboInput.ResetQueue();
        var app = new ComboApp();
        try
        {
            var lists = new List<TListBox>();
            for (int w = 0; w < windows; w++)
                app.DeskTop!.Insert(BuildDialog(w * 9 % Math.Max(1, columns - 60), w * 3 % Math.Max(1, rows - 24), w, lists));
            app.Redraw();
            body(app, lists);
        }
        finally
        {
            app.ShutDown();
            ComboInput.ResetQueue();
        }
    }

    private readonly record struct Result(double P50, double P95, double Mean, double CpuMean, double QuietMean, long BytesPerOp,
        int Gen0, int Gen1, int Gen2);

    // Times `op` alone, once per sample (`between` runs untimed before each sample).
    private static Result Measure(Action op, Action? between)
    {
        var micros = new double[Samples];
        double tick = 1e6 / Stopwatch.Frequency;
        int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
        long allocated = 0;
        long cpu0 = ThreadCpu100ns();
        long cpuBetween = 0;
        for (int i = 0; i < Samples; i++)
        {
            if (between != null)
            {
                long c = ThreadCpu100ns();
                between();
                cpuBetween += ThreadCpu100ns() - c;
            }
            long a = GC.GetAllocatedBytesForCurrentThread();
            long t = Stopwatch.GetTimestamp();
            op();
            long e = Stopwatch.GetTimestamp();
            allocated += GC.GetAllocatedBytesForCurrentThread() - a;
            micros[i] = (e - t) * tick;
        }
        long cpu = ThreadCpu100ns() - cpu0 - cpuBetween;
        gen0 = GC.CollectionCount(0) - gen0;
        gen1 = GC.CollectionCount(1) - gen1;
        gen2 = GC.CollectionCount(2) - gen2;

        // The same op with collections suspended: its own time without the GCs its allocations trigger.
        double quiet = double.NaN;
        const int quietSamples = QuietSamples;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        if (GC.TryStartNoGCRegion(Math.Max(16L << 20, (allocated / Samples + 4096) * quietSamples * 4)))
        {
            try
            {
                double sum = 0;
                for (int i = 0; i < quietSamples; i++)
                {
                    between?.Invoke();
                    long t = Stopwatch.GetTimestamp();
                    op();
                    sum += (Stopwatch.GetTimestamp() - t) * tick;
                }
                quiet = sum / quietSamples;
            }
            finally
            {
                if (System.Runtime.GCSettings.LatencyMode == System.Runtime.GCLatencyMode.NoGCRegion) GC.EndNoGCRegion();
            }
        }

        double[] sorted = (double[])micros.Clone();
        Array.Sort(sorted);
        return new Result(sorted[Samples / 2], sorted[(int)(Samples * 0.95)], micros.Average(),
            cpu < 0 ? double.NaN : cpu / 10.0 / Samples, quiet, allocated / Samples, gen0, gen1, gen2);
    }

    private void Report(string name, Result r, string? extra = null)
    {
        string line = string.Create(CultureInfo.InvariantCulture,
            $"{name}: p50={r.P50:F1} µs p95={r.P95:F1} µs mean={r.Mean:F1} µs cpu-mean={r.CpuMean:F1} µs no-GC-mean={r.QuietMean:F1} µs " +
            $"alloc={r.BytesPerOp} B/op gc0/1/2={r.Gen0}/{r.Gen1}/{r.Gen2} {extra} " +
            $"[{RuntimeInformation.FrameworkDescription}, {RuntimeInformation.ProcessArchitecture}, {Environment.ProcessorCount} CPUs, " +
            $"{(IsDebug ? "Debug" : "Release")}, samples={Samples}, warmup={Warmup}]");
        _output.WriteLine(line);
        File.AppendAllText(OutputPath, line + Environment.NewLine);
    }

    // Thread CPU time in 100 ns units (Windows), or -1 where unavailable. Granularity is the scheduler tick, so it is
    // only meaningful summed over a whole measurement.
    private static long ThreadCpu100ns()
    {
        if (!OperatingSystem.IsWindows()) return -1;
        return GetThreadTimes(GetCurrentThread(), out _, out _, out long kernel, out long user) ? kernel + user : -1;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetThreadTimes(IntPtr thread, out long creation, out long exit, out long kernel, out long user);

#if DEBUG
    private const bool IsDebug = true;
#else
    private const bool IsDebug = false;
#endif

    // The TV20b benchmark dialog (21 views with the program), unchanged.
    private static TDialog BuildDialog(int x, int y, int n, List<TListBox> lists)
    {
        var d = new TDialog(new TRect(x, y, x + 60, y + 22), $"Dialog {n}");
        for (int i = 0; i < 4; i++)
        {
            var input = new TInputLine(new TRect(14, 2 + i, 40, 3 + i), 40) { Data = $"value {i}" };
            d.Insert(input);
            d.Insert(new TLabel(new TRect(2, 2 + i, 13, 3 + i), $"~F~ield {i}", input));
        }
        d.Insert(new TCheckBoxes(new TRect(2, 7, 22, 11), new TSItem("~A~", new TSItem("~B~", new TSItem("~C~", new TSItem("~D~", null))))));
        d.Insert(new TRadioButtons(new TRect(24, 7, 44, 11), new TSItem("~X~", new TSItem("~Y~", new TSItem("~Z~", null)))));
        var bar = new TScrollBar(new TRect(40, 12, 41, 19));
        d.Insert(bar);
        var list = new TListBox(new TRect(2, 12, 40, 19), 2, bar);
        var items = new TStringCollection();
        for (int i = 0; i < 40; i++) items.Insert($"item {i}");
        list.NewList(items);
        d.Insert(list);
        lists.Add(list);
        d.Insert(new TStaticText(new TRect(43, 2, 58, 6), "Some static text that wraps"));
        d.Insert(new TButton(new TRect(44, 13, 56, 15), "~O~K", Views.cmOK, ButtonConstants.bfDefault));
        d.Insert(new TButton(new TRect(44, 16, 56, 18), "Cancel", Views.cmCancel, ButtonConstants.bfNormal));
        return d;
    }
}
