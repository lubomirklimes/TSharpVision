using System.Reflection;
using TSharpVision.Drivers.SDL.Gpu;

namespace TSharpVision.Drivers.SDL.Tests.Gpu;

/// <summary>
/// Captures of a whole grid at any pixel density. <see cref="SDLGpuRenderer.RequestCaptureForTesting"/> refuses pictures over
/// <see cref="DiagnosticCaptureLimits.MaximumRgbaBytes"/>, which protects an application whose window is captured and stays as
/// it is; a grid of 120x37 cells at density 2 is larger. A larger picture is registered here as the same request, without
/// that check and with the limit of the tests instead. Rendering, readback and completion are the renderer's own.
/// </summary>
internal static class NativeCapture
{
    /// <summary>8-bit RGBA. The renderer refuses to capture a swapchain of another format.</summary>
    internal const int BytesPerPixel = 4;

    /// <summary>The largest grid of the tests, 160x50 cells of 24x48 pixels at density 2, takes 36,864,000 bytes.</summary>
    internal const int MaximumBytes = 64 * 1024 * 1024;

    /// <summary>Called with the size of every picture that arrived complete, for the report of the native runner.</summary>
    internal static Action<int, int>? Completed { get; set; }

    /// <summary>The bytes of a picture, or an exception: no size, or one that no test should ask for.</summary>
    internal static int ByteCount(long width, long height)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), $"A capture of {width}x{height} pixels has no size.");
        long bytes;
        try { bytes = checked(width * height * BytesPerPixel); }
        catch (OverflowException) { bytes = long.MaxValue; }
        if (bytes > MaximumBytes)
            throw new ArgumentOutOfRangeException(nameof(width), $"A capture of {width}x{height} pixels is over the {MaximumBytes >> 20} MiB of the native tests.");
        return (int)bytes;
    }

    /// <summary>
    /// The next frame, whole: <paramref name="columns"/> x <paramref name="rows"/> cells of the size that is drawn now.
    /// </summary>
    public static Task<GpuFrameCapture> RequestGridCapture(this SDLGpuRenderer renderer, long columns, long rows)
    {
        long width = renderer.CellWidth * columns, height = renderer.CellHeight * rows;
        var timeout = TimeSpan.FromSeconds(10);
        if (ByteCount(width, height) <= DiagnosticCaptureLimits.MaximumRgbaBytes)
            return renderer.RequestCaptureForTesting((uint)width, (uint)height, timeout);
        // The small request makes every other check (disposed, stopped, one at a time) and is then replaced by the whole one.
        Task<GpuFrameCapture> small = renderer.RequestCaptureForTesting(1, 1, timeout);
        FieldInfo slot = typeof(SDLGpuRenderer).GetField("_captureRequest", BindingFlags.Instance | BindingFlags.NonPublic)!;
        object request = slot.GetValue(renderer)!;
        SetSize(request, "TargetWidth", (uint)width);
        SetSize(request, "TargetHeight", (uint)height);
        return small;
    }

    private static void SetSize(object request, string name, uint value) => request.GetType().GetProperty(name)!.SetValue(request, value);

    /// <summary>A picture has the bytes of its size; anything else would let a comparison pass over what is missing.</summary>
    internal static void AssertComplete(GpuFrameCapture frame)
    {
        Assert.Equal(ByteCount(frame.Width, frame.Height), frame.Rgba.Length);
        Completed?.Invoke(frame.Width, frame.Height);
    }

    /// <summary>
    /// The density a driver's window is tested at: <paramref name="density"/>, or 0 for the one that its display gives it, 2 on
    /// a Retina display. Returns what is drawn with.
    /// </summary>
    public static int UseDensity(this SDLGpuRenderer renderer, int density) =>
        (int)MathF.Round(density == 0 ? renderer.Metrics.Density : renderer.RequestPixelDensity(density).Density);
}
