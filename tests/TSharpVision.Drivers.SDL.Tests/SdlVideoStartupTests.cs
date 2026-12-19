using TSharpVision.Drivers.SDL.Gpu;

namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>TV20-R5b: a failed SDL_Init says so when the cause is the thread. Nothing here starts SDL or opens a window.</summary>
[Collection("SDL initialization")]
public sealed class SdlVideoStartupTests
{
    private const string SdlError = "No available video device";

    [Fact]
    public void The_wrong_thread_is_named_and_SDLs_own_error_stays()
    {
        string message = SdlVideoStartup.FailureMessage(SdlError, mainThread: false);
        Assert.StartsWith($"SDL_Init failed: {SdlError}", message);
        Assert.Contains("not the main thread", message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public void Any_other_failure_reads_as_before(bool? mainThread)
        => Assert.Equal($"SDL_Init failed: {SdlError}", SdlVideoStartup.FailureMessage(SdlError, mainThread));

    // The production start with only SDL_Init itself replaced: nothing is started.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_start_sets_the_hints_first_and_asks_for_the_thread_after_a_failure(bool mainThread)
    {
        string? optionKeys = null, quit = null;
        var error = Assert.Throws<InvalidOperationException>(() => SdlVideoStartup.Start(() =>
        {
            optionKeys = global::SDL3.SDL.GetHint(global::SDL3.SDL.Hints.MacOptionAsAlt);
            quit = global::SDL3.SDL.GetHint(global::SDL3.SDL.Hints.QuitOnLastWindowClose);
            return false;
        }, () => mainThread));
        Assert.Equal(!mainThread, error.Message.Contains(SdlVideoStartup.NotMainThread));
        Assert.False(string.IsNullOrEmpty(quit));
        if (OperatingSystem.IsMacOS()) Assert.True(!string.IsNullOrEmpty(optionKeys) || Environment.GetEnvironmentVariable(global::SDL3.SDL.Hints.MacOptionAsAlt) != null);
        else Assert.True(string.IsNullOrEmpty(optionKeys) || Environment.GetEnvironmentVariable(global::SDL3.SDL.Hints.MacOptionAsAlt) != null);
    }

    [Fact]
    public void A_started_thread_is_not_the_main_thread_on_macOS_and_the_question_is_not_asked_elsewhere()
    {
        bool? answer = true;
        var thread = new Thread(() => answer = SdlVideoStartup.IsProcessMainThread()) { IsBackground = true };
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        Assert.Equal(OperatingSystem.IsMacOS() ? false : null, answer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_sentence_reaches_the_error_of_both_drivers(bool gpu)
    {
        string? previous = Environment.GetEnvironmentVariable(SdlHeadlessOptOut.EnvironmentVariable);
        string? previousLegacy = Environment.GetEnvironmentVariable(SdlHeadlessOptOut.LegacyEnvironmentVariable);
        Environment.SetEnvironmentVariable(SdlHeadlessOptOut.EnvironmentVariable, null);
        Environment.SetEnvironmentVariable(SdlHeadlessOptOut.LegacyEnvironmentVariable, null);
        try
        {
            void Fail() => throw new InvalidOperationException(SdlVideoStartup.FailureMessage(SdlError, mainThread: false));
            using var driver = gpu ? (IDisposable)new SDLGpuDriver() : new SDLDriver();
            var error = Assert.Throws<InvalidOperationException>(() =>
            {
                if (driver is SDLGpuDriver other) other.Initialize(Fail);
                else ((SDLDriver)driver).Initialize(Fail);
            });
            Assert.Contains(SdlError, error.Message);
            Assert.Contains(SdlVideoStartup.NotMainThread, error.Message);
        }
        finally
        {
            Environment.SetEnvironmentVariable(SdlHeadlessOptOut.EnvironmentVariable, previous);
            Environment.SetEnvironmentVariable(SdlHeadlessOptOut.LegacyEnvironmentVariable, previousLegacy);
        }
    }
}
