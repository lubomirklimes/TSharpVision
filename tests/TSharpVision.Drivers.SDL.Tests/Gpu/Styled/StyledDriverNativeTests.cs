using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled;

/// <summary>
/// TV20c-2 end to end on the real GPU (opt-in): the production <see cref="SDLGpuDriver"/> started with
/// <c>TSHARPVISION_SDLGPU_STYLE=experimental</c>, a real program loop (<see cref="TProgram.GetEvent"/>: pre-present
/// observers, then <c>PumpMessages</c> → <c>SubmitFrame</c>), a modal-style nested redraw and a theme switch. Each presented
/// frame pins the scene of exactly its cells; style off makes the next frame classic and leaves no registration.
/// </summary>
[Collection("SDL initialization")]
public sealed class StyledDriverNativeTests
{
    private readonly ITestOutputHelper _output;
    public StyledDriverNativeTests(ITestOutputHelper output) => _output = output;

    private static void Pass(TProgram app, int times = 1)
    {
        for (int i = 0; i < times; i++)
        {
            TEvent ev = default;
            app.GetEvent(ref ev);
        }
    }

    [NativeGpuFact]
    public void A_program_loop_on_the_SDL_GPU_driver_presents_styled_frames_with_coherent_scenes()
    {
        string? saved = Environment.GetEnvironmentVariable(SDLGpuOptions.StyleVariable);
        IDriver? previous = TDisplay.driver;
        int observers = PixelGraphicsSynchronization.SceneObserverCount;
        Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, "experimental");
        var driver = new SDLGpuDriver { ExtraWindowFlagsForTesting = SDL3.SDL.WindowFlags.Hidden };
        StyledTestApp? app = null;
        try
        {
            driver.Initialize();
            TDisplay.driver = driver;
            TScreen.ScreenBuffer = driver.AllocateScreenBuffer();
            StyledTestScene.ResetQueue();
            Assert.NotNull(driver.StyledSessionForTesting);
            Assert.Same(StyledTheme.Light, driver.StyledTheme);
            SDLGpuRenderer r = driver.RendererForTesting!;

            app = new StyledTestApp();
            var dialog = new TDialog(new TRect(10, 3, 60, 18), "Driver");
            var ok = new TButton(new TRect(20, 10, 30, 12), "~O~K", Views.cmOK, ButtonConstants.bfDefault);
            dialog.Insert(ok);
            app.DeskTop!.Insert(dialog);
            app.Redraw();

            Pass(app, 4);   // attach, first capture, present
            Assert.Equal(1, driver.StyledSessionForTesting!.Attachments);
            Assert.Equal(StyledPinResult.Pinned, r.LastPinResult);
            Assert.Equal(ScreenGeneration.Current, r.PinnedSceneForTesting!.FrameGeneration);

            long pinned = r.StyledFramesPinned;
            Pass(app, 20);  // idle: no new scene; any re-present pins the same, still current scene
            Assert.Equal(0, r.StyledGenerationMismatches);

            // A redraw (cells change) → the next present pins the new scene; never a mismatch on this path.
            dialog.MoveTo(12, 4);
            dialog.DrawView();
            Pass(app, 2);
            Assert.Equal(StyledPinResult.Pinned, r.LastPinResult);
            Assert.Equal(ScreenGeneration.Current, r.PinnedSceneForTesting!.FrameGeneration);
            Assert.True(r.StyledFramesPinned > pinned);
            Assert.Equal(0, r.StyledGenerationMismatches);

            // Capture what the loop presents next: styled, real backend.
            uint cols = TScreen.ScreenWidth, rows = TScreen.ScreenHeight;
            var pending = r.RequestCaptureForTesting((uint)(r.CellWidth * cols), (uint)(r.CellHeight * rows), TimeSpan.FromSeconds(10));
            driver.SetStyledTheme(StyledTheme.Dark);   // scene-only change: invalidate + present
            Pass(app, 3);
            Assert.True(pending.Wait(TimeSpan.FromSeconds(20)), "capture timed out");
            GpuFrameCapture c = pending.Result;
            _output.WriteLine($"backend={c.Backend} styled={c.Styled} {c.Width}x{c.Height} pinned={r.StyledFramesPinned} " +
                $"noScene={r.StyledFramesWithoutScene} mismatch={r.StyledGenerationMismatches}");
            Assert.True(c.Styled);

            // Style off: the session goes, the renderer's scene is cleared, the next frame is classic.
            driver.SetStyledTheme(null);
            Assert.Null(driver.StyledSessionForTesting);
            Pass(app, 2);
            Assert.Equal(StyledPinResult.Classic, r.LastPinResult);
            Assert.Null(r.PinnedSceneForTesting);
        }
        finally
        {
            TDisplay.driver = driver;
            app?.ShutDown();
            driver.Shutdown();
            TDisplay.driver = previous;
            Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, saved);
            StyledTestScene.ResetQueue();
        }
        Assert.Equal(observers, PixelGraphicsSynchronization.SceneObserverCount);
    }
}
