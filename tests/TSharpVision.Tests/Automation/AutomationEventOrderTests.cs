// TV20-R4b.1 (R4a-03, WB-1): an action that would replace an event which waits for the loop answers Refused and does
// nothing; actions from another thread wait for their turn, so no command of theirs or of the application is lost.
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
public sealed class AutomationEventOrderTests : IDisposable
{
    private const ushort A = 2101, B = 2102, C = 2103;

    private readonly DriverScope _driver = new(100, 40);
    private readonly App _app;
    private readonly TAutomation _automation;
    private readonly TWindow _window = new(new TRect(1, 1, 60, 30), "Main", Views.wnNoNumber);
    private readonly TButton _a, _b;

    public AutomationEventOrderTests()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        _app = new App();
        _automation = new TAutomation(_app);
        _a = new TButton(new TRect(2, 2, 14, 4), "A", A, ButtonConstants.bfNormal);
        _b = new TButton(new TRect(2, 5, 14, 7), "B", B, ButtonConstants.bfNormal);
        _window.Insert(_a);
        _window.Insert(_b);
        _app.DeskTop!.Insert(_window);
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
        public Action<ushort>? OnCommand;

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
            base.HandleEvent(ref ev);
        }

        public override TMenuBar? InitMenuBar(TRect r)
        {
            r.b.y = r.a.y + 1;
            return new TMenuBar(r, new TMenu(new TMenuItem("~G~o", B, Keys.kbNoKey)));
        }

        public override TStatusLine? InitStatusLine(TRect r)
        {
            r.a.y = r.b.y - 1;
            return new TStatusLine(r, new TStatusDef(0, 0xFFFF) + new TStatusItem("~F2~ Status", Keys.kbF2, C));
        }
    }

    private sealed class List : TListViewer
    {
        public List(TRect bounds) : base(bounds, 1, null, null)
        {
            options |= Views.ofSelectable;
            SetRange(3);
        }

        public List<int> Opened { get; } = new();
        public Action? Focused;
        public override string GetText(int item, int maxChars) => "Row " + item;
        public override void SelectItem(int item) => Opened.Add(item);

        public override void FocusItem(int item)
        {
            base.FocusItem(item);
            Focused?.Invoke();
        }
    }

    private void Pump(int passes = 12)
    {
        for (int i = 0; i < passes; i++)
        {
            TEvent ev = default;
            _app.GetEvent(ref ev);
            if (ev.What != Events.evNothing) _app.HandleEvent(ref ev);
        }
    }

    // The loop was pumped on this thread: the call has ended, only its continuation may still be on the way.
    private static AutomationResult Done(Task<AutomationResult> call)
    {
        Assert.True(SpinWait.SpinUntil(() => call.IsCompleted, 5000));
        return call.GetAwaiter().GetResult();
    }

    private AutomationId Id(TView view) => _automation.Capture(view).Root.Id;

    private AutomationResult Invoke(AutomationId id) => _automation.Perform(id, AutomationActions.Invoke);

    [Fact]
    public void TheSecondInvokeInOneTurnIsRefusedAndTheFirstCommandStays()
    {
        Assert.True(Invoke(Id(_a)).Succeeded);
        AutomationResult second = Invoke(Id(_b));
        Assert.Equal(AutomationStatus.Refused, second.Status);
        Assert.Contains("event loop", second.Message);
        Pump();
        Assert.Equal(new[] { A }, _app.Commands);
        Assert.True(Invoke(Id(_b)).Succeeded);     // after the loop has run it works
        Pump();
        Assert.Equal(new[] { A, B }, _app.Commands);
    }

    [Fact]
    public void ARefusedInvokeMovesNoFocusAndActivatesNoWindow()
    {
        var front = new TWindow(new TRect(20, 5, 50, 20), "Front", Views.wnNoNumber);
        front.Insert(new TInputLine(new TRect(2, 2, 20, 3), 10));
        _app.DeskTop!.Insert(front);
        TView? before = _app.DeskTop.current;
        _app.Put(C);
        Assert.Equal(AutomationStatus.Refused, Invoke(Id(_a)).Status);
        Assert.Same(before, _app.DeskTop.current);
    }

    [Theory]
    [InlineData("menu")]
    [InlineData("status")]
    [InlineData("list")]
    [InlineData("tree")]
    [InlineData("provider")]
    [InlineData("broadcast")]
    public void EveryKindOfInvokeIsRefusedWhileACommandWaits(string kind)
    {
        var list = new List(new TRect(20, 2, 40, 6));
        var tree = new Tree(new TRect(20, 8, 40, 12));
        var broadcast = new TButton(new TRect(2, 10, 14, 12), "All", 2200, ButtonConstants.bfBroadcast);
        _window.Insert(list);
        _window.Insert(tree);
        _window.Insert(broadcast);
        var provider = new Provider();
        _automation.Register<Custom>(provider);
        var custom = new Custom();
        _window.Insert(custom);
        AutomationId target = kind switch
        {
            "menu" => _automation.Capture(_app.MenuBar).Root.Children[0].Id,
            "status" => _automation.Capture(_app.StatusLine).Root.Children[0].Id,
            "list" => new AutomationId(Id(list).View, "1"),
            "tree" => new AutomationId(Id(tree).View, "0"),
            "broadcast" => Id(broadcast),
            _ => Id(custom),
        };
        _app.Put(A);
        Assert.Equal(AutomationStatus.Refused, Invoke(target).Status);
        Assert.Empty(list.Opened);
        Assert.Equal(0, tree.Activated);
        Assert.Equal(0, provider.Invoked);
        Pump();
        Assert.Equal(new[] { A }, _app.Commands);
        Assert.True(Invoke(target).Succeeded);
    }

    private sealed class Custom() : TView(new TRect(2, 14, 10, 15));

    private sealed class Provider : AutomationProvider
    {
        public int Invoked;
        public override void Describe(TView view, AutomationNodeBuilder node) => node.Actions |= AutomationActions.Invoke;

        public override AutomationResult Perform(TView view, string? item, AutomationActions action, string? text)
        {
            if (action != AutomationActions.Invoke) return AutomationResult.Unsupported();
            Invoked++;
            return AutomationResult.Success;
        }
    }

    private sealed class Tree : TOutline
    {
        public Tree(TRect bounds) : base(bounds, null, null, new TNode("root")) { Update(); }
        public int Activated;
        public override void Selected(int i) => Activated++;
    }

    [Fact]
    public void ACommandPutWhileTheActionMovesIsNotReplacedEither()
    {
        var list = new List(new TRect(20, 2, 40, 6));
        _window.Insert(list);
        var id = new AutomationId(Id(list).View, "2");
        list.Focused = () => _app.Put(A);          // a handler of the move, between the checks and the effect
        Assert.Equal(AutomationStatus.Refused, Invoke(id).Status);
        Assert.Empty(list.Opened);
        list.Focused = null;
        Pump();
        Assert.Equal(new[] { A }, _app.Commands);
    }

    [Fact]
    public void ActionsThatPutNoCommandWorkWhileOneWaits()
    {
        var input = new TInputLine(new TRect(20, 2, 40, 3), 10);
        _window.Insert(input);
        AutomationId id = Id(input);
        Assert.True(Invoke(Id(_a)).Succeeded);
        Assert.True(_automation.Perform(id, AutomationActions.SetText, "x").Succeeded);
        Pump();
        Assert.Equal(new[] { A }, _app.Commands);
        Assert.Equal("x", input.Data);
    }

    [Fact]
    public void QueuedInvokesKeepForwardedAndApplicationCommandsInOrder()
    {
        // The probe of WB-1: the handler of A forwards C while the invoke of B is already queued.
        _app.OnCommand = c => { if (c == A) _app.Put(C); };
        Task<AutomationResult> a = _automation.PerformAsync(Id(_a), AutomationActions.Invoke);
        _app.Post(() => _app.Put(3001));
        Task<AutomationResult> b = _automation.PerformAsync(Id(_b), AutomationActions.Invoke);
        _app.Post(() => _app.Put(3002));
        Pump();
        Assert.True(Done(a).Succeeded);
        Assert.True(Done(b).Succeeded);
        Assert.Equal(new ushort[] { A, C, 3001, B, 3002 }, _app.Commands);
    }

    [Fact]
    public void AnInvokeQueuedBeforeADialogEndsActsAfterIt()
    {
        var dialog = new TDialog(new TRect(5, 5, 45, 15), "Ask");
        var ok = new TButton(new TRect(2, 7, 12, 9), "OK", Views.cmOK, ButtonConstants.bfNormal);
        dialog.Insert(ok);
        Task<AutomationResult>? first = null, second = null;
        _app.Post(() =>
        {
            first = _automation.PerformAsync(Id(ok), AutomationActions.Invoke);
            second = _automation.PerformAsync(Id(_a), AutomationActions.Invoke);
        });
        Assert.Equal(Views.cmOK, _app.DeskTop!.ExecView(dialog));
        dialog.ShutDown();
        Pump();
        Assert.True(Done(first!).Succeeded);
        Assert.True(Done(second!).Succeeded);
        Assert.Equal(new[] { A }, _app.Commands);
    }

    [Fact]
    public async Task ManyAwaitedInvokesAgainstARunningLoopLoseNothing()
    {
        const int rounds = 300;
        App? app = null;
        TAutomation? automation = null;
        AutomationId a = default, b = default;
        using var started = new ManualResetEventSlim();
        var loop = new Thread(() =>
        {
            app = new App();
            automation = new TAutomation(app);
            var window = new TWindow(new TRect(1, 1, 60, 30), "Loop", Views.wnNoNumber);
            var first = new TButton(new TRect(2, 2, 14, 4), "A", A, ButtonConstants.bfNormal);
            var second = new TButton(new TRect(2, 5, 14, 7), "B", B, ButtonConstants.bfNormal);
            window.Insert(first);
            window.Insert(second);
            app.DeskTop!.Insert(window);
            app.OnCommand = c => { if (c == A) app.Put(C); };
            a = automation.Capture(first).Root.Id;
            b = automation.Capture(second).Root.Id;
            started.Set();
            app.Run();
            app.ShutDown();
        }) { IsBackground = true };
        loop.Start();
        Assert.True(started.Wait(5000));
        for (int i = 0; i < rounds; i++)
        {
            Assert.True((await automation!.PerformAsync(a, AutomationActions.Invoke)).Succeeded);
            Assert.True((await automation.PerformAsync(b, AutomationActions.Invoke)).Succeeded);
        }
        await automation!.CaptureAsync();
        _ = app!.InvokeAsync(() => app.EndModal(Views.cmQuit));
        Assert.True(loop.Join(10_000));
        Assert.Equal(Enumerable.Repeat(new[] { A, C, B }, rounds).SelectMany(x => x), app.Commands);
    }

    [Fact]
    public void AnInvokeThatStillWaitsWhenTheProgramEndsIsCanceled()
    {
        _app.Put(C);
        Task<AutomationResult> late = _automation.PerformAsync(Id(_a), AutomationActions.Invoke);
        _app.ShutDown();
        Assert.True(SpinWait.SpinUntil(() => late.IsCompleted, 5000));
        Assert.True(late.IsCanceled);
        Assert.Empty(_app.Commands);
    }
}
