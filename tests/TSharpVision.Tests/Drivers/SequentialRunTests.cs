using TSharpVision.Config;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Tests.Localization;
using Xunit;

namespace TSharpVision.Tests.Drivers;

/// <summary>
/// Applications one after another in a process: a driver the framework started ends with its application, a driver the
/// caller assigned stays the caller's, and nothing of one application reaches the next.
/// </summary>
[Collection("NonParallel")]
public sealed class SequentialRunTests : IDisposable
{
    private readonly ConfiguredLanguageScope _language = new();
    private readonly IDriver? _previousDriver = TDisplay.driver;
    private readonly ScreenBuffer? _previousBuffer = TScreen.ScreenBuffer;
    private readonly TCommandSet _previousCommands = TView.curCommandSet;
    private readonly List<RecordingDriver> _made = [];

    public SequentialRunTests()
    {
        ScreenDriverFactory.ClearDriverRegistration();
        TDisplay.driver = null;
        TSharpVisionRuntime.UseConfiguration(new TSharpVisionConfiguration());
        TSharpVisionRuntime.UseDriver(Make);
    }

    public void Dispose()
    {
        foreach (RecordingDriver driver in _made) driver.ShutdownFailure = null;
        TDisplay.EndDriver();
        ScreenDriverFactory.ClearDriverRegistration();
        TSharpVisionRuntime.ClearCodeConfiguration();
        TEventQueue.DiscardQueued();
        TView.curCommandSet = _previousCommands;
        TDisplay.driver = _previousDriver;
        TScreen.ScreenBuffer = _previousBuffer!;
        _language.Dispose();
    }

    private IDriver Make()
    {
        var driver = new RecordingDriver();
        _made.Add(driver);
        return driver;
    }

    // Refuses to be used when it is not started, as a real driver does.
    private sealed class RecordingDriver : IDriver
    {
        private readonly NullDriver _inner = new(80, 25);
        public int Initialized, Ended;
        public bool Active;
        public Exception? ShutdownFailure;

        private void Use() { if (!Active) throw new InvalidOperationException("The driver is not started."); }

        public void Initialize() { Initialized++; Active = true; _inner.Initialize(); }
        public void Shutdown()
        {
            Ended++;
            if (ShutdownFailure is { } failure) throw failure;
            Active = false;
        }
        public void Suspend() { }
        public void Resume() { }
        public ushort GetCols() { Use(); return 80; }
        public ushort GetRows() { Use(); return 25; }
        public TDisplay.SM GetScreenMode() { Use(); return TDisplay.SM.CO80; }
        public void SetScreenMode(TDisplay.SM mode) => Use();
        public ScreenBuffer AllocateScreenBuffer() { Use(); return _inner.AllocateScreenBuffer(); }
        public void ClearScreen(ushort cols, ushort rows) => Use();
        public ushort GetCursorType() { Use(); return 0; }
        public void SetCursorType(ushort cursorType) => Use();
        public void SetCaretPosition(int x, int y) => Use();
        public void WriteBuf(int x, int y, int w, int h, Span<TScreenChar> buf) => Use();
        public void MakeBeep() { }
        public void PumpMessages() => Use();
        public bool ReadKeyEvent(out TEvent ev) { Use(); ev = default; return false; }
        public bool SupportsMouse => false;
        public bool SupportsTrueColor => false;
        public bool SupportsGraphics => false;
    }

    private sealed class App(Action<App>? onIdle = null) : TApplication
    {
        public readonly List<ushort> Commands = [];
        public int Idles;

        public override void HandleEvent(ref TEvent @event)
        {
            if (@event.What == Events.evCommand) Commands.Add(@event.message.command);
            base.HandleEvent(ref @event);
        }

        public override void Idle()
        {
            base.Idle();
            Idles++;
            onIdle?.Invoke(this);
            EndModal(Constants.Views.cmQuit);
        }
    }

    [Fact]
    public void EachRunStartsAndEndsItsOwnDriver()
    {
        for (int run = 1; run <= 3; run++)
        {
            App? app = null;
            IDriver? during = null;
            Assert.Equal(0, TSharpVisionRuntime.Run(() => app = new App(_ => during = TDisplay.driver)));
            Assert.Equal(run, _made.Count);
            Assert.Same(_made[^1], during);
            Assert.True(app!.Idles > 0);
            Assert.Null(TDisplay.driver);
        }
        Assert.All(_made, driver => Assert.Equal((1, 1, false), (driver.Initialized, driver.Ended, driver.Active)));
    }

