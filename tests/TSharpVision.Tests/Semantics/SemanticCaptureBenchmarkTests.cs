// TV20b: measured, not asserted. Reports the cost of one headless capture on two representative trees.
using System.Diagnostics;
using System.Runtime.InteropServices;
using TSharpVision.Constants;
using TSharpVision.Semantics;
using TSharpVision.Tests.Dialogs;
using TSharpVision.Tests.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace TSharpVision.Tests.Semantics;

[Collection("NonParallel")]
public sealed class SemanticCaptureBenchmarkTests
{
    private readonly ITestOutputHelper _output;

    public SemanticCaptureBenchmarkTests(ITestOutputHelper output) => _output = output;

    [Theory]
    [InlineData(120, 37, 1)]
    [InlineData(240, 67, 12)]
    [Trait("Category", "Performance")]
    public void Capture_cost_is_measured(int columns, int rows, int windows)
    {
        using var driver = new DriverScope(checked((ushort)columns), checked((ushort)rows));
        ComboInput.ResetQueue();
        var app = new ComboApp();
        try
        {
            for (int w = 0; w < windows; w++)
                app.DeskTop!.Insert(BuildDialog(w * 9 % Math.Max(1, columns - 60), w * 3 % Math.Max(1, rows - 24), w));
            SemanticSnapshotBuilder builder = SemanticCapture.BuilderFor(app);
            for (int i = 0; i < 50; i++) builder.Capture(app); // warm up (JIT, pools, id table)

            const int iterations = 2000;
            int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            var sw = Stopwatch.StartNew();
            SemanticSnapshot? last = null;
            for (int i = 0; i < iterations; i++) last = builder.Capture(app);
            sw.Stop();
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            gen0 = GC.CollectionCount(0) - gen0;
            gen1 = GC.CollectionCount(1) - gen1;
            gen2 = GC.CollectionCount(2) - gen2;

            // The same loop with collections suspended: the capture's own CPU time, without the cost of the GCs its
            // allocations trigger in this (large) test process.
            const int quiet = 300;
            double quietMicros = double.NaN;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            if (GC.TryStartNoGCRegion(Math.Max(16L << 20, (allocated / iterations + 4096) * quiet * 2)))
            {
                try
                {
                    var q = Stopwatch.StartNew();
                    for (int i = 0; i < quiet; i++) last = builder.Capture(app);
                    q.Stop();
                    quietMicros = q.Elapsed.TotalMilliseconds * 1000 / quiet;
                }
                finally
                {
                    if (System.Runtime.GCSettings.LatencyMode == System.Runtime.GCLatencyMode.NoGCRegion) GC.EndNoGCRegion();
                }
            }

            int parts = 0;
            foreach (SemanticNode n in last!.Nodes) parts += last.PartsOf(n).Length;
            string line = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{columns}x{rows}, {windows} dialog(s): nodes={last.Count} parts={parts} " +
                $"mean={sw.Elapsed.TotalMilliseconds * 1000 / iterations:F1} µs (gen0/1/2 GCs in {iterations} captures: {gen0}/{gen1}/{gen2}) " +
                $"no-GC mean={quietMicros:F1} µs alloc={allocated / iterations} B/capture " +
                $"({RuntimeInformation.FrameworkDescription}, {RuntimeInformation.OSDescription}, {RuntimeInformation.ProcessArchitecture}, " +
                $"{Environment.ProcessorCount} CPUs, debug={IsDebug})");
            _output.WriteLine(line);
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "tv20b-semantic-bench.txt"), line + Environment.NewLine);
            Assert.True(last.Count > 10 * windows);
        }
        finally
        {
            app.ShutDown();
            ComboInput.ResetQueue();
        }
    }

#if DEBUG
    private const bool IsDebug = true;
#else
    private const bool IsDebug = false;
#endif

    private static TDialog BuildDialog(int x, int y, int n)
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
        d.Insert(new TStaticText(new TRect(43, 2, 58, 6), "Some static text that wraps"));
        d.Insert(new TButton(new TRect(44, 13, 56, 15), "~O~K", Views.cmOK, ButtonConstants.bfDefault));
        d.Insert(new TButton(new TRect(44, 16, 56, 18), "Cancel", Views.cmCancel, ButtonConstants.bfNormal));
        return d;
    }
}
