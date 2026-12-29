using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Config;
using TSharpVision.Drivers;

namespace AutomationProbe;

/// <summary>
/// Exit codes: 0 passed, 1 a check failed, 2 wrong arguments, 3 the application did not start or end properly,
/// 5 no progress (the watchdog ended the program).
/// </summary>
internal static class Program
{
    private static readonly TimeSpan QuietLimit = TimeSpan.FromSeconds(20), TotalLimit = TimeSpan.FromSeconds(100);

    /// <summary>Asked of the runtime, not of the way the program was built.</summary>
    private static string RuntimeKind => !RuntimeFeature.IsDynamicCodeSupported && JitInfo.GetCompiledMethodCount() == 0 ? "aot" : "jit";

    private static int Main(string[] args)
    {
        string? expected = null, path = null;
        bool identify = false;
        Injection injection = Injection.None;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--identify": identify = true; break;
                case "--expect-runtime" when i + 1 < args.Length: expected = args[++i]; break;
                case "--out" when i + 1 < args.Length: path = args[++i]; break;
                case "--inject-failure" when i + 1 < args.Length && Enum.TryParse(args[i + 1], ignoreCase: true, out injection) && injection != Injection.None: i++; break;
                default:
                    Console.Error.WriteLine("Arguments: [--identify] [--expect-runtime aot|jit] [--out file] [--inject-failure model|provider|leak|unsettled|hang]");
                    return 2;
            }
        }

        Assembly own = typeof(Program).Assembly;
        string source = own.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "ProbeSource")?.Value ?? "";
        Console.WriteLine($"runtime={RuntimeKind} source={source}");
        Console.WriteLine($"framework={RuntimeInformation.FrameworkDescription} os={RuntimeInformation.RuntimeIdentifier} library={VersionOf(typeof(TView))} table={VersionOf(typeof(TSharpVision.TableView.TTableView))} hex={VersionOf(typeof(TSharpVision.HexView.THexView))}");
        if (identify) return 0;
        if (expected != null && expected != RuntimeKind)
        {
            Console.WriteLine($"FAIL  expected the runtime {expected}");
            return 1;
        }

        var secrets = new Secrets();
        var transcript = new Transcript(secrets, Console.Out);
        using var captured = new CheckedWriter(transcript);
        Console.SetOut(captured);
        Console.SetError(captured);
        // The runtime would write the whole exception to the native error stream, past every check.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            transcript.Check("no thread fails", false, e.ExceptionObject.ToString());
            Environment.Exit(3);
        };
        Watch(transcript);

        // Beside the transcript, so that nothing stays elsewhere when the program is ended by force.
        string directory = path != null ? Directory.CreateDirectory(path + ".work").FullName : Directory.CreateTempSubdirectory("tsharpvision-probe-").FullName;
        int exit = 3;
        try
        {
            exit = Run(transcript, secrets, Path.Combine(directory, "probe.hlp"), injection);
        }
        catch (Exception ex)
        {
            transcript.Check("the application runs", false, $"{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
        captured.Finish();
        transcript.Write("", $"{transcript.Passed} passed, {transcript.Failed} failed, {transcript.Leaks} leaked");
        if (path != null) transcript.Save(path);
        return exit != 0 ? exit : transcript.Failed == 0 && transcript.Passed > 0 ? 0 : 1;
    }

    private static string VersionOf(Type type) =>
        type.Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

    private static int Run(Transcript transcript, Secrets secrets, string helpPath, Injection injection)
    {
        TSharpVisionRuntime.UseConfiguration(new TSharpVisionConfiguration());
        TSharpVisionRuntime.UseDriver(static () => new NullDriver(100, 40));

        Task<bool>? scenario = null;
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int code = TSharpVisionRuntime.Run(() =>
        {
            var app = new ProbeApp(secrets, helpPath);
            var automation = new TAutomation(app);
            // A provider is named by the application, one by one. Nothing is searched for.
            automation.Register<OrderList>(new OrderProvider());
            automation.Register<Gauge>(new GaugeProvider());
            automation.Register<TSharpVision.TableView.TTableView>(new TSharpVision.TableView.TableViewAutomationProvider(row => row.Tag as string));
            automation.Register<TSharpVision.HexView.THexView>(new TSharpVision.HexView.HexViewAutomationProvider());
            var run = new Scenario(app, automation, transcript, secrets, injection, ended.Task);
            scenario = Task.Run(run.RunAsync);
            return app;
        });
        ended.SetResult();
        // The event loop is over; what is left are the scenario's calls to a program that has ended.
        if (scenario == null || !scenario.Wait(TimeSpan.FromSeconds(30))) return 3;
        return code != 0 ? 3 : scenario.Result ? 0 : 1;
    }

    // Independent of the event loop, of the scenario and of the thread pool.
    private static void Watch(Transcript transcript)
    {
        long begin = System.Diagnostics.Stopwatch.GetTimestamp();
        new Thread(() =>
        {
            while (transcript.Quiet < QuietLimit && System.Diagnostics.Stopwatch.GetElapsedTime(begin) < TotalLimit) Thread.Sleep(200);
            // Not even a writer that is stuck may keep the program alive.
            var last = new Thread(() => transcript.Write("", "WATCHDOG  no progress; the program is ended")) { IsBackground = true };
            last.Start();
            last.Join(1000);
            Environment.Exit(5);
        }) { IsBackground = true, Name = "Watchdog" }.Start();
    }
}
