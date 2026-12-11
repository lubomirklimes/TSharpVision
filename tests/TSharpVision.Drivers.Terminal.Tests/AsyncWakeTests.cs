// UI work queued from a worker reaches a loop that waits through the ANSI terminal driver.
// On Windows only the detached wait path exists here (the attached path is POSIX poll on stdin + a wake pipe).
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Drivers.Terminal.Tests;

[Collection("NonParallel")]
public sealed class TerminalAsyncWakeTests
{
    [Fact]
    public void WorkerInvokeWakesTheTerminalDriverWaitAndRunsOnTheLoopThread()
    {
        using var driver = new AnsiTerminalDriver();     // not initialized: the detached wait path
        var result = AsyncWakeProbe.Run(driver.WaitForEvent, TimeSpan.FromSeconds(10));
        Assert.Null(result.Failure);
        Assert.True(result.Finished);
        Assert.True(result.RanOnLoopThread);
    }
}
