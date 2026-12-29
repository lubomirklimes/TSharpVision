using TSharpVision.Constants;

namespace TSharpVision;

/// <summary>A view that owns a circular list of child views and coordinates their drawing, focus, event routing, and modal execution.</summary>
public class TGroup : TView
{
    /// <summary>Type identifier used to register and restore this object in a stream.</summary>
    public new static readonly string Name = "TGroup";

    /// <summary>Currently selected child, or null when no child is selected.</summary>
    public TView? current;
    /// <summary>Last child in the circular sibling list; its Next link identifies the first child.</summary>
    public TView? last;

    /// <summary>Command result requested for the current modal loop; zero keeps the loop running.</summary>
    public ushort endState;

    /// <summary>Optional cell buffer used to retain this group's rendered content.</summary>
    public ScreenBuffer? buffer;
    /// <summary>Nested drawing-lock count; the final unlock redraws the group.</summary>
    public byte lockFlag;

    // The instance FreeBuffer() released. It stays in `buffer` so GetBuffer() can reuse the
    // allocation, but until GetBuffer() revives it it is not an image of this group: it holds
    // what was drawn before the release, laid out for the size the group had then. Held by
    // reference rather than as a flag so that it describes that one instance — a buffer assigned
    // to the public field afterwards (TProgram adopts the driver's) is live without further ado.
    private ScreenBuffer? _freedBuffer;

    /// <summary>
    /// The buffer this group may draw through and its children may write into: the retained
    /// buffer, or null when there is none or <see cref="FreeBuffer"/> has released it.
    /// </summary>
    /// <remarks>
    /// Every size change of a buffered group goes through <see cref="FreeBuffer"/> and
    /// <see cref="GetBuffer"/> in <see cref="ChangeBounds"/>, and <see cref="GetBuffer"/> only
    /// revives a released buffer of exactly the current size, so a live buffer always fits the
    /// group's current bounds.
    /// </remarks>
    internal ScreenBuffer? LiveBuffer => ReferenceEquals(buffer, _freedBuffer) ? null : buffer;

    /// <summary>Current drawing clip rectangle in group-local character cells.</summary>
    public TRect clip;

    // Containers may reserve decoration outside the region available to children.
    // Keep transient redraw clipping separate from that persistent content boundary.
    internal virtual TRect ChildClip => clip;
    /// <summary>Current pre-process, focused, or post-process phase of event dispatch.</summary>
    public phaseType phase;

    /// <summary>Creates an empty group with the specified owner-relative cell bounds.</summary>
    public TGroup(TRect bounds) 
        : base(bounds) 
    {
        current = null;
        last = null;
        phase = phaseType.phFocused;
        buffer = null;
        lockFlag = 0;
        endState = 0;

        options |= Views.ofSelectable | Views.ofBuffered;
        clip = GetExtent();
        eventMask = 0xFFFF;
    }

    /// <summary>Finalizes the group without invoking view shutdown or disposing child views.</summary>
    ~TGroup() { }

    /// <summary>
    /// Awakens streamed children in circular-list order after the complete group graph is linked.
    /// Overrides that add group work should normally call base so descendants receive their callbacks.
    /// </summary>
    public override void Awaken() => ForEachView(view => view.Awaken());

    /// <inheritdoc />
    /// <remarks>Shuts down and removes owned children before detaching this group.</remarks>
    public override void ShutDown()
    {
        // Avoid problems if a hidden or unselectable TView was forced to be
        // selected. Marek Bojarski <bojarski@if.uj.edu.pl>
        ResetCurrent();
        // Autation-safe traversal. The original p.Prev()-based loop
        // assumed each p.ShutDown() removed p from the list (mutating `last`).
        // TWindow.ShutDown() was previously a no-op and did not remove itself,
        // causing an infinite loop whenever the group contained open windows.
        // This pattern — always take `last`, shut it down, repeat — is safe
        // regardless of how many child views remain and does not depend on
        // p.Prev() returning a valid next pointer after list mutation.
        while (last != null)
        {
            TView p = last;
            p.ShutDown(); // expected to call owner.Remove(this) via base.ShutDown()
        }
        FreeBuffer();
        current = null;
        base.ShutDown();
    }

