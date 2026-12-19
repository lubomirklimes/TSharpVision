namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>
/// TV20-R2d: <see cref="AllocationMeter"/> while other threads allocate, which is what the parallel tests do to the
/// zero-allocation assertions.
/// </summary>
[Collection("SDL initialization")]
public sealed class AllocationMeterR2dTests
{
    private static int s_sink;
    private static object? s_kept;

    private static void NoAllocation()
    {
        for (int i = 0; i < 20_000; i++) s_sink += i;
    }

    private static void UnderPressure(Action test)
    {
        using var stop = new CancellationTokenSource();
        Thread[] threads = [.. Enumerable.Range(0, 4).Select(_ => new Thread(() =>
        {
            var held = new byte[64][];
            for (int i = 0; !stop.IsCancellationRequested; i++) held[i % held.Length] = new byte[1000 + i % 90_000];
        }) { IsBackground = true })];
        foreach (Thread thread in threads) thread.Start();
        try { test(); }
        finally
        {
            stop.Cancel();
            foreach (Thread thread in threads) thread.Join();
        }
    }

    [Fact]
    public void Code_that_allocates_nothing_measures_zero_while_others_allocate() => UnderPressure(() =>
    {
        for (int i = 0; i < 500; i++) Assert.Equal(0, AllocationMeter.Measure(NoAllocation));
    });

    [Fact]
    public void One_small_allocation_is_never_missed() => UnderPressure(() =>
    {
        for (int i = 0; i < 500; i++)
            Assert.True(AllocationMeter.Measure(() => { NoAllocation(); s_kept = new object(); }) > 0, $"missed in round {i}");
    });

    [Fact]
    public void A_collection_during_the_measurement_discards_it()
    {
        AllocationMeter meter = AllocationMeter.Start();
        GC.Collect();
        Assert.False(meter.TryStop(out _));
    }
}
