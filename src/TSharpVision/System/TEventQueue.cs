using TSharpVision.Constants;

namespace TSharpVision;

/// <summary>Shared input queue with mouse-click classification and separately targeted posted-event delivery.</summary>
public class TEventQueue : IDisposable
{
    // dblclick 500 ms (C++ had doubleDelay = 8 ticks ≈ 8*55ms)
    /// <summary>Maximum interval in milliseconds between matching button-down events for double-click recognition.</summary>
    public static int DoubleDelay = 500;
    /// <summary>Compatibility preference for swapping mouse buttons; the current queue does not apply it.</summary>
    public static bool MouseReverse = false;

    /// <summary>Initial held-button delay in milliseconds used by mouse auto-repeat classification.</summary>
    public static int RepeatDelay = 500;
    /// <summary>Interval in milliseconds between held-button auto-repeat classifications.</summary>
    public static int AutoDelay = 0;

    private static readonly object _lock = new object();
    private static readonly Queue<TEvent> _queue = new Queue<TEvent>();
    // Reset and producer signaling share the queue lock. Generation also retains wakes
    // that have no queued payload (EndModal, shutdown, and pending-slot changes).
    private static readonly ManualResetEvent _wake = new(false);
    private static long _wakeGeneration;
    internal static bool HasPendingWork { get { lock (_lock) return _queue.Count != 0 || _posts.Count != 0; } }
    internal static long WakeGeneration { get { lock (_lock) return _wakeGeneration; } }
    /// <summary>Wakes an event-loop waiter without synthesizing an input event.</summary>
    public static void WakeEventLoop() => Wake();

    /// <summary>Wakes the loop. A pass that begins afterwards reads the returned generation or a later one.</summary>
    internal static long Wake()
    {
        lock (_lock)
        {
            _wake.Set();
            return ++_wakeGeneration;
        }
    }
    internal static WaitHandle? PrepareWait(long generation)
    {
        lock (_lock)
        {
            if (generation != _wakeGeneration || (_mouseEvents && _queue.Count != 0) || _posts.Count != 0)
                return null;
            _wake.Reset();
            return _wake;
        }
    }

    // Posted events live in their own queue rather than in _queue. An event taken from
    // _queue is handed to whichever group currently owns the event loop, so a modal view
    // running through TGroup.ExecView would receive — and drop — anything meant for a view
    // underneath it. Keeping posts separate lets DeliverPostedEvent hand them straight to
    // their target and leaves ordinary event semantics untouched.
    private static readonly object _postLock = _lock;
    private static readonly Queue<TPostedEvent> _posts = new Queue<TPostedEvent>();

    private static MouseEventType _lastMouse;
    private static MouseEventType _downMouse;
    private static int _downTime;
    private static int _autoTime;

    private static volatile bool _mouseEvents = false;
    private bool disposedValue;

    /// <summary>Whether a mouse button is down, as far as the events read so far tell.</summary>
    internal static bool MouseHeld => _lastMouse.buttons != 0;

    private static int CurrentTick => Environment.TickCount & Int32.MaxValue;

    /// <summary>Resumes shared input delivery and resets mouse-click tracking state.</summary>
    public TEventQueue()
    {
        Resume();
    }

    /// <summary>Enables queued-event retrieval and resets mouse tracking and timers without clearing queued events.</summary>
    public static void Resume()
    {
        _mouseEvents = true;
        // Inicializovat stav
        _lastMouse = default;
        _downMouse = default;
        _downTime = CurrentTick;
        _autoTime = CurrentTick;
        Wake();
    }

    /// <summary>
    /// Forgets every queued event, commands included, and the buttons taken for held: an application has ended, and what
    /// it did not read, such as the quit command of a second Ctrl+C, is not the next one's. Posted events are not
    /// touched; those of the ended application are dropped by <see cref="DropUndeliverablePosts"/>.
    /// </summary>
    internal static void DiscardQueued()
    {
        lock (_lock) _queue.Clear();
        _lastMouse = _downMouse = default;
    }