    /// <summary>Runs a child modally and returns its terminating command, restoring the prior owner, selection, and command set afterward.</summary>
    public virtual ushort ExecView(TView p)
    {
        if (p == null) return Views.cmCancel;

        ushort saveOptions = p.options;
        TGroup? saveOwner = p.owner;
        TView? saveTopView = ModalTopView;
        TView? saveCurrent = current;
        TCommandSet saveCommands = new TCommandSet();
        GetCommands(saveCommands);

        int oldLock = lockFlag;
        bool inserted = false;
        TProgram? program = FindProgram();
        ModalTopView = p;
        try
        {
            p.options = (ushort)(p.options & ~Views.ofSelectable);
            p.SetState(Views.sfModal, true);
            SetCurrent(p, selectMode.enterSelect);
            if (saveOwner == null)
            {
                Insert(p);
                inserted = true;
            }

            if (lockFlag != 0) { lockFlag = 1; Unlock(); }
            return p.Execute();
        }
        finally
        {
            p.SetState(Views.sfActive, false);
            lockFlag = (byte)oldLock;
            if (inserted && p.owner == this)
                Remove(p);
            SetCurrent(saveCurrent, selectMode.leaveSelect);
            p.SetState(Views.sfModal, false);
            p.options = saveOptions;
            ModalTopView = saveTopView;
            program?.DropPassedOver(p);
            SetCommands(saveCommands);
        }
    }
    /// <inheritdoc />
    public override void EndModal(ushort command)
    {
        if ((state & Views.sfModal) != 0)
        {
            endState = command;
            TEventQueue.Wake();
        }
        else
            base.EndModal(command);
    }

    /// <summary>Forwards an unhandled-event notification to the owner.</summary>
    public virtual void EventError(TEvent ev)
    {
        owner?.EventError(ev);
    }

    [ThreadStatic] internal static int EventLoopDepth;

    // Set by a loop that dispatches what it reads, right before it reads, and taken by the program's GetEvent. Unset, the
    // reader waits for something of its own (the release of a button, a key), and the program is not settled meanwhile.
    [ThreadStatic] internal static bool ReadsToDispatch;

    // Set by a driver that takes the whole program off the screen for a while: every group's loop of this thread ends with
    // cmCancel, whatever its views say to it. An application that is closed is asked by Valid as ever.
    [ThreadStatic] internal static bool LeavingLoops;

    /// <summary>
    /// Modal entry point reused by <see cref="TProgram"/>. Drains events
    /// through <see cref="HandleEvent"/> until <see cref="EndModal"/> sets
    /// <see cref="endState"/> and the command validates.
    /// </summary>
    public override ushort Execute()
    {
        EventLoopDepth++;
        bool dispatching = ReadsToDispatch;   // of the loop whose GetEvent override runs this one before it reads
        var program = this as TProgram;
        try
        {
            program?.LoopBegins();
            do
            {
                endState = 0;
                do
                {
                    TEvent e = default;
                    ReadsToDispatch = true;
                    GetEvent(ref e);
                    ReadsToDispatch = false;   // an override may not have asked the program
                    HandleEvent(ref e);
                    if (e.What == Events.evCommand && e.message.command == Views.cmScreenResized)
                        ResizeProgram(ref e);
                    if (e.What != Events.evNothing)
                        EventError(e);
                } while (endState == 0 && !LeavingLoops);
                // The request has reached validation. Clear the pending modal end
                // while validation runs so GetEvent does not auto-cancel dialogs
                // opened by Valid (for example, an editor's unsaved-file prompt).
                ushort command = endState;
                endState = 0;
                if (!LeavingLoops && Valid(command) && !LeavingLoops)
                {
                    endState = command;
                    return command;
                }
                if (LeavingLoops) return endState = Views.cmCancel;
            } while (true);
        }
        finally
        {
            EventLoopDepth--;
            ReadsToDispatch = dispatching;
            program?.LoopEnded();
        }
    }

