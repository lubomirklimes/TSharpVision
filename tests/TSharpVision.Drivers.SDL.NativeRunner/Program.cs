// Runs the [NativeGpuFact] and [NativeGpuTheory] tests on the main thread, one after the other, and says what became of each.
// Every other skip stays in force. A class that leaves SDL's video running fails: the next user of SDL would inherit it.
//   dotnet run --project tests/TSharpVision.Drivers.SDL.NativeRunner -- [--filter TEXT] [--repeat N] [--list]
// Exit code: 0 when every test that ran has passed and at least one ran, 1 otherwise, 2 for wrong arguments.
using System.Diagnostics;
using System.Reflection;
using TSharpVision.Drivers.SDL.Tests.Gpu;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

const int HangSeconds = 120;
const BindingFlags Members = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

string filter = "";
int repeat = 1;
bool list = false;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--list") list = true;
    else if (args[i] == "--filter" && i + 1 < args.Length) filter = args[++i];
    else if (args[i] == "--repeat" && i + 1 < args.Length && int.TryParse(args[i + 1], out repeat) && repeat > 0) i++;
    else
    {
        Console.Error.WriteLine("Arguments: [--filter TEXT] [--repeat N] [--list]");
        return 2;
    }
}

Environment.SetEnvironmentVariable(NativeGpuFactAttribute.EnvironmentVariable, "1");
NativeGpuFactAttribute.OnMainThread = true; // before any attribute is read
if (!list) Console.WriteLine(DisplayReport.Read());

string running = "";
long started = 0;
new Thread(() =>
{
    while (true)
    {
        Thread.Sleep(1000);
        string name = Volatile.Read(ref running);
        if (name.Length == 0 || Stopwatch.GetElapsedTime(Volatile.Read(ref started)).TotalSeconds < HangSeconds) continue;
        Console.WriteLine($"HANG {name}: no end after {HangSeconds} s");
        Console.Out.Flush();
        Environment.Exit(1);
    }
}) { IsBackground = true }.Start();

int passed = 0, failed = 0, skipped = 0, methods = 0;
var clock = Stopwatch.StartNew();
Type[] classes = [.. typeof(NativeGpuFactAttribute).Assembly.GetTypes()
    .Where(t => t is { IsClass: true, IsAbstract: false } && NativeTests(t).Any()).OrderBy(t => t.FullName, StringComparer.Ordinal)];
for (int round = 0; round < repeat; round++)
{
    foreach (Type type in classes)
    {
        int before = passed + failed;
        foreach (MethodInfo method in NativeTests(type).OrderBy(m => m.Name, StringComparer.Ordinal))
        {
            string full = $"{type.Name}.{method.Name}";
            if (method.GetCustomAttribute<FactAttribute>()!.Skip is { } reason)
            {
                if (!full.Contains(filter)) continue;
                methods++;
                Skip(full, reason);
                continue;
            }
            bool counted = false;
            foreach ((object?[] row, string? skip) in Rows(method))
            {
                string name = row.Length == 0 ? full : $"{full}({string.Join(", ", row.Select(a => a ?? "null"))})";
                if (!name.Contains(filter)) continue;
                if (!counted) { methods++; counted = true; }
                if (skip != null) Skip(name, skip);
                else if (list) Console.WriteLine(name);
                else Run(type, method, row, name);
            }
        }
        if (passed + failed != before && SDL3.SDL.WasInit(SDL3.SDL.InitFlags.Video) != 0)
        {
            Fail($"{type.Name}: SDL video is still running after its last test", null, 0);
            SDL3.SDL.Quit();
        }
    }
}
Console.WriteLine($"RESULT methods {methods}, passed {passed}, failed {failed}, skipped {skipped}, {clock.Elapsed.TotalSeconds:F0} s");
return list || (failed == 0 && passed > 0) ? 0 : 1;

static IEnumerable<MethodInfo> NativeTests(Type type) => type.GetMethods(Members)
    .Where(m => m.GetCustomAttribute<FactAttribute>() is NativeGpuFactAttribute or NativeGpuTheoryAttribute);

