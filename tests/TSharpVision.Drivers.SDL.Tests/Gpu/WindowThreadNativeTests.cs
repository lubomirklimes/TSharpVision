using System.Runtime.InteropServices;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Tests;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu;

/// <summary>
/// TV20-R3b: on which native thread the calls that have an owner really run. The production call sites name themselves
/// (<see cref="SdlNativeCalls"/>); the observer notes the operating system's thread and what SDL says about it, not a
/// managed name. The window is shown: only then is a swapchain image acquired and presented on every backend.
/// </summary>
[Collection("SDL initialization")]
public sealed class WindowThreadNativeTests(ITestOutputHelper output)
{
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    private static ulong NativeThread() => OperatingSystem.IsWindows() ? GetCurrentThreadId() : SDL3.SDL.GetCurrentThreadID();

    private readonly record struct Seen(string Call, ulong Thread, bool Main);

    [NativeGpuTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_owned_native_call_runs_on_the_thread_that_created_the_window(bool cpuFallback)
    {
        var seen = new Dictionary<Seen, int>();
        string? style = Environment.GetEnvironmentVariable(SDLGpuOptions.StyleVariable);
        string? diagnostics = Environment.GetEnvironmentVariable("TSHARPVISION_SDLGPU_DIAGNOSTICS");
        IDriver? previous = TDisplay.driver;
        long presented;
        using (var looks = new ThemeTestFiles())
        using (var files = new ThemeTestFiles())
        {
            looks.Install("fixture-bevel");
            using var scope = new ThemesDirectoryScope(looks.Root);
            Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, "modern-light");
            // The display scale is only asked for by the diagnostics.
            Environment.SetEnvironmentVariable("TSHARPVISION_SDLGPU_DIAGNOSTICS", "1");
            SdlNativeCalls.ObserverForTesting = call =>
            {
                var key = new Seen(call, NativeThread(), SDL3.SDL.IsMainThread());
                lock (seen) seen[key] = seen.GetValueOrDefault(key) + 1;
            };
            var driver = new SDLGpuDriver { SimulateShaderPipelineFailureForTesting = cpuFallback };
            try
            {
                driver.Initialize();
                driver.SetGridSize(100, 30);
                using (var h = new DesignerHarness(files.Root, () => driver, null, 100, 30, driver))
                {
                    h.Key(Constants.Keys.kbEsc); // the start-up chooser
                    for (int i = 0; i < 5; i++) h.Do(() => h.App.Redraw(), "redraw");
                    if (!cpuFallback) h.Do(() => ((IPresentationThemeService)driver).Apply("fixture-bevel"), "another theme");
                    for (int i = 0; i < 5; i++) h.Do(() => { h.App.Redraw(); Thread.Sleep(20); }, "redraw");
                    h.Alt('X');
                    h.Run();
                }
                presented = driver.RendererForTesting!.FramesPresented;
                Assert.Equal(!cpuFallback, driver.RendererForTesting.ShaderPipelineActive);
            }
            finally
            {
                TDisplay.driver = driver;
                driver.Shutdown();
                TDisplay.driver = previous;
                SdlNativeCalls.ObserverForTesting = null;
                Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, style);
                Environment.SetEnvironmentVariable("TSHARPVISION_SDLGPU_DIAGNOSTICS", diagnostics);
            }
        }

        ulong window = Assert.Single(seen.Keys, s => s.Call == "SDL_CreateWindow").Thread;
        foreach (var call in seen.OrderBy(s => s.Key.Call).ThenBy(s => s.Key.Thread))
            output.WriteLine($"{(call.Key.Thread == window ? "window thread" : "OTHER THREAD "),-14} main={call.Key.Main,-5} {call.Value,5}x {call.Key.Call}");
        output.WriteLine($"presented {presented}");

        Assert.True(presented > 0, "nothing was presented to the visible window");
        string[] expected = ["SDL_AcquireGPUCommandBuffer", "SDL_SubmitGPUCommandBuffer", "SDL_BeginGPURenderPass", "SDL_BeginGPUCopyPass",
            "TTF_Init", "TTF_OpenFont", "TTF_CloseFont", "TTF_RenderGlyph_Blended", "TTF_Quit", "SDL_PollEvent",
            "SDL_ClaimWindowForGPUDevice", "SDL_ReleaseWindowFromGPUDevice", "SDL_DestroyGPUDevice", "SDL_DestroyWindow", "SDL_Quit"];
        foreach (string call in expected) Assert.Contains(seen.Keys, s => s.Call == call);
        Assert.Contains(seen.Keys, s => s.Call.EndsWith("AcquireGPUSwapchainTexture", StringComparison.Ordinal));
        if (!cpuFallback)
            foreach (string call in new[] { "SDL_GetWindowDisplayScale", "TTF_RenderText_Blended" })
                Assert.Contains(seen.Keys, s => s.Call == call);
        // A thread that opened a font and is gone cannot be told apart by its id alone, hence SDL's own answer too.
        Assert.DoesNotContain(seen.Keys, s => s.Thread != window);
    }
}