    // A modal loop never hands an unhandled command to the program, but a screen resize is the program's: the driver has
    // already replaced the screen buffer. Unless the program takes the new one, every view keeps drawing into the old
    // one, and all cell text stays off the screen, also after the modal view has ended. The modal views themselves have
    // seen the command before (a dropdown closes and puts it back).
    private void ResizeProgram(ref TEvent @event)
    {
        TGroup? root = owner;
        while (root != null && root is not TProgram) root = root.owner;
        if (root == null) return; // this is the program, or a group outside one (an embedded surface)
        root.HandleEvent(ref @event);

        // A dialog keeps its place, which a smaller screen may no longer show: a modal view must stay reachable.
        if (owner is not { } desk) return; // the application's own handler removed this view
        desk.ForEachView(view =>
        {
            if ((view.state & Views.sfModal) == 0) return;
            int x = Math.Max(0, Math.Min(view.origin.x, desk.size.x - view.size.x));
            int y = Math.Max(0, Math.Min(view.origin.y, desk.size.y - view.size.y));
            if (x != view.origin.x || y != view.origin.y) view.MoveTo(x, y);
        });
    }

    /// <summary>Links a view before the target child without performing the higher-level visibility and selection updates of InsertBefore.</summary>
    public void InsertView(TView p, TView? target)
    {
        p.owner = this;
        if (target != null)
        {
            target = target.Prev();
            p.Next = target.Next;
            target.Next = p;
        }
        else
        {
            if (last == null)
                p.Next = p;
            else
            {
                p.Next = last.Next;
                last.Next = p;
            }
            last = p;
        }
    }
    
    /// <summary>Detaches a child and updates drawing and selection without shutting down or disposing the child.</summary>
    public void Remove(TView p)
    {
        if (!ReferenceEquals(p.owner, this)) return;
        TView? previousCurrent = current;
        ushort saveState = p.state;
        p.Hide();
        RemoveView(p);
        p.owner = null;
        p.Next = null;
        if ((saveState & Views.sfVisible) != 0)
            p.Show();
        // Hiding a selectable child resets selection. Removing a background
        // window must not steal focus from the window the user has activated.
        if (!ReferenceEquals(previousCurrent, p) && previousCurrent != null
            && ReferenceEquals(previousCurrent.owner, this)
            && (previousCurrent.state & (Views.sfVisible | Views.sfDisabled)) == Views.sfVisible)
            SetCurrent(previousCurrent, selectMode.normalSelect);
    }

    /// <summary>Unlinks a child from the circular list without performing the visibility and selection updates of Remove.</summary>
    public void RemoveView(TView? p)
    {
        // Membership first, then splice one ring edge. Lifecycle belongs to Remove.
        var member = FirstThat((child, sought) => ReferenceEquals(child, sought), p);
        if (member == null) return;
        var predecessor = ReferenceEquals(member.Next, member) ? null : member.Prev();
        if (predecessor != null) predecessor.Next = member.Next;
        if (ReferenceEquals(last, member)) last = predecessor;
    }
    /// <summary>Selects the first visible child that permits selection.</summary>
    public void ResetCurrent() 
    {
        SetCurrent(ResetCurrentTarget(), selectMode.normalSelect);
    }

    /// <summary>The child <see cref="ResetCurrent"/> selects: the first visible child that permits selection.</summary>
    internal virtual TView? ResetCurrentTarget() => FirstMatch(Views.sfVisible, Views.ofSelectable);

    private void FocusView(TView? p, bool enable)
    {
        if ((state & Views.sfFocused) != 0 && p != null)
            p.SetState(Views.sfFocused, enable);
    }

    /// <summary>Changes the selected child and updates focus according to the selection-transition mode.</summary>
    /// <param name="p">View to make current; null leaves the group with no current view.</param>
    /// <param name="mode">Selection-transition mode applied while changing the current view.</param>
    public void SetCurrent(TView? p, selectMode mode)
    {
        if (current != p)
        {
            Lock();
            FocusView(current, false);
            if (mode != selectMode.enterSelect)
                if (current != null)
                    current.SetState(Views.sfSelected, false);
            if (mode != selectMode.leaveSelect)
                if (p != null)
                    p.SetState(Views.sfSelected, true);
            if ((state & Views.sfFocused) != 0 && p != null)
                p.SetState(Views.sfFocused, true);
            current = p;
            Unlock();
        }
    }

    /// <summary>Selects the next eligible sibling; true follows Next links and false follows predecessor links.</summary>
    public void SelectNext(bool forwards) => FindNext(forwards)?.Select();

