using TSharpVision.Drivers;

namespace TSharpVision.Samples.AotDemo;

/// <summary>
/// The explicit driver set of this sample. Every driver is named in code, so Native AOT compiles exactly these and
/// no reflection is involved in choosing one.
/// </summary>
internal static class DriverChoice
{
    public static IReadOnlyList<string> Names { get; } =
#if AOTDEMO_SDL
        ["null", "console", "terminal", "sdlgpu", "sdl"];
#else
        ["null", "console", "terminal"];
#endif

    /// <summary>The last driver a registered factory constructed (the self-check compares it with the active one).</summary>
    public static IDriver? Constructed { get; private set; }

    /// <summary>
    /// Registers the named driver with <see cref="TSharpVisionRuntime.UseDriver"/>. The framework constructs and
    /// initializes it when the application starts. Under <c>sdlgpu</c> a GPU that cannot start is replaced by the SDL
    /// renderer driver once, unless <paramref name="noFallback"/> is set.
    /// </summary>
    public static void Register(string name, bool noFallback)
    {
        Func<IDriver>? fallback = null;
#if AOTDEMO_SDL
        if (name == "sdlgpu" && !noFallback)
            fallback = () => Constructed = new TSharpVision.Drivers.SDL.SDLDriver();
#endif
        TSharpVisionRuntime.UseDriver(() => Constructed = Create(name), fallback);
    }

    private static IDriver Create(string name)
    {
        switch (name)
        {
            case "null":
                return new NullDriver(80, 25);
            case "console":
                if (!OperatingSystem.IsWindows())
                    throw new PlatformNotSupportedException("The console driver needs Windows; use --driver terminal.");
                return new TSharpVision.Drivers.Console.Win32ConsoleDriver();
            case "terminal":
                return new TSharpVision.Drivers.Terminal.AnsiTerminalDriver();
#if AOTDEMO_SDL
            case "sdlgpu":
                return new TSharpVision.Drivers.SDL.Gpu.SDLGpuDriver();
            case "sdl":
                return new TSharpVision.Drivers.SDL.SDLDriver();
#else
            case "sdlgpu" or "sdl":
                throw new PlatformNotSupportedException(
                    "This build is the text tier; publish with -p:AotDemoSdl=true for the SDL drivers.");
#endif
            default:
                throw new PlatformNotSupportedException(
                    $"Unknown driver '{name}'. This build offers: {string.Join(", ", Names)}.");
        }
    }
}
