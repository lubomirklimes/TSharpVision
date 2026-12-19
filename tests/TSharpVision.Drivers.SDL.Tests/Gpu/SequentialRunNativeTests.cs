using TSharpVision.Config;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Config;
using TSharpVision.Drivers.SDL.Gpu;

namespace TSharpVision.Drivers.SDL.Tests.Gpu;

/// <summary>
/// One application after another on real windows, as a program does that opens its TSharpVision interface now and then: every run has a
/// driver, a window and a configuration of its own, and draws.
/// </summary>
[Collection("SDL initialization")]
public sealed class SequentialRunNativeTests : IDisposable
{
    private readonly IDriver? _previous = TDisplay.driver;
    private readonly (ushort, ushort, ScreenBuffer?) _screen = (TScreen.ScreenWidth, TScreen.ScreenHeight, TScreen.ScreenBuffer);
    private readonly TCommandSet _commands = TView.curCommandSet;

    private readonly (TSharpVisionConfiguration?, string?) _settings = (ScreenDriverFactory.Configuration, ScreenDriverFactory.WindowTitle);
    private readonly string? _style = Environment.GetEnvironmentVariable(StyleVariable);
    private const string StyleVariable = "TSHARPVISION_SDLGPU_STYLE";   // would win over the style of the test

    public SequentialRunNativeTests()
    {
        TDisplay.driver = null;
        Environment.SetEnvironmentVariable(StyleVariable, null);
    }

    public void Dispose()
    {
        ScreenDriverFactory.ClearDriverRegistration();
        TSharpVisionRuntime.ClearCodeConfiguration();
        TEventQueue.DiscardQueued();
        TView.curCommandSet = _commands;
        Environment.SetEnvironmentVariable(StyleVariable, _style);
        (ScreenDriverFactory.Configuration, ScreenDriverFactory.WindowTitle) = _settings;
        TDisplay.driver = _previous;
        (TScreen.ScreenWidth, TScreen.ScreenHeight, TScreen.ScreenBuffer) = _screen;
    }

    private sealed class App(Func<bool> done) : TApplication
    {
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

        public override void Idle()
        {
            base.Idle();
            if (done()) EndModal(Views.cmQuit);
            else Assert.True(_clock.Elapsed.TotalSeconds < 20, "no frame was shown");
        }

        protected override int GetIdleWaitTimeout() => 5;
    }

    private static void Style(string? style) => TSharpVisionRuntime.UseConfiguration(new TSharpVisionConfiguration
    {
        DriverSections = [new SdlDriverConfiguration { Style = style }],
    });

    [NativeGpuFact]
    public void Every_run_of_the_GPU_driver_has_its_own_window_and_style()
    {
        var made = new List<SDLGpuDriver>();
        TSharpVisionRuntime.UseDriver(() => { made.Add(new SDLGpuDriver()); return made[^1]; });
        foreach (string style in new[] { "classic", "modern-dark", "modern-light", "classic" })
        {
            Style(style);
            string? active = null;
            Assert.Equal(0, TSharpVisionRuntime.Run(() => new App(() =>
            {
                active = TDisplay.PresentationThemes?.ActiveThemeId;
                return made[^1].RendererForTesting!.FramesPresented > 0;
            })));
            Assert.Equal(style, active);
            Assert.Null(TDisplay.driver);
        }
        Assert.Equal(4, made.Distinct().Count());
    }

    [NativeGpuFact]
    public void The_renderer_driver_and_the_GPU_driver_can_follow_each_other()
    {
        Style("classic");
        foreach (bool gpu in new[] { false, true, false, false })
        {
            IDriver? during = null;
            TSharpVisionRuntime.UseDriver(() => gpu ? new SDLGpuDriver() : new SDLDriver());
            int idles = 0;
            Assert.Equal(0, TSharpVisionRuntime.Run(() => new App(() => { during = TDisplay.driver; return ++idles > 5; })));
            Assert.Equal(gpu ? typeof(SDLGpuDriver) : typeof(SDLDriver), during!.GetType());
            Assert.Null(TDisplay.driver);
        }
    }
}