    /// <summary>
    /// Forgets the user's input: key and mouse events not read yet and the buttons taken for held. Commands and
    /// broadcasts stay, in their order.
    /// </summary>
    internal static void DiscardInput()
    {
        lock (_lock)
        {
            for (int n = _queue.Count; n > 0; n--)
            {
                TEvent ev = _queue.Dequeue();
                if ((ev.What & Events.evMessage) != 0) _queue.Enqueue(ev);
            }
        }
        _lastMouse = _downMouse = default;
    }

    /// <summary>Suspends queued-event retrieval without removing pending events.</summary>
    public static void Suspend()
    {
        _mouseEvents = false;
        Wake();
    }

    /// <summary>Thread-safely appends an event copy to the shared FIFO input queue.</summary>
    public static void Enqueue(TEvent ev)
    {
        lock (_lock)
        {
            _queue.Enqueue(ev);
            Wake();
        }
    }

    // ── posted events ────────────────────────────────────────────────────────

    /// <summary>
    /// Managed id of the thread that runs the event loop, or 0 before one is known.
    ///
    /// Established by <see cref="TProgram"/> when it is constructed and when it starts
    /// running, and otherwise by the first <see cref="DeliverPostedEvent"/> call. Posted
    /// events are only ever delivered on this thread.
    /// </summary>
    public static int UiThreadId { get; private set; }

    /// <summary>True when the caller is running on the event-loop thread.</summary>
    public static bool IsUiThread => UiThreadId == Environment.CurrentManagedThreadId;

    /// <summary>Number of posted events still waiting to be delivered.</summary>
    public static int PostedCount
    {
        get { lock (_postLock) { return _posts.Count; } }
    }

    /// <summary>
    /// Records the calling thread as the event-loop thread.
    ///
    /// <see cref="TProgram"/> does this when it is constructed and when it starts running, so
    /// applications never need to call it. It is public for a host that drives the loop
    /// itself from a thread TSharpVision has not seen; call it from that thread, and only
    /// from it, before pumping <see cref="DeliverPostedEvent"/>.
    /// </summary>
    public static void ClaimUiThread() => UiThreadId = Environment.CurrentManagedThreadId;

    /// <summary>
    /// Queues <paramref name="command"/> for delivery to <paramref name="target"/>.
    /// Safe to call from any thread. Use <see cref="TView.Post(ushort, IInfo?)"/> rather than this directly.
    /// </summary>
    internal static void Post(TView target, ushort command, IInfo? info)
    {
        ArgumentNullException.ThrowIfNull(target);

        lock (_postLock)
        {
            _posts.Enqueue(new TPostedEvent(target, command, info));
            Wake();
        }
    }

    /// <summary>
    /// Queues UI-thread work for <paramref name="target"/>. Safe to call from any thread.
    /// Refused, returning <c>false</c>, when the target has been shut down (unless the work runs without a target)
    /// or the work is already obsolete. The check and the enqueue share the queue lock with
    /// <see cref="CloseAsyncTarget"/>, so work is either refused or queued before the target's shutdown drops it.
    /// </summary>
    internal static bool PostWork(TView target, TPostedWork work)
    {
        lock (_postLock)
        {
            if (work.IsObsolete || (!work.RunsWithoutTarget && target.IsAsyncClosed))
                return false;
            _posts.Enqueue(new TPostedEvent(target, work));
            Wake();
            return true;
        }
    }

    /// <summary>
    /// Marks <paramref name="view"/> as shut down for asynchronous work and returns its lifetime source, if one was
    /// created, so the caller can cancel it outside the lock.
    /// </summary>
    internal static CancellationTokenSource? CloseAsyncTarget(TView view)
    {
        lock (_postLock)
            return view.ExchangeAsyncLifetime(TView.ClosedAsyncLifetime);
    }

    /// <summary>The asynchronous lifetime of <paramref name="view"/>, created on first use.</summary>
    internal static CancellationToken GetAsyncLifetime(TView view)
    {
        lock (_postLock)
            return view.GetOrCreateAsyncLifetime().Token;
    }

    // Work dropped while the lock was held is completed (canceled) only after it is released: dropping can complete
    // tasks and cancel tokens, and token callbacks are application code.
    private static void DropAll(List<TPostedWork>? dropped)
    {
        if (dropped == null) return;
        foreach (TPostedWork work in dropped) work.Drop();
    }

