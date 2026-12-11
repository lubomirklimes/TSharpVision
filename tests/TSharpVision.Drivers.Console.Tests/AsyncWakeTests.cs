// UI work queued from a worker wakes a loop blocked in the Win32 console driver's real native wait
// (WaitForMultipleObjects on {console input, framework wake}).
using TSharpVision.Drivers.Console;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Drivers;

[Collection("NonParallel")]
public sealed class ConsoleAsyncWakeTests
{
    [Fact]
    public void WorkerInvokeWakesTheNativeConsoleWaitAndRunsOnTheLoopThread()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var input = new ManualResetEvent(false);   // console input that never arrives
        var result = AsyncWakeProbe.Run(
            (timeout, wake) => Win32ConsoleDriver.WaitOnHandles(input.SafeWaitHandle.DangerousGetHandle(), wake, timeout),
            TimeSpan.FromSeconds(10));
        Assert.Null(result.Failure);
        Assert.True(result.Finished, "the loop stayed blocked in the console wait");
        Assert.True(result.RanOnLoopThread);
        Assert.True(result.Waits >= 1);
    }

    [Fact]
    public void WorkerInvokeWakesTheDetachedConsoleDriverWait()
    {
        using var driver = new Win32ConsoleDriver();     // not initialized: the detached wait path
        var result = AsyncWakeProbe.Run(driver.WaitForEvent, TimeSpan.FromSeconds(10));
        Assert.Null(result.Failure);
        Assert.True(result.Finished);
        Assert.True(result.RanOnLoopThread);
    }
}
