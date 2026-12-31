using System.Diagnostics;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;

namespace TSharpVision.Drivers.SDL.Tests.Gpu;

/// <summary>
/// Turns of the application's loop with nothing to do: pump, then wait. What ends a wait is counted where SDL queues it, so
/// a loop that wakes by itself is told apart from one that real window events wake.
/// </summary>
internal static class IdleLoop
{
    private const int Limit = 150, FullSleeps = 3, DeadlineMilliseconds = 10_000;

    /// <summary>
    /// The driver lets its loop sleep: <see cref="FullSleeps"/> waits last as long as they may, and every shorter turn has a
    /// reason, a window event or the one repaint that follows a size change on macOS. A window that was just opened gets such
    /// events for some hundred milliseconds. Each turn pumps, as the application does: an event asks for a new frame, and until
    /// it was given one no driver sleeps. Events come in groups, and the first of a group ends the wait. The rest stays queued,
    /// sometimes past the next pump (SDL ends a poll at the mark that an earlier poll left in the queue), so a turn is explained
    /// by an event that is queued when it starts or that comes during it, and by nothing older.
    /// </summary>
    public static void AssertSleeps<T>(T driver) where T : IDriver, IIdleWaitDriver
    {
        int events = 0, full = 0;
        SdlResizeRepaint repaint = driver is SDLGpuDriver gpu ? gpu.ResizeRepaint : ((SDLDriver)(object)driver).ResizeRepaint;
        SDL3.SDL.EventFilter count = (IntPtr _, ref SDL3.SDL.Event _) => { Interlocked.Increment(ref events); return true; };
        Assert.True(SDL3.SDL.AddEventWatch(count, IntPtr.Zero), SDL3.SDL.GetError());
        try
        {
            using var wake = new ManualResetEvent(false);
            var clock = Stopwatch.StartNew();
            bool first = true; // what was asked of the driver before the first turn is not known
            while (full < FullSleeps)
            {
                Assert.True(clock.ElapsedMilliseconds < DeadlineMilliseconds, $"{full} full waits in {clock.ElapsedMilliseconds} ms, {events} events");
                int since = Volatile.Read(ref events);
                bool explained = first || SDL3.SDL.HasEvents((uint)SDL3.SDL.EventType.First, (uint)SDL3.SDL.EventType.PollSentinel - 1); // the mark is no event
                first = false;
                driver.PumpMessages();
                bool repaintDue = repaint.Limit(-1) >= 0;
                long start = Stopwatch.GetTimestamp();
                driver.WaitForEvent(Limit, wake);
                double slept = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (slept >= Limit - 1) full++;
                else Assert.True(explained || repaintDue || Volatile.Read(ref events) != since, $"the loop woke after {slept:F1} of {Limit} ms without an event");
            }
        }
        finally
        {
            SDL3.SDL.RemoveEventWatch(count, IntPtr.Zero);
            GC.KeepAlive(count);
        }
    }

    /// <summary>A sleeping loop is woken at once by the application's signal, long before its limit.</summary>
    public static void AssertWakes<T>(T driver) where T : IDriver, IIdleWaitDriver
    {
        AssertSleeps(driver); // nothing is left that would end the wait below
        using var wake = new ManualResetEvent(false);
        for (int turn = 0; turn < 20; turn++) // an event may come first
        {
            driver.PumpMessages();
            wake.Reset();
            long set = 0;
            using var timer = new Timer(_ => { Volatile.Write(ref set, Stopwatch.GetTimestamp()); wake.Set(); }, null, 50, Timeout.Infinite);
            driver.WaitForEvent(1000, wake);
            long woke = Stopwatch.GetTimestamp();
            Assert.True(wake.WaitOne(5000));
            if (woke < Volatile.Read(ref set)) continue;
            Assert.InRange(Stopwatch.GetElapsedTime(Volatile.Read(ref set), woke).TotalMilliseconds, 0, 500);
            return;
        }
        Assert.Fail("events ended every wait before the signal");
    }
}
