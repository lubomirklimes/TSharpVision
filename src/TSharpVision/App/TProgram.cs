using TSharpVision.Constants;

namespace TSharpVision;

/// <summary>Root view that owns the desktop, menu bar, status line, and application event loop.</summary>
public class TProgram : TGroup
{
    /// <summary>Application palette family selected for rendering standard controls.</summary>
    public enum AP : ushort
    {
        /// <summary>Use the standard color display palette.</summary>
        Color = 0,
        /// <summary>Use the black-and-white display palette.</summary>
        BlackWhite = 1,
        /// <summary>Use the monochrome display palette.</summary>
        Monochrome = 2
    }

    // Entry 62 was \x00 in the earlier port; restored to \x38 (dark-gray-on-cyan)
    // to match the original Borland / RHIDE TV definition.
    /// <summary>Packed display attributes for the standard color application palette.</summary>
    public const string cpColor = "\x71\x70\x78\x74\x20\x28\x24\x17\x1F\x1A\x31\x31\x1E\x71\x00" +
        "\x37\x3F\x3A\x13\x13\x3E\x21\x00\x70\x7F\x7A\x13\x13\x70\x7F\x00" +
        "\x70\x7F\x7A\x13\x13\x70\x70\x7F\x7E\x20\x2B\x2F\x78\x2E\x70\x30" +
        "\x3F\x3E\x1F\x2F\x1A\x20\x72\x31\x31\x30\x2F\x3E\x31\x13\x38\x00";

    /// <summary>Packed display attributes for the black-and-white application palette.</summary>
    public const string cpBlackWhite = "\x70\x70\x78\x7F\x07\x07\x0F\x07\x0F\x07\x70\x70\x07\x70\x00" +
        "\x07\x0F\x07\x70\x70\x07\x70\x00\x70\x7F\x7F\x70\x07\x70\x07\x00" +
        "\x70\x7F\x7F\x70\x07\x70\x70\x7F\x7F\x07\x0F\x0F\x78\x0F\x78\x07" +
        "\x0F\x0F\x0F\x70\x0F\x07\x70\x70\x70\x07\x70\x0F\x07\x07\x07\x00";

    /// <summary>Packed display attributes for the monochrome application palette.</summary>
    public const string cpMonochrome = "\x70\x07\x07\x0F\x70\x70\x70\x07\x0F\x07\x70\x70\x07\x70\x00" +
        "\x07\x0F\x07\x70\x70\x07\x70\x00\x70\x70\x70\x07\x07\x70\x07\x00" +
        "\x70\x70\x70\x07\x07\x70\x70\x70\x0F\x07\x07\x0F\x70\x0F\x70\x07" +
        "\x0F\x0F\x07\x70\x07\x07\x70\x07\x07\x07\x70\x0F\x07\x07\x07\x00";

    private static readonly TPalette color = new TPalette(cpColor, cpColor.Length);
    private static readonly TPalette blackwhite = new TPalette(cpBlackWhite, cpBlackWhite.Length);
    private static readonly TPalette monochrome = new TPalette(cpMonochrome, cpMonochrome.Length);

    private static readonly TPalette[] palettes =
    {
        color,
        blackwhite,
        monochrome
    };

    /// <summary>Application reference initialized to this root program.</summary>
    public TProgram Application { get; set; }
    /// <summary>Status-line view displaying context-sensitive shortcuts.</summary>
    public TStatusLine? StatusLine { get; set; }
    /// <summary>Top-level menu view for application commands.</summary>
    public TMenuBar? MenuBar { get; set; }
    /// <summary>Desktop group that owns application windows.</summary>
    public TDeskTop? DeskTop { get; set; }
    /// <summary>Palette family used to resolve standard application colors.</summary>
    /// <remarks>Assigning this property does not repaint; use <see cref="SetAppPalette"/> to switch a running program.</remarks>
    public AP AppPalette { get; set; }

    /// <summary>
    /// Switches the logical application palette family and repaints the whole program, including buffered and
    /// modal views, in this one call. Selecting the current family does nothing.
    /// </summary>
    /// <param name="palette">The palette family to resolve standard application colors with.</param>
    /// <remarks>
    /// Call on the UI thread of a constructed, running program. To start in a family, set <see cref="AppPalette"/>
    /// from an <see cref="InitScreen"/> override instead. Only the logical palette changes: the screen mode, shadow
    /// size, <see cref="TView.showMarkers"/> and the driver's colors are left as they are, and views that draw fixed
    /// attributes or their own color schemes keep them. <see cref="SetScreenMode"/> selects a legacy mode and
    /// re-derives the family from <see cref="TScreen.ScreenMode"/>.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="palette"/> is not a defined family.</exception>
    /// <exception cref="ObjectDisposedException">The program has been shut down.</exception>
    public void SetAppPalette(AP palette)
    {
        if (!Enum.IsDefined(palette))
            throw new ArgumentOutOfRangeException(nameof(palette), palette, "Undefined application palette family.");
        ObjectDisposedException.ThrowIf(_shutDown, this);
        if (AppPalette == palette) return;
        AppPalette = palette;
        Redraw();
    }

    /// <summary>Single pending event returned before normal queued input.</summary>
    protected static TEvent Pending;

    /// <summary>The program constructed last, until it shuts down: how one whose constructor failed is found.</summary>
    /// <remarks>Keeps no program alive; one with posted work or a pending event is alive because of that.</remarks>
    internal static TProgram? Newest => s_newest != null && s_newest.TryGetTarget(out TProgram? program) ? program : null;
    private static WeakReference<TProgram>? s_newest;

