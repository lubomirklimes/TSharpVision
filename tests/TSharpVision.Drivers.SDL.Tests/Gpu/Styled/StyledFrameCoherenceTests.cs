using System.Collections.Concurrent;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled;

/// <summary>
/// TV20c-2 CP1, device-free: the production <see cref="SDLGpuRenderer"/> (no GPU device: its render thread copies each
/// submitted pair and returns before drawing) pins the scene with the copied cells under one lock, only when the scene
/// describes the current generation and grid, and the render thread consumes exactly that pair.
/// </summary>
[Collection("SDL initialization")]
public sealed class StyledFrameCoherenceTests
{
    private static SDLGpuRenderer DeviceFreeRenderer() => new(IntPtr.Zero, SDLGpuOptions.FromEnvironment());

    [Fact]
    public void Submit_pins_the_scene_only_for_its_own_generation_and_size_and_counts_every_classic_reason()
    {
        using var scene = new StyledTestScene().Populate();
        using SDLGpuRenderer renderer = DeviceFreeRenderer();
        ScreenBuffer cells = scene.Screen;
        uint cols = cells.Width, rows = cells.Height;
        SemanticSnapshot snapshot = SemanticCapture.BuilderFor(scene.App).Capture(scene.App, ScreenGeneration.Current);

        // Classic mode: nothing pinned, even with a scene published.
        renderer.SceneFrame = snapshot;
        renderer.Render(cells, 0, 0, cols, rows);
        Assert.Null(renderer.PinnedSceneForTesting);
        Assert.Equal(StyledPinResult.Classic, renderer.LastPinResult);

        renderer.StyledEnabled = true;
        renderer.Render(cells, 0, 0, cols, rows);
        Assert.Same(snapshot, renderer.PinnedSceneForTesting);
        Assert.Equal(StyledPinResult.Pinned, renderer.LastPinResult);

        // Cells written after the capture (e.g. a host writing to the driver directly): the scene is stale → classic.
        ScreenGeneration.Advance();
        renderer.Render(cells, 0, 0, cols, rows);
        Assert.Null(renderer.PinnedSceneForTesting);
        Assert.Equal(StyledPinResult.GenerationMismatch, renderer.LastPinResult);

        // Current generation but another grid (resize before the next capture) → classic.
        SemanticSnapshot current = SemanticCapture.BuilderFor(scene.App).Capture(scene.App, ScreenGeneration.Current);
        renderer.SceneFrame = current;
        var bigger = new ScreenBuffer((ushort)(cols + 4), (ushort)rows);
        renderer.Render(bigger, 0, 0, cols + 4, rows);
        Assert.Null(renderer.PinnedSceneForTesting);
        Assert.Equal(StyledPinResult.SizeMismatch, renderer.LastPinResult);

        renderer.SceneFrame = null;
        renderer.Render(cells, 0, 0, cols, rows);
        Assert.Equal(StyledPinResult.NoScene, renderer.LastPinResult);

        renderer.SceneFrame = current;
        renderer.Render(cells, 0, 0, cols, rows);
        Assert.Same(current, renderer.PinnedSceneForTesting);

        Assert.Equal(2, renderer.StyledFramesPinned);
        Assert.Equal(1, renderer.StyledGenerationMismatches);
        Assert.Equal(1, renderer.StyledSizeMismatches);
        Assert.Equal(1, renderer.StyledFramesWithoutScene);
    }

    [Fact]
    public void The_render_thread_always_consumes_the_scene_pinned_with_exactly_those_cells_even_when_frames_are_dropped()
    {
        using SDLGpuRenderer renderer = DeviceFreeRenderer();
        renderer.StyledEnabled = true;
        const uint cols = 6, rows = 2;
        // Each frame encodes its generation in cell (0,0); a scene is published for most frames, sometimes stale.
        var consumed = new ConcurrentQueue<(long CellGeneration, long? SceneGeneration)>();
        renderer.FrameConsumedForTesting = (buf, s) =>
            consumed.Enqueue((buf.GetChar(0, 0).Character, s?.FrameGeneration));
        renderer.StartRenderThread();

        using var scene = new StyledTestScene((ushort)cols, (ushort)rows);
        var builder = SemanticCapture.BuilderFor(scene.App);
        var rnd = new Random(7);
        int frames = 2000;
        for (int f = 0; f < frames; f++)
        {
            ScreenGeneration.Advance();
            long gen = ScreenGeneration.Current;
            var cells = new ScreenBuffer((ushort)cols, (ushort)rows);
            cells.SetChar(0, 0, new TScreenChar((char)(gen & 0xFFFF), (TColorAttr)0x07));
            int mode = rnd.Next(4);
            if (mode == 0) renderer.SceneFrame = null;
            else
            {
                SemanticSnapshot s = builder.Capture(scene.App, gen);
                renderer.SceneFrame = s;
                if (mode == 1) ScreenGeneration.Advance();   // a write sneaks in after the capture: stale
            }
            renderer.Render(cells, 0, 0, cols, rows);
            if (rnd.Next(8) == 0) Thread.Yield();
        }
        SpinWait.SpinUntil(() => consumed.Count > 0 && renderer.PinnedSceneForTesting == null || consumed.Count > 10, 2000);
        Thread.Sleep(50);
        renderer.FrameConsumedForTesting = null;

        Assert.NotEmpty(consumed);
        int styled = 0;
        foreach (var (cellGen, sceneGen) in consumed)
        {
            if (sceneGen is long g)
            {
                Assert.Equal(cellGen, g & 0xFFFF);   // never a scene of another frame's cells
                styled++;
            }
        }
        Assert.True(styled > 0, "no styled frame was consumed");
        Assert.True(renderer.StyledGenerationMismatches > 0);
        Assert.True(renderer.StyledFramesWithoutScene > 0);
    }
}
