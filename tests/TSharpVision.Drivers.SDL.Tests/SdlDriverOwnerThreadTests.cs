using System.Reflection;

namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>TV20-R3d (R3b-4): the classic SDL driver refuses window calls from another thread, like the GPU driver.</summary>
[Collection("SDL initialization")]
public sealed class SdlDriverOwnerThreadTests
{
    [Fact]
    public void AnotherThreadIsRefusedAndTheOwnerKeepsItsWindow()
    {
        var driver = new SDLDriver();
        using var signal = new ManualResetEvent(false);
        Set(driver, "_attached", true);
        Set(driver, "window", new IntPtr(123));
        Set(driver, "_ownerThread", Environment.CurrentManagedThreadId);
        try
        {
            Refused("SetGridSize", () => driver.SetGridSize(90, 30));
            Refused("WaitForEvent", () => driver.WaitForEvent(0, signal));
            Refused("PumpMessages", driver.PumpMessages);
            Refused("Shutdown", driver.Shutdown);
            Assert.True(Get<bool>(driver, "_attached"));
            Assert.Equal(new IntPtr(123), Get<IntPtr>(driver, "window"));
            // Nothing was stopped: a stopped wait would throw. The frame that is due returns at once.
            driver.WaitForEvent(-1, signal);
        }
        finally
        {
            Set(driver, "_attached", false);
            Set(driver, "window", IntPtr.Zero);
        }
    }

    [Gpu.NativeGpuFact]
    public void A_real_window_belongs_to_the_thread_that_initialized_the_driver()
    {
        var driver = new SDLDriver { ExtraWindowFlagsForTesting = SDL3.SDL.WindowFlags.Hidden };
        driver.Initialize();
        try
        {
            Refused("PumpMessages", driver.PumpMessages);
            Refused("Shutdown", driver.Shutdown);
            driver.PumpMessages();
        }
        finally { driver.Shutdown(); }
    }

    private static void Refused(string operation, Action action)
    {
        Exception? thrown = null;
        var thread = new Thread(() => thrown = Record.Exception(action)) { IsBackground = true };
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        Assert.Contains($"{operation} was called on another thread", Assert.IsType<InvalidOperationException>(thrown).Message);
    }

    private static void Set(object target, string name, object value)
        => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    private static T Get<T>(object target, string name)
        => (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;

    [Fact]
    public void Native_window_tests_run_on_macOS_only_in_the_native_runner_and_elsewhere_only_on_request()
    {
        Assert.Contains("main thread", TSharpVision.Drivers.SDL.Tests.Gpu.NativeGpuFactAttribute.SkipReason(macOS: true, "1"));
        Assert.Null(TSharpVision.Drivers.SDL.Tests.Gpu.NativeGpuFactAttribute.SkipReason(macOS: true, "1", onMainThread: true));
        Assert.NotNull(TSharpVision.Drivers.SDL.Tests.Gpu.NativeGpuFactAttribute.SkipReason(macOS: true, null, onMainThread: true));
        Assert.NotNull(TSharpVision.Drivers.SDL.Tests.Gpu.NativeGpuFactAttribute.SkipReason(macOS: false, null));
        Assert.Null(TSharpVision.Drivers.SDL.Tests.Gpu.NativeGpuFactAttribute.SkipReason(macOS: false, "1"));
    }
}