    /// <summary>
    /// Ends what was constructed of a program whose constructor failed, with the work it has posted: nobody else can.
    /// <paramref name="earlier"/>, the newest one before, stays.
    /// </summary>
    internal static void EndUnfinished(TProgram? earlier)
    {
        if (Newest is not { } unfinished || unfinished == earlier) return;
        try { unfinished.ShutDown(); }
        catch (Exception ex) { InputTrace.Log("Shutdown", $"the unfinished application: {ex.GetType().Name}: {ex.Message}"); }
        TDisplay.ForgetApplication();
    }

    // The program whose PutEvent wrote Pending, or null once it is read or when a subclass wrote the slot itself.
    // The slot is process-wide, but its event belongs to that program and ends with it (DiscardOwnPendingEvent).
    private static TProgram? _pendingOwner;

    // Commands and broadcasts of posted work that a view read while it waited for the pointer or a key (TView.KeyEvent,
    // TView.MouseEvent), each with the modal view whose loop read it (null: the program's own). They are read after the
    // pending slot and before new input, only by that loop: another dialog could take a cmOK for its own. They end with it.
    private List<(TEvent Event, TView? Modal)>? _passedOver;

    private TView? RunningModal => ReferenceEquals(ModalTopView, this) ? null : ModalTopView;

    private int NextPassedOver => _passedOver is { Count: > 0 } waiting ? waiting.FindIndex(kept => ReferenceEquals(kept.Modal, RunningModal)) : -1;

    /// <summary>Whether the last event <see cref="GetEvent"/> gave out was put by posted work, not by input or idle work.</summary>
    internal bool LastEventFromPost { get; set; }

    /// <summary>Whether an event waits that the event loop reads before new input; another PutEvent could replace it.</summary>
    internal bool HasWaitingEvent => Pending.What != Events.evNothing || NextPassedOver >= 0;

    // The event that waited in the slot when an automation action began. The action may run application code, whose PutEvent
    // would replace it. An action can run a loop in which others are performed, so they nest.
    private sealed record HeldEvent(TEvent Event, TProgram? Owner, TView? Modal, HeldEvent? Outer);

    private HeldEvent? _held;

    /// <summary>
    /// <see cref="HasWaitingEvent"/> as an action sees it: also when the event is held back for the running loop meanwhile. For the
    /// loop itself there is nothing to read then.
    /// </summary>
    internal bool HasWaitingOrHeldEvent
    {
        get
        {
            if (HasWaitingEvent) return true;
            for (HeldEvent? held = _held; held != null; held = held.Outer)
                if (ReferenceEquals(held.Modal, RunningModal)) return true;
            return false;
        }
    }

    /// <summary>Takes the event out of the pending slot until <see cref="ReleaseWaitingEvent"/>. Null when there is none of this program.</summary>
    internal object? HoldWaitingEvent()
    {
        if (Pending.What == Events.evNothing || (_pendingOwner != null && _pendingOwner != this)) return null;
        _held = new(Pending, _pendingOwner, RunningModal, _held);
        Pending = default;
        _pendingOwner = null;
        return _held;
    }

    /// <summary>Puts the event back. One that was put meanwhile is read right after it.</summary>
    internal void ReleaseWaitingEvent(object? token)
    {
        if (token is not HeldEvent held || !ReferenceEquals(_held, held)) return;   // none, or the program has shut down
        _held = held.Outer;
        if (Pending.What != Events.evNothing) KeepPassedOver([Pending]);
        Pending = held.Event;
        _pendingOwner = held.Owner;
        TEventQueue.Wake();
    }

    /// <summary>Gives events back that a waiting view passed over, in their order.</summary>
    internal void KeepPassedOver(List<TEvent> events)
    {
        if (_shutDown) return;
        TView? modal = RunningModal;
        (_passedOver ??= new()).InsertRange(0, events.ConvertAll(ev => (ev, modal)));   // read before what is left
        TEventQueue.Wake();
    }

    /// <summary>Drops what was kept for the loop of a modal view that has ended.</summary>
    internal void DropPassedOver(TView modal) => _passedOver?.RemoveAll(kept => ReferenceEquals(kept.Modal, modal));

    // Idle / CPU-throttle bookkeeping.
    /// <summary>Environment tick count, in milliseconds, at the last idle-time measurement.</summary>
    internal static int LastIdleClock;
    /// <summary>Accumulated idle duration in milliseconds.</summary>
    internal static int InIdleTime;
    /// <summary>Whether idle processing is currently active.</summary>
    internal static bool InIdle;
    /// <summary>Nonzero inhibits yielding the CPU during idle processing.</summary>
    protected static byte DoNotReleaseCPU;
    /// <summary>Nonzero disables the standard Alt+number window-selection handler.</summary>
    protected static byte DoNotHandleAltNumber;

    // Zeroes the idle accumulator so suspend/resume bridges don't leak
    // measured idle ticks across pauses.
    /// <summary>Clears accumulated idle time and restarts measurement from the current environment tick count.</summary>
    public static void ResetIdleTime()
    {
        InIdleTime = 0;
        LastIdleClock = Environment.TickCount;
    }