    /// <summary>
    /// Focuses the next eligible sibling as <see cref="SelectNext"/> would select it, but through <see cref="TView.Focus"/>,
    /// so a current view marked <see cref="Views.ofValidate"/> may refuse to be left. Returns false on refusal.
    /// </summary>
    internal bool FocusNext(bool forwards)
    {
        TView? p = FindNext(forwards);
        if (p == null || ReferenceEquals(p, current)) return true;
        if (p.Focus()) return true;
        // The Tab direction a group box recorded for this key was never consumed.
        (p as TGroupBox)?.ForgetTabEntry();
        return false;
    }

    private TView? FindNext(bool forwards)
    {
        if (current == null) return null;
        TView? p = current;
        do
        {
            p = forwards ? p.Next : p.Prev();
            if (p is null) return null;
        } while (!(
            (((p.state & (Views.sfVisible | Views.sfDisabled)) == Views.sfVisible)
             && (p.options & Views.ofSelectable) != 0)
            || p == current));
        return p;
    }

    /// <summary>
    /// Focuses this group on behalf of <paramref name="child"/>, which <see cref="TView.Focus"/> is focusing. A group
    /// that chooses which child to enter when it gains focus enters <paramref name="child"/>.
    /// </summary>
    internal virtual bool FocusFor(TView child) => Focus();

    /// <summary>Returns the first child satisfying the predicate, or null when none matches.</summary>
    public TView? FirstThat(Func<TView, object?, bool> func, object? args)
    {
        TView? temp = last;
        if (temp == null) return null;
        do
        {
            temp = temp.Next;
            if (temp is null) return null;
            if (func(temp, args)) return temp;
        } while (temp != last);
        return null;
    }

    // Generic overload for strongly-typed args.
    /// <summary>Returns the first child satisfying a predicate with a typed argument, or null when none matches.</summary>
    public TView? FirstThat<T>(Func<TView, T, bool> func, T args)
    {
        TView? temp = last;
        if (temp == null) return null;
        do
        {
            temp = temp.Next;
            if (temp is null) return null;
            if (func(temp, args)) return temp;
        } while (temp != last);
        return null;
    }
    /// <summary>Invokes an action for each child, passing the supplied typed argument.</summary>
    public void ForEach<T>(Action<TView, /*object*/ T> func, /*object */ T args) 
    {
        TView? term = last;
        TView? temp = last;

        if (temp == null)
            return;

        TView? next = temp.Next;
        do
        {
            temp = next;
            if (temp is null) return;
            next = temp.Next;
            func(temp, args);
        } while (temp != term);
    }

    /// <summary>Inserts a detached view at the front, applying centering options and updating visibility and selection.</summary>
    public void Insert(TView p)
    {
        InsertBefore(p, First());
    }
    /// <summary>Inserts a detached view before a child, or at the end when target is null, applying centering and selection rules.</summary>
    public void InsertBefore(TView p, TView? target)
    {
        if (p != null && p.owner == null && (target == null || target.owner == this))
        {
            if ((p.options & Views.ofCenterX) != 0)
                p.origin.x = (size.x - p.size.x) / 2;
            if ((p.options & Views.ofCenterY) != 0)
                p.origin.y = (size.y - p.size.y) / 2;
            ushort saveState = p.state;
            p.Hide();
            InsertView(p, target);
            if ((saveState & Views.sfVisible) != 0)
                p.Show();
            if ((saveState & Views.sfActive) != 0)
                p.SetState(Views.sfActive, true);
        }
    }
    /// <summary>Returns the child reached by advancing index links from last; index zero returns last.</summary>
    public TView? At(short index)
    {
        TView? temp = last;
        while (temp != null && index-- > 0) temp = temp.Next;
        return temp;
    }
    /// <summary>Returns the first child containing all requested state and option bits, or null.</summary>
    public TView? FirstMatch(ushort aState, ushort aOptions)
    {
        if (last == null)
            return null;

        TView? temp = last;
        while(true)
        {
            if ( ((temp.state & aState) == aState)
                && ((temp.options & aOptions) == aOptions))
                return temp;

            temp = temp.Next;
            if (temp == last || temp is null)
                return null;
        }
    }

