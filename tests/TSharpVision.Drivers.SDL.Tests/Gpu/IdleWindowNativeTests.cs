using System.Reflection;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using Xunit.Sdk;

namespace TSharpVision.Drivers.SDL.Tests.Gpu;

/// <summary>
/// Both SDL drivers with the real states of a window: shown, hidden or minimized, and back. The loop sleeps in each, the
/// application's signal wakes it, and what was written meanwhile is presented when the window is back.
/// </summary>
[Collection("SDL initialization")]
public sealed class IdleWindowNativeTests
{
    [NativeGpuTheory]
    [InlineData(false, SDL3.SDL.WindowFlags.Hidden)]
    [InlineData(true, SDL3.SDL.WindowFlags.Hidden)]
    [MacInlineData(false, SDL3.SDL.WindowFlags.Minimized)]
    [MacInlineData(true, SDL3.SDL.WindowFlags.Minimized)]
    public void The_loop_sleeps_and_wakes_while_the_window_is_shown_away_and_back(bool gpu, SDL3.SDL.WindowFlags away)
    {
        if (gpu)
        {
            var driver = new SDLGpuDriver();
            Run(driver, away, () => driver.RendererForTesting!.FramesPresented, stops: true);
        }
        else
        {
            var driver = new SDLDriver();
            Run(driver, away, () => driver.DirtyRenderCount, stops: false); // it draws; SDL's renderer shows it later
        }
    }

    private static void Run<T>(T driver, SDL3.SDL.WindowFlags away, Func<long> frames, bool stops) where T : IDriver, IIdleWaitDriver
    {
        IDriver? previous = TDisplay.driver;
        var screen = (TScreen.ScreenWidth, TScreen.ScreenHeight, TScreen.ScreenBuffer);
        TDisplay.driver = driver;
        try
        {
            driver.Initialize();
            (TScreen.ScreenWidth, TScreen.ScreenHeight) = (driver.GetCols(), driver.GetRows());
            TScreen.ScreenBuffer = driver.AllocateScreenBuffer();
            IntPtr window = Assert.Single(SDL3.SDL.GetWindows(out _)!);
            Write('A');
            IdleLoop.AssertWakes(driver);
            Assert.True(frames() > 0);

            Assert.True(away == SDL3.SDL.WindowFlags.Hidden ? SDL3.SDL.HideWindow(window) : SDL3.SDL.MinimizeWindow(window), SDL3.SDL.GetError());
            WaitFor(() => (SDL3.SDL.GetWindowFlags(window) & away) != 0, $"the window is not {away}");
            IdleLoop.AssertWakes(driver);
            long before = frames();
            Write('B');
            IdleLoop.AssertWakes(driver);
            if (stops) Assert.Equal(before, frames()); // nothing to show it on

            Assert.True(away == SDL3.SDL.WindowFlags.Hidden ? SDL3.SDL.ShowWindow(window) : SDL3.SDL.RestoreWindow(window), SDL3.SDL.GetError());
            WaitFor(() => (SDL3.SDL.GetWindowFlags(window) & away) == 0, $"the window is still {away}");
            WaitFor(() => frames() > before, "nothing was presented after the window came back");
            IdleLoop.AssertWakes(driver);
        }
        finally
        {
            driver.Shutdown();
            TDisplay.driver = previous;
            (TScreen.ScreenWidth, TScreen.ScreenHeight, TScreen.ScreenBuffer) = screen;
        }

        void Write(char ch) => driver.WriteBuf(0, 0, 1, 1, new[] { new TScreenChar(ch, (TColorAttr)0x1F) });

        // The state changes with an event that the loop itself takes in: turns of the loop until it is there.
        void WaitFor(Func<bool> reached, string otherwise)
        {
            using var wake = new ManualResetEvent(false);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!reached())
            {
                Assert.True(clock.Elapsed.TotalSeconds < 10, otherwise);
                driver.PumpMessages();
                driver.WaitForEvent(50, wake);
            }
        }
    }
}

/// <summary>A row for macOS: elsewhere the window manager decides whether and when a window is minimized, or does not say.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class MacInlineDataAttribute : DataAttribute
{
    private readonly object[] _data;

    public MacInlineDataAttribute(params object[] data)
    {
        _data = data;
        Skip = (OperatingSystem.IsMacOS() ? null : "macOS only: elsewhere the window manager decides about minimizing.")!;
    }

    public override IEnumerable<object[]> GetData(MethodInfo testMethod) => [_data];
}
