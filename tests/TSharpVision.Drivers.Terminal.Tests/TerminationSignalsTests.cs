using System.Diagnostics;
using System.Runtime.InteropServices;
using Xunit;

namespace TSharpVision.Drivers.Terminal.Tests;

/// <summary>
/// Real signals to this test process. A registration made first is asked last and cancels them, so the process goes on.
/// What a terminal looks like after a signal is checked outside the unit tests, on a pseudo-terminal.
/// </summary>
[Collection(ProcessWideTests.Name)]
public sealed class TerminationSignalsTests : ProcessWideTest
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    [PosixFact]
    public void Each_signal_runs_the_action_once_and_not_after_disposal()
    {
        foreach (PosixSignal signal in new[] { PosixSignal.SIGTERM, PosixSignal.SIGHUP })
        {
            using var asked = new SemaphoreSlim(0);
            using PosixSignalRegistration guard = PosixSignalRegistration.Create(signal, c => { c.Cancel = true; asked.Release(); });
            int runs = 0;
            using (TerminationSignals.Register(() => Interlocked.Increment(ref runs)))
            {
                Send(signal);
                Assert.True(asked.Wait(Limit), $"{signal} did not arrive");
                Assert.Equal(1, runs);
            }
            Send(signal);
            Assert.True(asked.Wait(Limit), $"{signal} did not arrive");
            Assert.Equal(1, runs);
        }
    }

    [PosixFact]
    public void A_signal_that_the_application_cancels_does_not_run_the_action()
    {
        using var asked = new SemaphoreSlim(0);
        using PosixSignalRegistration last = PosixSignalRegistration.Create(PosixSignal.SIGTERM, c => { c.Cancel = true; asked.Release(); });
        int runs = 0;
        using IDisposable action = TerminationSignals.Register(() => Interlocked.Increment(ref runs));
        using PosixSignalRegistration application = PosixSignalRegistration.Create(PosixSignal.SIGTERM, c => c.Cancel = true);
        Send(PosixSignal.SIGTERM);
        Assert.True(asked.Wait(Limit), "the signal did not arrive");
        Assert.Equal(0, runs);
    }

    [PosixFact]
    public void A_signal_may_end_the_process_until_a_handler_cancels_it()
    {
        foreach (PosixSignal signal in new[] { PosixSignal.SIGTERM, PosixSignal.SIGHUP })
        {
            using var working = new ManualResetEventSlim();
            using var decide = new ManualResetEventSlim();
            using var asked = new SemaphoreSlim(0);
            using PosixSignalRegistration application = PosixSignalRegistration.Create(signal, c =>
            {
                working.Set();
                decide.Wait(Limit);
                c.Cancel = true;
                asked.Release();
            });
            bool known = false;
            using TerminationSignals registered = TerminationSignals.Register(() => known = TerminationSignals.MayStillEndProcess);
            Assert.False(TerminationSignals.MayStillEndProcess);
            Send(signal);
            Assert.True(working.Wait(Limit), $"{signal} did not arrive");
            Assert.True(known, "the action ran before the signal was known");
            Assert.True(TerminationSignals.MayStillEndProcess);
            decide.Set();
            Assert.True(asked.Wait(Limit));
            Assert.False(TerminationSignals.MayStillEndProcess);
        }
    }

    /// <summary>
    /// A signal that nobody cancels and that does not end the process either, such as SIGHUP to the first process of a
    /// container: when its handlers have returned, it is over. The runtime asks for SIGHUP on a thread of the pool.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_signal_without_effect_is_over_soon_after_its_handlers(bool pool)
    {
        // Not disposed: if an assertion fails, the handlers may still use them, and an exception there ends the test process.
        var working = new ManualResetEventSlim();
        var finish = new ManualResetEventSlim();
        void Handlers(object? _)
        {
            var context = new PosixSignalContext(pool ? PosixSignal.SIGHUP : PosixSignal.SIGTERM);
            for (int driver = 0; driver < 2; driver++) TerminationSignals.Handle(context, () => { });
            Task.Run(() => { }).Wait(); // an application may use tasks and other contexts in its handler
            ExecutionContext.Run(ExecutionContext.Capture()!, static _ => { }, null);
            working.Set();
            finish.Wait(Limit * 2);
        }
        try
        {
            if (pool) ThreadPool.UnsafeQueueUserWorkItem(Handlers, null); else new Thread(Handlers) { IsBackground = true }.UnsafeStart(null);
            Assert.True(working.Wait(Limit), "the handlers did not start");
            for (long end = Environment.TickCount64 + 1300; Environment.TickCount64 < end; Thread.Sleep(20)) Assert.True(TerminationSignals.MayStillEndProcess);
            finish.Set();
            Assert.True(SpinWait.SpinUntil(() => !TerminationSignals.MayStillEndProcess, Limit), "the signal is not known to be over");
        }
        finally { finish.Set(); }
    }

    private static void Send(PosixSignal signal)
    {
        using Process kill = Process.Start("/bin/kill", [signal == PosixSignal.SIGHUP ? "-HUP" : "-TERM", $"{Environment.ProcessId}"]);
        Assert.True(kill.WaitForExit(Limit) && kill.ExitCode == 0);
    }
}