    /// <summary>Returns the child's one-based position from the first child, or zero when absent.</summary>
    public short IndexOf(TView p)
    {
        if (last == null) return 0;
        short index = 0;
        TView? temp = last;
        do
        {
            index++;
            temp = temp.Next;
            if (temp is null) return 0;
        } while (temp != p && temp != last);
        return temp != p ? (short)0 : index;
    }

    /// <summary>Tests whether this group is the view's owner.</summary>
    public bool Matches(TView p) => p.owner == this;
    /// <summary>Returns the first child in the circular list, or null for an empty group.</summary>
    public TView? First()
    {
        if (last == null)
            return null;
        else
            return last.Next;
    }

    private void DoExpose(TView p, bool o)
    {
        if ((p.state & Views.sfVisible) != 0)
            p.SetState(Views.sfExposed, o);
    }

    private void DoSetState(TView p, SetBlock b)
    {
        p.SetState(b.st, b.en);
    }

    /// <inheritdoc />
    public override void SetState(ushort aState, bool enable) 
    {
        SetBlock setBlock = new SetBlock(aState, enable);

        base.SetState(aState, enable);

        if ((aState & (Views.sfActive | Views.sfDragging)) != 0)
        {
            Lock();
            ForEach(DoSetState, setBlock);
            Unlock();
        }

        if ((aState & Views.sfFocused) != 0)
        {
            if (current != null)
                current.SetState(Views.sfFocused, enable);
        }

        if ((aState & Views.sfExposed) != 0)
        {
            ForEach(DoExpose, enable);
            if (enable == false)
                FreeBuffer();
        }
    }

    /// <inheritdoc />
    public override void HandleEvent(ref TEvent @event)
    {
        // for focused events; positional events fan out via firstThat-with-mouse;
        // everything else is broadcast to all subviews.
        base.HandleEvent(ref @event);
        if (@event.What == Events.evNothing) return;

        // Local event copy so subviews can clear it.
        TEvent localEv = @event;

        void Dispatch(TView? p)
        {
            if (p == null) return;
            if ((p.state & Views.sfDisabled) != 0
                && ((localEv.What & (Views.positionalEvents | Views.focusedEvents)) != 0
                    || localEv.What == Events.evMouseWheel))
                return;
            switch (phase)
            {
                case phaseType.phPreProcess:
                    if ((p.options & Views.ofPreProcess) == 0) return;
                    break;
                case phaseType.phPostProcess:
                    if ((p.options & Views.ofPostProcess) == 0) return;
                    break;
            }
            if ((localEv.What & p.eventMask) != 0)
                p.HandleEvent(ref localEv);
        }

        if ((@event.What & Views.focusedEvents) != 0)
        {
            phase = phaseType.phPreProcess;
            ForEachView(v => Dispatch(v));
            phase = phaseType.phFocused;
            Dispatch(current);
            phase = phaseType.phPostProcess;
            ForEachView(v => Dispatch(v));
        }
        else
        {
            phase = phaseType.phFocused;
            if ((@event.What & Views.positionalEvents) != 0 || @event.What == Events.evMouseWheel)
            {
                TEvent positional = @event;
                Dispatch(FirstThat<TEvent>((v, pos) => v.ContainsMouse(pos), positional));
            }
            else
            {
                ForEachView(v => Dispatch(v));
            }
        }

        @event = localEv;
    }

    /// <summary>
    /// Iterates every subview in upstream traversal order (last.Next -> last).
    /// Mirrors <c>TGroup::forEach</c>; lambdas capture per-call state safely.
    /// </summary>
    public void ForEachView(Action<TView> action)
    {
        TView? term = last;
        TView? temp = last;
        if (temp == null) return;
        TView? next = temp.Next;
        do
        {
            temp = next;
            if (temp is null) return;
            next = temp.Next;
            action(temp);
        } while (temp != term);
    }
    
    /// <summary>Draws siblings from the supplied starting view up to, but excluding, the stopping view.</summary>
    /// <param name="p">First view to draw; null draws nothing.</param>
    /// <param name="bottom">View to stop before; null draws through the end of the sequence.</param>
    public void DrawSubViews(TView? p, TView? bottom)
    { 
        TView? cur = p;
        while (cur != bottom && cur is not null)
        {
            cur.DrawView();
            cur = cur.NextView();
        }
    }

