using NativeSdl = global::SDL3.SDL;

namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>
/// TV20-R3d: how long <see cref="SdlIdleWait"/> waits, with a clock of its own and a wait that behaves like SDL's on Windows:
/// it subtracts what it has used already and cuts the rest down to whole milliseconds. Nothing here depends on real time.
/// </summary>
[Collection("SDL initialization")]
public sealed class IdleWaitSchedulingTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public long Microseconds;
        public override long TimestampFrequency => 1_000_000;
        public override long GetTimestamp() => Microseconds;
    }

    private const int Overhead = 5; // microseconds of a native call that does not wait

    private readonly Clock _clock = new();
    private readonly List<int> _asked = new();
    private readonly ManualResetEvent _signal = new(false);

    public IdleWaitSchedulingTests() => Assert.True(NativeSdl.Init(NativeSdl.InitFlags.Events), NativeSdl.GetError());
    public void Dispose() { NativeSdl.Quit(); _signal.Dispose(); }

    private SdlIdleWait Waiting(SdlIdleWait.NativeWait native)
    {
        var waiting = new SdlIdleWait { ClockForTesting = _clock, WaitForTesting = native };
        waiting.Initialize();
        return waiting;
    }

    private bool LikeWindows(out NativeSdl.Event ev, int milliseconds)
    {
        ev = default;
        _asked.Add(milliseconds);
        _clock.Microseconds += Overhead + Math.Max(0, milliseconds * 1000 - Overhead) / 1000 * 1000;
        return false;
    }

    private bool Exact(out NativeSdl.Event ev, int milliseconds)
    {
        ev = default;
        _asked.Add(milliseconds);
        _clock.Microseconds += milliseconds * 1000;
        return false;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(16)]
    [InlineData(999)]
    public void A_wait_that_ends_early_is_completed_with_one_more_call(int milliseconds)
    {
        var waiting = Waiting(LikeWindows);
        waiting.Wait(milliseconds, _signal, _ => Assert.Fail("no event"));
        Assert.InRange(_clock.Microseconds, milliseconds * 1000, (milliseconds + 1) * 1000);
        Assert.Equal(new[] { milliseconds, 2 }, _asked);
    }

    [Fact]
    public void Polling_every_millisecond_does_not_spin()
    {
        var waiting = Waiting(LikeWindows);
        int passes = 0;
        for (; _clock.Microseconds < 100_000; passes++) waiting.Wait(1, _signal, _ => { });
        Assert.InRange(passes, 50, 100);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(16, 16)]
    [InlineData(1000, -1)]
    [InlineData(1000, 5000)]
    public void An_exact_wait_is_asked_for_once(int expected, int milliseconds)
    {
        var waiting = Waiting(Exact);
        waiting.Wait(milliseconds, _signal, _ => { });
        Assert.Equal(new[] { expected }, _asked);
    }

    [Fact]
    public void No_time_is_one_look_at_the_queue()
    {
        var waiting = Waiting(LikeWindows);
        waiting.Wait(0, _signal, _ => { });
        Assert.Equal(new[] { 0 }, _asked);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void An_event_ends_the_wait_at_once_also_in_the_second_call(int call)
    {
        const uint type = (uint)NativeSdl.EventType.WindowExposed;
        var waiting = Waiting((out NativeSdl.Event ev, int ms) =>
        {
            if (_asked.Count + 1 < call) return LikeWindows(out ev, ms);
            _asked.Add(ms);
            ev = new NativeSdl.Event { Type = type };
            return true;
        });
        var received = new List<uint>();
        waiting.Wait(1, _signal, ev => received.Add(ev.Type));
        Assert.Equal(new[] { type }, received);
        Assert.Equal(call, _asked.Count);
        Assert.True(_clock.Microseconds < 1000);
    }

    [Fact]
    public void An_error_text_that_SDL_left_behind_does_not_end_the_wait()
    {
        // SDL's documentation: only a return value tells of an error, and false from this call means that the time is over.
        var waiting = Waiting((out NativeSdl.Event ev, int ms) =>
        {
            NativeSdl.SetError("left behind by a successful call");
            return Exact(out ev, ms);
        });
        waiting.Wait(16, _signal, _ => Assert.Fail("no event"));
        Assert.Equal(new[] { 16 }, _asked);
    }

    [Fact]
    public void A_wait_without_SDLs_event_system_is_an_error_and_does_not_spin()
    {
        var waiting = Waiting((out NativeSdl.Event ev, int ms) =>
        {
            ev = default;
            _asked.Add(ms);
            Assert.True(_asked.Count < 100, "the wait spins");
            NativeSdl.Quit();
            return false;
        });
        Assert.Throws<InvalidOperationException>(() => waiting.Wait(1000, _signal, _ => { }));
        Assert.Single(_asked);
    }
}
