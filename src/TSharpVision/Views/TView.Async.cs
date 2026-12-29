namespace TSharpVision;

// Asynchronous work that belongs to a view. Every piece runs on the event-loop (UI) thread through the same
// post queue as TView.Post(ushort, IInfo?); see docs/architecture/async-ui.md.
public partial class TView
{
    // A canceled source shared by every view that was shut down before it ever used the async API.
    internal static readonly CancellationTokenSource ClosedAsyncLifetime = CreateClosedLifetime();

    // Null until the view first uses the async API; canceled once the view is shut down. Written only under the
    // event-queue lock (TEventQueue.GetAsyncLifetime / CloseAsyncTarget), read by workers.
    private CancellationTokenSource? _asyncLifetime;

    private static CancellationTokenSource CreateClosedLifetime()
    {
        var source = new CancellationTokenSource();
        source.Cancel();
        return source;
    }

    /// <summary>Whether the view has been shut down, so it accepts no more asynchronous work.</summary>
    internal bool IsAsyncClosed => Volatile.Read(ref _asyncLifetime)?.IsCancellationRequested == true;

    internal CancellationTokenSource GetOrCreateAsyncLifetime() => _asyncLifetime ??= new CancellationTokenSource();

    internal CancellationTokenSource? ExchangeAsyncLifetime(CancellationTokenSource value)
    {
        CancellationTokenSource? previous = _asyncLifetime;
        _asyncLifetime = value;
        return previous;
    }

    private void CloseAsyncLifetime()
    {
        CancellationTokenSource? lifetime = TEventQueue.CloseAsyncTarget(this);
        if (lifetime == null || lifetime == ClosedAsyncLifetime) return;
        // Token callbacks are application code; one that throws must not break the shutdown of the view tree.
        try { lifetime.Cancel(); }
        catch (AggregateException ex) { TAsyncFailures.Report(this, null, ex); }
    }

    /// <summary>The program at the root of this view's owner chain, or null when the view is not in one.</summary>
    internal TProgram? FindProgram()
    {
        TView view = this;
        while (view.owner != null) view = view.owner;
        return view as TProgram;
    }

    /// <summary>
    /// The command that <see cref="TProgram.KeyBindings"/> gives a pressed key, for a control that carries out some commands
    /// itself; zero without one, and for a key that types.
    /// </summary>
    internal ushort BoundCommand(in KeyDownEvent key) =>
        FindProgram()?.KeyBindings is { Count: > 0 } bindings && bindings.TryGetCommand(key, out ushort command)
        && KeyText.PrintableText(key).Length == 0 ? command : (ushort)0;

    /// <summary>
    /// Queues <paramref name="callback"/> to run on the event-loop thread, later, for this view.
    /// <b>Safe to call from any thread.</b>
    /// </summary>
    /// <param name="callback">The work. It may read and change this view and any other view of the program.</param>
    /// <remarks>
    /// The callback shares the FIFO of <see cref="Post(ushort, IInfo?)"/>: posts run in the order they were made, one
    /// per pass of the event loop, from whichever loop runs, including a modal view's nested loop. They wait while an
    /// event put with <see cref="PutEvent(ref TEvent)"/> has not been read yet. It never runs
    /// inline, not even when called on the UI thread. It is dropped if this view has been shut down, or has left the
    /// view tree by its turn. An exception it throws does not leave the event loop: it is passed to
    /// <see cref="TProgram.HandleAsyncFailure"/>.
    /// </remarks>
    public void Post(Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        TEventQueue.PostWork(this, new TCallbackWork(callback));
    }

    /// <summary>
    /// Queues <paramref name="callback"/> to run on the event-loop thread for this view, and returns a task that
    /// completes after it ran. <b>Safe to call from any thread.</b>
    /// </summary>
    /// <param name="callback">The work, run on the UI thread.</param>
    /// <param name="cancellationToken">Cancels the call while it is still waiting for its turn.</param>
    /// <returns>
    /// A task that completes once the callback has run, faults with the exception the callback threw, and is
    /// canceled when the callback will not run: the token was canceled before its turn, this view was shut down,
    /// left the view tree by its turn, or the program shut down first. Its continuations never run inline on the
    /// UI thread's dispatch.
    /// </returns>
    /// <remarks>
    /// Ordering and delivery are those of <see cref="Post(Action)"/>. The exception of a failed callback belongs to
    /// the returned task and is not reported to <see cref="TProgram.HandleAsyncFailure"/>. Never block the UI thread
    /// on the returned task (<c>Wait</c>, <c>Result</c>): it can only complete when that thread runs the loop.
    /// </remarks>
    public Task InvokeAsync(Action callback, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(callback);
        if (cancellationToken.IsCancellationRequested)
            return Task.FromCanceled(cancellationToken);

        var work = new TInvocationWork(callback, cancellationToken);
        work.RegisterCancellation();
        if (!TEventQueue.PostWork(this, work))
            work.Drop();
        return work.Task;
    }

    /// <summary>
    /// Runs an asynchronous operation that belongs to this view. Its code up to the first incomplete
    /// <c>await</c> runs now; after each <c>await</c> it continues on the UI thread, so it can update views
    /// directly. <b>Call on the UI thread.</b>
    /// </summary>
    /// <param name="operation">
    /// The operation. Its token is canceled when <paramref name="cancellationToken"/> is canceled or when this view is
    /// shut down (closing its window, or the program shutting down). Pass it to the awaited I/O, and check it after
    /// every <c>await</c> before touching a view.
    /// </param>
    /// <param name="cancellationToken">A caller's token, such as the one behind a Cancel button.</param>
    /// <returns>
    /// A task that mirrors the operation: completed, canceled (by its token, or because the program shut down before
    /// the operation finished), or faulted. It is safe to discard: a failure is also reported to
    /// <see cref="TProgram.HandleAsyncFailure"/> and is never an unobserved task exception.
    /// </returns>
    /// <remarks>
    /// Continuations are posted through the queue of <see cref="Post(ushort, IInfo?)"/>, one per loop pass, and run
    /// from modal loops too. They keep running after this view is shut down, with the token already canceled, so the
    /// operation can unwind (<c>catch</c>/<c>finally</c>); once the program has shut down they are discarded and the
    /// returned task is canceled. Awaits with <c>ConfigureAwait(false)</c> leave the UI thread on purpose. CPU-heavy
    /// work belongs in <see cref="Task.Run(Func{Task})"/>; naturally asynchronous I/O does not.
    /// </remarks>
    /// <exception cref="InvalidOperationException">Called on a thread other than the UI thread.</exception>
    public Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (!TEventQueue.IsUiThread)
            throw new InvalidOperationException("RunAsync must be called on the TSharpVision UI thread.");
        if (cancellationToken.IsCancellationRequested)
            return Task.FromCanceled(cancellationToken);
        if (IsAsyncClosed)
            return Task.FromCanceled(new CancellationToken(canceled: true));

        TAsyncOperation op = TAsyncOperation.Start(this, TEventQueue.GetAsyncLifetime(this), cancellationToken);
        Task task;
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(op.Context);
        try
        {
            task = operation(op.Token)
                ?? Task.FromException(new InvalidOperationException("The asynchronous operation returned no task."));
        }
        catch (Exception ex)
        {
            task = Task.FromException(ex);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        if (task.IsCompleted)
            op.Finish(task);
        else
            task.ContinueWith(static (t, s) => ((TAsyncOperation)s!).Finish(t), op,
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return op.Completion;
    }
}
