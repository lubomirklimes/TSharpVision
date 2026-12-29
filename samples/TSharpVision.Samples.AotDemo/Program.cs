// TSharpVision.Samples.AotDemo
//
// The smallest TSharpVision application that publishes and runs as Native AOT.
//
// A Native AOT executable has no managed driver assemblies to discover, so the application names its driver with
// TSharpVisionRuntime.UseDriver before it constructs TApplication. The framework then constructs, initializes and
// shuts down that driver, and never scans for one. The same code runs unchanged under the JIT (dotnet run).
//
//   AotDemo                         interactive, Win32 console driver on Windows, ANSI terminal elsewhere
//   AotDemo --driver terminal       interactive, any driver: null | console | terminal | sdlgpu | sdl
//   AotDemo --smoke                 headless self-check on NullDriver; exit code 0 = passed, 1 = failed
//   AotDemo --driver X --script     the same self-check on a real driver, which then exits
//   AotDemo --lang cs               framework strings in Czech (any built-in language code)
//   AotDemo --log file              write the self-check report to a file as well
//   AotDemo --discover              skip explicit registration, to show what discovery does (see README)
//   AotDemo --smoke --inject-failure  proves that a failed check unwinds the dialogs and exits with 1
//
// Help/aotdemo.hlp and aotdemo.tvr, compiled from Assets/ when the sample is built, are read from the directory of
// the executable; a missing or damaged file ends the program with exit code 5.
//
// sdlgpu and sdl exist only in the SDL tier (dotnet publish -p:AotDemoSdl=true).
using TSharpVision;
using TSharpVision.Drivers;

namespace TSharpVision.Samples.AotDemo;

internal static class Program
{
    private static int Main(string[] args)
    {
        Options options;
        try
        {
            options = Options.Parse(args);
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(ex.Message);
            Console.Error.WriteLine(Options.Usage);
            return 2;
        }

        TSharpVisionRuntime.Configure("TSharpVision AotDemo");
        if (options.Language is { } language && !TSharpVisionIntl.UseBuiltInLanguage(language))
        {
            Console.Error.WriteLine($"Unknown language '{language}'. Built-in languages: {string.Join(", ", TSharpVisionIntl.BuiltInLanguages)}.");
            return 2;
        }

        // Before the driver starts, so a message about a missing file reaches a normal console.
        DemoAssets assets;
        try
        {
            assets = DemoAssets.Load(AppContext.BaseDirectory);
        }
        catch (DemoAssetException ex)
        {
            Console.Error.WriteLine($"AotDemo: {ex.Message}");
            return 5;
        }

        using (assets)
            return Run(options, assets);
    }

    private static int Run(Options options, DemoAssets assets)
    {
        // The driver is constructed and initialized when the application's screen is, not here.
        if (!options.Discover)
            DriverChoice.Register(options.Driver, options.NoFallback);

        SelfCheck? check = options.Script
            ? new SelfCheck(options.Driver, options.Language ?? "en", assets, options.InjectFailure)
            : null;
        AotDemoApp app;
        try
        {
            app = new AotDemoApp(assets, check);
        }
        catch (Exception ex) when (TDisplay.driver is null && options.Discover && ex is InvalidOperationException)
        {
            // Under Native AOT this is ScreenDriverFactory's error that names the explicit path.
            Console.Error.WriteLine($"AotDemo --discover: {ex.Message}");
            return 4;
        }
        catch (Exception ex) when (TDisplay.driver is null && !options.Discover
                                   && ex is PlatformNotSupportedException or InvalidOperationException or DllNotFoundException)
        {
            // The registered driver could not start; the framework has disposed it.
            Console.Error.WriteLine($"AotDemo: the {options.Driver} driver could not start: {ex.Message}");
            return 3;
        }
        int exit = AppLifecycleGuard.Run(app);

        if (check is null) return exit;
        // UTF-8 regardless of the console code page, so the Czech check names survive redirection.
        using (var stdout = new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false)))
        {
            check.Report(stdout);
            stdout.WriteLine($"framework={System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
        }
        if (options.LogPath is { } log) File.WriteAllText(log, check.ReportText());
        return exit == 0 && check.Passed ? 0 : 1;
    }
}

internal sealed record Options(string Driver, bool Script, bool NoFallback, bool Discover, string? Language, string? LogPath,
                               bool InjectFailure)
{
    public const string Usage =
        "Usage: AotDemo [--smoke] [--driver null|console|terminal|sdlgpu|sdl] [--script] [--no-fallback] "
        + "[--lang <code>] [--log <file>] [--discover] [--inject-failure]";

    public static Options Parse(string[] args)
    {
        string driver = OperatingSystem.IsWindows() ? "console" : "terminal";
        bool script = false, noFallback = false, discover = false, smoke = false, injectFailure = false;
        string? language = null, log = null;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--smoke": smoke = true; break;
                case "--script": script = true; break;
                case "--no-fallback": noFallback = true; break;
                case "--discover": discover = true; break;
                case "--inject-failure": injectFailure = true; break;
                case "--driver": driver = Value(args, ref i).ToLowerInvariant(); break;
                case "--lang": language = Value(args, ref i); break;
                case "--log": log = Value(args, ref i); break;
                case "-h" or "--help" or "/?": throw new ArgumentException("AotDemo: TSharpVision Native AOT sample.");
                default: throw new ArgumentException($"Unknown argument '{args[i]}'.");
            }
        }

        if (smoke)
        {
            // The headless self-check: NullDriver, Czech framework strings unless another language was asked for.
            driver = "null";
            script = true;
            language ??= "cs";
        }
        return new Options(driver, script, noFallback, discover, language, log, injectFailure);
    }

    private static string Value(string[] args, ref int i)
        => ++i < args.Length ? args[i] : throw new ArgumentException($"'{args[i - 1]}' needs a value.");
}
