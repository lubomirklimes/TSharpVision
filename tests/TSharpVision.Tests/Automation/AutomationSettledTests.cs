// TV20-R4b.2: TAutomation.WaitForSettledAsync completes after a whole idle pass with nothing left to do, and not before.
#pragma warning disable TSVAUTO001
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Automation;

[Collection("NonParallel")]
public sealed class AutomationSettledTests : IDisposable
{
    private const ushort A = 2101, B = 2102, C = 2103, Local = 210;

    private readonly LiveProgram<LiveApp> _live;
    private LiveApp App => _live.App;

    public AutomationSettledTests() => _live = new(() => new LiveApp(), app =>
    {
        TWindow window = new TWindow(new TRect(1, 1, 60, 30), "Main", 0).Named("main");
        window.Insert(new TButton(new TRect(2, 2, 14, 4), "A", A, ButtonConstants.bfNormal).Named("a"));
        window.Insert(new TButton(new TRect(2, 5, 14, 7), "Local", Local, ButtonConstants.bfNormal).Named("local"));
        app.DeskTop!.Insert(window);
    });

    public void Dispose()
    {
        TView.EnableCommand(Local);
        _live.Dispose();
    }

    private static void Mouse(ushort what, TPoint at, byte buttons)
    {
        var ev = new TEvent { What = what };
        ev.mouse.where = at;
        ev.mouse.buttons = buttons;
        TEventQueue.Enqueue(ev);
    }

    private static void Key(ushort code)
    {
        var ev = new TEvent { What = Events.evKeyDown };
        ev.keyDown.keyCode = code;
        ev.keyDown.charScan = new CharScanType(code);
        TEventQueue.Enqueue(ev);
    }

    // The task must not complete by itself. The time only bounds how long a wrong completion is looked for.
    private static async Task StaysPending(Task task, int milliseconds = 60)
    {
        await Task.WhenAny(task, Task.Delay(milliseconds));
        Assert.False(task.IsCompleted);
    }

    private async Task<TPoint> Place(string name)
    {
        TRect bounds = (await _live.Node(name)).Bounds!.Value;
        return new TPoint(bounds.a.x + 3, bounds.a.y);
    }

    // ── what it waits for ─────────────────────────────────────────────────────

    [Fact]
    public async Task ASleepingProgramSettlesWithoutAnyInput()
    {
        await _live.Settled();
        await _live.Settled();
        int waits = _live.Driver.Waits, idles = App.Idles;
        await _live.Settled();
        Assert.InRange(App.Idles - idles, 1, 3);                   // a pass or two, no polling
        Assert.True(_live.Driver.Waits >= waits);
        App.HasWaiters(0);
    }

    [Fact]
    public async Task AChainOfForwardedCommandsAndPostsIsHandledFirst()
    {
        App.OnCommand = command =>
        {
            if (command is >= 3000 and < 3050) App.Put((ushort)(command + 1));
            if (command == 3050) App.Post(() => App.Post(() => App.Put(B)));
        };
        for (int round = 0; round < 20; round++)
        {
            App.Post(() => App.Put(3000));
            await _live.Settled();
            Assert.Equal(52, App.Commands.Count);
            Assert.Equal(B, App.Commands[^1]);
            App.Commands.Clear();
        }
    }

    [Fact]
    public async Task QueuedInputIsHandledFirst()
    {
        var ev = new TEvent { What = Events.evCommand };
        for (int i = 0; i < 100; i++)
        {
            ev.message.command = (ushort)(3000 + i);
            TEventQueue.Enqueue(ev);
        }
        await _live.Settled();
        Assert.Equal(Enumerable.Range(3000, 100).Select(i => (ushort)i), App.Commands);
    }

    [Fact]
    public async Task WhatIdleWorkPutsIsHandledFirst()
    {
        int left = 5;
        App.OnIdle = () => { if (left-- > 0) App.Put(A); };
        await _live.Settled();
        Assert.Equal(5, App.Commands.Count(c => c == A));
        App.OnIdle = null;
    }

