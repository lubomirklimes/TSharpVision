using System.Diagnostics;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-2b costs (Release, <c>Category=StyledPerf</c>), CPU only: changed-frame projection of the chrome scene, the
/// hit-map rebuild after a new scene, steady pointer motion (routing + hover target + cursor decision) and a cursor
/// change. Reported, not asserted, apart from steady-state allocations. No GPU timing is claimed.
/// </summary>
[Collection("SDL initialization")]
[Trait("Category", "StyledPerf")]
public sealed class ChromeE2bPerformanceTests
{
    private readonly ITestOutputHelper _output;
    public ChromeE2bPerformanceTests(ITestOutputHelper output) => _output = output;

    private const int Warmup = 200, Samples = 2000;

    private static (double P50, double P95, double Bytes) Measure(Action op)
    {
        for (int i = 0; i < Warmup; i++) op();
        var t = new double[Samples];
        long bytes = 0;
        int counted = 0; // samples that no collection paused
        for (int i = 0; i < Samples; i++)
        {
            AllocationMeter meter = AllocationMeter.Start();
            long t0 = Stopwatch.GetTimestamp();
            op();
            long t1 = Stopwatch.GetTimestamp();
            if (meter.TryStop(out long allocations)) (bytes, counted) = (bytes + allocations, counted + 1);
            t[i] = (t1 - t0) * 1e6 / Stopwatch.Frequency;
        }
        Array.Sort(t);
        return (t[Samples / 2], t[Samples * 95 / 100], (double)bytes / counted);
    }

    private (double P50, double P95, double Bytes) Report(string name, (double P50, double P95, double Bytes) m)
    {
        _output.WriteLine($"{name,-52} p50 {m.P50,9:F2} us  p95 {m.P95,9:F2} us  alloc {m.Bytes,9:F0} B");
        return m;
    }

    [Fact]
    public void Chrome_projection_hit_map_and_pointer_costs_are_measured()
    {
        using var rig = new ChromeInteractionTests.GadgetRig(PackagedThemes.Bevel, 1f);
        SemanticSnapshot a = rig.Republish();
        rig.Win.Select();
        rig.Other.Select();
        rig.Scene.App.Redraw();
        SemanticSnapshot b = rig.Scene.Capture();
        int cw = rig.Cw, ch = rig.Ch;
        var input = new StyledProjectionInput { Text = new StyledTextAtlas(new FakeTextRasterizer()) };
        var batch = new StyledInstanceBatch();
        int[] oa = new int[a.Columns * a.Rows], ob = new int[b.Columns * b.Rows];
        CellTreatmentMask.BuildModel(a, new byte[oa.Length], oa);
        CellTreatmentMask.BuildModel(b, new byte[ob.Length], ob);
        bool flip = false;
        foreach (StyledTheme t in (StyledTheme[])[PackagedThemes.Bevel, .. PackagedThemes.LinedThemes, StyledTheme.FromId("modern-light")!, ChromeInteractionTests.Fixture()])
        {
            Report($"project changed frame ({t.Id})", Measure(() =>
            {
                flip = !flip;
                SemanticSnapshot s = flip ? a : b;
                input.Owners = flip ? oa : ob;
                StyledSceneProjection.Project(s, cw, ch, 1f, t, input, batch);
            }));
        }

        var map = new StyledChromeHitMap();
        var m = Report("hit-map rebuild on a new scene (fixture-bevel)", Measure(() =>
        {
            flip = !flip;
            map.Update(flip ? a : b, PackagedThemes.Bevel, cw, ch, 1f);
        }));
        Assert.Equal(0, m.Bytes, 0);

        rig.Driver.SetStyledInputForTesting(a, PackagedThemes.Bevel);
        TPoint o = rig.Win.Origin();
        int i = 0;
        m = Report("pointer motion: route + hover target + cursor", Measure(() =>
        {
            i++;
            rig.Driver.PointerMotionForTesting(o.x * cw + i % 600, o.y * ch + i % 40);
        }));
        Assert.Equal(0, m.Bytes, 0);

        var cursors = new SdlSystemCursors(native: false);
        m = Report("cursor change (state only, device-free)", Measure(() =>
        {
            flip = !flip;
            cursors.Apply(flip ? StyledPointerCursor.Move : StyledPointerCursor.Default);
        }));
        Assert.Equal(0, m.Bytes, 0);
    }
}
