using TSharpVision.Drivers.SDL.Gpu;

namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>TV20-R5b: on macOS one more frame follows the last size change of a window. No SDL and no window here.</summary>
[Collection("SDL initialization")]
public sealed class SdlResizeRepaintTests
{
    private const int Delay = SdlResizeRepaint.DelayMilliseconds;
    private long _now = 5000;

    private SdlResizeRepaint Repaint(bool needed = true) => new(needed, () => _now);

    [Fact]
    public void One_repaint_follows_the_last_of_several_changes()
    {
        SdlResizeRepaint repaint = Repaint();
        repaint.SizeChanged();
        _now += Delay - 1;
        repaint.SizeChanged(); // the drag goes on
        _now += Delay - 1;
        Assert.False(repaint.TakeDue());
        _now += 1;
        Assert.True(repaint.TakeDue());
        Assert.False(repaint.TakeDue());
        Assert.Equal(-1, repaint.Limit(-1));
    }

    [Fact]
    public void The_wait_ends_when_the_repaint_is_due_and_never_gets_longer()
    {
        SdlResizeRepaint repaint = Repaint();
        repaint.SizeChanged();
        Assert.Equal(Delay, repaint.Limit(-1));
        Assert.Equal(Delay, repaint.Limit(5000));
        Assert.Equal(10, repaint.Limit(10));
        _now += Delay + 50;
        Assert.Equal(0, repaint.Limit(-1));
    }

    [Fact]
    public void Nothing_happens_where_it_is_not_needed()
    {
        SdlResizeRepaint repaint = Repaint(needed: false);
        repaint.SizeChanged();
        _now += Delay;
        Assert.False(repaint.TakeDue());
        Assert.Equal(-1, repaint.Limit(-1));
    }

    [Theory]
    [InlineData(false, SDL3.SDL.EventType.WindowResized)]
    [InlineData(false, SDL3.SDL.EventType.WindowPixelSizeChanged)]
    [InlineData(true, SDL3.SDL.EventType.WindowResized)]
    [InlineData(true, SDL3.SDL.EventType.WindowPixelSizeChanged)]
    public void Both_drivers_ask_for_it_when_the_window_changes_its_size(bool gpu, SDL3.SDL.EventType type)
    {
        SdlResizeRepaint repaint = Repaint();
        using var driver = gpu ? (IDisposable)new SDLGpuDriver { ResizeRepaint = repaint } : new SDLDriver { ResizeRepaint = repaint };
        var resized = new SDL3.SDL.Event { Type = (uint)type };
        if (driver is SDLGpuDriver other) other.DrainForTesting(resized);
        else ((SDLDriver)driver).DrainForTesting(resized);
        _now += Delay;
        Assert.True(repaint.TakeDue());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Both_drivers_wait_no_longer_than_that_and_take_it_in_the_pump(bool gpu)
    {
        int waited = 0;
        SdlResizeRepaint repaint = Repaint();
        var idle = new SdlIdleWait { WaitForTesting = (out SDL3.SDL.Event ev, int ms) => { ev = default; waited = ms; _now += ms; return true; } };
        using var driver = gpu
            ? (IDisposable)new SDLGpuDriver { ResizeRepaint = repaint, IdleWaitForTesting = idle }
            : new SDLDriver { ResizeRepaint = repaint, IdleWaitForTesting = idle };
        var (metrics, scale) = (SdlCellMetrics.ForDensity(8, 16, 1f), new SdlDisplayScale(640, 400, 640, 400, 1f));
        if (driver is SDLGpuDriver other) other.AttachForTest(metrics, scale, 80, 25);
        else ((SDLDriver)driver).AttachForTest(metrics, scale, 80, 25);
        ((IDriver)driver).PumpMessages(); // the first frame
        repaint.SizeChanged();
        using var wake = new ManualResetEvent(false);
        ((IIdleWaitDriver)driver).WaitForEvent(900, wake);
        Assert.InRange(waited, 1, Delay + 1);
        _now += Delay;
        ((IDriver)driver).PumpMessages();
        Assert.False(repaint.TakeDue()); // the pump has it
    }

    [Fact]
    public void The_pump_draws_the_due_repaint_once()
    {
        SdlResizeRepaint repaint = Repaint();
        using var driver = new SDLDriver { ResizeRepaint = repaint };
        driver.AttachForTest(SdlCellMetrics.ForDensity(8, 16, 1f), new SdlDisplayScale(640, 400, 640, 400, 1f), 80, 25);
        driver.ClearDirtyForTest();
        repaint.SizeChanged();
        driver.PumpMessages();
        Assert.Equal(0, driver.DirtyRenderCount);
        _now += Delay;
        driver.PumpMessages();
        driver.PumpMessages();
        Assert.Equal(1, driver.DirtyRenderCount);
    }
}