    [Fact]
    public async Task ThePassThatRunsWhenTheCallIsMadeDoesNotCount()
    {
        // Called from idle work. The pass that serves an earlier caller must not serve this one too.
        Task? earlier = null, later = null;
        (bool, bool)? seen = null;
        bool? early = null;
        App.OnIdle = () =>
        {
            if (earlier == null) earlier = _live.Settled();
            else if (later == null)
            {
                early = earlier.IsCompleted;                       // by the test's own waiter, in the pass of the call
                later = _live.Settled();
            }
            else seen ??= (earlier.IsCompleted, later.IsCompleted);
        };
        await _live.Settled();
        for (int i = 0; i < 3; i++) await _live.Settled();
        Assert.False(early);
        Assert.Equal((true, false), seen);
        await later!;
        App.OnIdle = null;
    }

    [Fact]
    public async Task ACommandHeldBackByAnActionThatOpensAMenuIsStillWaited()
    {
        TMenuPopup menu = null!;
        Task? settled = null;
        bool? early = null;
        int passes = 0;
        await App.InvokeAsync(() =>
        {
            var line = new OpensMenu();
            var window = (TGroup)App.DeskTop!.current!;
            window.Insert(line);
            window.SelectNext(false);                              // away from the line
            menu = new TMenuPopup(new TRect(5, 5, 20, 9), new TMenu(new TMenuItem("~A~", A, Keys.kbNoKey)));
            line.Arrived = () =>
            {
                settled = _live.Settled();
                App.OnIdle = () =>
                {
                    if (++passes < 5) { TEventQueue.Wake(); return; }
                    App.OnIdle = null;
                    early = settled.IsCompleted;
                    Key(Keys.kbEsc);
                };
                App.DeskTop.Insert(menu);
                menu.Execute();
                App.DeskTop.Remove(menu);
            };
            AutomationId id = _live.Automation.Capture(line).Root.Id;
            App.Put(B);
            _live.Automation.Perform(id, AutomationActions.Focus);
        });
        await settled!;
        Assert.False(early);
        Assert.Contains(B, App.Commands);
    }

    private sealed class OpensMenu() : TInputLine(new TRect(2, 8, 20, 9), 10)
    {
        public Action? Arrived;
        public override void SetState(ushort aState, bool enable)
        {
            base.SetState(aState, enable);
            if (aState == Views.sfFocused && enable) Arrived?.Invoke();
        }
    }