    /// <summary>Creates the root at the current screen size, claims the UI thread, and constructs standard application views.</summary>
    public TProgram()
        : base(new TRect(0, 0, TScreen.ScreenWidth, TScreen.ScreenHeight))
    {
        // The thread that builds the program owns the screen and runs the event loop, so it
        // is the thread posted events are delivered on.
        TEventQueue.ClaimUiThread();

        Application = this;
        s_newest = new(this);
        InitScreen();
        state = Views.sfVisible | Views.sfSelected | Views.sfFocused | Views.sfModal | Views.sfExposed;
        size.x = TScreen.ScreenWidth;
        size.y = TScreen.ScreenHeight;
        options = 0;
        buffer = TScreen.ScreenBuffer;

        StatusLine = InitStatusLine(GetExtent());
        MenuBar = InitMenuBar(GetExtent());
        DeskTop = InitDesktop(GetExtent());

        // Upstream insert order: statusLine, menuBar, deskTop.
        // Each Insert sends the new child to the front of the z-list
        // and selects it, so deskTop ends up as `current`.
        if (StatusLine != null)
            Insert(StatusLine);

        if (MenuBar != null)
            Insert(MenuBar);

        if (DeskTop != null)
            Insert(DeskTop);
    }

    /// <summary>
    /// Keys that mean a command in this program, beside those of its menus, its status line and its controls. They belong to
    /// this program alone and end with it. On macOS they begin with the Command keys for the clipboard, undo and redo;
    /// elsewhere there are none.
    /// </summary>
    public TKeyBindings KeyBindings { get; } = new(OperatingSystem.IsMacOS());

    /// <summary>Finalizer hook for the root program; deterministic shutdown remains the caller's responsibility.</summary>
    ~TProgram()
    {
    }


    Func<TView, TEvent, bool> HasMouse = (TView p, TEvent ev)
        => ((p.state & Views.sfVisible) != 0) && p.MouseInView(ev.mouse.where);

    /// <inheritdoc />
    public override void GetEvent(ref TEvent @event)
    {
        LastEventFromPost = false;
        bool dispatching = TGroup.ReadsToDispatch;
        TGroup.ReadsToDispatch = false;   // what runs inside this pass reads for itself
        if (TGroup.EventLoopDepth != 0) ObjectDisposedException.ThrowIf(_shutDown, this);
        // Unwind nested modal loops after the root accepted termination. Menus
        // also understand cmCancel; leave final quit validation to the root loop.
        if (endState != 0 && ModalTopView != null && ModalTopView != this)
        {
            CancelModalView(out @event);
            return;
        }
        long wakeGeneration = TEventQueue.WakeGeneration;
        // Pixel-graphics layers follow views opened/moved/closed over them before this frame is presented.
        TSharpVision.Drivers.PixelGraphicsSynchronization.BeforePresent(this);
        TScreen.ActiveDriver.PumpMessages();
        if (TGroup.LeavingLoops)
        {
            // Left just now: what is queued waits for the next run instead of being lost in a loop that ends.
            @event = default;
            if (ModalTopView != null && ModalTopView != this) CancelModalView(out @event);
            return;
        }

        // One posted event per pass. Every loop reaches this method through the owner chain,
        // including the nested one a modal view runs via TGroup.ExecView, so a post always
        // gets delivered straight to its target no matter who currently owns dispatch.
        // Taking only one keeps posts and input from starving each other.
        // Posted work may put an event, and there is one pending slot: while an earlier event waits
        // to be read, the post waits too, as new input does. It is read below, so the post has its
        // turn on the next pass unless the handler of that event puts another one.
        bool deliveredPost = !HasWaitingEvent && TEventQueue.DeliverPostedEvent();
        LastEventFromPost = false;   // the post may have run a loop of its own

        if (Pending.What != Events.evNothing)
        {
            @event = Pending;
            Pending = default;   // with the object it names, such as a closed window
            _pendingOwner = null;
            LastEventFromPost = deliveredPost;   // the slot was empty before the post
            if (InputTrace.Enabled)
                InputTrace.LogEvent("Stage4-GetEvent(Pending)", @event);
        }
        else if (NextPassedOver is >= 0 and int next)
        {
            @event = _passedOver![next].Event;
            _passedOver.RemoveAt(next);
            LastEventFromPost = true;
            if (InputTrace.Enabled)
                InputTrace.LogEvent("Stage4-GetEvent(PassedOver)", @event);
        }
        else
        {
            @event.GetNextEvent(TScreen.ActiveDriver);
            if (@event.What == Events.evNothing)
            {
                Idle();
                // Posted work of this pass may still be followed by what an override does after this method; the next pass tells.
                NotifyIdleBoundary(dispatching && !deliveredPost, wakeGeneration);
                // All owning/modal loops retrieve through here. A direct non-loop probe
                // remains nonblocking, as before. Finish the current Idle pass before waiting.
                if (TGroup.EventLoopDepth != 0 && !deliveredPost && DoNotReleaseCPU == 0
                    && !_shutDown && endState == 0 && (ModalTopView is not TGroup modal || modal.endState == 0)
                    && !HasWaitingEvent)
                {
                    int timeout = GetIdleWaitTimeout();
                    if (timeout < -1) throw new InvalidOperationException("Idle wait timeout must be -1 or nonnegative.");
                    WaitHandle? wake = TEventQueue.PrepareWait(wakeGeneration);
                    if (wake != null)
                    {
                        if (TScreen.ActiveDriver is TSharpVision.Drivers.IIdleWaitDriver waitingDriver)
                            waitingDriver.WaitForEvent(timeout, wake);
                        else
                            wake.WaitOne(timeout < 0 ? 100 : Math.Min(timeout, 100));
                    }
                }
            }
            else if (InputTrace.Enabled)
                InputTrace.LogEvent("Stage4-GetEvent(driver)", @event);
        }

        if (deliveredPost || @event.What != Events.evNothing) _refreshPasses = 0;
        // Before the status line and every view, modal loops and menus included: they all read through here.
        if (@event.What == Events.evKeyDown || @event.What == Events.evKeyUp)
            NormalizeKeyEvent(ref @event);

        if (StatusLine != null)
        {
            if (((@event.What & Events.evKeyDown) != 0) ||
                (((@event.What & Events.evMouseDown) != 0) &&
                 (FirstThat<TEvent>(HasMouse, @event) == StatusLine)))
            {
                if (InputTrace.Enabled)
                    InputTrace.LogEvent("Stage4-StatusLinePreFilter(before)", @event);
                StatusLine.HandleEvent(ref @event);
                if (InputTrace.Enabled)
                    InputTrace.LogEvent("Stage4-StatusLinePreFilter(after)", @event);
            }
        }
        // Native close, Ctrl+C and ordinary queued quit remain application requests
        // even while a modal owns dispatch. Honor the application's virtual handler
        // (including veto/confirmation) on the UI thread, outside all queue locks.
        if (@event.What == Events.evCommand && @event.message.command == Views.cmQuit
            && ModalTopView != null && ModalTopView != this)
        {
            HandleEvent(ref @event);
            @event.What = Events.evNothing;
        }

    }

