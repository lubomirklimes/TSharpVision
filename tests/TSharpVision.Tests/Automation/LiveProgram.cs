// A program whose real event loop runs on its own thread, on a driver that sleeps until it is woken: a missing wake shows as a
// test that runs into its deadline, and a loop that polls shows in the number of its passes.
#pragma warning disable TSVAUTO001
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Automation;

internal class LiveApp : TProgram
{
    public readonly List<ushort> Commands = new();
    public Action<ushort>? OnCommand;
    public Action? OnIdle;
    public Action? BeforeGetEvent;
    public Action? AfterGetEvent;
    public volatile int Idles;

    public void Put(ushort command) => PutEvent(Events.evCommand, command, null);

    public override void GetEvent(ref TEvent ev)
    {
        BeforeGetEvent?.Invoke();
        base.GetEvent(ref ev);
        AfterGetEvent?.Invoke();
    }

    public override void Idle()
    {
        base.Idle();
        Idles++;
        OnIdle?.Invoke();
    }

    public override void HandleEvent(ref TEvent ev)
    {
        if (ev.What == Events.evCommand && ev.message.command is > 2000 and < 5000 or (> 200 and < 250))
        {
            ushort command = ev.message.command;
            Commands.Add(command);
            ClearEvent(ref ev);
            OnCommand?.Invoke(command);
            return;
        }
        base.HandleEvent(ref ev);
    }
}

internal sealed class SleepingDriver : IDriver, IIdleWaitDriver, IEventLoopObserver
{
    private readonly NullDriver _inner = new(100, 40);
    public volatile int Waits;
    public Action<TProgram>? Observed;
    public void OnIdleBoundary(TProgram application) => Observed?.Invoke(application);
    public void WaitForEvent(int timeoutMilliseconds, WaitHandle wakeSignal) { Waits++; wakeSignal.WaitOne(timeoutMilliseconds); }
    public void Initialize() => _inner.Initialize();
    public void Suspend() => _inner.Suspend();
    public void Resume() => _inner.Resume();
    public void Shutdown() => _inner.Shutdown();
    public ushort GetCols() => _inner.GetCols();
    public ushort GetRows() => _inner.GetRows();
    public TDisplay.SM GetScreenMode() => _inner.GetScreenMode();
    public void SetScreenMode(TDisplay.SM mode) => _inner.SetScreenMode(mode);
    public ScreenBuffer AllocateScreenBuffer() => _inner.AllocateScreenBuffer();
    public void ClearScreen(ushort cols, ushort rows) { }
    public ushort GetCursorType() => _inner.GetCursorType();
    public void SetCursorType(ushort type) => _inner.SetCursorType(type);
    public void SetCaretPosition(int x, int y) { }
    public void WriteBuf(int x, int y, int w, int h, Span<TScreenChar> buf) { }
    public void MakeBeep() { }
    public void PumpMessages() { }
    public bool ReadKeyEvent(out TEvent ev) { ev = default; return false; }
    public bool SupportsMouse => true;
    public bool SupportsTrueColor => false;
    public bool SupportsGraphics => false;
}

/// <summary>Runs one <see cref="LiveApp"/> and gives the test thread what a consumer has: a TAutomation.</summary>
internal sealed class LiveProgram<TApp> : IDisposable where TApp : LiveApp
{
    private readonly DriverScope _scope = new(100, 40);
    private readonly Thread _thread;
    private readonly CancellationTokenSource _deadline = new(TimeSpan.FromSeconds(20));
    private Exception? _failure;

    public SleepingDriver Driver { get; } = new();
    public TApp App { get; private set; } = null!;
    public TAutomation Automation { get; private set; } = null!;

    /// <summary>Ends every wait of a test that hangs.</summary>
    public CancellationToken Deadline => _deadline.Token;

