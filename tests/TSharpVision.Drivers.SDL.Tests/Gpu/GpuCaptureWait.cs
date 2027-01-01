using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using TSharpVision.Drivers.SDL.Gpu;

namespace TSharpVision.Drivers.SDL.Tests.Gpu;

/// <summary>
/// Waits for a capture on the window's thread. A capture's fence is asked by the pumps of that same thread
/// (<see cref="SDLGpuRenderer.ServiceCapture"/>), so blocking on the task would wait for ever: this does what the pumps do.
/// </summary>
internal static class GpuCaptureWait
{
    /// <summary>False when the capture has not ended within <paramref name="seconds"/>. Throws what the capture threw.</summary>
    public static bool Completes(this SDLGpuRenderer renderer, [NotNull] Task? pending, int seconds = 20)
    {
        ArgumentNullException.ThrowIfNull(pending);
        var clock = Stopwatch.StartNew();
        while (!pending.IsCompleted && clock.Elapsed.TotalSeconds < seconds)
        {
            renderer.ServiceCapture();
            if (!pending.IsCompleted) Thread.Sleep(1);
        }
        if (!pending.Wait(0)) return false;
        if (pending is Task<GpuFrameCapture> capture) NativeCapture.AssertComplete(capture.Result);
        return true;
    }
}
