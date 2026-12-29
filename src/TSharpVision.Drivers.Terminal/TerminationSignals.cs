using System.Runtime.InteropServices;

namespace TSharpVision.Drivers.Terminal;

/// <summary>
/// Runs a last action when SIGTERM or SIGHUP is about to end the process. Since .NET 10 the runtime leaves these signals
/// to the system, which ends the process at once: <see cref="AppDomain.ProcessExit"/> is not raised. The signal itself is
/// not changed, so the process still ends by it. The runtime asks the newest registration first: an application that
/// cancels the signal in a later registration goes on without the action, one that does so in an earlier registration
/// goes on after it.
/// </summary>
/// <remarks>
/// That the process still runs says nothing about the signal: an application may work for any time in its handler. All
/// handlers of one signal share one <see cref="PosixSignalContext"/>, so its <see cref="PosixSignalContext.Cancel"/> tells
/// what the handlers asked after this one have decided. Cancelling counts as soon as it is seen; a handler that takes it
/// back later is not supported. See <see cref="MayStillEndProcess"/>.
/// </remarks>
internal sealed class TerminationSignals : IDisposable
{
    // Signals that ran an action and may still end the process. Of the process, not of one driver: a driver may start while
    // a signal is undecided that an earlier one has seen.
    private static readonly List<Delivery> Open = [];

    private readonly PosixSignalRegistration[] _registrations;

    private TerminationSignals(Action beforeEnd)
    {
        void Handle(PosixSignalContext context) => TerminationSignals.Handle(context, beforeEnd);
        _registrations = [PosixSignalRegistration.Create(PosixSignal.SIGTERM, Handle), PosixSignalRegistration.Create(PosixSignal.SIGHUP, Handle)];
    }

    public static TerminationSignals Register(Action beforeEnd) => new(beforeEnd);

    /// <summary>Gets whether a signal may still end the process: no handler has cancelled it, and its handlers are at work or have just ended.</summary>
    public static bool MayStillEndProcess
    {
        get
        {
            lock (Open)
            {
                Open.RemoveAll(static delivery => delivery.IsOver);
                return Open.Count != 0;
            }
        }
    }

    /// <summary>What a registration does; also called by tests, on a thread like that of the runtime.</summary>
    internal static void Handle(PosixSignalContext context, Action beforeEnd)
    {
        if (context.Cancel) return;
        lock (Open) // before the action, so nobody undoes the action in between
        {
            Open.RemoveAll(static old => old.IsOver);
            // Two drivers are asked for the same signal on the same thread: one entry, because only the last would hear of the end.
            if (!Open.Exists(known => known.IsFor(context))) Open.Add(Delivery.OnThisThread(context));
        }
        beforeEnd();
    }

    public void Dispose()
    {
        foreach (PosixSignalRegistration one in _registrations) one.Dispose();
    }

    /// <summary>
    /// One signal, from the first look at it until it is cancelled or its handlers have returned. After that the runtime
    /// sends an uncancelled signal again, which ends the process. A few go on all the same: the first process of a
    /// container, for which the system ignores the signal, and one with native code that handles it.
    /// </summary>
    private sealed class Delivery
    {
        private const int EndTakesAtMost = 1000; // ms, from the return of the last handler: only the system is left to act

        // SIGTERM has a thread of its own, which ends after the last handler. SIGHUP is a work item of the pool. The pool
        // takes the execution context of an item from the thread when the item has ended, and an AsyncLocal is told so. It
        // is also told when a handler works in a context captured before the signal: if that takes longer than
        // EndTakesAtMost, the signal counts as over too early.
        private static readonly AsyncLocal<Delivery?> OfItem = new(static change =>
        {
            if (!change.ThreadContextChanged) return;
            int thread = Environment.CurrentManagedThreadId; // tasks of a handler take the value to other threads
            if (change.PreviousValue is { } left && left._itemThread == thread) left._itemEnded = true;
            if (change.CurrentValue is { } entered && entered._itemThread == thread) entered._itemEnded = false;
        });

        private readonly PosixSignalContext _context;
        private readonly Thread? _ownThread;
        private readonly int _itemThread;
        private volatile bool _itemEnded;
        private long? _endedAt;

        private Delivery(PosixSignalContext context)
        {
            _context = context;
            if (Thread.CurrentThread.IsThreadPoolThread) _itemThread = Environment.CurrentManagedThreadId;
            else _ownThread = Thread.CurrentThread;
        }

        public static Delivery OnThisThread(PosixSignalContext context)
        {
            var delivery = new Delivery(context);
            if (delivery._ownThread == null) OfItem.Value = delivery;
            return delivery;
        }

        public bool IsFor(PosixSignalContext context) => ReferenceEquals(_context, context);

        public bool IsOver
        {
            get
            {
                if (_context.Cancel) return true;
                if (_ownThread is { IsAlive: true } || (_ownThread == null && !_itemEnded))
                {
                    _endedAt = null;
                    return false;
                }
                _endedAt ??= Environment.TickCount64;
                return Environment.TickCount64 - _endedAt >= EndTakesAtMost;
            }
        }
    }
}
