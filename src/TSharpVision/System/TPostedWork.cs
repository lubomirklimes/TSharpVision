namespace TSharpVision;

/// <summary>
/// A unit of UI-thread work carried by a post instead of a command. It travels through the same FIFO as
/// <see cref="TView.Post(ushort, IInfo?)"/>, so command posts and work items keep their relative order, and it is
/// delivered by <see cref="TEventQueue.DeliverPostedEvent"/> from whichever loop runs.
/// </summary>
internal abstract class TPostedWork
{
    /// <summary>Runs the work on the UI thread. <paramref name="target"/> is the post's target view.</summary>
    internal abstract void Run(TView target);

    /// <summary>
    /// Called, outside the queue lock and on any thread, instead of <see cref="Run"/> when the work will never run.
    /// Must not throw and must not run application view code.
    /// </summary>
    internal abstract void Drop();

    /// <summary>Whether the work still runs when its target has left the view tree (operation continuations).</summary>
    internal virtual bool RunsWithoutTarget => false;

    /// <summary>Whether the work is to be discarded without running (canceled invocation, abandoned operation).</summary>
    internal virtual bool IsObsolete => false;
}

/// <summary><see cref="TView.Post(Action)"/>: fire and forget; a failure goes to the program's failure hook.</summary>
internal sealed class TCallbackWork(Action callback) : TPostedWork
{
    internal override void Run(TView target)
    {
        try { callback(); }
        catch (Exception ex) { TAsyncFailures.Report(target, null, ex); }
    }

    internal override void Drop() { }
}

/// <summary><see cref="TView.InvokeAsync"/>: completion, exception and cancellation flow through a task.</summary>
internal sealed class TInvocationWork : TPostedWork
{
    private const int Pending = 0, Started = 1, Canceled = 2;

    private readonly Action _callback;
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationToken _token;
    private CancellationTokenRegistration _registration;
    private int _state;

    internal TInvocationWork(Action callback, CancellationToken token)
    {
        _callback = callback;
        _token = token;
    }

    internal Task Task => _completion.Task;

    internal void RegisterCancellation()
    {
        if (_token.CanBeCanceled)
            _registration = _token.Register(static s => ((TInvocationWork)s!).Cancel(), this);
    }

    internal override bool IsObsolete => Volatile.Read(ref _state) == Canceled;

    private void Cancel()
    {
        if (Interlocked.CompareExchange(ref _state, Canceled, Pending) == Pending)
            _completion.TrySetCanceled(_token);
    }

    internal override void Run(TView target)
    {
        _registration.Dispose();
        if (Interlocked.CompareExchange(ref _state, Started, Pending) != Pending) return;
        try
        {
            _callback();
            _completion.TrySetResult();
        }
        catch (Exception ex)
        {
            // The caller asked for completion, so the exception belongs to its task, not to the loop.
            _completion.TrySetException(ex);
        }
    }

    internal override void Drop()
    {
        _registration.Dispose();
        if (Interlocked.CompareExchange(ref _state, Canceled, Pending) == Pending)
            _completion.TrySetCanceled();
    }
}

/// <summary>A continuation of a <see cref="TView.RunAsync"/> operation, posted by its synchronization context.</summary>
internal sealed class TContinuationWork(TAsyncOperation operation, SendOrPostCallback callback, object? state) : TPostedWork
{
    internal override bool RunsWithoutTarget => true;

    internal override bool IsObsolete => operation.IsAbandoned;

    internal override void Run(TView target) => operation.Context.RunInline(callback, state);

    internal override void Drop() => operation.Abandon();
}

/// <summary>Delivers an async failure to <see cref="TProgram.HandleAsyncFailure"/> on the UI thread.</summary>
internal sealed class TFailureWork(TView source, Exception exception) : TPostedWork
{
    internal override void Run(TView target)
    {
        if (target is TProgram program)
            program.HandleAsyncFailure(source, exception);
        else
            TAsyncFailures.Trace(source, exception);
    }

    internal override void Drop() => TAsyncFailures.Trace(source, exception);
}

/// <summary>Routes failures of asynchronous UI work.</summary>
internal static class TAsyncFailures
{
    /// <summary>
    /// Queues <paramref name="exception"/> for the program's <see cref="TProgram.HandleAsyncFailure"/>. It runs on a
    /// later pass of the loop, never inline, so a failing callback cannot reenter the code that reported it. Without
    /// a live program the failure is written to <see cref="System.Diagnostics.Trace"/>.
    /// </summary>
    internal static void Report(TView source, TProgram? program, Exception exception)
    {
        program ??= source.FindProgram();
        if (program == null || !TEventQueue.PostWork(program, new TFailureWork(source, exception)))
            Trace(source, exception);
    }

    internal static void Trace(TView source, Exception exception) =>
        System.Diagnostics.Trace.TraceError(
            $"TSharpVision: asynchronous work of {source.GetType().Name} failed: {exception}");
}