    private static void CancelModalView(out TEvent @event)
    {
        @event = default;
        @event.What = Events.evCommand;
        @event.message.command = Views.cmCancel;
    }

    // True while an IEventLoopObserver callback runs; loops it starts are not observed.
    private bool _observingIdleBoundary;

    // The opt-in observer boundary (IEventLoopObserver documents the contract enforced here), and after it the callers of
    // WaitForSettledAsync. What the observer queues is still to be done.
    private void NotifyIdleBoundary(bool mayBeSettled, long generation)
    {
        if (!_observingIdleBoundary && TScreen.ActiveDriver is TSharpVision.Drivers.IEventLoopObserver observer && IsAtIdleBoundary)
        {
            _observingIdleBoundary = true;
            try { observer.OnIdleBoundary(this); }
            finally { _observingIdleBoundary = false; }
        }
        if (_settled.Any && mayBeSettled) CompleteSettled(generation);
    }

    private bool IsAtIdleBoundary => TGroup.EventLoopDepth != 0 && !_shutDown && endState == 0
        && (ModalTopView is not TGroup modal || modal.endState == 0) && !HasWaitingEvent && !TEventQueue.HasPendingWork;

    // ── settled ───────────────────────────────────────────────────────────────

    private readonly SettledWaiters _settled = new();

    // Idle passes in a row that were asked for only because idle work itself had changed the enabled commands.
    private int _refreshPasses;
    private const int MaxRefreshPasses = 4;

    /// <summary>
    /// Completes at the end of an idle pass, begun after this call, that found nothing to do; see TAutomation.WaitForSettledAsync.
    /// </summary>
    internal Task WaitForSettledAsync(CancellationToken cancellationToken) => _settled.Add(cancellationToken);

    internal int SettledWaiterCount => _settled.Count;

    private void CompleteSettled(long generation)
    {
        if (!IsAtIdleBoundary || HasWaitingOrHeldEvent || TGroup.LeavingLoops || !_settled.AnySince(generation)) return;
        if (!commandSetChanged)
        {
            _refreshPasses = 0;
            _settled.Complete(generation);
        }
        // Idle work changed commands after Idle had told the views; the next pass tells them. A program that changes them in
        // every pass is not kept running for that: it stays unsettled and goes on at its own pace.
        else if (_refreshPasses < MaxRefreshPasses)
        {
            _refreshPasses++;
            TEventQueue.Wake();
        }
    }

    private int _loops;   // more than one when the program is run again from inside its own loop

    internal void LoopBegins()
    {
        _loops++;
        _refreshPasses = 0;
        if (!_shutDown) _settled.Open();
    }

    internal void LoopEnded()
    {
        if (--_loops == 0) _settled.Close();
    }

    /// <summary>
    /// Gives a key press or release read by <see cref="GetEvent"/> its semantic identity before anything handles it.
    /// The default applies <see cref="KeypadKeys.Normalize"/>; a program that must see keys exactly as the driver
    /// reported them overrides this.
    /// </summary>
    protected virtual void NormalizeKeyEvent(ref TEvent @event) => KeypadKeys.Normalize(ref @event);

    /// <inheritdoc />
    public override TPalette GetPalette()
    {
        return palettes[(int)AppPalette];
    }

