// TV20-R4b.1 (R4a-03, WB-1, R4a-22): the program has one pending slot for an event. Posted work waits while an earlier
// event is unread there, and a command it puts while a view waits for the pointer or a key is read after the wait.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Core;

[Collection("NonParallel")]
public sealed class PostedCommandOrderTests : IDisposable
{
    private const ushort A = 2101, B = 2102, C = 2103, D = 2104;

    private readonly DriverScope _driver = new();
    private readonly App _app;

    public PostedCommandOrderTests()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        _app = new App();
    }

    public void Dispose()
    {
        _app.ShutDown();
        TEventQueue.ClearPosted();
        _driver.Dispose();
    }

    private sealed class App : TProgram
    {
        public List<ushort> Commands { get; } = new();
        public List<ushort> Keys { get; } = new();
        public Action<ushort>? OnCommand;
        public Action? OnIdle;

        public void Put(ushort command) => PutEvent(Events.evCommand, command, null);

        public override void HandleEvent(ref TEvent ev)
        {
            if (ev.What == Events.evCommand && ev.message.command is > 2000 and < 5000)
            {
                ushort command = ev.message.command;
                Commands.Add(command);
                ClearEvent(ref ev);
                OnCommand?.Invoke(command);
                return;
            }
            if (ev.What == Events.evKeyDown) Keys.Add(ev.keyDown.keyCode);
            base.HandleEvent(ref ev);
        }

        public override void Idle()
        {
            base.Idle();
            OnIdle?.Invoke();
        }
    }

    // Ends itself after some passes without an event, so a failing test never hangs.
    private sealed class Dialog() : TDialog(new TRect(4, 4, 44, 14), "Modal")
    {
        public List<ushort> Commands { get; } = new();
        public Action? Started;
        private int _idle, _passes;

        public override void GetEvent(ref TEvent ev)
        {
            Action? started = Started;
            Started = null;
            started?.Invoke();
            base.GetEvent(ref ev);
            _idle = ev.What == Events.evNothing ? _idle + 1 : 0;
            if (_idle > 6 || ++_passes > 500) EndModal(9999);
        }

        public override void HandleEvent(ref TEvent ev)
        {
            if (ev.What == Events.evCommand) Commands.Add(ev.message.command);
            base.HandleEvent(ref ev);
        }
    }

    private void Pass()
    {
        TEvent ev = default;
        _app.GetEvent(ref ev);
        if (ev.What != Events.evNothing) _app.HandleEvent(ref ev);
    }

    private void Pump(int passes = 12)
    {
        for (int i = 0; i < passes; i++) Pass();
    }

    private static TEvent Key(ushort code)
    {
        var ev = new TEvent { What = Events.evKeyDown };
        ev.keyDown.keyCode = code;
        ev.keyDown.charScan = new CharScanType(code);
        return ev;
    }

    private static void Mouse(ushort what, int x, int y, byte buttons)
    {
        var ev = new TEvent { What = what };
        ev.mouse.where = new TPoint(x, y);
        ev.mouse.buttons = buttons;
        TEventQueue.Enqueue(ev);
    }

    // ── the pending slot ──────────────────────────────────────────────────────

    [Fact]
    public void ACommandForwardedByAHandlerIsNotReplacedByTheNextPost()
    {
        _app.OnCommand = c => { if (c == A) _app.Put(B); };
        _app.Post(() => _app.Put(A));
        _app.Post(() => _app.Put(C));
        Pump();
        Assert.Equal(new[] { A, B, C }, _app.Commands);
        Assert.Equal(0, TEventQueue.PostedCount);
    }

    [Fact]
    public void ACommandThatWaitsBeforeThePostIsHandledFirst()
    {
        bool ran = false;
        _app.Put(A);
        _app.Post(() => { ran = true; _app.Put(B); });
        TEvent ev = default;
        _app.GetEvent(ref ev);
        Assert.Equal(A, ev.message.command);
        Assert.False(ran);   // it has not run before the command either
        _app.HandleEvent(ref ev);
        Pump();
        Assert.Equal(new[] { A, B }, _app.Commands);
    }

    [Fact]
    public void ACommandPostIsHeldBackTheSameWay()
    {
        var order = new List<string>();
        _app.OnCommand = c => order.Add("command " + c);
        _app.Put(A);
        _app.Post(B);      // handed straight to its target
        Pump(1);
        Assert.Equal(new[] { "command 2101" }, order);
        Pump(1);
        Assert.Equal(new[] { "command 2101", "command 2102" }, order);
    }

    [Fact]
    public void ManyPostsWithForwardedChainsKeepEveryCommandInOrder()
    {
        // 100 + n forwards 200 + n, which forwards 300 + n.
        _app.OnCommand = c => { if (c < 4300) _app.Put((ushort)(c + 100)); };
        var expected = new List<ushort>();
        for (int i = 0; i < 50; i++)
        {
            ushort first = (ushort)(4100 + i);
            _app.Post(() => _app.Put(first));
            expected.AddRange(new[] { first, (ushort)(first + 100), (ushort)(first + 200) });
        }
        Pump(200);
        Assert.Equal(expected, _app.Commands);
    }

    // ── no starvation ─────────────────────────────────────────────────────────

    [Fact]
    public void PostsKeepTheirTurnWhileIdleWorkPutsAnEventEveryTime()
    {
        int ran = 0;
        _app.OnIdle = () => _app.Put(D);
        for (int i = 0; i < 20; i++) _app.Post(() => ran++);
        Pump(60);
        Assert.Equal(20, ran);
    }

    [Fact]
    public void AChainOfForwardedCommandsHoldsThePostBackOnlyUntilItEnds()
    {
        int left = 30, ranAfter = -1;
        _app.OnCommand = c => { if (c == A && --left > 0) _app.Put(A); };
        _app.Put(A);
        _app.Post(() => ranAfter = _app.Commands.Count);
        Pump(40);
        Assert.Equal(30, ranAfter);
    }

    [Fact]
    public void InputPostsAndForwardedCommandsAllGetThrough()
    {
        int posts = 0;
        _app.OnCommand = c => { if (c == A) _app.Put(B); };
        for (int i = 0; i < 10; i++)
        {
            _app.Post(() => { posts++; _app.Put(A); });
            _driver.Driver.EnqueueKey(Key(Keys.kbDown));
        }
        Pump(60);
        Assert.Equal(10, posts);
        Assert.Equal(20, _app.Commands.Count);
        Assert.Equal(10, _app.Keys.Count);
    }

    // ── modal loops ───────────────────────────────────────────────────────────

    [Fact]
    public void InAModalLoopTheForwardedCommandComesFirstToo()
    {
        var dialog = new Dialog();
        dialog.Started = () =>
        {
            TEvent esc = Key(Keys.kbEsc);
            dialog.HandleEvent(ref esc);          // TDialog forwards cmCancel through the slot
            _app.Post(() => _app.Put(C));         // must not replace it
        };
        Assert.Equal(Views.cmCancel, _app.DeskTop!.ExecView(dialog));
        dialog.ShutDown();
        Pump();
        Assert.Equal(new[] { C }, _app.Commands); // delivered after the dialog, not lost in it
    }

    [Fact]
    public void EnterPressesTheDefaultButtonAlthoughAPostWaits()
    {
        var dialog = new Dialog();
        dialog.Insert(new TButton(new TRect(2, 7, 12, 9), "~O~K", Views.cmOK, ButtonConstants.bfDefault));
        bool ran = false;
        dialog.Started = () =>
        {
            _driver.Driver.EnqueueKey(Key(Keys.kbEnter));   // cmDefault, then cmOK: two events through the slot
            _app.Post(() => ran = true);
            _app.Post(() => _app.Put(C));
        };
        ushort result = _app.DeskTop!.ExecView(dialog);
        dialog.ShutDown();
        Pump();
        Assert.True(ran);
        // Whichever of the two is read first, neither the acceptance nor the command disappears unseen.
        Assert.Equal(Views.cmOK, result);
        Assert.Equal(1, _app.Commands.Count(c => c == C) + dialog.Commands.Count(c => c == C));
    }

    [Fact]
    public void NestedDialogsEndInOrderAndLoseNoCommand()
    {
        var outer = new Dialog();
        var inner = new Dialog();
        ushort innerResult = 0;
        outer.Started = () => _app.Post(() =>
        {
            innerResult = _app.DeskTop!.ExecView(inner);
            _app.Put(Views.cmOK);                 // for the outer one
        });
        inner.Started = () =>
        {
            TEvent esc = Key(Keys.kbEsc);
            inner.HandleEvent(ref esc);
            _app.Post(() => _app.Put(C));
        };
        ushort outerResult = _app.DeskTop!.ExecView(outer);
        inner.ShutDown();
        outer.ShutDown();
        Assert.Equal(Views.cmCancel, innerResult);
        Assert.Equal(Views.cmOK, outerResult);
        Pump();
        Assert.Equal(new[] { C }, _app.Commands);
    }

    [Fact]
    public void AMenuChoiceIsNotReplacedByAPost()
    {
        var menu = new TMenuBar(new TRect(0, 0, 80, 1), new TMenu(new TMenuItem("~F~ile", 0, new TMenu(
            new TMenuItem("~N~ew", A, Keys.kbNoKey)))));
        _app.Insert(menu);
        _driver.Driver.EnqueueKey(Key(Keys.kbEnter));   // chooses New once the box is open
        _app.OnIdle = null;
        _app.Post(() => { });
        _app.Post(() => { });
        for (int i = 0; i < 6; i++) _app.Post(() => { });
        _app.Post(() => _app.Put(B));
        TEvent open = Key(Keys.kbAltF);
        menu.HandleEvent(ref open);
        Pump();
        Assert.Equal(new[] { A, B }, _app.Commands);
        menu.ShutDown();
    }

    [Fact]
    public void ACommandPostedIntoAnOpenMenuClosesItAndIsHandled()
    {
        var menu = new TMenuBar(new TRect(0, 0, 80, 1), new TMenu(new TMenuItem("~F~ile", 0, new TMenu(
            new TMenuItem("~N~ew", A, Keys.kbNoKey)))));
        _app.Insert(menu);
        for (int i = 0; i < 4; i++) _app.Post(() => { });
        _app.Post(() => _app.Put(B));
        _app.Post(() => _app.Put(C));
        TEvent open = Key(Keys.kbAltF);
        menu.HandleEvent(ref open);
        Pump();
        Assert.Equal(new[] { B, C }, _app.Commands);
        menu.ShutDown();
    }

    [Fact]
    public void TheKeyAComboBoxHandsBackIsNotReplacedByAPost()
    {
        var dialog = new TDialog(new TRect(4, 4, 44, 14), "Combo");
        var combo = new TComboBox(new TRect(2, 2, 20, 3), new[] { "Red", "Green" });
        var next = new TInputLine(new TRect(2, 4, 20, 5), 10);
        dialog.Insert(combo);
        dialog.Insert(next);
        _app.DeskTop!.Insert(dialog);
        combo.Select();
        _driver.Driver.EnqueueKey(Key(Keys.kbTab));     // commits and is handed back to the dialog through the slot
        Assert.True(combo.OpenDropDown());
        _app.Post(() => _app.Put(C));
        Pump();
        Assert.True((next.state & Views.sfSelected) != 0);
        Assert.Equal(new[] { C }, _app.Commands);
        dialog.ShutDown();
    }

    // ── a view that waits for the pointer or a key ────────────────────────────

    private (TWindow Window, TButton Button) TrackedButton()
    {
        var window = new TWindow(new TRect(0, 0, 30, 12), "W", Views.wnNoNumber);
        var button = new TButton(new TRect(2, 2, 14, 4), "Go", D, ButtonConstants.bfNormal);
        window.Insert(button);
        _app.DeskTop!.Insert(window);
        return (window, button);
    }

    [Fact]
    public void ACommandPostedWhileAButtonIsHeldIsHandledAfterTheRelease()
    {
        (TWindow window, TButton button) = TrackedButton();
        TPoint at = button.MakeGlobal(new TPoint(4, 0));
        _app.Post(() => _app.Put(A));
        _app.Post(() => _app.Put(B));
        _app.Post(() => Mouse(Events.evMouseMove, at.x + 1, at.y, 1));
        _app.Post(() => _app.Put(C));
        _app.Post(() => Mouse(Events.evMouseUp, at.x, at.y, 0));
        TEvent down = new() { What = Events.evMouseDown };
        down.mouse.where = at;
        down.mouse.buttons = 1;
        window.HandleEvent(ref down);          // tracks until the release
        Assert.Empty(_app.Commands);
        Pump();
        // The button's own command was put into the slot at the release; the others follow in their order.
        Assert.Equal(new[] { D, A, B, C }, _app.Commands);
        window.ShutDown();
    }

    // Holds a button of the dialog while the commands are posted, then releases on it or elsewhere.
    private void Hold(TView button, bool releaseOnIt, params ushort[] posted)
    {
        TPoint at = button.MakeGlobal(new TPoint(4, 0));
        _app.Post(() => Mouse(Events.evMouseDown, at.x, at.y, 1));
        foreach (ushort command in posted) _app.Post(() => _app.Put(command));
        if (!releaseOnIt) _app.Post(() => Mouse(Events.evMouseMove, 0, 0, 1));
        _app.Post(() => Mouse(Events.evMouseUp, releaseOnIt ? at.x : 0, releaseOnIt ? at.y : 0, 0));
    }

    [Theory]
    [InlineData(true, new[] { Views.cmOK }, Views.cmCancel)]                  // the release cancels the inner dialog first
    [InlineData(false, new[] { Views.cmOK, Views.cmOK }, Views.cmOK)]         // the first ends it, the second has no dialog left
    public void ACommandKeptForADialogNeverReachesTheOneBelowOrTheNext(bool release, ushort[] posted, ushort expected)
    {
        Dialog outer = new(), inner = new();
        var cancel = new TButton(new TRect(2, 2, 14, 4), "Cancel", Views.cmCancel, ButtonConstants.bfNormal);
        inner.Insert(cancel);
        ushort first = 0, again = 0;
        inner.Started = () => Hold(cancel, release, posted);
        outer.Started = () =>
        {
            first = _app.DeskTop!.ExecView(inner);
            again = _app.DeskTop!.ExecView(inner);
        };
        Assert.Equal(9999, _app.DeskTop!.ExecView(outer));                    // nothing ended it: its own safety limit
        Assert.Equal((expected, (ushort)9999), (first, again));
        Assert.DoesNotContain(Views.cmOK, outer.Commands);
        Assert.False(_app.HasWaitingEvent);
        inner.ShutDown();
        outer.ShutDown();
    }

    [Fact]
    public void ACommandKeptForTheProgramWaitsWhileADialogRunsAndHoldsNothingBack()
    {
        (TWindow window, TButton button) = TrackedButton();
        var dialog = new Dialog();
        bool posted = false;
        dialog.Started = () => _app.Post(() => posted = true);
        _app.OnCommand = command => { if (command == D) _app.DeskTop!.ExecView(dialog); };
        Hold(button, true, A);
        Pump(30);
        Assert.True(posted);
        Assert.DoesNotContain(A, dialog.Commands);
        Assert.Equal(new[] { D, A }, _app.Commands);
        dialog.ShutDown();
        window.ShutDown();
    }

    private sealed class OwnQueue : TView
    {
        public OwnQueue() : base(new TRect(0, 0, 5, 1)) { }
        public readonly Queue<TEvent> Own = new();
        public override void GetEvent(ref TEvent ev)
        {
            if (Own.TryDequeue(out TEvent own)) ev = own;
            else base.GetEvent(ref ev);
        }
    }

    [Fact]
    public void AnEventThatDoesNotComeFromTheProgramIsNotTakenForAPostedOne()
    {
        var view = new OwnQueue();
        _app.DeskTop!.Insert(view);
        _app.Post(() => _app.Put(A));
        TEvent ev = default;
        _app.GetEvent(ref ev);
        TEvent own = new() { What = Events.evCommand };
        own.message.command = B;
        view.Own.Enqueue(own);
        view.Own.Enqueue(Key(Keys.kbEnter));
        view.KeyEvent(ref ev);
        Pump();
        Assert.Empty(_app.Commands);
        view.ShutDown();
    }

    [Fact]
    public void AWaitForCommandsKeepsTheOneThatCameWithTheEndOfItsView()
    {
        (TWindow window, TButton button) = TrackedButton();
        _app.Post(() => { _app.Put(A); window.ShutDown(); });
        TEvent ev = default;
        Assert.False(button.MouseEvent(ref ev, Events.evCommand));
        Pump();
        Assert.Equal(new[] { A }, _app.Commands);
    }

    [Fact]
    public void ACommandPostedWhileAViewWaitsForAKeyIsHandledAfterwards()
    {
        _app.Post(() => _app.Put(A));
        _app.Post(() => _driver.Driver.EnqueueKey(Key(Keys.kbEnter)));
        TEvent ev = default;
        _app.DeskTop!.KeyEvent(ref ev);
        Assert.Equal(Keys.kbEnter, ev.keyDown.keyCode);
        Pump();
        Assert.Equal(new[] { A }, _app.Commands);
    }

    [Fact]
    public void ACommandOfTheUsersOwnKeyIsStillIgnoredByAWaitingView()
    {
        _driver.Driver.EnqueueKey(Key(Keys.kbAltX));  // cmQuit by the status line
        _driver.Driver.EnqueueKey(Key(Keys.kbEnter));
        TEvent ev = default;
        _app.DeskTop!.KeyEvent(ref ev);
        Assert.Equal(Keys.kbEnter, ev.keyDown.keyCode);
        _app.GetEvent(ref ev);
        Assert.Equal(Events.evNothing, ev.What);
    }

    [Fact]
    public void AWaitThatAsksForCommandsGetsThem()
    {
        _app.Post(() => _app.Put(A));
        TEvent ev = default;
        Assert.True(_app.DeskTop!.MouseEvent(ref ev, Events.evCommand));
        Assert.Equal(A, ev.message.command);
        _app.GetEvent(ref ev);
        Assert.Equal(Events.evNothing, ev.What);
    }

    [Fact]
    public void CommandsPassedOverSurviveManyShortWaitsInOrder()
    {
        for (ushort c = A; c <= D; c++) { ushort put = c; _app.Post(() => _app.Put(put)); }
        for (int i = 0; i < 6; i++)
        {
            int x = i;
            _app.Post(() => Mouse(Events.evMouseMove, x, 1, 1));
        }
        TEvent ev = default;
        for (int i = 0; i < 6; i++) Assert.True(_app.DeskTop!.MouseEvent(ref ev, Events.evMouseMove));
        Pump();
        Assert.Equal(new[] { A, B, C, D }, _app.Commands);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWaitEndsWhenPostedWorkClosesTheWaitingView(bool key)
    {
        (TWindow window, TButton button) = TrackedButton();
        _app.Post(() => _app.Put(A));
        _app.Post(() => window.Close());
        TEvent ev = default;
        if (key)
        {
            button.KeyEvent(ref ev);
            Assert.Equal(Keys.kbEsc, ev.keyDown.keyCode);
        }
        else
        {
            Assert.False(button.MouseEvent(ref ev, Events.evMouseMove));
            Assert.Equal(new TPoint(-1, -1), ev.mouse.where);
        }
        Pump();
        Assert.Equal(new[] { A }, _app.Commands);
    }

    private sealed class CountingButton(TRect bounds) : TButton(bounds, "Go", D, ButtonConstants.bfNormal)
    {
        public int Presses;
        public override void Press() => Presses++;
    }

    private sealed class CountingTree() : TOutline(new TRect(2, 5, 20, 10), null, null, new TNode("Root", new TNode("a"), null))
    {
        public int Adjusted;
        public override void Adjust(TNode node, bool expand) => Adjusted++;
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void AControlHeldWhilePostedWorkTakesItsWindowAwayIsNotPressed(bool remove, int expected)
    {
        var window = new TWindow(new TRect(0, 0, 30, 12), "W", Views.wnNoNumber);
        var button = new CountingButton(new TRect(2, 2, 14, 4));
        var tree = new CountingTree();
        window.Insert(button);
        window.Insert(tree);
        tree.Update();
        foreach (TView view in new TView[] { button, tree })
        {
            _app.DeskTop!.Insert(window);
            TPoint at = view.MakeGlobal(new TPoint(view == tree ? 0 : 4, 0));
            if (remove) _app.Post(() => _app.DeskTop.Remove(window));
            else _app.Post(() => Mouse(Events.evMouseUp, at.x, at.y, 0));
            TEvent down = new() { What = Events.evMouseDown };
            down.mouse.where = at;
            down.mouse.buttons = 1;
            view.HandleEvent(ref down);
            if (!remove) _app.DeskTop.Remove(window);
        }
        Assert.Equal((expected, expected), (button.Presses, tree.Adjusted));
        window.ShutDown();
    }

    [Fact]
    public void ADragEndsWhenItsWindowIsShutDownWhileAMoveIsQueued()
    {
        (TWindow window, TButton button) = TrackedButton();
        _app.Post(() => { window.ShutDown(); Mouse(Events.evMouseMove, 5, 5, 1); });
        TEvent ev = default;
        Assert.False(button.MouseEvent(ref ev, Events.evMouseMove));

        (window, button) = TrackedButton();
        _app.Post(() => { window.ShutDown(); _driver.Driver.EnqueueKey(Key(Keys.kbRight)); });
        button.KeyEvent(ref ev);
        Assert.Equal(Keys.kbEsc, ev.keyDown.keyCode);
    }

    [Fact]
    public void CommandsPassedOverSurviveAnExceptionThatEndsTheWait()
    {
        _app.Post(() => _app.Put(A));
        _app.Post(() => _app.OnIdle = () => { _app.OnIdle = null; throw new InvalidOperationException("idle"); });
        TEvent ev = default;
        Assert.Throws<InvalidOperationException>(() => _app.DeskTop!.KeyEvent(ref ev));
        Pump();
        Assert.Equal(new[] { A }, _app.Commands);
    }

    [Fact]
    public void ACommandFromTheInputQueueIsNotTakenForAPostedOneAfterAPostRanALoop()
    {
        _app.Post(() =>
        {
            var dialog = new Dialog();
            dialog.Started = () => _app.Post(() => { _app.Put(A); dialog.EndModal(9999); });
            _app.DeskTop!.ExecView(dialog);
            TEvent command = new() { What = Events.evCommand };
            command.message.command = B;
            TEventQueue.Enqueue(command);
            _driver.Driver.EnqueueKey(Key(Keys.kbEnter));
        });
        TEvent ev = default;
        _app.DeskTop!.KeyEvent(ref ev);
        Assert.Equal(Keys.kbEnter, ev.keyDown.keyCode);
        Pump();
        Assert.DoesNotContain(B, _app.Commands);
    }

    [Fact]
    public void TheCancelThatEndsAModalViewIsNotTakenForAPostedCommand()
    {
        _app.Post(() => _app.Put(A));
        Pass();
        Assert.True(_app.LastEventFromPost);
        var dialog = new Dialog();
        bool? fromPost = null;
        dialog.Started = () =>
        {
            _app.EndModal(Views.cmQuit);
            TEvent ev = default;
            _app.GetEvent(ref ev);
            Assert.Equal(Views.cmCancel, ev.message.command);
            fromPost = _app.LastEventFromPost;
        };
        _app.DeskTop!.ExecView(dialog);
        Assert.False(fromPost);
    }

    // ── shutdown and cancellation ─────────────────────────────────────────────

    [Fact]
    public void WhatWaitsWhenTheProgramEndsIsCanceledAndReachesNoOtherProgram()
    {
        var first = new App();
        first.Post(() => first.Put(A));
        first.Post(() => _driver.Driver.EnqueueKey(Key(Keys.kbEnter)));
        TEvent ev = default;
        first.DeskTop!.KeyEvent(ref ev);              // A was passed over and waits
        first.Put(B);
        Task late = first.InvokeAsync(() => first.Commands.Add(D));
        first.ShutDown();
        Assert.True(late.IsCanceled);

        Pump();
        Assert.Empty(_app.Commands);
        Assert.Empty(first.Commands);
        Assert.Equal(0, TEventQueue.PostedCount);
    }

    [Fact]
    public void ACallCanceledWhileItIsHeldBackNeverRuns()
    {
        using var stop = new CancellationTokenSource();
        bool ran = false;
        _app.Put(A);
        Task call = _app.InvokeAsync(() => ran = true, stop.Token);
        Pump(1);                                      // reads A; the call still waits
        Assert.False(call.IsCompleted);
        stop.Cancel();
        Pump();
        Assert.True(call.IsCanceled);
        Assert.False(ran);
    }

    [Fact]
    public void ARunningLoopDeliversPostsMadeByAWorkerWithoutLosingForwardedCommands()
    {
        _app.OnCommand = c =>
        {
            if (c is >= 3000 and < 4000) _app.Put((ushort)(c + 1000));
            else if (c == 4499) _app.EndModal(Views.cmQuit);
        };
        var worker = new Thread(() =>
        {
            for (int i = 0; i < 500; i++)
            {
                ushort c = (ushort)(3000 + i);
                _app.InvokeAsync(() => _app.Put(c)).Wait(10_000);   // the next post races the forwarded command
            }
        }) { IsBackground = true };
        using var watchdog = new Timer(_ => { _app.EndModal(Views.cmQuit); }, null, 20_000, Timeout.Infinite);
        worker.Start();
        _app.Run();
        Assert.True(worker.Join(10_000));
        Assert.Equal(Enumerable.Range(0, 500).SelectMany(i => new[] { (ushort)(3000 + i), (ushort)(4000 + i) }), _app.Commands);
    }
}