    /// <inheritdoc />
    public override void ChangeBounds(TRect bounds)
    {
        TPoint d = new TPoint(
            (bounds.b.x - bounds.a.x) - size.x,
            (bounds.b.y - bounds.a.y) - size.y);
        if (d.x == 0 && d.y == 0)
        {
            SetBounds(bounds);
            DrawView();
        }
        else
        {
            FreeBuffer();
            SetBounds(bounds);
            clip = GetExtent();
            GetBuffer();
            Lock();
            ForEachView(p =>
            {
                TRect r = default;
                p.CalcBounds(ref r, d);
                p.ChangeBounds(r);
            });
            Unlock();
        }
    }

    /// <inheritdoc />
    public override ushort DataSize()
    {
        int total = 0;
        ForEachView(p => total = checked(total + p.DataSize()));
        return checked((ushort)total);
    }

    /// <inheritdoc />
    public override void GetData(ref object rec)
    {
        if (rec is TDataRecordCursor nestedCursor)
        {
            GetAggregateData(nestedCursor);
            return;
        }

        var record = new TDataRecord(DataSize());
        var cursor = new TDataRecordCursor(record);
        GetAggregateData(cursor);
        cursor.EnsureComplete();
        rec = record;
    }

    private void GetAggregateData(TDataRecordCursor cursor)
    {
        ForEachDataView(view =>
        {
            ushort size = view.DataSize();
            if (view is TGroup)
            {
                object nestedRecord = cursor;
                view.GetData(ref nestedRecord);
                if (!ReferenceEquals(nestedRecord, cursor))
                    throw new InvalidOperationException("A nested group replaced the shared aggregate data-record cursor.");
            }
            else
            {
                object value = TDataRecordCursor.NoValue;
                view.GetData(ref value);
                cursor.Append(size, ReferenceEquals(value, TDataRecordCursor.NoValue) ? null : value);
            }
        });
    }

    /// <inheritdoc />
    public override void SetData(object rec)
    {
        if (rec is TDataRecordCursor nestedCursor)
        {
            SetAggregateData(nestedCursor);
            return;
        }

        if (rec is not TDataRecord record)
            throw new ArgumentException("TGroup.SetData requires a TDataRecord produced for a compatible group.", nameof(rec));
        if (record.Size != DataSize())
            throw new ArgumentException("The aggregate data record size does not match the target group.", nameof(rec));

        var cursor = new TDataRecordCursor(record);
        SetAggregateData(cursor);
        cursor.EnsureComplete();
    }

    private void SetAggregateData(TDataRecordCursor cursor)
    {
        ForEachDataView(view =>
        {
            ushort size = view.DataSize();
            if (view is TGroup)
                view.SetData(cursor);
            else
            {
                object? value = cursor.Read(size);
                if (value is null)
                {
                    if (size != 0)
                        throw new ArgumentException("The aggregate data record contains a null value for a non-empty leaf view.", nameof(cursor));
                    value = TDataRecordCursor.NoValue;
                }
                view.SetData(value);
            }
        });
    }

    private void ForEachDataView(Action<TView> action)
    {
        if (last == null) return;

        TView view = last;
        do
        {
            action(view);
            view = view.Prev();
        } while (view != last);
    }
    /// <inheritdoc />
    public override void Draw() 
    { 
        // A released buffer is no buffer: it is the image from before the release, possibly of
        // another size. Obtain a live one and repaint the children into it.
        if (LiveBuffer == null)
        {
            GetBuffer();
            if (LiveBuffer != null)
            {
                lockFlag++;
                DrawSubViews(First(), null);
                lockFlag--;
            }
        }

        if (LiveBuffer is { } live)
        {
            WriteBuf(0, 0, size.x, size.y, live);
        }
        else
        {
            clip = GetClipRect();
            DrawSubViews(First(), null);
            clip = GetExtent();
        }
    }

    /// <summary>Repaints all child views, invalidating cached descendant compositions.</summary>
    public void Redraw() 
    {
        InvalidateChildBuffers();
        DrawSubViews(First(), null);
    }

