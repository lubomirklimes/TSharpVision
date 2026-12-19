using TSharpVision;
using TSharpVision.Drivers;
using Xunit;

namespace TSharpVision.Tests.Drivers;

/// <summary>TSharpVisionRuntime.UseDriver: precedence, ownership, failure cleanup and fallback of a registered driver.</summary>
[Collection("NonParallel")]
public sealed class DriverRegistrationTests : IDisposable
{
    private readonly IDriver? _previousDriver = TDisplay.driver;
    private readonly ScreenBuffer? _previousBuffer = TScreen.ScreenBuffer;

    public DriverRegistrationTests()
    {
        ScreenDriverFactory.ClearDriverRegistration();
        TDisplay.driver = null;
    }

    public void Dispose()
    {
        ScreenDriverFactory.ClearDriverRegistration();
        TDisplay.driver = _previousDriver;
        TScreen.ScreenBuffer = _previousBuffer!;
    }

    private sealed class FakeDriver(string name, Func<Exception?>? failure = null, Exception? disposeFailure = null)
        : IDriver, IDisposable
    {
        private readonly NullDriver _inner = new(80, 25);
        public string Name { get; } = name;
        public int Initialized, Disposed, ShutDown;

        public void Initialize()
        {
            Initialized++;
            if (failure?.Invoke() is { } ex) throw ex;
            _inner.Initialize();
        }

        public void Dispose()
        {
            Disposed++;
            if (disposeFailure is not null) throw disposeFailure;
        }

        public void Suspend() { }
        public void Resume() { }
        public void Shutdown() => ShutDown++;
        public ushort GetCols() => 80;
        public ushort GetRows() => 25;
        public TDisplay.SM GetScreenMode() => TDisplay.SM.CO80;
        public void SetScreenMode(TDisplay.SM mode) { }
        public ScreenBuffer AllocateScreenBuffer() => _inner.AllocateScreenBuffer();
        public void ClearScreen(ushort cols, ushort rows) { }
        public ushort GetCursorType() => 0;
        public void SetCursorType(ushort cursorType) { }
        public void SetCaretPosition(int x, int y) { }
        public void WriteBuf(int x, int y, int w, int h, Span<TScreenChar> buf) { }
        public void MakeBeep() { }
        public void PumpMessages() { }
        public bool ReadKeyEvent(out TEvent ev) { ev = default; return false; }
        public bool SupportsMouse => false;
        public bool SupportsTrueColor => false;
        public bool SupportsGraphics => false;
    }

    // Counts calls and keeps every driver it made.
    private sealed class Factory(Func<int, FakeDriver?> create)
    {
        public readonly List<FakeDriver> Made = [];
        public int Calls;
        public IDriver Create()
        {
            Calls++;
            FakeDriver? driver = create(Calls);
            if (driver is not null) Made.Add(driver);
            return driver!;
        }
    }

    private static DriverStartupFallbackException GpuUnavailable() =>
        new("SDLGpuDriver initialization failed: no device", "SDLDriver", new InvalidOperationException("no device"));

    private sealed class MinimalApp : TApplication;

    [Fact]
    public void UseDriverRejectsANullFactory()
    {
        Assert.Throws<ArgumentNullException>(() => TSharpVisionRuntime.UseDriver(null!));
        Assert.False(ScreenDriverFactory.HasDriverRegistration);
    }

    [Fact]
    public void TheApplicationStartsTheRegisteredDriverOnceAndDiscoveryDoesNotRun()
    {
        var factory = new Factory(_ => new FakeDriver("main"));
        TSharpVisionRuntime.UseDriver(factory.Create);
        int discoveries = ScreenDriverFactory.DiscoveryRuns;

        var app = new MinimalApp();
        try
        {
            Assert.Same(factory.Made[0], TDisplay.driver);
            Assert.Equal(1, factory.Made[0].Initialized);

            // A second screen while the driver is active reuses it.
            var second = new MinimalApp();
            second.ShutDown();
        }
        finally { app.ShutDown(); }

        Assert.Equal(1, factory.Calls);
        Assert.Equal(discoveries, ScreenDriverFactory.DiscoveryRuns);
        Assert.Equal(0, factory.Made[0].Disposed);
    }