    [Fact]
    public async Task APassThatRanPostedWorkIsNotTheLastOne()
    {
        // An override acts after GetEvent on what a post has changed, as the dropdown of a combo box does.
        bool posted = false;
        int done = 0;
        App.AfterGetEvent = () => { if (posted) { posted = false; Interlocked.Increment(ref done); } };
        for (int i = 1; i <= 200; i++)
        {
            App.Post(() => posted = true);
            int seen = 0;
            await _live.Settled().ContinueWith(_ => seen = Volatile.Read(ref done), CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            Assert.Equal(i, seen);
        }
        App.AfterGetEvent = null;
    }

    [Fact]
    public async Task ADropdownWhoseComboBoxGoesAwayHasClosedWhenSettled()
    {
        TComboBox combo = new TComboBox(new TRect(20, 2, 40, 3), new[] { "red", "blue" }).Named("combo");
        await App.InvokeAsync(() => ((TGroup)App.DeskTop!.current!).Insert(combo));
        App.OnCommand = command => { if (command == B) combo.Hide(); };
        for (int i = 0; i < 30; i++)
        {
            int after = 0;
            App.Post(() => { combo.Show(); combo.Select(); combo.OpenDropDown(); Volatile.Write(ref after, 1); });
            await _live.Settled();
            Assert.NotNull((await _live.Automation.CaptureAsync()).ModalView);
            Assert.Equal(0, Volatile.Read(ref after));
            App.Post(combo.Hide);
            await _live.Settled();
            Assert.Equal(1, Volatile.Read(ref after));
            Assert.Null((await _live.Automation.CaptureAsync()).ModalView);
        }
    }

    private sealed class AsksFirst() : TDialog(new TRect(40, 5, 70, 15), "Asks")
    {
        private bool _asked;
        public override void GetEvent(ref TEvent ev)
        {
            if (!_asked)
            {
                _asked = true;
                KeyEvent(ref ev);
            }
            base.GetEvent(ref ev);
        }
    }

    [Fact]
    public async Task ADialogThatWaitsForAKeyBeforeItsFirstEventIsNotSettled()
    {
        AsksFirst dialog = new AsksFirst().Named("asks");
        App.Post(() => App.DeskTop!.ExecView(dialog));
        await App.InvokeAsync(() => { });
        Task settled = _live.Settled();
        await StaysPending(settled);
        Key(Keys.kbF9);
        await settled;
        App.Post(() => dialog.EndModal(Views.cmCancel));
        await _live.Settled();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALoopThatAnOverrideRunsBeforeItReadsLeavesTheWaitWorking(bool menu)
    {
        Task? settled = null;
        bool run = false;
        App.BeforeGetEvent = () =>
        {
            if (!run) return;
            run = false;
            TView view = menu ? new TMenuPopup(new TRect(5, 5, 20, 9), new TMenu(new TMenuItem("~A~", A, Keys.kbNoKey)))
                              : new TGroup(new TRect(5, 5, 20, 9));   // no window: its closing would be an event
            App.OnIdle = () =>
            {
                App.OnIdle = null;
                settled = _live.Settled();
                if (menu) Key(Keys.kbEsc); else ((TGroup)view).EndModal(Views.cmCancel);
            };
            App.DeskTop!.ExecView(view);
        };
        await App.InvokeAsync(() => run = true);
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref settled) != null, 5000));
        await settled!;                                            // nothing else wakes the loop
        App.BeforeGetEvent = null;
    }

    [Fact]
    public async Task AProgramRunFromInsideItsOwnLoopKeepsServingAfterwards()
    {
        ushort inner = 0;
        await App.InvokeAsync(() =>
        {
            App.Post(() => App.EndModal(Views.cmQuit));
            inner = App.Execute();
            App.endState = 0;
        });
        Assert.Equal(Views.cmQuit, inner);
        await _live.Settled();
    }

    [Fact]
    public async Task WhatTheDriversObserverQueuesIsHandledFirst()
    {
        int left = 3;
        _live.Driver.Observed = app => { if (left-- > 0) app.Post(() => App.Commands.Add(B)); };
        await _live.Settled();
        Assert.Equal(3, App.Commands.Count);
        _live.Driver.Observed = null;
    }

    [Fact]
    public async Task ControlsShowTheCommandsAsTheyAreEnabledNow()
    {
        Assert.True((await _live.Node("local")).Has(AutomationStates.Enabled));
        for (int i = 0; i < 20; i++)
        {
            await App.InvokeAsync(() => TView.DisableCommand(Local));
            await _live.Settled();
            Assert.False((await _live.Node("local")).Has(AutomationStates.Enabled));
            await App.InvokeAsync(() => TView.EnableCommand(Local));
            await _live.Settled();
            Assert.True((await _live.Node("local")).Has(AutomationStates.Enabled));
        }
    }

    [Fact]
    public async Task CommandsThatIdleWorkItselfChangesAreShownToo()
    {
        // The usual pattern: Idle, after its base, enables what the document allows. The views learn it a pass later.
        bool dirty = false;
        App.OnIdle = () => { if (dirty) TView.EnableCommand(Local); else TView.DisableCommand(Local); };
        await _live.Settled();
        Assert.False((await _live.Node("local")).Has(AutomationStates.Enabled));
        dirty = true;
        await _live.Settled();
        Assert.True((await _live.Node("local")).Has(AutomationStates.Enabled));
        App.OnIdle = null;
    }

    [Fact]
    public async Task IdleWorkThatNeverComesToRestNeitherSettlesNorKeepsTheLoopSpinning()
    {
        bool on = false;
        App.OnIdle = () => { if (on = !on) TView.EnableCommand(Local); else TView.DisableCommand(Local); };
        await App.InvokeAsync(() => { });
        int before = App.Idles;
        using var deadline = new CancellationTokenSource(150);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _live.Automation.WaitForSettledAsync(deadline.Token));
        Assert.InRange(App.Idles - before, 1, 12);
        App.OnIdle = null;
        await _live.Settled();
    }

    // ── views that wait for something themselves ──────────────────────────────

    [Fact]
    public async Task AHeldButtonIsNotSettled()
    {
        TPoint at = await Place("a");
        Mouse(Events.evMouseDown, at, 1);
        Task settled = _live.Settled();
        await StaysPending(settled);
        // Actions are still delivered while it is held; their command waits for the release (R4b1-02, second part).
        AutomationResult posted = await _live.Automation.PerformVerifiedAsync(await _live.Node("local"), AutomationActions.Invoke);
        Assert.True(posted.Succeeded);
        Assert.Empty(App.Commands);
        await StaysPending(settled);
        Mouse(Events.evMouseUp, at, 0);
        await settled;
        Assert.Equal(new[] { A, Local }, App.Commands);
    }

    [Fact]
    public async Task ADialogOpenedWhileAButtonIsHeldHasALoopOfItsOwn()
    {
        TPoint at = await Place("a");
        Mouse(Events.evMouseDown, at, 1);
        Task settled = _live.Settled();
        await StaysPending(settled);
        TDialog dialog = new TDialog(new TRect(40, 5, 70, 15), "Ask").Named("ask");
        App.Post(() => App.DeskTop!.ExecView(dialog));
        await settled;
        Assert.True((await _live.Node("ask")).Has(AutomationStates.Modal));
        App.Post(() => dialog.EndModal(Views.cmCancel));
        await App.InvokeAsync(() => { });
        settled = _live.Settled();
        await StaysPending(settled);                               // the button is held as before
        Mouse(Events.evMouseUp, at, 0);
        await settled;
        Assert.Equal(new[] { A }, App.Commands);
    }

    private sealed class KeyReader() : TView(new TRect(2, 10, 12, 11))
    {
        public ushort Code;
        public void Read()
        {
            TEvent ev = default;
            KeyEvent(ref ev);
            Code = ev.keyDown.keyCode;
        }
    }

    [Fact]
    public async Task AViewThatWaitsForAKeyIsNotSettled()
    {
        var reader = new KeyReader();
        await App.InvokeAsync(() => App.DeskTop!.Insert(reader));
        App.Post(reader.Read);
        Task settled = _live.Settled();
        await StaysPending(settled);
        Key(Keys.kbF9);
        await settled;
        Assert.Equal(Keys.kbF9, reader.Code);
    }

    private sealed class MenuApp : LiveApp
    {
        public override TMenuBar? InitMenuBar(TRect r)
        {
            r.b.y = r.a.y + 1;
            return new TMenuBar(r, new TMenu(new TMenuItem("~F~ile", Keys.kbAltF, new TMenu(
                new TMenuItem("~A~", A, Keys.kbNoKey, 0, null, new TMenuItem("~B~", B, Keys.kbNoKey)))))).Named("menu");
        }
    }

    [Fact]
    public async Task AnOpenMenuIsSettledUnlessItsMouseButtonIsHeld()
    {
        _live.Dispose();
        using var live = new LiveProgram<MenuApp>(() => new MenuApp());
        Key(Keys.kbAltF);
        await live.Settled();
        AutomationSnapshot open = await live.Automation.CaptureAsync();
        Assert.Equal(AutomationRole.Menu, open.Find(open.ModalView!.Value)!.Role);
        Key(Keys.kbEsc);
        Key(Keys.kbEsc);
        await live.Settled();
        Assert.Null((await live.Automation.CaptureAsync()).ModalView);

        TPoint file = new(3, 0);
        Mouse(Events.evMouseDown, file, 1);
        Task settled = live.Settled();
        await StaysPending(settled);
        Mouse(Events.evMouseUp, file, 0);                          // a click leaves it open
        await settled;
        Assert.NotNull((await live.Automation.CaptureAsync()).ModalView);
        Key(Keys.kbEsc);
        Key(Keys.kbEsc);
        await live.Settled();
    }

    // ── modal views ───────────────────────────────────────────────────────────

    [Fact]
    public async Task InADialogItsOwnLoopCountsAndWhatWaitsBehindItDoesNot()
    {
        // A command kept for the program's own loop, while a dialog runs above it.
        TPoint at = await Place("a");
        TDialog dialog = new TDialog(new TRect(40, 5, 70, 15), "Ask").Named("ask");
        App.OnCommand = command => { if (command == A) App.DeskTop!.ExecView(dialog); };
        Mouse(Events.evMouseDown, at, 1);
        await App.InvokeAsync(() => { });                          // a post comes before the input of its pass
        await App.InvokeAsync(() => App.Put(B));                   // read by the held button and kept
        Mouse(Events.evMouseUp, at, 0);
        await _live.Settled();
        Assert.True((await _live.Node("ask")).Has(AutomationStates.Modal));
        Assert.Equal(new[] { A }, App.Commands);
        await _live.Settled();                                     // B still waits, and nobody waits for it
        App.Post(() => dialog.EndModal(Views.cmCancel));
        await _live.Settled();
        Assert.Equal(new[] { A, B }, App.Commands);
    }

    [Fact]
    public async Task AWaitBegunInADialogGoesOnWhenTheDialogEnds()
    {
        TDialog dialog = new TDialog(new TRect(40, 5, 70, 15), "Ask").Named("ask");
        App.OnIdle = () => { if (TView.ModalTopView == dialog) dialog.EndModal(Views.cmOK); };
        ushort result = 0;
        App.Post(() => { result = App.DeskTop!.ExecView(dialog); App.Put(B); });
        await _live.Settled();
        Assert.Equal(Views.cmOK, result);
        Assert.Equal(new[] { B }, App.Commands);
        App.OnIdle = null;
    }

    // ── callers ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task ManyCallersFromManyThreadsAreAllServedAndNoneIsKept()
    {
        await Task.WhenAll(Enumerable.Range(0, 16).Select(worker => Task.Run(async () =>
        {
            for (int i = 0; i < 50; i++)
            {
                int done = 0;
                App.Post(() => App.Post(() => Volatile.Write(ref done, 1)));
                await _live.Settled();
                Assert.Equal(1, Volatile.Read(ref done));          // what a caller has posted before is done
            }
        })));
        App.HasWaiters(0);
    }

    [Fact]
    public async Task ACanceledCallerIsForgottenAndTheOthersAreServed()
    {
        TPoint at = await Place("a");
        Mouse(Events.evMouseDown, at, 1);                          // nothing settles meanwhile
        Task stays = _live.Settled();
        using var cancel = new CancellationTokenSource();
        Task[] canceled = Enumerable.Range(0, 1000).Select(_ => _live.Automation.WaitForSettledAsync(cancel.Token)).ToArray();
        await App.InvokeAsync(() => { });
        App.HasWaiters(1001);
        cancel.Cancel();
        foreach (Task task in canceled)
            Assert.Equal(cancel.Token, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task)).CancellationToken);
        App.HasWaiters(1);
        await StaysPending(stays, 20);
        Mouse(Events.evMouseUp, at, 0);
        await stays;
        Assert.True(_live.Automation.WaitForSettledAsync(cancel.Token).IsCanceled);
        App.HasWaiters(0);
    }

    [Fact]
    public async Task ContinuationsDoNotRunInsideTheLoop()
    {
        int ui = await _live.On(() => Environment.CurrentManagedThreadId);
        int thread = 0;
        Task observed = _live.Settled().ContinueWith(_ => thread = Environment.CurrentManagedThreadId,
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        await observed;
        Assert.NotEqual(ui, thread);
    }

    [Fact]
    public async Task AnOperationOfTheProgramCanAwaitIt()
    {
        var order = new List<string>();
        Task? operation = null;
        await App.InvokeAsync(() => operation = App.RunAsync(async token =>
        {
            App.Put(A);
            await _live.Automation.WaitForSettledAsync(token);     // the loop runs meanwhile
            order.Add(string.Join(",", App.Commands) + (TEventQueue.IsUiThread ? " on the UI thread" : ""));
        }));
        await operation!.WaitAsync(_live.Deadline);
        Assert.Equal(new[] { A + " on the UI thread" }, order);
    }

    // ── the end of the loop ───────────────────────────────────────────────────

    [Fact]
    public async Task ItEndsCanceledWhenTheProgramEndsWithoutHavingSettled()
    {
        Mouse(Events.evMouseDown, await Place("a"), 1);
        Task settled = _live.Settled();
        await StaysPending(settled, 20);
        App.Post(() => App.EndModal(Views.cmQuit));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => settled);
        _live.Ended();
        Assert.True(_live.Settled().IsCanceled);
        App.HasWaiters(0);
    }
}