    private void InvalidateChildBuffers()
    {
        ForEachView(view =>
        {
            if (view is TGroup group)
            {
                group.InvalidateChildBuffers();
                group.FreeBuffer();
            }
        });
    }
    /// <summary>Defers buffered display updates by increasing the lock count when buffering or a lock is active.</summary>
    public void Lock() 
    {
        if (LiveBuffer != null || lockFlag != 0)
            lockFlag++;
    }
    /// <summary>Releases one drawing lock and redraws when the count reaches zero.</summary>
    public void Unlock() 
    {
        if (lockFlag != 0 && --lockFlag == 0)
            DrawView();
    }
    /// <inheritdoc />
    public override void ResetCursor() 
    {
        if (current != null)
            current.ResetCursor();
    }

    /// <inheritdoc />
    public override ushort GetHelpCtx()
    {
        ushort h = Views.hcNoContext;
        if (current != null)
            h = current.GetHelpCtx();
        if (h == Views.hcNoContext)
            h = base.GetHelpCtx();
        return h;
    }

    /// <inheritdoc />
    public override bool Valid(ushort command)
    {
        if (command == Views.cmReleasedFocus)
        {
            if (current != null && (current.options & Views.ofValidate) != 0)
                return current.Valid(command);
            return true;
        }
        return FirstThat((v, c) => c is ushort validationCommand && !v.Valid(validationCommand), command) == null;
    }

    /// <summary>Marks the retained buffer available for replacement or reuse on the next allocation.</summary>
    public void FreeBuffer()
    {
        if ((options & Views.ofBuffered) != 0 && buffer != null)
        {
            _freedBuffer = buffer;
        }
    }
    /// <summary>Obtains or reuses a cell buffer when this group is exposed and has the buffered option.</summary>
    public void GetBuffer()
    {
        if ((state & Views.sfExposed) != 0)
            if ((options & Views.ofBuffered) != 0)
            {
                int sz = Math.Max(size.x * size.y * ScreenBuffer.GetSize(), 0);
                if (buffer != null && ReferenceEquals(buffer, _freedBuffer) && buffer.Size == sz)
                {
                    buffer.Clear();
                }
                else
                {
                    buffer = new ScreenBuffer(sz);
                }
                _freedBuffer = null;
            }
    }

    /// <summary>Creates an empty shell whose state will be restored from a stream.</summary>
    protected TGroup(object streamableInit) : base(StreamableInit.streamableInit) { }
    /// <summary>Stream registry descriptor and factory for restoring this concrete type.</summary>
    public static readonly TStreamableClass StreamableClassTGroup =
        new TStreamableClass("TGroup", () => new TGroup(StreamableInit.streamableInit), 0);

    /// <inheritdoc />
    public override void Write(Opstream os)
    {
        // Write base TView fields first.
        base.Write(os);

        // Count children in the circular linked list.
        int count = 0;
        if (last != null)
        {
            TView? p = last;
            do { count++; p = p.Next; if (p is null) break; } while (p != last);
        }

        // Save current index before writing (IndexOf returns 0 if current==null).
        short currentIndex = last != null && current != null ? IndexOf(current) : (short)0;

        os.WriteInt((uint)count);
        // Write each child pointer in circular-list order (first→last).
        if (last != null)
        {
            TView? p = last;
            do
            {
                p = p.Next;
                if (p is null) break;
                os.WritePointer(p);
            } while (p != last);
        }
        os.WriteShort((ushort)currentIndex);
    }

    /// <inheritdoc />
    public override object Read(Ipstream isStream)
    {
        // Restore base TView fields.
        base.Read(isStream);
        clip  = GetExtent();
        phase = phaseType.phFocused;
        current = null;
        buffer  = null;
        lockFlag = 0;
        endState = 0;

        int count = (int)isStream.ReadInt();
        for (int i = 0; i < count; i++)
        {
            var tv = isStream.ReadPointer() as TView;
            if (tv != null) InsertView(tv, null);
        }

        short currentIndex = (short)isStream.ReadShort();
        if (last != null)
            SetCurrent(At(currentIndex), selectMode.normalSelect);
        return this;
    }

    /// <summary>Creates an instance for stream restoration; its stored state must be read before use.</summary>
    public new static TStreamable Build() { return new TGroup(StreamableInit.streamableInit); }
    /// <inheritdoc />
    public override string StreamableName() { return Name; }
}
