using System.Runtime.InteropServices;

namespace TSharpVision.Drivers.SDL;

/// <summary>What to tell the user when a native library of the SDL drivers does not load.</summary>
internal static class SdlNativeLibraryFailure
{
    /// <summary>The message of <paramref name="error"/>; for a native library that does not load, the reason and what helps.</summary>
    internal static string Describe(Exception error) => Describe(error, SystemKind(), RuntimeInformation.RuntimeIdentifier);

    /// <summary>For tests: as on another system.</summary>
    internal static string Describe(Exception error, OSPlatform system, string runtimeIdentifier)
    {
        if (error is not (DllNotFoundException or BadImageFormatException)) return error.Message;
        string help = system == OSPlatform.Windows
            ? "Deploy the whole publish output for this architecture, and install the Microsoft Visual C++ Redistributable (2015 or later), which these libraries need."
            : system == OSPlatform.Linux
                ? "Deploy the whole publish output for this architecture. On linux-x64 and linux-arm64 these libraries need glibc 2.38 or newer; musl is not supported."
                : "Deploy the whole publish output for this architecture.";
        string text = $"a native library of the SDL drivers could not be loaded on {runtimeIdentifier}. {help} "
            + "The SDL drivers have no fallback to a text driver; if the application includes one, select it with TSHARPVISION_DRIVER "
            + "(terminal on Linux and macOS, console on Windows).";
        return Reason(error.Message) is { } reason ? $"{text} Loader: {reason}" : text;
    }

    // On Linux and macOS .NET lists every name it tried, nearly all missing. The reason is the line about something else: a symbol
    // version, another error, or a missing library that is not the one asked for. Without one, the first line names the library.
    private static string? Reason(string message)
    {
        string[] lines = message.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string first = lines.FirstOrDefault() ?? "";
        string asked = first.Split('\'') is { Length: > 2 } parts ? parts[1] : "";
        string[] tried = lines.Length > 1 ? lines[1..] : [];
        return tried.FirstOrDefault(line => line.Contains("version `", StringComparison.Ordinal))
            ?? tried.FirstOrDefault(IsAnotherError)
            ?? tried.FirstOrDefault(line => asked.Length > 0 && !line.Split(':')[0].Contains(asked, StringComparison.OrdinalIgnoreCase))
            ?? (first.Length > 0 ? first : null);
    }

    // macOS puts all attempts for one name into one line: dlopen(name, flags): tried: 'path' (reason), 'path' (reason).
    private static bool IsAnotherError(string line)
    {
        int tried = line.IndexOf("tried:", StringComparison.Ordinal);
        if (tried < 0) return !line.Contains("No such file", StringComparison.OrdinalIgnoreCase);
        return line[tried..].Split("' (").Skip(1).Any(reason => !reason.StartsWith("no such file", StringComparison.OrdinalIgnoreCase));
    }

    private static OSPlatform SystemKind() =>
        OperatingSystem.IsWindows() ? OSPlatform.Windows : OperatingSystem.IsLinux() ? OSPlatform.Linux : OSPlatform.OSX;
}
