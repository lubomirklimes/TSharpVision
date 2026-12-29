// TV20-R4b.2: the reproductions of R4b1-01, -02, -03 and R4a-25. Each says what the program still does by itself, and what a
// caller gets who waits until the program has settled.
#pragma warning disable TSVAUTO001
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Automation;

[Collection("NonParallel")]
public sealed class AutomationSequentialWorkflowTests : IDisposable
{
    private const ushort A = 2101, B = 2102, C = 2103;

    private readonly LiveProgram<LiveApp> _live;
    private LiveApp App => _live.App;
    private TAutomation Automation => _live.Automation;
    private NoisyInput _field = null!;

    public AutomationSequentialWorkflowTests() => _live = new(() => new LiveApp(), app =>
    {
        TWindow window = new TWindow(new TRect(1, 1, 60, 30), "Main", 0).Named("main");
        window.Insert(new TButton(new TRect(2, 2, 14, 4), "A", A, ButtonConstants.bfNormal).Named("a"));
        window.Insert(new TButton(new TRect(2, 5, 14, 7), "B", B, ButtonConstants.bfNormal).Named("b"));
        _field = new NoisyInput(app).Named("field");
        window.Insert(_field);
        app.DeskTop!.Insert(window);
        window.SelectNext(false);
    });

    public void Dispose() => _live.Dispose();

    // An application that answers the arrival of the focus with a command.
    private sealed class NoisyInput(LiveApp app) : TInputLine(new TRect(20, 2, 40, 3), 20)
    {
        public Action? Arrived;
        public ushort Answer;

        public override void SetState(ushort aState, bool enable)
        {
            base.SetState(aState, enable);
            if (aState != Views.sfFocused || !enable) return;
            Arrived?.Invoke();
            if (Answer != 0) app.Put(Answer);
        }
    }

    private static void Mouse(ushort what, TPoint at, byte buttons)
    {
        var ev = new TEvent { What = what };
        ev.mouse.where = at;
        ev.mouse.buttons = buttons;
        TEventQueue.Enqueue(ev);
    }

    private async Task<TPoint> Place(string name)
    {
        TRect bounds = (await _live.Node(name)).Bounds!.Value;
        return new TPoint(bounds.a.x + 3, bounds.a.y);
    }

    // ── R4b1-02: an action other than Invoke, while a command waits ───────────

    [Fact]
    public async Task ACommandOfTheApplicationDuringAnActionDoesNotReplaceTheOneThatWaits()
    {
        _field.Answer = B;
        AutomationNode a = await _live.Node("a"), field = await _live.Node("field");
        var results = new List<AutomationResult>();
        await App.InvokeAsync(() =>
        {
            // Both in one turn: the command of the button has not been handled when the focus moves.
            _field.Answer = 0;
            results.Add(Automation.PerformVerified(a, AutomationActions.Invoke));
            _field.Answer = B;
            results.Add(Automation.PerformVerified(field, AutomationActions.SetText, "text"));
            _field.Answer = 0;
            results.Add(Automation.PerformVerified(a, AutomationActions.Invoke));   // there is still one that waits
        });
        await _live.Settled();
        Assert.Equal(new[] { AutomationStatus.Success, AutomationStatus.Success, AutomationStatus.Refused }, results.Select(r => r.Status));
        Assert.Equal(new[] { A, B }, App.Commands);
        Assert.Equal("text", _field.Data);
    }

    [Fact]
    public async Task AnActionInsideAnActionSeesTheEventThatIsHeldBack()
    {
        AutomationNode a = await _live.Node("a"), b = await _live.Node("b"), field = await _live.Node("field");
        AutomationResult inner = default;
        _field.Arrived = () => inner = Automation.PerformVerified(b, AutomationActions.Invoke);
        await App.InvokeAsync(() =>
        {
            _field.Arrived = null;
            Automation.PerformVerified(a, AutomationActions.Invoke);
            _field.Arrived = () => inner = Automation.PerformVerified(b, AutomationActions.Invoke);
            Automation.PerformVerified(field, AutomationActions.Focus);
        });
        await _live.Settled();
        Assert.Equal(AutomationStatus.Refused, inner.Status);
        Assert.Equal(new[] { A }, App.Commands);
    }

    [Fact]
    public async Task ADialogThatAnActionOpensDoesNotReadTheCommandThatWaitsForTheProgram()
    {
        // The field asks something when it gets the focus. A cmOK that waits for the program is not the answer.
        AutomationNode field = await _live.Node("field");
        ushort answer = 0;
        _field.Arrived = () =>
        {
            TDialog dialog = new TDialog(new TRect(10, 10, 40, 18), "Sure?").Named("sure");
            answer = App.DeskTop!.ExecView(dialog);
            dialog.ShutDown();
        };
        Task done = App.InvokeAsync(() =>
        {
            App.Put(A);
            Automation.PerformVerified(field, AutomationActions.Focus);
        });
        await _live.Settled();
        Assert.True((await _live.Node("sure")).Has(AutomationStates.Modal));
        Assert.Empty(App.Commands);
        await App.InvokeAsync(() => (TView.ModalTopView as TDialog)!.EndModal(Views.cmNo));
        await done;
        await _live.Settled();
        Assert.Equal(Views.cmNo, answer);
        Assert.Equal(new[] { A }, App.Commands);
    }

