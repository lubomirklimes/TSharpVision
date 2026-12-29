using System.Reflection;
using TSharpVision.Drivers.SDL.Gpu;

namespace TSharpVision.Drivers.SDL.Tests.Gpu;

public sealed class GpuShutdownTests
{
    // TV20-R3b: there is no worker to join. What replaces the join is the owner thread: nobody else can close the renderer
    // while it may be drawing, and a refused close leaves everything for the owner.
    [Fact]
    public void AnotherThreadCannotCloseTheRendererAndTheOwnerStillCan()
    {
        var renderer = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions());
        Set(renderer, "_ownerThread", Environment.CurrentManagedThreadId);
        OnAnotherThread(() => Assert.Throws<InvalidOperationException>(renderer.Dispose));
        Assert.False(Get<bool>(renderer, "_disposed"));
        renderer.Dispose();
        Assert.True(Get<bool>(renderer, "_disposed"));
        renderer.Dispose();
        OnAnotherThread(renderer.Dispose); // closed already: nothing to refuse
    }

    [Fact]
    public void DriverKeepsItsWindowWhenAnotherThreadShutsItDown()
    {
        var renderer = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions());
        Set(renderer, "_ownerThread", Environment.CurrentManagedThreadId);
        var driver = new SDLGpuDriver();
        Set(driver, "_gpuRenderer", renderer);
        Set(driver, "_attached", true);
        Set(driver, "_window", new IntPtr(123));
        try
        {
            OnAnotherThread(() => Assert.Throws<InvalidOperationException>(driver.Shutdown));
            Assert.Same(renderer, Get<SDLGpuRenderer>(driver, "_gpuRenderer"));
            Assert.Equal(new IntPtr(123), Get<IntPtr>(driver, "_window"));
            Assert.True(Get<bool>(driver, "_attached"));
            Assert.False(Get<bool>(renderer, "_disposed"));
            // Not stopped either: the owner's loop goes on (a stopped wait would throw). The frame that is due returns at once.
            using var signal = new ManualResetEvent(false);
            driver.WaitForEvent(-1, signal);
        }
        finally
        {
            Set(driver, "_attached", false);
            Set(driver, "_window", IntPtr.Zero);
            renderer.Dispose();
        }
    }

    [Fact]
    public void AClosedRendererTakesNoFrameAndNoCapture()
    {
        var renderer = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions());
        renderer.Render(new ScreenBuffer(4, 2), 0, 0, 4, 2);
        renderer.Dispose();
        int frames = 0;
        renderer.FrameConsumedForTesting = (_, _) => frames++;
        renderer.Render(new ScreenBuffer(4, 2), 0, 0, 4, 2);
        Assert.False(renderer.RenderFrame());
        Assert.Equal(GpuPresentOutcome.None, renderer.RetryPresentation());
        Assert.Equal(0, frames);
        Assert.Equal(-1, renderer.WorkDelayMilliseconds);
        Assert.Throws<InvalidOperationException>(() => { _ = renderer.RequestCaptureForTesting(8, 8, TimeSpan.FromSeconds(1)); });
    }

    private static void OnAnotherThread(Action action)
    {
        Exception? thrown = null;
        var thread = new Thread(() => { try { action(); } catch (Exception ex) { thrown = ex; } }) { IsBackground = true };
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        if (thrown != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(thrown).Throw();
    }

    private static void Set(object target, string name, object value)
        => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    private static T Get<T>(object target, string name)
        => (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
}
