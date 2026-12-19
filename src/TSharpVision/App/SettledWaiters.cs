using System.Linq;

namespace TSharpVision;

/// <summary>
/// The callers that wait for the event loop of one program to have nothing left to do. Any thread adds, the UI thread
/// completes. It knows nothing of the program, so a token or a task that outlives the program does not keep it alive.
/// </summary>
internal sealed class SettledWaiters
{
    private sealed class Waiter(SettledWaiters list)
    {
        public readonly SettledWaiters List = list;
        public readonly TaskCompletionSource Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationTokenRegistration Registration;
        public long Generation;
    }

    // Locked before the event queue, never after it, and never while a task completes.
    private readonly object _lock = new();
    private readonly HashSet<Waiter> _waiters = new();   // each may be canceled by itself
    private volatile int _count;
    private bool _closed;

    /// <summary>Read by every idle pass.</summary>
    public bool Any => _count != 0;

    internal int Count => _count;

    /// <summary>The room the list holds, for tests.</summary>
    internal int Capacity { get { lock (_lock) return _waiters.Capacity; } }

    /// <summary>Adds a waiter for a pass of the event loop that begins after this call.</summary>
    public Task Add(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) return Task.FromCanceled(cancellationToken);
        var waiter = new Waiter(this);
        // Registered first: a token canceled in between is seen by the check below.
        if (cancellationToken.CanBeCanceled)
            waiter.Registration = cancellationToken.UnsafeRegister(static (state, token) =>
            {
                var canceled = (Waiter)state!;
                if (canceled.Completion.TrySetCanceled(token)) canceled.List.Remove(canceled);
            }, waiter);

        bool closed;
        lock (_lock)
        {
            closed = _closed;
            if (!closed && !waiter.Completion.Task.IsCompleted)
            {
                _waiters.Add(waiter);
                _count = _waiters.Count;
                // The loop may be asleep. The number tells the passes that begin after this one from the pass that runs now.
                waiter.Generation = TEventQueue.Wake();
            }
        }
        if (closed) Cancel(waiter);
        return waiter.Completion.Task;
    }

    private void Remove(Waiter waiter)
    {
        lock (_lock)
        {
            _waiters.Remove(waiter);
            _count = _waiters.Count;
            Trim();
        }
    }

    // The scans go over all the room that was ever used, whether the waiters were served or canceled. A quarter keeps this rare.
    private void Trim()
    {
        if (_waiters.Capacity > 1000 && _waiters.Count < _waiters.Capacity / 4) _waiters.TrimExcess();
    }

    /// <summary>Whether a waiter was there before the pass began that has seen <paramref name="generation"/>.</summary>
    public bool AnySince(long generation)
    {
        if (_count == 0) return false;
        lock (_lock)
        {
            foreach (Waiter waiter in _waiters)
                if (waiter.Generation <= generation) return true;
            return false;
        }
    }

    /// <summary>Completes those that were there before the pass began.</summary>
    public void Complete(long generation)
    {
        List<Waiter> done;
        lock (_lock)
        {
            done = _waiters.Where(waiter => waiter.Generation <= generation).ToList();
            _waiters.RemoveWhere(waiter => waiter.Generation <= generation);
            _count = _waiters.Count;
            Trim();
        }
        foreach (Waiter waiter in done)
        {
            waiter.Registration.Unregister();
            waiter.Completion.TrySetResult();
        }
    }

    /// <summary>The event loop begins: waiters are accepted (as before the first one, for which they may wait).</summary>
    public void Open()
    {
        lock (_lock) _closed = false;
    }

    /// <summary>No loop is left to wait for: cancels all, and every later one at once until <see cref="Open"/>.</summary>
    public void Close()
    {
        Waiter[] left;
        lock (_lock)
        {
            _closed = true;
            left = _waiters.ToArray();
            _waiters.Clear();
            _count = 0;
            Trim();
        }
        foreach (Waiter waiter in left) Cancel(waiter);
    }

    private static void Cancel(Waiter waiter)
    {
        waiter.Registration.Unregister();
        waiter.Completion.TrySetCanceled();
    }
}
