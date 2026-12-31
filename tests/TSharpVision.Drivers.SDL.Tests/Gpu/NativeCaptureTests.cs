using TSharpVision.Drivers.SDL.Gpu;

namespace TSharpVision.Drivers.SDL.Tests.Gpu;

/// <summary>The size of a native capture, without a window: at density 1 and 2, at the limit, and what has no valid size.</summary>
public sealed class NativeCaptureTests
{
    // Menlo at 20 points: a cell of 12x24 points.
    [Theory]
    [InlineData(120, 37, 1f, 1440, 888, 5_114_880)]
    [InlineData(120, 37, 2f, 2880, 1776, 20_459_520)]
    [InlineData(160, 50, 2f, 3840, 2400, 36_864_000)]
    [InlineData(120, 37, 1.5f, 2160, 1332, 11_508_480)]
    public void The_bytes_follow_the_drawable_pixels(int columns, int rows, float density, int width, int height, int bytes)
    {
        SdlCellMetrics cell = SdlCellMetrics.ForDensity(12, 24, density);
        Assert.Equal((width, height), (cell.PixelWidth * columns, cell.PixelHeight * rows));
        Assert.Equal(bytes, NativeCapture.ByteCount(cell.PixelWidth * columns, cell.PixelHeight * rows));
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(100, 0)]
    [InlineData(-1, 100)]
    [InlineData(-100, -100)]
    [InlineData(4096, 4097)]                   // one row over the limit
    [InlineData(uint.MaxValue, uint.MaxValue)] // over 64 bits
    [InlineData(long.MaxValue, 2)]
    [InlineData(1L << 62, 4)]                  // 0 after an unchecked multiplication
    public void What_no_test_may_ask_for_is_refused(long width, long height) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => NativeCapture.ByteCount(width, height));

    [Fact]
    public void The_limit_itself_is_allowed() => Assert.Equal(NativeCapture.MaximumBytes, NativeCapture.ByteCount(4096, 4096));

    /// <summary>The limit that protects applications is not the one of the tests, and still stands.</summary>
    [Fact]
    public async Task Only_a_grid_capture_of_the_tests_may_be_larger_than_an_applications()
    {
        using var renderer = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions());
        long columns = 4096 / renderer.CellWidth + 1, rows = 1024 / renderer.CellHeight + 1; // just over 16 MiB
        uint width = (uint)(columns * renderer.CellWidth), height = (uint)(rows * renderer.CellHeight);
        Assert.Throws<NotSupportedException>(() => { _ = renderer.RequestCaptureForTesting(width, height, TimeSpan.FromSeconds(1)); });
        Task<GpuFrameCapture> pending = renderer.RequestGridCapture(columns, rows);
        Assert.False(pending.IsCompleted);
        Assert.Throws<InvalidOperationException>(() => { _ = renderer.RequestGridCapture(columns, rows); }); // one at a time
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = renderer.RequestGridCapture(1_000_000, 1_000_000); });
        renderer.CancelDiagnosticCapture(pending);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    public void A_picture_with_missing_bytes_is_not_accepted()
    {
        NativeCapture.AssertComplete(Frame(4, 2, 32));
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => NativeCapture.AssertComplete(Frame(4, 2, 31)));
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => NativeCapture.AssertComplete(Frame(4, 2, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => NativeCapture.AssertComplete(Frame(0, 2, 0)));
    }

    private static GpuFrameCapture Frame(int width, int height, int bytes) =>
        new(width, height, "R8G8B8A8Unorm", new byte[bytes], "shader", "none", 1, 1, 1, 0, 0, 0, 0, 0, TimeSpan.Zero);
}