/// <summary>The same without a running thread: before, between and after runs, and what keeps what alive.</summary>
[Collection("NonParallel")]
public sealed class AutomationSettledLifetimeTests : IDisposable
{
    private readonly DriverScope _driver = new(80, 25);

    public AutomationSettledLifetimeTests()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        TEventQueue.DiscardInput();
    }

    public void Dispose()
    {
        TEventQueue.ClearPosted();
        _driver.Dispose();
    }

    [Fact]
    public void ItWaitsForTheFirstRunIsCanceledBetweenRunsAndWorksInTheNext()
    {
        var app = new LiveApp();
        var automation = new TAutomation(app);
        try
        {
            Task early = automation.WaitForSettledAsync();
            TEvent ev = default;
            for (int i = 0; i < 5; i++) app.GetEvent(ref ev);      // a loop of the caller is none the framework knows
            Assert.False(early.IsCompleted);

            app.OnIdle = () => { if (early.IsCompleted) app.EndModal(Views.cmQuit); };
            app.Run();
            Assert.True(early.IsCompletedSuccessfully);
            Assert.True(automation.WaitForSettledAsync().IsCanceled);

            Task? second = null;
            app.OnIdle = () =>
            {
                second ??= automation.WaitForSettledAsync();
                if (second.IsCompleted) app.EndModal(Views.cmQuit);
            };
            app.Run();
            Assert.True(second!.IsCompletedSuccessfully);
        }
        finally { app.ShutDown(); }
        Assert.True(automation.WaitForSettledAsync().IsCanceled);
        Assert.Throws<ObjectDisposedException>(app.Run);
        Assert.True(automation.WaitForSettledAsync().IsCanceled);
    }

    [Fact]
    public void ALoopThatFailsCancelsIt()
    {
        var app = new LiveApp();
        Task? settled = null;
        app.OnIdle = () =>
        {
            settled = new TAutomation(app).WaitForSettledAsync();
            throw new InvalidOperationException("idle work failed");
        };
        Assert.Throws<InvalidOperationException>(app.Run);
        Assert.True(settled!.IsCanceled);
        app.ShutDown();
    }

    private sealed class LeavingLine() : TInputLine(new TRect(2, 2, 20, 3), 10)
    {
        public Action? Arrived;
        public override void SetState(ushort aState, bool enable)
        {
            base.SetState(aState, enable);
            if (aState == Views.sfFocused && enable) Arrived?.Invoke();
        }
    }

    [Fact]
    public void AnActionLeavesTheEventOfAnotherProgramWhereItIs()
    {
        LiveApp first = new(), second = new();
        first.Put(3001);
        var window = new TWindow(new TRect(1, 1, 40, 10), "W", 0);
        var line = new LeavingLine();
        window.Insert(line);
        window.Insert(new TInputLine(new TRect(2, 4, 20, 5), 10));
        second.DeskTop!.Insert(window);
        line.Arrived = second.ShutDown;                            // the program ends inside the action
        var automation = new TAutomation(second);
        AutomationResult result = automation.Perform(automation.Capture(line).Root.Id, AutomationActions.Focus);
        Assert.Equal(AutomationStatus.Stale, result.Status);
        TEvent ev = default;
        first.GetEvent(ref ev);
        Assert.Equal((Events.evCommand, (ushort)3001), (ev.What, ev.message.command));
        first.ShutDown();
    }

    [Fact]
    public void ShuttingDownCancelsAWaitThatNeverHadALoop()
    {
        var app = new LiveApp();
        Task settled = new TAutomation(app).WaitForSettledAsync();
        Assert.False(settled.IsCompleted);
        app.ShutDown();
        Assert.True(settled.IsCanceled);
    }

    [Fact]
    public void AWaitingCallerAndItsTokenKeepNoProgramAlive()
    {
        using var token = new CancellationTokenSource();
        (WeakReference app, Task task) = Make(token.Token);
        TEventQueue.ClearPosted();
        TView.ModalTopView = null;
        for (int i = 0; i < 10 && app.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.False(app.IsAlive);
        Assert.False(task.IsCompleted);
        token.Cancel();                                            // nobody is left, and nothing goes wrong
        Assert.True(task.IsCanceled);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static (WeakReference, Task) Make(CancellationToken token)
        {
            var app = new LiveApp();
            return (new WeakReference(app), new TAutomation(app).WaitForSettledAsync(token));
        }
    }
}