    /// <inheritdoc />
    public override void HandleEvent(ref TEvent @event)
    {
        if (InputTrace.Enabled && @event.What != Events.evNothing)
            InputTrace.LogEvent("Stage5-TProgram.HandleEvent(entry)", @event);

        // Host console resize.
        // Intercept before base.HandleEvent so the event is not dispatched
        // to children (TProgram owns the relayout; children resize via growMode).
        if (@event.What == Events.evCommand
            && @event.message.command == Views.cmScreenResized)
        {
            HandleScreenResize();
            ClearEvent(ref @event);
            return;
        }

        // Alt+1..9 selects the numbered desktop window by broadcasting cmSelectWindowNum.
        // Must run BEFORE base.HandleEvent so the key is processed here first.
        if (DoNotHandleAltNumber == 0 && @event.What == Events.evKeyDown)
        {
            char ac = TMenuView.GetAltChar(
                @event.keyDown.keyCode,
                @event.keyDown.charScan.charCode,
                @event.keyDown.controlKeyState);
            if (ac >= '1' && ac <= '9'
                && CanMoveFocus())
            {
                if (DeskTop != null)
                {
                    TEvent selEv = default;
                    selEv.What = Events.evBroadcast;
                    selEv.message.command = Views.cmSelectWindowNum;
                    selEv.message.infoInt = (short)(ac - '0');
                    DeskTop.HandleEvent(ref selEv);
                    if (selEv.What == Events.evNothing)
                        ClearEvent(ref @event);
                }
            }
        }

        // Track help window closure: when the non-modal help window is closed it
        // broadcasts cmClosingWindow so we can clear the reference.
        if (@event.What == Events.evBroadcast
            && @event.message.command == Views.cmClosingWindow
            && ReferenceEquals(@event.message.infoPtr, _helpWindow))
        {
            _helpWindow = null;
        }

        base.HandleEvent(ref @event);

        // A key that nothing has used, as a menu shortcut (TMenuView.KeyToHotKey): the command is read with the next event.
        if (@event.What == Events.evKeyDown && KeyBindings.TryGetCommand(@event.keyDown, out ushort bound) && CommandEnabled(bound))
        {
            TEvent command = default;
            command.What = Events.evCommand;
            command.message.command = bound;
            PutEvent(ref command);
            ClearEvent(ref @event);
        }

        if (@event.What == Events.evCommand)
        {
            if (@event.message.command == Views.cmQuit)
            {
                EndModal(Views.cmQuit);
                ClearEvent(ref @event);
                return;
            }

            // application-level cmHelp dispatch. The viewer window is inserted
            // non-modally into the desktop so the user can keep it open while
            // working in other windows. If a help window is already open it is
            // brought to the front instead of opening a second one.
            if (@event.message.command == Views.cmHelp)
            {
                // Close notifications are queued; do not reuse a detached window
                // if another request arrives before its notification is dispatched.
                if (_helpWindow != null && !ReferenceEquals(_helpWindow.owner, DeskTop))
                    _helpWindow = null;
                if (_helpWindow != null)
                {
                    _helpWindow.Select();
                    ClearEvent(ref @event);
                }
                else if (OpenHelpWindow())
                {
                    ClearEvent(ref @event);
                }
            }

            // Help search from anywhere (a menu item or status-line key): open help if needed, then search it.
            if (@event.message.command == Views.cmHelpSearch)
            {
                if (_helpWindow != null && !ReferenceEquals(_helpWindow.owner, DeskTop))
                    _helpWindow = null;
                if (_helpWindow != null || OpenHelpWindow())
                {
                    ClearEvent(ref @event);
                    if (_helpWindow is { } window)
                    {
                        window.Select();
                        window.Viewer?.Search();
                    }
                }
            }
        }
    }

    // Builds a help window for the current context from GetHelpCollection, or from GetHelpFile when the program has
    // no collection with files, and hands it to ExecuteHelp. Returns false when the program supplies no help.
    private bool OpenHelpWindow()
    {
        var window = CreateHelpWindow(GetHelpCtx());
        if (window == null || DeskTop == null || ValidView(window) == null) return false;
        ExecuteHelp(window);
        return true;
    }

    private THelpWindow? CreateHelpWindow(ushort context)
    {
        var collection = GetHelpCollection();
        if (collection != null && collection.Files.Count > 0)
            return new THelpWindow(collection, context);
        return GetHelpFile() is { } hf ? new THelpWindow(hf, context) : null;
    }

    // Help for a modal view. A modal loop never passes an unhandled cmHelp to HandleEvent: it ends in
    // EventError. So a modal dialog's Help button or F1 runs the topic as a modal window above that dialog; closing it
    // returns to the dialog with its state. Returns false, changing nothing, when the program supplies no help.
    internal bool ExecuteModalHelp(TGroup host, ushort context)
    {
        var window = CreateHelpWindow(context);
        // ValidView shuts an invalid window down itself.
        if (window == null || ValidView(window) == null) return false;
        try { host.ExecView(window); }
        finally { window.ShutDown(); }
        return true;
    }

    /// <summary>
    /// Returns the application's help collection, or null to use <see cref="GetHelpFile"/>. When it has files, F1 help
    /// opens the topic from the first registered file that defines the context, and help search covers every file.
    /// </summary>
    /// <remarks>The program does not dispose the collection; the application owns it.</remarks>
    public virtual THelpCollection? GetHelpCollection() => null;

    // application-supplied help-file factory. Default returns null, which suppresses the
    // cmHelp dispatch above. Subclasses override to bind a THelpFile.
    /// <summary>Returns the application help store, or null to disable standard help dispatch; override to supply help topics.</summary>
    public virtual THelpFile? GetHelpFile() => null;

    // inserts the help window non-modally into the desktop. Split out so smoke
    // tests can intercept this step without reimplementing the cmHelp dispatch.
    /// <summary>Inserts the help window into the desktop for nonmodal interaction.</summary>
    protected virtual void ExecuteHelp(THelpWindow window)
    {
        if (InsertWindow(window) != null)
        {
            _helpWindow = window;
        }
    }

