namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>The hint exists for macOS only. Skipped where the environment of the test run already chooses.</summary>
public sealed class MacPressAndHoldFactAttribute : FactAttribute
{
    public MacPressAndHoldFactAttribute() => Skip = (
        !OperatingSystem.IsMacOS() ? "SDL_MAC_PRESS_AND_HOLD exists only on macOS."
        : Environment.GetEnvironmentVariable(global::SDL3.SDL.Hints.MacPressAndHold) != null ? "SDL_MAC_PRESS_AND_HOLD is set in the environment."
        : null)!;
}

public sealed class NotMacFactAttribute : FactAttribute
{
    public NotMacFactAttribute() => Skip = (OperatingSystem.IsMacOS() ? "For the other systems." : null)!;
}

/// <summary>
/// TV20-R5b.1: a held letter repeats on macOS because the drivers turn SDL's accents menu off, unless the application or the
/// environment has chosen. The production start with only SDL_Init replaced, against the real SDL library: no window, and no
/// key is pressed. That keys then really repeat is a check for a person at a keyboard.
/// </summary>
[Collection("SDL initialization")]
public sealed class SdlPressAndHoldR5b1Tests
{
    private const string Hint = global::SDL3.SDL.Hints.MacPressAndHold;

    /// <summary>What SDL would find. It reads the value once per process, at the first event pump after SDL_Init.</summary>
    private static string? ValueAtInit()
    {
        string? value = null;
        SdlVideoStartup.Start(() => { value = global::SDL3.SDL.GetHint(Hint); return true; }, static () => true);
        return value;
    }

    private static void WithCleanHint(Action test)
    {
        global::SDL3.SDL.ResetHint(Hint);
        try { test(); }
        finally { global::SDL3.SDL.ResetHint(Hint); }
    }

    [MacPressAndHoldFact]
    public void Held_keys_repeat_by_default() => WithCleanHint(() =>
    {
        Assert.Equal("0", ValueAtInit());
        Assert.Equal("0", ValueAtInit()); // a second start in the same process
    });

    [MacPressAndHoldFact]
    public void The_application_can_choose_the_accents_menu_before_the_start() => WithCleanHint(() =>
    {
        Assert.True(global::SDL3.SDL.SetHint(Hint, "1"));
        Assert.Equal("1", ValueAtInit());
    });

    [MacPressAndHoldFact]
    public void An_application_that_chose_with_default_priority_is_not_overwritten() => WithCleanHint(() =>
    {
        Assert.True(global::SDL3.SDL.SetHintWithPriority(Hint, "1", global::SDL3.SDL.HintPriority.Default));
        Assert.Equal("1", ValueAtInit());
    });

    // The value only: SDL itself does not look at it a second time.
    [MacPressAndHoldFact]
    public void The_drivers_value_has_default_priority_and_blocks_no_later_one() => WithCleanHint(() =>
    {
        Assert.Equal("0", ValueAtInit());
        Assert.True(global::SDL3.SDL.SetHintWithPriority(Hint, "1", global::SDL3.SDL.HintPriority.Default));
        Assert.Equal("1", ValueAtInit());
    });

    // SDL_Quit forgets the hints; the start of SDLDriver after a missing GPU must still find the application's choice.
    [MacPressAndHoldFact]
    public void The_applications_choice_survives_the_fallback_to_the_other_driver() => WithCleanHint(() =>
    {
        const string option = global::SDL3.SDL.Hints.MacOptionAsAlt;
        string? optionBefore = global::SDL3.SDL.GetHint(option);
        Assert.True(global::SDL3.SDL.SetHint(Hint, "1"));
        global::SDL3.SDL.SetHint(option, "both"); // refused when the environment has a value
        try
        {
            Assert.Equal("1", ValueAtInit());
            SdlVideoStartup.QuitAfterFailedStart(() =>
            {
                global::SDL3.SDL.ResetHint(Hint);
                global::SDL3.SDL.ResetHint(option);
                Assert.True(string.IsNullOrEmpty(global::SDL3.SDL.GetHint(Hint)));
            });
            Assert.Equal("1", ValueAtInit());
            if (Environment.GetEnvironmentVariable(option) == null) Assert.Equal("both", global::SDL3.SDL.GetHint(option));
        }
        finally
        {
            global::SDL3.SDL.ResetHint(option);
            if (optionBefore != null) global::SDL3.SDL.SetHintWithPriority(option, optionBefore, global::SDL3.SDL.HintPriority.Default);
        }
    });

    [MacPressAndHoldFact]
    public void The_environment_can_choose() => WithCleanHint(() =>
    {
        // SDL's own copy of the environment, which it reads for hints; the environment of the process stays as it is.
        IntPtr environment = global::SDL3.SDL.GetEnvironment();
        Assert.True(global::SDL3.SDL.SetEnvironmentVariable(environment, Hint, "1", true));
        try { Assert.Equal("1", ValueAtInit()); }
        finally { global::SDL3.SDL.UnsetEnvironmentVariable(environment, Hint); }
    });

    [NotMacFact]
    public void Nothing_is_set_on_other_systems() =>
        Assert.Equal(Environment.GetEnvironmentVariable(Hint), ValueAtInit());
}