    [Fact]
    public void AppLifecycleGuardShutsTheRegisteredDriverDown()
    {
        var factory = new Factory(_ => new FakeDriver("main"));
        TSharpVisionRuntime.UseDriver(factory.Create);
        var app = new QuitApp();
        Assert.Equal(0, AppLifecycleGuard.Run(app));
        Assert.Equal(1, factory.Made[0].ShutDown);
    }

    private sealed class QuitApp : TApplication
    {
        public override void Idle()
        {
            base.Idle();
            EndModal(Constants.Views.cmQuit);
        }
    }

    [Fact]
    public void AnAssignedDriverTakesPrecedenceOverTheRegisteredFactory()
    {
        var assigned = new FakeDriver("assigned");
        assigned.Initialize();
        TDisplay.driver = assigned;
        var factory = new Factory(_ => new FakeDriver("registered"));
        TSharpVisionRuntime.UseDriver(factory.Create);

        var app = new MinimalApp();
        app.ShutDown();

        Assert.Same(assigned, TDisplay.driver);
        Assert.Equal(0, factory.Calls);
    }

    [Fact]
    public void TheLastRegistrationWins()
    {
        var first = new Factory(_ => new FakeDriver("first"));
        var second = new Factory(_ => new FakeDriver("second"));
        TSharpVisionRuntime.UseDriver(first.Create);
        TSharpVisionRuntime.UseDriver(second.Create);

        IDriver started = ScreenDriverFactory.CreateAndInitializeScreenDriver();

        Assert.Equal((0, 1), (first.Calls, second.Calls));
        Assert.Same(second.Made[0], started);
    }

    [Fact]
    public void AFactoryThatReturnsNullFailsAndLeavesNoDriver()
    {
        TSharpVisionRuntime.UseDriver(() => null!);
        var error = Assert.Throws<InvalidOperationException>(() => new MinimalApp());
        Assert.Contains("UseDriver returned null", error.Message);
        Assert.Null(TDisplay.driver);
    }

    [Fact]
    public void AFactoryExceptionPropagatesUnchanged()
    {
        var thrown = new DllNotFoundException("SDL3");
        TSharpVisionRuntime.UseDriver(() => throw thrown);
        Assert.Same(thrown, Assert.Throws<DllNotFoundException>(() => new MinimalApp()));
        Assert.Null(TDisplay.driver);
    }