    public LiveProgram(Func<TApp> create, Action<TApp>? build = null)
    {
        TDisplay.driver = Driver;
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        for (TEvent ev = new() { What = 1 }; ev.What != Events.evNothing;) TEventQueue.GetNextEvent(ref ev);
        TEventQueue.DiscardInput();
        using var started = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            try
            {
                App = create();
                Automation = new TAutomation(App);
                build?.Invoke(App);
                started.Set();
                App.Run();
            }
            catch (Exception ex) { _failure = ex; }
            finally { started.Set(); App?.ShutDown(); }
        }) { IsBackground = true, Name = "UI" };
        _thread.Start();
        Assert.True(started.Wait(5000));
    }

    public Task Settled() => Automation.WaitForSettledAsync(Deadline);

    /// <summary>Captures and resolves; the one node there must be.</summary>
    public async Task<AutomationNode> Node(AutomationSelector selector)
    {
        AutomationMatch match = (await Automation.CaptureAsync(cancellationToken: Deadline)).Resolve(selector);
        Assert.Equal(AutomationMatchStatus.Found, match.Status);
        return match.Node!;
    }

    public Task<AutomationNode> Node(string name) => Node(new AutomationSelector { AssignedName = name });

    /// <summary>The ordinary step: resolve, act on exactly that, wait until it has been handled.</summary>
    public async Task Do(string name, AutomationActions action, string? text = null)
    {
        AutomationResult result = await Automation.PerformVerifiedAsync(await Node(name), action, text, Deadline);
        Assert.Equal(AutomationResult.Success, result);
        await Settled();
    }

    public async Task<T> On<T>(Func<T> read)
    {
        T value = default!;
        await App.InvokeAsync(() => value = read(), Deadline);
        return value;
    }

    public async Task<bool> Exists(string name) =>
        (await Automation.CaptureAsync(cancellationToken: Deadline)).Resolve(new() { AssignedName = name }).IsFound;

    /// <summary>Waits for the program to end by itself.</summary>
    public void Ended()
    {
        Assert.True(_thread.Join(10_000), "the program did not end");
        Assert.Null(_failure);
    }

    // What the loop is doing when it does not end; read from the test thread, for the message only.
    private string Describe()
    {
        int idles = App.Idles, waits = Driver.Waits;
        Thread.Sleep(200);
        return $"the loop does not end: idle passes {idles}+{App.Idles - idles}, sleeps {waits}+{Driver.Waits - waits}, "
            + $"waiting event {App.HasWaitingEvent}, held {App.HasWaitingOrHeldEvent}, modal {TView.ModalTopView?.GetType().Name}, "
            + $"end state {App.endState}, waiters {App.SettledWaiterCount}, thread {_thread.ThreadState}";
    }

    public void Dispose()
    {
        string? stuck = null;
        if (_thread.IsAlive)
        {
            App.Post(App.ShutDownFromLoop);
            if (!_thread.Join(10_000)) stuck = Describe();
        }
        if (stuck != null) throw new InvalidOperationException(stuck);   // the driver stays: the thread still uses it
        TEventQueue.ClearPosted();
        TEventQueue.DiscardInput();
        _scope.Dispose();
        _deadline.Dispose();
        if (_failure is { } failure and not ObjectDisposedException) throw new InvalidOperationException("the loop failed", failure);
    }
}

internal static class LiveProgramExtensions
{
    /// <summary>Ends the program with whatever modal views are open.</summary>
    public static void ShutDownFromLoop(this TProgram app) => app.EndModal(Views.cmQuit);

    /// <summary>A canceled task completes just before its waiter is forgotten, so another thread may be too early.</summary>
    public static void HasWaiters(this TProgram app, int count)
    {
        SpinWait.SpinUntil(() => app.SettledWaiterCount == count, 5000);
        Assert.Equal(count, app.SettledWaiterCount);
    }

    public static T Named<T>(this T view, string name) where T : TView
    {
        view.SetAutomationName(name);
        return view;
    }
}