    private THelpWindow? _helpWindow;

    /// <summary>Updates context-sensitive status and command notifications between input events.</summary>
    public virtual void Idle()
    {
        if (StatusLine != null)
            StatusLine.Update();

        if (commandSetChanged)
        {
            Message(this, Events.evBroadcast, Views.cmCommandSetChanged, null);
            commandSetChanged = false;
        }
    }

    /// <summary>Returns milliseconds until application Idle work is next required, or -1 for no deadline.</summary>
    /// <returns>A nonnegative maximum wait in milliseconds, or -1 when no application deadline exists.</returns>
    /// <remarks>Called on the UI thread after Idle only when no immediate work remains. Override for periodic application
    /// work; recompute from a monotonic clock. Queue a framework event when a background producer changes
    /// an earlier deadline. Idle now runs once per empty pass, then the loop waits. DoNotReleaseCPU bypasses waiting.</remarks>
    protected virtual int GetIdleWaitTimeout() => -1;

    /// <summary>Chooses palette and shadow settings for the current logical screen mode.</summary>
    public virtual void InitScreen()
    {
        if ((TScreen.ScreenMode & (TScreen.SM)0x00FF) != TDisplay.SM.Mono)
        {
            TView.shadowSize = (TScreen.ScreenMode & TDisplay.SM.Font8x8) != 0
                ? new TPoint(1, 1)
                : new TPoint(2, 1);
            showMarkers = false;

            if ((TScreen.ScreenMode & (TScreen.SM)0x00FF) == TDisplay.SM.BW80)
                AppPalette = AP.BlackWhite;
            else
                AppPalette = AP.Color;
        }
        else
        {
            TView.shadowSize = new TPoint(0, 0);
            showMarkers = true;
            AppPalette = AP.Monochrome;
        }
    }

    /// <summary>Application hook for reporting allocation failure; the default takes no action.</summary>
    public virtual void OutOfMemory() { /* empty by design */ }

    /// <summary>
    /// Reports a failure of asynchronous UI work of this program: an exception thrown by a
    /// <see cref="TView.Post(Action)"/> callback, or an operation started with <see cref="TView.RunAsync"/> that
    /// ended with an exception other than its own cancellation. Called on the UI thread, on a later pass of the
    /// event loop than the failure, once per failure.
    /// </summary>
    /// <param name="source">The view the work belonged to. It may have been closed since.</param>
    /// <param name="exception">The failure.</param>
    /// <remarks>
    /// The default shows the message in an error box while this program's event loop runs, and otherwise writes the
    /// exception to <see cref="System.Diagnostics.Trace"/>. Override it to log, retry or show something else. An
    /// exception thrown from an override leaves the event loop like an exception thrown from
    /// <see cref="TView.HandleEvent"/>. <see cref="TView.InvokeAsync"/> failures are not reported here: they belong
    /// to the task it returns.
    /// </remarks>
    public virtual void HandleAsyncFailure(TView source, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(exception);
        if (!_shutDown && endState == 0 && TGroup.EventLoopDepth != 0 && DeskTop != null)
        {
            string text = string.IsNullOrWhiteSpace(exception.Message) ? exception.GetType().Name : exception.Message;
            MsgBox.MessageBox(DeskTop, text, (ushort)(MsgBox.mfError | MsgBox.mfOKButton));
        }
        else
        {
            TAsyncFailures.Trace(source, exception);
        }
    }

    /// <inheritdoc />
    /// <inheritdoc />
    /// <remarks>A program that has shut down has no loop left to read the event, so the post is dropped rather than
    /// left for the next program in the process.</remarks>
    public override void PutEvent(ref TEvent ev)
    {
        if (_shutDown) return;
        Pending = ev;
        _pendingOwner = this;
        TEventQueue.Wake();
    }

    // Ends this program's claim on the process-wide pending slot. An event another program wrote stays: only the
    // writer's own end discards it. A slot with no recorded writer was set directly by a subclass; with one
    // application at a time per process, the program that is ending is the one it was meant for.
    internal void DiscardOwnPendingEvent()
    {
        _passedOver = null;
        _held = null;
        DiscardOwnPendingSlot();
    }

    private void DiscardOwnPendingSlot()
    {
        if (Pending.What == Events.evNothing || (_pendingOwner != null && _pendingOwner != this))
            return;
        Pending = default;
        _pendingOwner = null;
    }

    /// <summary>The same for input and a cancel only; another command or broadcast waits for the next <see cref="Run"/>.</summary>
    internal void DiscardOwnPendingInput()
    {
        if ((Pending.What & Events.evMessage) == 0 || Pending.message.command == Views.cmCancel) DiscardOwnPendingSlot();
        _passedOver?.RemoveAll(static kept => kept.Event.What == Events.evCommand && kept.Event.message.command == Views.cmCancel);
    }

    /// <summary>Claims the calling thread as the UI thread and runs the modal application event loop until termination.</summary>
    public virtual void Run()
    {
        TEventQueue.ClaimUiThread();
        Execute();
    }

