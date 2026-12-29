// Native AOT check of complete styled GPU frames (R0-009). The same source runs under the JIT; scripts/aot-styled-smoke.ps1
// runs both and compares the frames byte by byte.
//
//   StyledFrameProbe --backend direct3d12|vulkan|metal [--out dir] [--expect-runtime aot|jit] [--inject-failure pixel|font|model]
//   StyledFrameProbe --identify     prints the runtime and the fingerprint of the sources it was built from
//
// Exit codes: 0 passed, 1 a check failed, 2 wrong arguments, 3 the driver could not start.
//
// The window is a real, shown window (Vulkan gives a hidden one no image to present), but it lies outside every display and
// never takes the focus: real mouse and keyboard input cannot reach it and the desktop is not disturbed.
using System.Reflection;
using TSharpVision;
using TSharpVision.Config;
using TSharpVision.Drivers.SDL.Gpu;

namespace TSharpVision.StyledFrameProbe;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args is ["--identify"])
        {
            string? source = typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "ProbeSource")?.Value;
            Console.WriteLine($"runtime={FrameProbe.Runtime} source={(string.IsNullOrEmpty(source) ? "unknown" : source)}");
            return 0;
        }
        string? backend = null, outDir = null, runtime = null, inject = null;
        for (int i = 0; i < args.Length; i++)
        {
            string? value = i + 1 < args.Length ? args[i + 1] : null;
            switch (args[i])
            {
                case "--backend" when value is "direct3d12" or "vulkan" or "metal": backend = value; i++; break;
                case "--out" when value != null: outDir = value; i++; break;
                case "--expect-runtime" when value is "aot" or "jit": runtime = value; i++; break;
                case "--inject-failure" when value is "pixel" or "font" or "model": inject = value; i++; break;
                default:
                    Console.Error.WriteLine($"Unknown or incomplete argument '{args[i]}'.");
                    return Usage();
            }
        }
        if (backend == null) return Usage();
        outDir = Path.GetFullPath(outDir ?? "styled-frames");
        Directory.CreateDirectory(outDir);

        // Nothing but the arguments decides what is drawn: no environment setting and no .cfg file.
        foreach (object key in Environment.GetEnvironmentVariables().Keys)
            if (key is string name && name.StartsWith("TSHARPVISION_", StringComparison.OrdinalIgnoreCase))
                Environment.SetEnvironmentVariable(name, null);
        Environment.SetEnvironmentVariable("TSHARPVISION_SDLGPU_BACKEND", backend);
        TSharpVisionRuntime.UseConfiguration(new TSharpVisionConfiguration());
        TSharpVisionRuntime.Configure("TSharpVision styled frame probe");

        SDLGpuDriver? driver = null;
        // No fallback: a GPU that cannot start is a failure here.
        TSharpVisionRuntime.UseDriver(() =>
        {
            driver = new SDLGpuDriver { ExtraWindowFlagsForTesting = SDL3.SDL.WindowFlags.Hidden | SDL3.SDL.WindowFlags.NotFocusable | SDL3.SDL.WindowFlags.Utility };
            driver.SetGridSize(80, 25);
            return driver;
        });

        ProbeApp app;
        try { app = new ProbeApp(); }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"StyledFrameProbe: the driver could not start on {backend}: {ex}");
            return 3;
        }
        SDL3.SDL.SetHint(SDL3.SDL.Hints.WindowActivateWhenShown, "0");
        SDL3.SDL.SetWindowPosition(driver!.WindowForTesting, -20000, -20000); // Wayland refuses it: the window is then on the desktop
        if (!SDL3.SDL.ShowWindow(driver.WindowForTesting))
            Console.Error.WriteLine($"The window could not be shown: {SDL3.SDL.GetError()}");
        var probe = new FrameProbe(app, driver, backend, outDir, runtime, inject);
        app.Step = probe.Step;
        int exit = AppLifecycleGuard.Run(app, ex => probe.Fail($"the application ended with {ex}"));
        return probe.Report() && exit == 0 ? 0 : 1;
    }

    private static int Usage()
    {
        Console.Error.WriteLine("Usage: StyledFrameProbe --backend direct3d12|vulkan|metal [--out dir] [--expect-runtime aot|jit] [--inject-failure pixel|font|model]");
        return 2;
    }
}
