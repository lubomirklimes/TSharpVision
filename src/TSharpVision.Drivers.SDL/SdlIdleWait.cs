using NativeSdl = global::SDL3.SDL;

namespace TSharpVision.Drivers.SDL;

// A managed signal is bridged to one persistent SDL user event. Registration never
// dispatches UI code. Cleanup joins callbacks before native resources may be released.
internal sealed class SdlIdleWait
{
    private readonly object _gate = new();
    private readonly ManualResetEventSlim _finished = new(true);
    private bool _stopped;
    private bool _waiting;
    private uint _eventType;
    private string? _wakeError;

    internal delegate bool NativeWait(out NativeSdl.Event ev, int milliseconds);

    /// <summary>Test seam: SDL's wait and the clock it is measured with.</summary>
    internal NativeWait WaitForTesting { get; init; } = static (out NativeSdl.Event ev, int ms) => NativeSdl.WaitEventTimeout(out ev, ms);
    internal TimeProvider ClockForTesting { get; init; } = TimeProvider.System;

    internal void Initialize()
    {
        lock (_gate)
        {
            _stopped = false;
            _wakeError = null;
            _eventType = NativeSdl.RegisterEvents(1);
            if (_eventType == 0 || _eventType == uint.MaxValue) throw new InvalidOperationException(NativeSdl.GetError());
        }
    }

    private void PushWake()
    {
        var ev = new NativeSdl.Event { Type = _eventType };
        if (!NativeSdl.PushEvent(ref ev))
            Volatile.Write(ref _wakeError, $"SDL managed wake failed: {NativeSdl.GetError()}");
    }

    internal void Wait(int timeout, WaitHandle signal, Action<NativeSdl.Event> accept)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_stopped, this);
            _waiting = true;
            _finished.Reset();
        }
        RegisteredWaitHandle? registration = null;
        var callbackGate = new object();
        bool callbackActive = true;
        try
        {
            // Bounded native safety deadline detects a filtered/failed user-event wake.
            // Normal idle/input/posts interrupt this wait immediately.
            registration = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) =>
            {
                lock (callbackGate) { if (callbackActive) PushWake(); }
            }, null, -1, true);
            if (WaitFully(timeout < 0 ? 1000 : Math.Min(timeout, 1000), out var ev) && ev.Type != _eventType) accept(ev);
        }
        finally
        {
            if (registration != null)
            {
                registration.Unregister(null);
                lock (callbackGate) callbackActive = false;
            }
            lock (_gate) { _waiting = false; _finished.Set(); }
        }
        if (Volatile.Read(ref _wakeError) is string wakeError) throw new InvalidOperationException(wakeError);
        ObjectDisposedException.ThrowIf(_stopped, this);
    }

    // True: an event came. False: the whole time has passed. SDL on Windows subtracts the time it has already used and cuts
    // the rest down to whole milliseconds, so it returns up to one millisecond early and does not wait at all when asked for
    // one: a loop that waits a millisecond at a time would spin (TV20-R3d). What is missing is therefore waited for again, one
    // millisecond longer to make up for the cut.
    private bool WaitFully(int milliseconds, out NativeSdl.Event ev)
    {
        long start = ClockForTesting.GetTimestamp();
        for (int ask = milliseconds; ;)
        {
            if (WaitForTesting(out ev, ask)) return true;
            // False means that the time is over. SDL leaves error texts behind that no call has reported, so its text says
            // nothing here; only without its event system would this return at once every time.
            if (NativeSdl.WasInit(NativeSdl.InitFlags.Events) == 0)
                throw new InvalidOperationException("SDL idle wait failed: SDL's event system is not running.");
            double left = milliseconds - ClockForTesting.GetElapsedTime(start).TotalMilliseconds;
            if (left <= 0) return false;
            ask = (int)Math.Ceiling(left) + 1;
        }
    }

    /// <summary>
    /// Any thread: wakes a pending or the next <see cref="Wait"/> (for a late pixel-face answer). Does nothing
    /// before <see cref="Initialize"/> or after <see cref="Stop"/>.
    /// </summary>
    internal void Wake()
    {
        lock (_gate)
        {
            if (_stopped || _eventType == 0) return;
            PushWake();
        }
    }

    internal void ThrowIfStopped() { lock (_gate) ObjectDisposedException.ThrowIf(_stopped, this); }

    internal void Stop()
    {
        bool waiting;
        lock (_gate) { _stopped = true; waiting = _waiting; }
        if (waiting) { PushWake(); _finished.Wait(); }
    }
}