    [Fact]
    public async Task AFailedActionGivesTheWaitingEventBackAndTheEndOfTheProgramDoesNot()
    {
        AutomationNode field = await _live.Node("field");
        _field.Arrived = () => throw new InvalidOperationException("focus handler");
        await Assert.ThrowsAsync<InvalidOperationException>(() => App.InvokeAsync(() =>
        {
            App.Put(A);
            Automation.PerformVerified(field, AutomationActions.Focus);
        }));
        _field.Arrived = null;
        await _live.Settled();
        Assert.Equal(new[] { A }, App.Commands);
    }

    // ── R4b1-02, second part: several accepted while a button is held ─────────

    [Fact]
    public async Task ActionsDuringAHeldButtonAreAcceptedAndASettledWaitPutsThemInSequence()
    {
        TPoint at = await Place("a");
        AutomationNode b = await _live.Node("b");
        Mouse(Events.evMouseDown, at, 1);
        await App.InvokeAsync(() => { });
        for (int i = 0; i < 3; i++) Assert.True((await Automation.PerformVerifiedAsync(b, AutomationActions.Invoke)).Succeeded);
        Assert.Empty(App.Commands);                                // accepted, none handled: as documented

        // The caller who waits after every action finds out at the first one.
        using var deadline = new CancellationTokenSource(60);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Automation.WaitForSettledAsync(deadline.Token));
        Mouse(Events.evMouseUp, at, 0);
        await _live.Settled();
        Assert.Equal(new[] { A, B, B, B }, App.Commands);
    }

    private sealed class ApplyDialog() : TDialog(new TRect(10, 5, 60, 20), "Ask")
    {
        public int Applied;

        public override void HandleEvent(ref TEvent ev)
        {
            base.HandleEvent(ref ev);
            if (ev.What != Events.evCommand || ev.message.command != C) return;
            Applied++;
            ClearEvent(ref ev);
        }
    }

    // ── R4b1-03: a command accepted by a dialog that ends ─────────────────────

    [Fact]
    public async Task ACommandAcceptedInADialogThatEndsIsLostAndASettledWaitTellsBefore()
    {
        ApplyDialog dialog = new ApplyDialog().Named("ask");
        dialog.Insert(new TButton(new TRect(2, 2, 14, 4), "Cancel", Views.cmCancel, ButtonConstants.bfNormal).Named("cancel"));
        dialog.Insert(new TButton(new TRect(2, 5, 14, 7), "Apply", C, ButtonConstants.bfNormal).Named("apply"));
        App.Post(() => App.DeskTop!.ExecView(dialog));
        await _live.Settled();
        TPoint at = await Place("cancel");
        AutomationNode apply = await _live.Node("apply");

        // The user holds Cancel. The command of Apply is accepted and kept; the release ends the dialog, and it with it.
        Mouse(Events.evMouseDown, at, 1);
        await App.InvokeAsync(() => { });
        Assert.True((await Automation.PerformVerifiedAsync(apply, AutomationActions.Invoke)).Succeeded);
        Task settled = _live.Settled();
        await Task.Delay(30);
        Assert.False(settled.IsCompleted);                         // so the caller does not take it for done
        Mouse(Events.evMouseUp, at, 0);
        await settled;
        Assert.False(await _live.Exists("ask"));
        Assert.Equal(0, dialog.Applied);                           // documented limitation: it was dropped
        Assert.Empty(App.Commands);
    }

    [Fact]
    public async Task WithoutTheUserActionAndWaitInADialogLoseNothing()
    {
        ApplyDialog dialog = new ApplyDialog().Named("ask");
        dialog.Insert(new TButton(new TRect(2, 2, 14, 4), "OK", Views.cmOK, ButtonConstants.bfNormal).Named("ok"));
        dialog.Insert(new TButton(new TRect(2, 5, 14, 7), "Apply", C, ButtonConstants.bfNormal).Named("apply"));
        ushort result = 0;
        App.Post(() => result = App.DeskTop!.ExecView(dialog));
        await _live.Settled();
        for (int i = 0; i < 10; i++) await _live.Do("apply", AutomationActions.Invoke);
        await _live.Do("ok", AutomationActions.Invoke);
        Assert.Equal(Views.cmOK, result);
        Assert.Equal(10, dialog.Applied);
    }

    // ── R4b1-01: the program never runs out of events ─────────────────────────

    [Fact]
    public async Task AProgramThatAlwaysPutsAnotherEventHoldsPostsBackAndTheDeadlineEndsTheWait()
    {
        AutomationNode b = await _live.Node("b");
        bool stop = false;
        App.OnCommand = command => { if (command == A && !Volatile.Read(ref stop)) App.Put(A); };
        App.Post(() => App.Put(A));
        await Task.Delay(20);
        Task<AutomationResult> action = Automation.PerformVerifiedAsync(b, AutomationActions.Invoke, cancellationToken: _live.Deadline);
        using var deadline = new CancellationTokenSource(80);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Automation.WaitForSettledAsync(deadline.Token));
        Assert.False(action.IsCompleted);                          // documented limitation: no turn for posts
        App.HasWaiters(0);

        Volatile.Write(ref stop, true);
        Assert.True((await action).Succeeded);
        await _live.Settled();
        Assert.Equal(B, App.Commands[^1]);
    }

    // ── R4a-25: two actions one after the other ───────────────────────────────

    [Fact]
    public async Task EveryActionSeesWhatTheOneBeforeHasDone()
    {
        int count = 0;
        App.OnCommand = command =>
        {
            if (command == A) App.Put(C);                          // forwarded
            if (command == C) App.Post(() => count++);             // and posted on
        };
        for (int i = 1; i <= 50; i++)
        {
            await _live.Do("a", AutomationActions.Invoke);
            Assert.Equal(i, count);
        }
    }
}