/// <summary>
/// One operation started by <see cref="TView.RunAsync"/>. Owns the cancellation source linked to the view's lifetime
/// and the caller's token, the scoped synchronization context, and the task handed back to the caller.
/// </summary>
internal sealed class TAsyncOperation
{
    private static readonly object s_lock = new();
    private static readonly HashSet<TAsyncOperation> s_active = new();

    private readonly CancellationTokenSource _cancellation;
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _abandoned;

    private TAsyncOperation(TView view, TProgram? program, CancellationToken lifetime, CancellationToken caller)
    {
        View = view;
        Program = program;
        _cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime, caller);
        Context = new TUiSynchronizationContext(this);
    }

    internal TView View { get; }

    /// <summary>The program the view belonged to when the operation started; its shutdown abandons the operation.</summary>
    internal TProgram? Program { get; }

    internal TUiSynchronizationContext Context { get; }

    internal CancellationToken Token => _cancellation.Token;

    internal Task Completion => _completion.Task;

    internal bool IsAbandoned => _abandoned;

    /// <summary>Operations not yet finished or abandoned, for tests and diagnostics.</summary>
    internal static int ActiveCount { get { lock (s_lock) return s_active.Count; } }

    internal static TAsyncOperation Start(TView view, CancellationToken lifetime, CancellationToken caller)
    {
        var operation = new TAsyncOperation(view, view.FindProgram(), lifetime, caller);
        lock (s_lock) s_active.Add(operation);
        return operation;
    }

    /// <summary>Mirrors the operation's task once it completes, on whatever thread completed it.</summary>
    internal void Finish(Task task)
    {
        lock (s_lock) s_active.Remove(this);
        if (_abandoned) { _ = task.Exception; return; }

        if (task.IsCompletedSuccessfully)
        {
            _completion.TrySetResult();
            return;
        }
        if (task.IsCanceled)
        {
            _completion.TrySetCanceled(_cancellation.IsCancellationRequested ? _cancellation.Token : default);
            return;
        }

        AggregateException failure = task.Exception!;   // reading it marks the task observed
        if (_cancellation.IsCancellationRequested
            && failure.InnerExceptions.All(static e => e is OperationCanceledException))
        {
            _completion.TrySetCanceled(_cancellation.Token);
            return;
        }

        _completion.TrySetException(failure.InnerExceptions);
        _ = _completion.Task.Exception;   // reported below; never an UnobservedTaskException
        TAsyncFailures.Report(View, Program, failure.InnerExceptions.Count == 1 ? failure.InnerExceptions[0] : failure);
    }

    /// <summary>
    /// Ends the operation without running anything else of it: its task is canceled, its token is canceled and any
    /// continuation still queued or posted later is discarded.
    /// </summary>
    internal void Abandon()
    {
        if (_abandoned) return;
        _abandoned = true;
        lock (s_lock) s_active.Remove(this);
        _completion.TrySetCanceled();
        try { _cancellation.Cancel(); }
        catch (AggregateException ex) { TAsyncFailures.Trace(View, ex); }
    }

    /// <summary>Abandons every operation started inside <paramref name="program"/>.</summary>
    internal static void AbandonFor(TProgram program)
    {
        TAsyncOperation[] ending;
        lock (s_lock) ending = s_active.Where(o => o.Program == program).ToArray();
        foreach (TAsyncOperation operation in ending) operation.Abandon();
    }
}

/// <summary>
/// The synchronization context of one <see cref="TView.RunAsync"/> operation. It is current only while that
/// operation's code runs on the UI thread, so code outside such an operation never sees it.
/// </summary>
internal sealed class TUiSynchronizationContext(TAsyncOperation operation) : SynchronizationContext
{
    /// <inheritdoc />
    public override void Post(SendOrPostCallback d, object? state)
    {
        ArgumentNullException.ThrowIfNull(d);
        // An abandoned operation's continuation is discarded here: its program is gone.
        TEventQueue.PostWork(operation.View, new TContinuationWork(operation, d, state));
    }

    /// <inheritdoc />
    /// <remarks>Runs inline on the UI thread. Refused elsewhere: it could only be done by blocking a worker on the
    /// UI thread, which deadlocks as soon as the UI thread waits for that worker.</remarks>
    public override void Send(SendOrPostCallback d, object? state)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (!TEventQueue.IsUiThread)
            throw new NotSupportedException("Synchronous dispatch to the TSharpVision UI thread is not supported; use Post.");
        RunInline(d, state);
    }

    /// <inheritdoc />
    public override SynchronizationContext CreateCopy() => this;

    internal void RunInline(SendOrPostCallback d, object? state)
    {
        SynchronizationContext? previous = Current;
        SetSynchronizationContext(this);
        try { d(state); }
        catch (Exception ex) { TAsyncFailures.Report(operation.View, operation.Program, ex); }
        finally { SetSynchronizationContext(previous); }
    }
}