    /// <summary>
    /// Drops the pending posts whose target has left the view tree, releasing those
    /// references, and leaves every still-deliverable post alone.
    ///
    /// This is what an application runs as it shuts down: its own views are detached by then,
    /// so its posts go, while posts belonging to any other live application are untouched.
    /// Undeliverable posts would be discarded on their turn anyway; this just stops them
    /// holding their targets alive until a loop next runs.
    /// </summary>
    internal static void DropUndeliverablePosts()
    {
        List<TPostedWork>? dropped = null;
        lock (_postLock)
        {
            int count = _posts.Count;
            for (int i = 0; i < count; i++)
            {
                TPostedEvent post = _posts.Dequeue();
                bool keep = post.Work is not { } work
                    ? post.Target.CanReceivePostedEvents
                    : !work.IsObsolete && (work.RunsWithoutTarget || post.Target.CanReceivePostedEvents);
                if (keep)
                    _posts.Enqueue(post);
                else if (post.Work != null)
                    (dropped ??= new()).Add(post.Work);
            }
        }
        DropAll(dropped);
    }

    /// <summary>
    /// Drops every pending post without delivering it, releasing the target references —
    /// including posts belonging to other live applications, so this is a whole-process
    /// reset rather than per-application cleanup. Shutdown uses
    /// <see cref="DropUndeliverablePosts"/> instead.
    /// </summary>
    /// <remarks>Pending <see cref="TView.InvokeAsync"/> tasks are canceled and pending <see cref="TView.RunAsync"/>
    /// operations are abandoned, so nothing waits on a post that will never be delivered.</remarks>
    public static void ClearPosted()
    {
        List<TPostedWork>? dropped = null;
        lock (_postLock)
        {
            foreach (TPostedEvent post in _posts)
                if (post.Work != null) (dropped ??= new()).Add(post.Work);
            _posts.Clear();
        }
        DropAll(dropped);
    }

    /// <summary>
    /// Delivers at most one posted event, as an <c>evCommand</c> handed straight to its
    /// target's <see cref="TView.HandleEvent"/>.
    ///
    /// <see cref="TProgram.GetEvent"/> calls this once per pass, so posts are delivered from
    /// every event loop — including the nested one a modal view runs through
    /// <see cref="TGroup.ExecView"/> — without that modal view ever seeing them.
    ///
    /// A host driving its own loop may call this directly. It refuses to do anything on any
    /// thread other than the event-loop thread, so view code never runs on a worker; the post
    /// simply stays queued until the loop picks it up.
    ///
    /// A post whose target has left the view tree is discarded rather than delivered.
    ///
    /// <see cref="TProgram.GetEvent"/> does not call this while an event put with <see cref="TView.PutEvent(ref TEvent)"/> waits to be
    /// read, because posted work may put one too and there is room for one. A host that calls this itself decides that itself.
    /// </summary>
    /// <returns><c>true</c> when a post was taken off the queue.</returns>
    public static bool DeliverPostedEvent()
    {
        if (UiThreadId == 0)
            ClaimUiThread();       // first thread to pump is the event-loop thread
        else if (!IsUiThread)
            return false;          // never run view code on a worker

        TPostedEvent post;
        lock (_postLock)
        {
            if (_posts.Count == 0) return false;
            post = _posts.Dequeue();
        }

        // Dispatch outside the lock: the handler may post again, or open a modal view whose
        // nested loop re-enters this method.
        if (post.Work is { } work)
        {
            if (work.IsObsolete || (!work.RunsWithoutTarget && !post.Target.CanReceivePostedEvents))
                work.Drop();       // canceled, abandoned, or its target is gone
            else
                work.Run(post.Target);
            return true;
        }

        if (!post.Target.CanReceivePostedEvents)
            return true;           // target is gone — taken off the queue and dropped

        TEvent ev = default;
        ev.What = Constants.Events.evCommand;
        ev.message.command = post.Command;
        ev.message.infoPtr = post.Info;
        post.Target.HandleEvent(ref ev);

        return true;
    }