    [Fact]
    public void AFailedStartDisposesTheDriverAndTheNextApplicationCallsTheFactoryAgain()
    {
        var failure = new InvalidOperationException("console unavailable");
        var factory = new Factory(call => call == 1 ? new FakeDriver("broken", () => failure) : new FakeDriver("working"));
        TSharpVisionRuntime.UseDriver(factory.Create);

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => new MinimalApp()));
        Assert.Null(TDisplay.driver);
        Assert.Equal((1, 1), (factory.Made[0].Initialized, factory.Made[0].Disposed));

        var app = new MinimalApp();
        app.ShutDown();
        Assert.Same(factory.Made[1], TDisplay.driver);
        Assert.Equal(2, factory.Calls);
    }

    [Fact]
    public void TheFallbackSignalStartsTheRegisteredFallbackOnce()
    {
        var primary = new Factory(_ => new FakeDriver("gpu", GpuUnavailable));
        var fallback = new Factory(_ => new FakeDriver("renderer"));
        var log = new StringWriter();

        IDriver started = ScreenDriverFactory.StartRegisteredDriver(primary.Create, fallback.Create, log);

        Assert.Same(fallback.Made[0], started);
        Assert.Equal((1, 1), (primary.Made[0].Initialized, primary.Made[0].Disposed));
        Assert.Equal((1, 0), (fallback.Made[0].Initialized, fallback.Made[0].Disposed));
        Assert.Equal(1, fallback.Calls);
        Assert.Contains("could not start: no device", log.ToString());
    }

    // What a driver outside the framework can do: no name, no cause, only "not here".
    [Fact]
    public void ACustomDriverCanAskForTheApplicationsFallback()
    {
        var primary = new Factory(_ => new FakeDriver("own", () => new DriverStartupFallbackException("no device")));
        var fallback = new Factory(_ => new FakeDriver("fallback"));
        TSharpVisionRuntime.UseDriver(primary.Create, fallback.Create);

        IDriver started = ScreenDriverFactory.CreateAndInitializeScreenDriver();

        Assert.Same(fallback.Made[0], started);
        Assert.Equal((1, 1), (primary.Made[0].Initialized, primary.Made[0].Disposed));
    }

    [Fact]
    public void WithoutAFallbackTheSignalBecomesTheDriversOwnErrorAndTheDriverIsDisposed()
    {
        DriverStartupFallbackException signal = GpuUnavailable();
        var primary = new Factory(_ => new FakeDriver("gpu", () => signal));

        var thrown = Assert.Throws<InvalidOperationException>(() =>
            ScreenDriverFactory.StartRegisteredDriver(primary.Create, null, null));

        Assert.IsNotType<DriverStartupFallbackException>(thrown);
        Assert.Equal(signal.Message, thrown.Message);
        Assert.Same(signal.InnerException, thrown.InnerException);
        Assert.Equal(1, primary.Made[0].Disposed);
    }

    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(NullReferenceException))]
    [InlineData(typeof(DllNotFoundException))]
    public void AnOrdinaryFailureNeverUsesTheFallback(Type type)
    {
        var original = (Exception)Activator.CreateInstance(type, "startup failure")!;
        var primary = new Factory(_ => new FakeDriver("gpu", () => original));
        var fallback = new Factory(_ => new FakeDriver("renderer"));

        Assert.Same(original, Assert.Throws(type, () =>
            ScreenDriverFactory.StartRegisteredDriver(primary.Create, fallback.Create, null)));

        Assert.Equal(0, fallback.Calls);
        Assert.Equal(1, primary.Made[0].Disposed);
    }

    [Fact]
    public void WhenTheFallbackFailsTooBothErrorsAreReportedAndEachDriverIsDisposedOnce()
    {
        var second = new InvalidOperationException("no video device");
        var primary = new Factory(_ => new FakeDriver("gpu", GpuUnavailable));
        var fallback = new Factory(_ => new FakeDriver("renderer", () => second));

        var thrown = Assert.Throws<AggregateException>(() =>
            ScreenDriverFactory.StartRegisteredDriver(primary.Create, fallback.Create, null));

        Assert.Same(second, thrown.InnerExceptions[1]);
        Assert.Equal(1, primary.Made[0].Disposed);
        Assert.Equal(1, fallback.Made[0].Disposed);
    }

    [Fact]
    public void AFallbackFactoryThatReturnsNullIsReportedAndThePrimaryIsDisposedOnce()
    {
        var primary = new Factory(_ => new FakeDriver("gpu", GpuUnavailable));
        var thrown = Assert.Throws<InvalidOperationException>(() =>
            ScreenDriverFactory.StartRegisteredDriver(primary.Create, () => null!, null));
        Assert.Contains("fallback driver factory", thrown.Message);
        Assert.Equal(1, primary.Made[0].Disposed);
    }

    [Fact]
    public void ACleanupFailureIsReportedWithTheStartupFailure()
    {
        var failure = new InvalidOperationException("console unavailable");
        var cleanup = new IOException("handle already closed");
        var primary = new Factory(_ => new FakeDriver("broken", () => failure, cleanup));

        var thrown = Assert.Throws<AggregateException>(() =>
            ScreenDriverFactory.StartRegisteredDriver(primary.Create, null, null));

        Assert.Equal([failure, cleanup], thrown.InnerExceptions);
    }

    [Fact]
    public void DiscoveryIsAvailableUnderTheJitAndARegistrationCanBeCleared()
    {
        Assert.True(ScreenDriverFactory.IsDiscoverySupported);
        TSharpVisionRuntime.UseDriver(() => new FakeDriver("x"));
        Assert.True(ScreenDriverFactory.HasDriverRegistration);
        ScreenDriverFactory.ClearDriverRegistration();
        Assert.False(ScreenDriverFactory.HasDriverRegistration);
    }
}