    // Host console resize handler.
    // Called when TProgram.HandleEvent receives cmScreenResized.
    // At this point TScreen.ScreenWidth/Height/ScreenBuffer have already been
    // updated by the driver (in PumpMessages).
    //
    // TProgram::setScreenMode (minus the video-mode flip); applies to all child views via growMode.
    /// <summary>Applies driver-updated screen dimensions and buffer to the root and resizes children using their grow modes.</summary>
    protected virtual void HandleScreenResize()
    {
        if (InputTrace.Enabled)
            InputTrace.Log("Resize",
                $"HandleScreenResize start: {TScreen.ScreenWidth}x{TScreen.ScreenHeight} " +
                $"bufSame={ReferenceEquals(buffer, TScreen.ScreenBuffer)}");

        // Whether the cell grid is the one this root is already laid out for. A driver may report a
        // resize that leaves it unchanged (a console's buffer-size record that arrives after the size
        // was already read, say), and the repaint below must not depend on the size having moved.
        bool sameSize = size.x == TScreen.ScreenWidth && size.y == TScreen.ScreenHeight;

        // 1. Sync root buffer BEFORE ChangeBounds.
        buffer = TScreen.ScreenBuffer;

        // 2. Clear stale console content BEFORE drawing the new layout.
        TScreen.ClearScreen();

        // 3. Resize root group; propagates sizes to all children via CalcBounds + ChangeBounds. 
        TRect r = new TRect(0, 0, TScreen.ScreenWidth, TScreen.ScreenHeight);
        ChangeBounds(r);

        if (InputTrace.Enabled)
            InputTrace.Log("Resize",
                $"HandleScreenResize after ChangeBounds: bufSame={ReferenceEquals(buffer, TScreen.ScreenBuffer)}");

        // 4. Reset exposure so child groups receive fresh buffers at the new size
        //    on the next draw cycle.
        SetState(Views.sfExposed, false);
        Redraw();
        SetState(Views.sfExposed, true);

        // 5. With the size unchanged, nothing above has painted: ChangeBounds repaints through the
        //    children's own ChangeBounds, which it only reaches when the size differs. The screen was
        //    cleared in step 2 and the root now holds the driver's new, empty buffer, so without this
        //    the views stay laid out and working behind a blank screen until something else draws.
        if (sameSize)
            Redraw();
    }

    // Real video-mode change is a driver concern: the mode goes to TScreen.SetVideoMode, which records it as the
    // logical mode, and the root then refreshes palette, geometry and drawing from it.
    /// <summary>
    /// Selects a logical screen mode and repaints the program in it: <see cref="TDisplay.SM.CO80"/> selects
    /// <see cref="AP.Color"/>, <see cref="TDisplay.SM.BW80"/> <see cref="AP.BlackWhite"/> and
    /// <see cref="TDisplay.SM.Mono"/> <see cref="AP.Monochrome"/>, through <see cref="InitScreen"/>, which also sets
    /// shadows and markers. Zero keeps the current <see cref="TScreen.ScreenMode"/> and only re-derives and repaints.
    /// </summary>
    /// <param name="mode">
    /// A legacy mode, normalized by <see cref="TScreen.FixCrtMode"/> (an unknown low byte becomes CO80, and
    /// <see cref="TDisplay.SM.Font8x8"/> is kept), or zero to refresh from the current mode.
    /// </param>
    /// <remarks>
    /// Shipped drivers keep their physical display, so no resolution, font or row count changes; only the logical
    /// mode and what <see cref="InitScreen"/> derives from it do. To change the palette family alone, leaving shadows,
    /// markers and the mode as they are, use <see cref="SetAppPalette"/>.
    /// </remarks>
    public void SetScreenMode(ushort mode)
    {
        TRect r;
        // Zero is not a mode Turbo Vision runs in (FixCrtMode would turn it into CO80). Before 1.2 this method
        // ignored its argument, and callers that set TScreen.ScreenMode themselves pass 0 to apply it.
        if (mode != 0)
            TScreen.SetVideoMode(mode);
        InitScreen();
        // syncScreenBuffer() equivalent: re-grab the driver's buffer.
        buffer = TScreen.ScreenBuffer;
        r = new TRect(0, 0, TScreen.ScreenWidth, TScreen.ScreenHeight);
        ChangeBounds(r);
        // Upstream order: re-expose, then redraw. Redrawing while unexposed paints nothing, which left the previous
        // palette on screen whenever the size was unchanged and ChangeBounds had not repainted.
        SetState(Views.sfExposed, false);
        SetState(Views.sfExposed, true);
        Redraw();
    }

    /// <summary>
    /// Determines whether the desktop's currently selected validation-enabled control permits focus to leave.
    /// The framework calls this before Alt+number window selection and window insertion; derived programs may
    /// override it to add an application-level focus policy.
    /// </summary>
    public virtual bool CanMoveFocus()
        => DeskTop != null && DeskTop.Valid(Views.cmReleasedFocus);

    /// <summary>
    /// Validates and executes a dialog modally, optionally initializing it from managed data and copying accepted
    /// results back. The helper takes lifecycle ownership of the dialog and always shuts it down, but does not call
    /// <see cref="IDisposable.Dispose"/>. Group/dialog aggregate data must be supplied as a compatible
    /// <see cref="TDataRecord"/>; cancellation leaves that record unchanged.
    /// </summary>
    /// <param name="dialog">Dialog whose active use ends when this method returns.</param>
    /// <param name="data">Optional aggregate record used for initialization and accepted-result extraction.</param>
    /// <returns>The modal result, or <see cref="Views.cmCancel"/> when validation or execution cannot start.</returns>
    public virtual ushort ExecuteDialog(TDialog? dialog, object? data = null)
    {
        if (dialog == null)
            return Views.cmCancel;
        if (ValidView(dialog) == null)
            return Views.cmCancel;
        if (DeskTop == null)
        {
            dialog.ShutDown();
            return Views.cmCancel;
        }

        ushort result = Views.cmCancel;
        try
        {
            if (data != null)
                dialog.SetData(data);

            result = DeskTop.ExecView(dialog);
            if (result != Views.cmCancel && data != null)
            {
                object extracted = data;
                dialog.GetData(ref extracted);
                if (data is TDataRecord target && extracted is TDataRecord source)
                    CopyRecordValues(source, target);
            }
            return result;
        }
        finally
        {
            dialog.ShutDown();
        }
    }