    /// <summary>
    /// Pulls the next queued event into <paramref name="ev"/>. Mirrors
    /// upstream <c>TEventQueue::getMouseEvent</c> (mis-named upstream — it
    /// actually serves all queued events: mouse, broadcast and command).
    /// Returns <c>evNothing</c> when the queue is empty.
    /// </summary>
    public static void GetMouseEvent(ref TEvent ev)
    {
        GetNextEvent(ref ev);
    }

    /// <summary>Removes the next queued event and updates mouse classification; sets evNothing when suspended or empty.</summary>
    public static void GetNextEvent(ref TEvent ev)
    {
        if (!_mouseEvents)
        {
            ev.What = Events.evNothing;
            return;
        }

        lock (_lock)
        {
            if (_queue.Count > 0)
            {
                ev = _queue.Dequeue();

                // For evMouseDown: run full click-detection to add doubleClick
                // and update _lastMouse, _downMouse, _downTime.
                // For evMouseUp / evMouseMove: only update _lastMouse so that
                // the next evMouseDown sees buttons==0 and correctly
                // recognises the transition (otherwise a second drag never
                // starts because _lastMouse.buttons stays non-zero after the
                // first drag ends).
                if (ev.What == Events.evMouseDown)
                    HandleClickDetection(ref ev);
                else if (ev.What == Events.evMouseWheel)
                {
                    // Wheel events can carry held physical buttons, but they do not
                    // describe a button transition. Do NOT update _lastMouse or the next real
                    // evMouseDown would see non-zero buttons and fail to
                    // detect the DOWN transition correctly.
                }
                else if ((ev.What & Events.evMouse) != 0)
                    _lastMouse = ev.mouse;  // keep state tracking current

                return;
            }
        }

        ev.What = Events.evNothing;
    }

    private static void HandleClickDetection(ref TEvent ev)
    {
        var m = ev.mouse;
        int now = CurrentTick;

        if (m.buttons == 0 && _lastMouse.buttons != 0)
        {
            ev.What = Events.evMouseUp;
            _lastMouse = m;
            return;
        }

        if (m.buttons != 0 && _lastMouse.buttons == 0)
        {
            // double‑click?
            if (m.buttons == _downMouse.buttons
                && m.where == _downMouse.where
                && now - _downTime <= DoubleDelay
                && (_downMouse.eventFlags & Events.meDoubleClick) == 0)
            {
                m.eventFlags |= Events.meDoubleClick;
            }

            // A driver marks a press outside the window, which another held button allows. It is no part of a press.
            m.eventFlags &= ~Events.meOutside;
            _downMouse = m;
            _downTime = now;
            _autoTime = now + RepeatDelay;
            ev.What = Events.evMouseDown;
            ev.mouse = m;
            _lastMouse = m;
            return;
        }

        if (m.where != _lastMouse.where)
        {
            ev.What = Events.evMouseMove;
            m.eventFlags |= Events.meMouseMoved;
            ev.mouse = m;
            _lastMouse = m;
            return;
        }

        if (m.buttons != 0 && now >= _autoTime)
        {
            _autoTime = now + AutoDelay;
            ev.What = Events.evMouseAuto;
            _lastMouse = m;
            return;
        }

        ev.What = Events.evNothing;
    }

    /// <summary>
    /// Every field of the queue except <c>disposedValue</c> is static, so an instance owns
    /// nothing: disposal exists only to let an application deterministically stop input
    /// delivery when it is finished with the queue.
    ///
    /// <paramref name="disposing"/> gates that. Suspending is a change to process-wide state
    /// shared with every other live application, so it must only happen on a deterministic
    /// call — never from a finalizer, which runs at an arbitrary time on the finalizer thread
    /// and would suspend the queue out from under whoever is using it now.
    /// </summary>
    protected virtual void Dispose(bool disposing)
    {
        if (disposedValue) return;
        disposedValue = true;

        if (disposing)
            Suspend();
    }

    // No finalizer: there is no unmanaged resource to release, and the only thing
    // Dispose does is mutate shared static state, which a finalizer must not touch.

    /// <summary>Deterministically suspends process-wide queue delivery through the disposal hook.</summary>
    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }
}
