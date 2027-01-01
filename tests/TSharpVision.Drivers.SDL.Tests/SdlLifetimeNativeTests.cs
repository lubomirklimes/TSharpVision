using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Tests.Gpu;

namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>
/// The end of SDL. Cocoa's keyboard watches SDL_MAC_OPTION_AS_ALT with the video device as its data, and SDL 3.4.10 forgets
/// that watch only in SDL_Quit, with every hint. After SDL_QuitSubSystem(video) alone the next change of the hint uses a device
/// that is freed. A driver that started SDL therefore ends all of it; one in a host's window ends and sets nothing.
/// </summary>
[Collection("SDL initialization")]
public sealed class SdlLifetimeNativeTests
{
    /// <summary>
    /// Nothing of SDL runs, and it has forgotten the hint. Watches live in the entry of their hint, so none is left either: a
    /// check that does not depend on what became of the freed memory.
    /// </summary>
    internal static void AssertEnded()
    {
        Assert.Equal((SDL3.SDL.InitFlags)0, SDL3.SDL.WasInit(0));
        Assert.True(string.IsNullOrEmpty(SDL3.SDL.GetHint(SDL3.SDL.Hints.MacOptionAsAlt)));
    }

    internal static void StartAndEnd(IDriver driver)
    {
        driver.Initialize();
        try
        {
            driver.PumpMessages();
            Assert.NotEqual((SDL3.SDL.InitFlags)0, SDL3.SDL.WasInit(SDL3.SDL.InitFlags.Video));
        }
        finally { driver.Shutdown(); }
        AssertEnded();
    }

    [NativeGpuTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_driver_starts_and_ends_again_and_again_with_another_choice_of_the_Option_keys(bool gpu)
    {
        foreach (string? option in new[] { null, "both", "none", "only_right", null, "only_left" })
        {
            if (option != null) Assert.True(SDL3.SDL.SetHint(SDL3.SDL.Hints.MacOptionAsAlt, option));
            StartAndEnd(gpu ? new SDLGpuDriver() : new SDLDriver());
        }
    }

    [NativeGpuFact]
    public void The_drivers_start_after_each_other()
    {
        for (int i = 0; i < 6; i++) StartAndEnd(i % 2 == 0 ? new SDLDriver() : new SDLGpuDriver());
    }
}