    private static void CopyRecordValues(TDataRecord source, TDataRecord target)
    {
        if (source.Size != target.Size || source.Segments.Count != target.Segments.Count)
            throw new InvalidOperationException("The accepted dialog data layout changed during execution.");

        for (int i = 0; i < source.Segments.Count; i++)
        {
            TDataRecord.Segment sourceSegment = source.Segments[i];
            TDataRecord.Segment targetSegment = target.Segments[i];
            if (sourceSegment.Offset != targetSegment.Offset || sourceSegment.Size != targetSegment.Size)
                throw new InvalidOperationException("The accepted dialog data layout changed during execution.");
            target.SetValue(i, sourceSegment.Value);
        }
    }

    /// <summary>
    /// Validates a window, checks the virtual focus-movement policy, and inserts it into the desktop.
    /// On validation or focus rejection the window is shut down according to the managed Close lifecycle but is
    /// not disposed. A successful return is the inserted window owned and selected by the desktop.
    /// </summary>
    public virtual TWindow? InsertWindow(TWindow? window)
    {
        if (window == null || ValidView(window) == null)
            return null;
        if (!CanMoveFocus())
        {
            window.ShutDown();
            return null;
        }

        if (DeskTop == null)
        {
            window.ShutDown();
            return null;
        }

        DeskTop.Insert(window);
        return window;
    }

    /// <summary>Returns a view that accepts the validation command; otherwise shuts it down and returns null.</summary>
    public TView? ValidView(TView? p)
    {
        if (p == null) return null;
        if (!p.Valid(Views.cmValid)) { p.ShutDown(); return null; }
        return p;
    }

    private volatile bool _shutDown;

    // Directory, with a trailing separator, of the file last accepted by an Open file dialog of this program.
    // Lives only as long as this program: nothing is saved and other programs in the process have their own.
    internal string? FileDialogSessionDirectory { get; set; }

    /// <summary>The root view has no owner, so it stays a valid post target until shutdown.</summary>
    internal override bool CanReceivePostedEvents => !_shutDown;

    /// <inheritdoc />
    public override void ShutDown()
    {
        _shutDown = true;
        if (Newest == this) s_newest = null;
        _settled.Close();
        EndModal(Views.cmQuit);
        TEventQueue.Wake();
        _helpWindow = null;

        StatusLine = null;
        MenuBar = null;
        DeskTop = null;
        base.ShutDown();

        // Operations started by RunAsync in this program end now: their tokens were canceled as their views shut
        // down above, and nothing of them runs after this point.
        TAsyncOperation.AbandonFor(this);

        // After base.ShutDown every view of this program is detached, so its pending posts
        // are the undeliverable ones. Dropping them releases the view tree without touching
        // posts that belong to another live application — the post queue is process-wide.
        TEventQueue.DropUndeliverablePosts();
        // Likewise the pending slot: an event this program put there and never read is not the next program's.
        DiscardOwnPendingEvent();
    }

    /// <summary>Hook for temporarily releasing application interaction with the host; the base program takes no action.</summary>
    public virtual void Suspend() { }
    /// <summary>Hook for restoring application interaction after suspension; the base program takes no action.</summary>
    public virtual void Resume() { }

    /// <summary>Creates a one-row status line at the bottom of the supplied cell bounds with the default quit shortcut.</summary>
    public virtual TStatusLine? InitStatusLine(TRect r)
    {
        r.a.y = r.b.y - 1;

        return new TStatusLine(r,
            new TStatusDef(0, 0xFFFF) +
            //new TStatusItem("~F1~ Help", 1, CommandCodes.cmHelp) +
            new TStatusItem(TSharpVisionIntl.Get("Status_AltX_ExitDash", "~Alt-X~ Exit"), Keys.kbAltX, Views.cmQuit) +
            new TStatusItem(null, Keys.kbF10, Views.cmMenu) +
            new TStatusItem(null, Keys.kbAltF3, Views.cmClose) +
            new TStatusItem(null, Keys.kbF5, Views.cmZoom) +
            new TStatusItem(null, Keys.kbCtrlF5, Views.cmResize)
            );
    }
    
    /// <summary>Creates an empty menu bar in the top row of the supplied cell bounds.</summary>
    public virtual TMenuBar? InitMenuBar(TRect r)
    {
        r.b.y = r.a.y + 1;
        return new TMenuBar(r, (TMenu?)null);
    }
    
    /// <summary>Creates a desktop within the screen bounds, reserving the menu and status areas.</summary>
    public virtual TDeskTop? InitDesktop(TRect r)
    {
        if (MenuBar != null)
            r.a.y += MenuBar.size.y;
        else
            r.a.y++;

        if (StatusLine != null)
            r.b.y -= StatusLine.size.y;
        else
            r.b.y--;

        return new TDeskTop(r);
    }
}