static IEnumerable<(object?[] Row, string? Skip)> Rows(MethodInfo method)
{
    DataAttribute[] data = [.. method.GetCustomAttributes<DataAttribute>()];
    if (data.Length == 0) return [([], null)];
    return data.SelectMany(d => d.Skip != null ? [(["…"], d.Skip)] : d.GetData(method).Select(row => ((object?[])row, (string?)null)));
}

void Skip(string name, string reason)
{
    skipped++;
    Console.WriteLine($"SKIP {name}: {reason}");
}

void Fail(string name, Exception? error, double milliseconds)
{
    failed++;
    Console.WriteLine($"FAIL {name} [{milliseconds:F0} ms]");
    if (error != null) Console.WriteLine("  " + error.ToString().ReplaceLineEndings("\n  "));
}

void Run(Type type, MethodInfo method, object?[] row, string name)
{
    var output = new Output();
    var captures = new List<string>();
    NativeCapture.Completed = (width, height) => captures.Add($"{width}x{height}");
    Exception? error = null;
    object? instance = null;
    Volatile.Write(ref started, Stopwatch.GetTimestamp());
    Volatile.Write(ref running, name);
    try
    {
        if (!method.IsStatic) instance = Activator.CreateInstance(type, type.GetConstructors().Single().GetParameters().Length == 0 ? [] : [output]);
        // The conversions of xUnit, then the widening that its own binder does (an int row for a float parameter).
        object?[] arguments = method.ResolveMethodArguments(row);
        ParameterInfo[] parameters = method.GetParameters();
        for (int i = 0; i < arguments.Length; i++)
            if (arguments[i] is IConvertible value && parameters[i].ParameterType is { IsPrimitive: true } wanted && value.GetType() != wanted)
                arguments[i] = Convert.ChangeType(value, wanted, System.Globalization.CultureInfo.InvariantCulture);
        if (method.Invoke(instance, arguments) is Task task) task.GetAwaiter().GetResult();
    }
    catch (Exception ex) { error = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex; }
    try { (instance as IDisposable)?.Dispose(); }
    catch (Exception ex) { error ??= ex; }
    double milliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    Volatile.Write(ref running, "");
    if (error != null) Fail(name, error, milliseconds);
    else
    {
        passed++;
        Console.WriteLine($"PASS {name} [{milliseconds:F0} ms]");
    }
    if (captures.Count > 0) Console.WriteLine($"    captured {string.Join(", ", captures.CountBy(size => size).Select(size => $"{size.Key} ({size.Value})"))}");
    foreach (string line in output.Lines) Console.WriteLine("    > " + line);
}

internal sealed class Output : ITestOutputHelper
{
    public List<string> Lines { get; } = [];
    public void WriteLine(string message) { lock (Lines) Lines.Add(message); }
    public void WriteLine(string format, params object[] args) => WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, format, args));
}

internal static class DisplayReport
{
    /// <summary>What the tests run on, asked of SDL itself with a hidden window.</summary>
    public static string Read()
    {
        int version = SDL3.SDL.GetVersion();
        string text = $"{System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription} {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}, " +
            $"SDL {version / 1000000}.{version / 1000 % 1000}.{version % 1000}";
        if (!SDL3.SDL.Init(SDL3.SDL.InitFlags.Video)) return $"{text}, no video: {SDL3.SDL.GetError()}";
        IntPtr window = SDL3.SDL.CreateWindow("TSharpVision native tests", 640, 400, SDL3.SDL.WindowFlags.Hidden | SDL3.SDL.WindowFlags.HighPixelDensity);
        if (window != IntPtr.Zero)
        {
            SDL3.SDL.GetWindowSize(window, out int width, out int height);
            SDL3.SDL.GetWindowSizeInPixels(window, out int pixelWidth, out int pixelHeight);
            text += $", video {SDL3.SDL.GetCurrentVideoDriver()}, window {width}x{height} = {pixelWidth}x{pixelHeight} pixels, density {SDL3.SDL.GetWindowPixelDensity(window)}";
            SDL3.SDL.DestroyWindow(window);
        }
        SDL3.SDL.Quit();
        return text;
    }
}
