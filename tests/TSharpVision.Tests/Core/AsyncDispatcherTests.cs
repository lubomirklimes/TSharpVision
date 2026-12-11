// Asynchronous UI work — TView.Post(Action), TView.InvokeAsync, TView.RunAsync and
// TProgram.HandleAsyncFailure. Completion is driven by TaskCompletionSource objects the tests
// complete themselves; the loop is pumped a bounded number of passes. No sleeps decide an outcome.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Core;

[Collection("NonParallel")]
public sealed class AsyncDispatcherTests : IDisposable
{
    private readonly DriverScope _driver = new();

    public AsyncDispatcherTests()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
    }

    public void Dispose()
    {
        TEventQueue.ClearPosted();
        _driver.Dispose();
    }

    private sealed class Probe : TView
    {
        public Probe(TRect bounds) : base(bounds) => eventMask = 0xFFFF;
        public List<string> Log { get; } = new();
        public override void HandleEvent(ref TEvent ev)
        {
            if (ev.What == Events.evCommand) { Log.Add("cmd" + ev.message.command); ClearEvent(ref ev); return; }
            base.HandleEvent(ref ev);
        }
    }

    private sealed class TestApp : TProgram
    {
        public Probe A { get; private set; } = null!;
        public List<(TView Source, Exception Error, int Thread)> Failures { get; } = new();

        public override TDeskTop InitDesktop(TRect r)
        {
            r.a.y += 1; r.b.y -= 1;
            var desktop = new TDeskTop(r);
            A = new Probe(new TRect(0, 0, 10, 3));
            desktop.Insert(A);
            return desktop;
        }

        public override void HandleAsyncFailure(TView source, Exception exception)
            => Failures.Add((source, exception, Environment.CurrentManagedThreadId));
    }

    private static void Pump(TProgram app, int passes = 8)
    {
        for (int i = 0; i < passes; i++)
        {
            TEvent ev = default;
            app.GetEvent(ref ev);
            if (ev.What != Events.evNothing) app.HandleEvent(ref ev);
        }
    }

    // Pumps until done or a generous bound; work completed on another thread is posted, not awaited.
    private static void PumpUntil(TProgram app, Func<bool> done, int maxPasses = 20000)
    {
        for (int i = 0; i < maxPasses && !done(); i++)
        {
            Pump(app, 1);
            if (!done() && TEventQueue.PostedCount == 0) Thread.Yield();
        }
        Assert.True(done(), "the expected UI-thread work never ran");
    }

    private static void OnWorker(Action work)
    {
        Exception? failure = null;
        var worker = new Thread(() => { try { work(); } catch (Exception ex) { failure = ex; } }) { IsBackground = true };
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(10)), "worker thread did not finish");
        if (failure is not null) throw failure;
    }

    // ── continuations and callbacks on the UI thread ──────────────────────────

    [Fact]
    public void RunAsyncResumesOnTheUiThreadAfterAnAwaitCompletedOnAWorker()
    {
        var app = new TestApp();
        int ui = Environment.CurrentManagedThreadId;
        var io = new TaskCompletionSource<string>();
        var threads = new List<int>();
        SynchronizationContext? before = SynchronizationContext.Current;

        Task op = app.A.RunAsync(async token =>
        {
            threads.Add(Environment.CurrentManagedThreadId);
            string text = await io.Task;
            threads.Add(Environment.CurrentManagedThreadId);
            app.A.Log.Add(text);
        });

        Assert.Equal(new[] { ui }, threads);                // the synchronous part ran inline
        OnWorker(() => io.SetResult("loaded"));             // completes on a worker
        Assert.Single(threads);                             // ...but nothing of the operation ran there
        Assert.Equal(1, TEventQueue.PostedCount);           // the continuation waits in the post queue

        Pump(app);
        Assert.Equal(new[] { ui, ui }, threads);
        Assert.Equal(new[] { "loaded" }, app.A.Log);
        Assert.True(op.IsCompletedSuccessfully);
        Assert.Same(before, SynchronizationContext.Current);   // the scoped context is not left behind
    }

    [Fact]
    public void InvokeAsyncFromAWorkerRunsOnTheUiThreadAndCompletesItsTask()
    {
        var app = new TestApp();
        int ui = Environment.CurrentManagedThreadId;
        int ranOn = 0;
        Task? call = null;

        OnWorker(() => call = app.A.InvokeAsync(() => ranOn = Environment.CurrentManagedThreadId));
        Assert.Equal(0, ranOn);
        Assert.False(call!.IsCompleted);

        Pump(app, 1);
        Assert.Equal(ui, ranOn);
        Assert.True(call.IsCompletedSuccessfully);
    }

    [Fact]
    public void InvokeAsyncFailureFaultsItsTaskAndNeverReachesTheLoopOrTheHook()
    {
        var app = new TestApp();
        Task call = app.A.InvokeAsync(() => throw new InvalidOperationException("boom"));

        Pump(app, 4);                                       // no exception escapes GetEvent
        var error = Assert.IsType<InvalidOperationException>(call.Exception!.InnerException);
        Assert.Equal("boom", error.Message);
        Assert.Empty(app.Failures);
    }

    [Fact]
    public void CommandPostsAndCallbacksShareOneFifoOnePerPass()
    {
        var app = new TestApp();
        app.A.Post(901);
        app.A.Post(() => app.A.Log.Add("callback"));
        _ = app.A.InvokeAsync(() => app.A.Log.Add("invoke"));
        app.A.Post(902);

        Pump(app, 1);
        Assert.Equal(new[] { "cmd901" }, app.A.Log);
        Pump(app, 3);
        Assert.Equal(new[] { "cmd901", "callback", "invoke", "cmd902" }, app.A.Log);
    }

    [Fact]
    public void PostedCallbackFailureIsReportedOnALaterPassOnTheUiThread()
    {
        var app = new TestApp();
        app.A.Post(() => throw new FormatException("bad data"));
        app.A.Post(() => app.A.Log.Add("still running"));

        Pump(app, 1);
        Assert.Empty(app.Failures);                         // reported later, never inline
        Pump(app, 4);
        var failure = Assert.Single(app.Failures);
        Assert.Same(app.A, failure.Source);
        Assert.IsType<FormatException>(failure.Error);
        Assert.Equal(Environment.CurrentManagedThreadId, failure.Thread);
        Assert.Equal(new[] { "still running" }, app.A.Log);
    }

    // ── cancellation ──────────────────────────────────────────────────────────

    [Fact]
    public void InvokeAsyncCanceledBeforeItsTurnDoesNotRun()
    {
        var app = new TestApp();
        using var cts = new CancellationTokenSource();
        bool ran = false;
        Task call = app.A.InvokeAsync(() => ran = true, cts.Token);
        cts.Cancel();

        Assert.True(call.IsCanceled);
        Pump(app, 4);
        Assert.False(ran);
        Assert.Equal(0, TEventQueue.PostedCount);
        Assert.True(app.A.InvokeAsync(() => ran = true, cts.Token).IsCanceled);   // already canceled
    }

    [Fact]
    public void WorkForAViewThatIsShutDownOrRemovedIsCanceledNotRun()
    {
        var app = new TestApp();
        var window = new TWindow(new TRect(5, 5, 40, 15), "Doomed", 0);
        app.DeskTop!.Insert(window);
        bool ran = false;

        Task queued = window.InvokeAsync(() => ran = true);
        window.Close();                                      // shuts it down while the call waits
        Pump(app, 4);
        Assert.True(queued.IsCanceled);

        Task late = window.InvokeAsync(() => ran = true);    // after shutdown: refused at once
        Assert.True(late.IsCanceled);
        window.Post(() => ran = true);
        Assert.Equal(0, TEventQueue.PostedCount);

        Task removed = app.A.InvokeAsync(() => ran = true);
        app.DeskTop.Remove(app.A);                           // left the tree before its turn
        Pump(app, 4);
        Assert.True(removed.IsCanceled);
        Assert.False(ran);
    }

    [Fact]
    public void RunAsyncCanceledByTheCallerEndsCanceledWithoutAFailureReport()
    {
        var app = new TestApp();
        using var stop = new CancellationTokenSource();
        var never = new TaskCompletionSource();
        Task op = app.A.RunAsync(async token =>
        {
            await never.Task.WaitAsync(token);
        }, stop.Token);

        stop.Cancel();
        PumpUntil(app, () => op.IsCompleted);
        Assert.True(op.IsCanceled);
        Pump(app, 4);
        Assert.Empty(app.Failures);
    }

    [Fact]
    public void ClosingTheViewCancelsItsOperationBeforeTheViewLeavesTheTreeAndTheOperationStillUnwinds()
    {
        var app = new TestApp();
        var window = new TWindow(new TRect(5, 5, 40, 15), "Busy", 0);
        app.DeskTop!.Insert(window);
        var io = new TaskCompletionSource();
        bool ownerAtCancel = false, finallyRan = false, touchedAfterClose = false;
        int finallyThread = 0;

        Task op = window.RunAsync(async token =>
        {
            token.Register(() => ownerAtCancel = window.owner != null);
            try
            {
                await io.Task;
                if (!token.IsCancellationRequested) touchedAfterClose = true;
                token.ThrowIfCancellationRequested();
            }
            finally
            {
                finallyRan = true;
                finallyThread = Environment.CurrentManagedThreadId;
            }
        });

        window.Close();
        Assert.True(ownerAtCancel);                          // canceled while still in the tree
        io.SetResult();                                      // the I/O finishes afterwards
        PumpUntil(app, () => op.IsCompleted);

        Assert.True(op.IsCanceled);
        Assert.True(finallyRan);
        Assert.False(touchedAfterClose);
        Assert.Equal(Environment.CurrentManagedThreadId, finallyThread);
        Assert.Empty(app.Failures);
    }

    // ── shutdown and lifecycle ─────────────────────────────────────────────────

    [Fact]
    public void ProgramShutdownAbandonsPendingOperationsAndDropsLateContinuations()
    {
        var app = new TestApp();
        var io = new TaskCompletionSource();
        bool resumed = false;
        Task op = app.A.RunAsync(async _ => { await io.Task; resumed = true; });
        Task call = app.A.InvokeAsync(() => resumed = true);
        int activeBefore = TAsyncOperation.ActiveCount;

        app.ShutDown();
        Assert.True(op.IsCanceled);
        Assert.True(call.IsCanceled);
        Assert.Equal(activeBefore - 1, TAsyncOperation.ActiveCount);

        io.SetResult();                                      // a late completion posts nothing
        Assert.Equal(0, TEventQueue.PostedCount);
        Assert.False(resumed);
    }

    [Fact]
    public void RepeatedStartupAndShutdownLeavesNoPendingWork()
    {
        var tasks = new List<Task>();
        for (int i = 0; i < 25; i++)
        {
            var app = new TestApp();
            var io = new TaskCompletionSource();
            tasks.Add(app.A.RunAsync(async token => await io.Task.WaitAsync(token)));
            tasks.Add(app.A.InvokeAsync(() => { }));
            app.A.Post(() => { });
            Pump(app, 1);
            app.ShutDown();
            io.SetResult();
            Assert.Equal(0, TEventQueue.PostedCount);
        }

        Assert.All(tasks, t => Assert.True(t.IsCompleted));
        Assert.Equal(0, TAsyncOperation.ActiveCount);
    }

    [Fact]
    public void WorkPostedBeforeTheLoopRunsIsDeliveredByTheFirstPass()
    {
        var app = new TestApp();
        Task call = app.A.InvokeAsync(() => app.A.Log.Add("early"));
        Assert.Empty(app.A.Log);
        Pump(app, 1);
        Assert.Equal(new[] { "early" }, app.A.Log);
        Assert.True(call.IsCompletedSuccessfully);
    }

    [Fact]
    public void ClearPostedCancelsPendingInvocations()
    {
        var app = new TestApp();
        Task call = app.A.InvokeAsync(() => { });
        TEventQueue.ClearPosted();
        Assert.True(call.IsCanceled);
    }

    // ── modal loops ───────────────────────────────────────────────────────────

    private sealed class ScriptedDialog : TDialog
    {
        private readonly DateTime _deadline = DateTime.UtcNow.AddSeconds(10);
        public ScriptedDialog(TRect bounds) : base(bounds, "Modal") { }
        public Action? BeforeEachPass { get; set; }
        public bool Finish { get; set; }
        public override void GetEvent(ref TEvent ev)
        {
            BeforeEachPass?.Invoke();
            base.GetEvent(ref ev);
            if (Finish || DateTime.UtcNow > _deadline) EndModal(Views.cmCancel);
        }
    }

    [Fact]
    public void ContinuationsOfAViewUnderAModalDialogRunInTheDialogsLoop()
    {
        var app = new TestApp();
        var io = new TaskCompletionSource<string>();
        Task op = app.A.RunAsync(async _ => app.A.Log.Add(await io.Task));
        var dialog = new ScriptedDialog(new TRect(5, 5, 45, 15));
        bool completed = false;
        dialog.BeforeEachPass = () =>
        {
            if (!completed) { completed = true; OnWorker(() => io.SetResult("during modal")); }
            else if (op.IsCompleted) dialog.Finish = true;
        };

        app.DeskTop!.ExecView(dialog);

        Assert.Equal(new[] { "during modal" }, app.A.Log);
        Assert.True(op.IsCompletedSuccessfully);
    }

    [Fact]
    public void AnOperationCanAwaitAModalDialogItOpensWithoutDeadlock()
    {
        var app = new TestApp();
        var io = new TaskCompletionSource();
        ushort result = 0;
        Task op = app.A.RunAsync(async _ =>
        {
            await io.Task;
            var dialog = new ScriptedDialog(new TRect(5, 5, 45, 15));
            // The dialog's nested loop runs inside this continuation; an InvokeAsync it awaits still gets delivered.
            Task inner = app.A.InvokeAsync(() => app.A.Log.Add("inside modal"));
            dialog.BeforeEachPass = () => { if (inner.IsCompleted) dialog.Finish = true; };
            result = app.DeskTop!.ExecView(dialog);
            await inner;
            app.A.Log.Add("after modal");
        });

        io.SetResult();
        PumpUntil(app, () => op.IsCompleted);
        Assert.True(op.IsCompletedSuccessfully);
        Assert.Equal(Views.cmCancel, result);
        Assert.Equal(new[] { "inside modal", "after modal" }, app.A.Log);
    }

    // ── failures and misuse ───────────────────────────────────────────────────

    [Fact]
    public void FailedOperationIsReportedOnceAndNeverUnobserved()
    {
        int unobserved = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, _) => Interlocked.Increment(ref unobserved);
        TaskScheduler.UnobservedTaskException += handler;
        try
        {
            var app = new TestApp();
            var io = new TaskCompletionSource();
            Discard(app, io);                                // the returned task is dropped on purpose
            io.SetException(new TimeoutException("server did not answer"));
            PumpUntil(app, () => app.Failures.Count == 1);
            Pump(app, 4);
            var failure = Assert.Single(app.Failures);
            Assert.IsType<TimeoutException>(failure.Error);
            Assert.Same(app.A, failure.Source);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.Equal(0, unobserved);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= handler;
        }

        static void Discard(TestApp app, TaskCompletionSource io) =>
            _ = app.A.RunAsync(async _ => await io.Task);
    }

    [Fact]
    public void SynchronousFailureOfTheOperationIsReportedTooAndTheCallerIsNotThrownAt()
    {
        var app = new TestApp();
        Task op = app.A.RunAsync(_ => throw new ArgumentException("bad"));
        Assert.True(op.IsFaulted);
        Pump(app, 4);
        Assert.IsType<ArgumentException>(Assert.Single(app.Failures).Error);
    }

    [Fact]
    public void RunAsyncOffTheUiThreadIsRefused()
    {
        var app = new TestApp();
        Exception? error = null;
        OnWorker(() =>
        {
            try { app.A.RunAsync(_ => Task.CompletedTask); }
            catch (Exception ex) { error = ex; }
        });
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void TheScopedContextRefusesBlockingSendFromAWorkerAndIsNotLeftCurrent()
    {
        var app = new TestApp();
        SynchronizationContext? captured = null;
        SynchronizationContext? before = SynchronizationContext.Current;
        _ = app.A.RunAsync(_ => { captured = SynchronizationContext.Current; return Task.CompletedTask; });

        Assert.NotNull(captured);
        Assert.Same(before, SynchronizationContext.Current);
        Exception? error = null;
        OnWorker(() =>
        {
            try { captured!.Send(_ => { }, null); }
            catch (Exception ex) { error = ex; }
        });
        Assert.IsType<NotSupportedException>(error);
    }

    [Fact]
    public void DefaultFailureHookWithoutARunningLoopWritesTraceInsteadOfOpeningABox()
    {
        var app = new PlainApp();
        app.HandleAsyncFailure(app, new InvalidOperationException("no loop"));   // returns at once, no modal box
        app.ShutDown();
    }

    private sealed class PlainApp : TProgram { }
}