    [Fact]
    public void ANewFactoryIsUsedByTheNextRun()
    {
        TSharpVisionRuntime.Run(() => new App());
        var second = new RecordingDriver();
        TSharpVisionRuntime.UseDriver(() => second);

        IDriver? during = null;
        TSharpVisionRuntime.Run(() => new App(_ => during = TDisplay.driver));

        Assert.Same(second, during);
        Assert.Single(_made);
        Assert.Equal((1, 1), (second.Initialized, second.Ended));
    }

    [Fact]
    public void AFactoryMayReturnTheSameDriverAgain()
    {
        var shared = new RecordingDriver();
        TSharpVisionRuntime.UseDriver(() => shared);
        TSharpVisionRuntime.Run(() => new App());
        TSharpVisionRuntime.Run(() => new App());
        Assert.Equal((2, 2, false), (shared.Initialized, shared.Ended, shared.Active));
    }

    [Fact]
    public void TheNextRunMayBeOnAnotherThread()
    {
        TSharpVisionRuntime.Run(() => new App());
        bool onUiThread = false;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { TSharpVisionRuntime.Run(() => new App(_ => onUiThread = TEventQueue.IsUiThread)); }
            catch (Exception ex) { failure = ex; }
        });
        thread.Start();
        thread.Join();
        Assert.Null(failure);
        Assert.True(onUiThread);
        Assert.Equal(2, _made.Count);
    }

    [Fact]
    public void ARunAfterOneThatThrewStartsCleanly()
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => TSharpVisionRuntime.Run(() => new App(_ => throw new InvalidOperationException("in the loop"))));
        Assert.Equal("in the loop", error.Message);
        Assert.Null(TDisplay.driver);

        Assert.Equal(0, TSharpVisionRuntime.Run(() => new App()));
        Assert.Equal(2, _made.Count);
        Assert.All(_made, driver => Assert.False(driver.Active));
    }

    [Fact]
    public void ADriverStartedForAnApplicationThatWasNotConstructedIsEnded()
    {
        Assert.Throws<InvalidOperationException>(() => TSharpVisionRuntime.Run(() =>
        {
            _ = new App();
            throw new InvalidOperationException("in the constructor");
        }));
        Assert.Null(TDisplay.driver);
        Assert.Equal((1, 1), (_made[0].Initialized, _made[0].Ended));

        Assert.Throws<ArgumentNullException>(() => TSharpVisionRuntime.Run(() => { _ = new App(); return null!; }));
        Assert.Null(TDisplay.driver);
        Assert.Equal(2, _made.Count);
        Assert.False(_made[1].Active);
    }

    [Fact]
    public void AStartupThatFailedLeavesTheNextRunAFreshStart()
    {
        int calls = 0;
        TSharpVisionRuntime.UseDriver(() => ++calls == 1 ? throw new InvalidOperationException("no device") : Make());
        Assert.Throws<InvalidOperationException>(() => TSharpVisionRuntime.Run(() => new App()));
        Assert.Null(TDisplay.driver);
        Assert.Equal(0, TSharpVisionRuntime.Run(() => new App()));
        Assert.Equal(2, calls);
    }

    [Fact]
    public void AnAssignedDriverStaysAssignedAndTheFactoryIsNotUsed()
    {
        var assigned = new RecordingDriver();
        assigned.Initialize();
        TDisplay.driver = assigned;

        TSharpVisionRuntime.Run(() => new App());

        Assert.Same(assigned, TDisplay.driver);
        Assert.Equal((1, 1), (assigned.Initialized, assigned.Ended));
        Assert.Empty(_made);

        // The owner starts it again; the framework never does.
        assigned.Initialize();
        TSharpVisionRuntime.Run(() => new App());
        Assert.Same(assigned, TDisplay.driver);
        Assert.Equal((2, 2), (assigned.Initialized, assigned.Ended));
    }

    [Fact]
    public void AnAssignedDriverIsNotEndedWhenTheApplicationWasNotConstructed()
    {
        var assigned = new RecordingDriver();
        assigned.Initialize();
        TDisplay.driver = assigned;
        Assert.Throws<InvalidOperationException>(
            () => TSharpVisionRuntime.Run(() => throw new InvalidOperationException("in the constructor")));
        Assert.Same(assigned, TDisplay.driver);
        Assert.Equal(0, assigned.Ended);
    }

    [Fact]
    public void ADriverAssignedInTheMiddleOfARunIsTheCallersAfterwards()
    {
        var replacement = new RecordingDriver();
        TSharpVisionRuntime.Run(() => new App(_ =>
        {
            TDisplay.driver!.Shutdown();
            replacement.Initialize();
            TDisplay.driver = replacement;
        }));
        Assert.Same(replacement, TDisplay.driver);
        Assert.False(replacement.Active);
    }

    [Fact]
    public void AShutdownThatWasRefusedIsRepeatedBeforeTheNextDriverStarts()
    {
        TSharpVisionRuntime.Run(() => new App(_ => _made[0].ShutdownFailure = new InvalidOperationException("busy")));
        Assert.Same(_made[0], TDisplay.driver);
        Assert.True(_made[0].Active);

        var error = Assert.Throws<InvalidOperationException>(() => TSharpVisionRuntime.Run(() => new App()));
        Assert.Equal("busy", error.InnerException!.Message);
        Assert.Single(_made);

        _made[0].ShutdownFailure = null;
        Assert.Equal(0, TSharpVisionRuntime.Run(() => new App()));
        Assert.Equal(2, _made.Count);
        Assert.False(_made[0].Active);
        Assert.Null(TDisplay.driver);
    }

    [Fact]
    public void QueuedEventsAndCommandStatesDoNotReachTheNextApplication()
    {
        const ushort Custom = 200;
        TSharpVisionRuntime.Run(() => new App(_ =>
        {
            TView.DisableCommand(Custom);
            var command = new TEvent { What = Events.evCommand };
            command.message.command = Custom;
            TEventQueue.Enqueue(command);   // the application ends before it reads this
        }));

        App? next = null;
        bool enabled = false;
        TSharpVisionRuntime.Run(() => next = new App(_ => enabled = TView.CommandEnabled(Custom)));
        Assert.True(enabled);
        Assert.DoesNotContain(Custom, next!.Commands);
    }

    private const ushort Left = 210;

    [Fact]
    public void AnAssignedDriverMakesNoDifferenceToWhatTheApplicationLeavesBehind()
    {
        var assigned = new RecordingDriver();
        assigned.Initialize();
        TDisplay.driver = assigned;
        TSharpVisionRuntime.Run(() => new App(_ =>
        {
            TView.DisableCommand(Left);
            var quit = new TEvent { What = Events.evCommand };
            quit.message.command = Constants.Views.cmQuit;
            TEventQueue.Enqueue(quit);
        }));
        assigned.Initialize();
        App? next = null;
        bool enabled = false;
        TSharpVisionRuntime.Run(() => next = new App(_ => enabled = TView.CommandEnabled(Left)));
        Assert.True(enabled);
        Assert.True(next!.Idles > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnApplicationWhoseConstructorFailsLeavesNothingToTheNext(bool assign)
    {
        var assigned = new RecordingDriver();
        if (assign) { assigned.Initialize(); TDisplay.driver = assigned; }
        int posted = TEventQueue.PostedCount;
        bool ran = false;
        Assert.Throws<InvalidOperationException>(() => TSharpVisionRuntime.Run(() =>
        {
            var app = new App();
            app.Post(() => ran = true);
            var command = new TEvent { What = Events.evCommand };
            command.message.command = Left;
            app.PutEvent(ref command);
            TEventQueue.Enqueue(command);
            throw new InvalidOperationException("in the constructor");
        }));
        Assert.Equal(posted, TEventQueue.PostedCount);
        Assert.Equal(assign, assigned.Active);

        App? next = null;
        TSharpVisionRuntime.Run(() => next = new App());
        Assert.False(ran);
        Assert.DoesNotContain(Left, next!.Commands);
    }

    [Fact]
    public void EachRunAppliesTheConfigurationOfThatTime()
    {
        var titles = new List<string?>();
        var second = new TSharpVisionConfiguration { Localization = new LocalizationConfiguration { Language = "de" } };
        TSharpVisionRuntime.Run(() => new App(_ => titles.Add(ScreenDriverFactory.WindowTitle)), "first");
        TSharpVisionRuntime.UseConfiguration(second);
        TSharpVisionRuntime.Run(() => new App(_ => titles.Add(ScreenDriverFactory.WindowTitle)), "second");
        Assert.Equal(["first", "second"], titles);
        Assert.Same(second, ScreenDriverFactory.Configuration);
    }
}
