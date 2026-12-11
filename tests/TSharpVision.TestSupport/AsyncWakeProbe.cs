using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Drivers;

namespace TSharpVision.Tests.Infrastructure;

/// <summary>
/// Cross-driver check: runs a real <see cref="TProgram.Run"/> loop on its own thread with a driver whose idle
/// wait is supplied by the test (a real driver's wait path), lets a worker queue UI work while that loop is blocked in
/// the wait, and reports whether the work woke the loop and ran on the loop's thread.
/// </summary>
public static class AsyncWakeProbe
{
    public sealed record Result(bool Finished, bool RanOnLoopThread, int Waits, Exception? Failure);

    /// <param name="wait">The driver wait: (timeout, framework wake signal). Must block until the signal is set.</param>
    /// <param name="timeout">How long the whole check may take before it is reported as not finished.</param>
    public static Result Run(Action<int, WaitHandle> wait, TimeSpan timeout)
    {
        int loopThread = 0, ranOn = 0, waits = 0;
        Exception? failure = null;
        using var entered = new ManualResetEventSlim();
        IDriver? previous = TDisplay.driver;
        var driver = new ProbeDriver((t, signal) =>
        {
            Interlocked.Increment(ref waits);
            entered.Set();
            wait(t, signal);
        });

        var loop = new Thread(() =>
        {
            try
            {
                driver.Initialize();
                TDisplay.driver = driver;
                TScreen.ScreenBuffer = driver.AllocateScreenBuffer();
                TEventQueue.Resume();
                var app = new TProgram();
                loopThread = Environment.CurrentManagedThreadId;
                var worker = new Thread(() =>
                {
                    if (!entered.Wait(timeout)) return;
                    // Queued while the loop is blocked in the driver: only the wake signal can get it out.
                    _ = app.InvokeAsync(() => ranOn = Environment.CurrentManagedThreadId);
                    app.Post(() => app.EndModal(Views.cmQuit));
                }) { IsBackground = true };
                worker.Start();
                try { app.Run(); }
                finally { app.ShutDown(); }
            }
            catch (Exception ex) { failure = ex; }
        }) { IsBackground = true };

        loop.Start();
        bool finished = loop.Join(timeout);
        if (finished) TDisplay.driver = previous;
        return new Result(finished, finished && ranOn != 0 && ranOn == loopThread, waits, failure);
    }

    private sealed class ProbeDriver(Action<int, WaitHandle> wait) : IDriver, IIdleWaitDriver
    {
        private readonly NullDriver _inner = new();
        public void WaitForEvent(int timeoutMilliseconds, WaitHandle wakeSignal) => wait(timeoutMilliseconds, wakeSignal);
        public void Initialize() => _inner.Initialize();
        public void Suspend() => _inner.Suspend();
        public void Resume() => _inner.Resume();
        public void Shutdown() => _inner.Shutdown();
        public ushort GetCols() => _inner.GetCols();
        public ushort GetRows() => _inner.GetRows();
        public TDisplay.SM GetScreenMode() => _inner.GetScreenMode();
        public void SetScreenMode(TDisplay.SM mode) => _inner.SetScreenMode(mode);
        public ScreenBuffer AllocateScreenBuffer() => _inner.AllocateScreenBuffer();
        public void ClearScreen(ushort cols, ushort rows) { }
        public ushort GetCursorType() => _inner.GetCursorType();
        public void SetCursorType(ushort type) => _inner.SetCursorType(type);
        public void SetCaretPosition(int x, int y) { }
        public void WriteBuf(int x, int y, int w, int h, Span<TScreenChar> buf) { }
        public void MakeBeep() { }
        public void PumpMessages() { }
        public bool ReadKeyEvent(out TEvent ev) { ev = default; return false; }
        public bool SupportsMouse => false;
        public bool SupportsTrueColor => false;
        public bool SupportsGraphics => false;
    }
}
