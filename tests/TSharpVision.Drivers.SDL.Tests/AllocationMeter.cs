namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>
/// TV20-R2d: what the calling thread allocates, for assertions that need the exact number.
/// <see cref="GC.GetAllocatedBytesForCurrentThread"/> is exact only while no garbage collection pauses the threads: a
/// background collection, which allocations of other tests start, can make it count the unused rest of the thread's
/// allocation buffer (up to 8 KB) for code that allocates nothing. A measurement with such a pause is therefore
/// discarded, never corrected; every one that counts is the runtime's own number.
/// </summary>
internal readonly struct AllocationMeter
{
    private const int Attempts = 100;

    private readonly TimeSpan _paused;
    private readonly long _before;

    private AllocationMeter(TimeSpan paused, long before) => (_paused, _before) = (paused, before);

    public static AllocationMeter Start()
    {
        TimeSpan paused = GC.GetTotalPauseDuration(); // before the counter: a pause between the two counts as one
        return new AllocationMeter(paused, GC.GetAllocatedBytesForCurrentThread());
    }

    /// <summary>The bytes allocated since <see cref="Start"/>; false when a collection paused the threads meanwhile.</summary>
    public bool TryStop(out long bytes)
    {
        bytes = GC.GetAllocatedBytesForCurrentThread() - _before;
        return GC.GetTotalPauseDuration() == _paused;
    }

    /// <summary>
    /// The bytes one run of <paramref name="operation"/> allocates, from the first run without a pause. When every run
    /// was paused, the smallest number seen: a pause only ever adds.
    /// </summary>
    public static long Measure(Action operation)
    {
        long least = long.MaxValue;
        for (int i = 0; i < Attempts; i++)
        {
            AllocationMeter meter = Start();
            operation();
            if (meter.TryStop(out long bytes)) return bytes;
            least = Math.Min(least, bytes);
        }
        return least;
    }
}
