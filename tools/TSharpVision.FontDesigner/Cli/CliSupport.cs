using System.Globalization;

namespace TSharpVision.FontDesigner.Cli;

/// <summary>The exit codes of the command line. They are stable: scripts test them.</summary>
internal static class ExitCode
{
    /// <summary>Done. Warnings may have been reported.</summary>
    public const int Success = 0;

    /// <summary>An input could not be read or is invalid, or an operation failed. Nothing was written.</summary>
    public const int Failed = 1;

    /// <summary>The command line or a batch manifest is malformed. Nothing was read or written.</summary>
    public const int Usage = 2;

    /// <summary>
    /// The inputs are valid and were read, but they do not satisfy what was asked: required characters are missing,
    /// a strict validation found warnings, a conflict stopped a mapping or a merge under the fail policy, or a
    /// comparison found the difference it was told to fail on. Nothing was written except reports.
    /// </summary>
    public const int CheckFailed = 3;
}

/// <summary>A malformed command line or manifest. The message says what is expected.</summary>
internal class CliUsageException(string message) : Exception(message);

/// <summary>
/// <c>--help</c> where an option belongs: the command line shows the command's help. In a batch manifest, which has
/// no help, it is malformed like any other unknown option.
/// </summary>
internal sealed class CliHelpRequested() : CliUsageException("--help is not an option here.");

/// <summary>A failure with the error kind that reports name, such as <c>output-exists</c>.</summary>
internal sealed class CliFailure(string kind, string message, int exitCode = ExitCode.Failed) : Exception(message)
{
    public string Kind { get; } = kind;

    public int ExitCode { get; } = exitCode;
}

/// <summary>
/// The arguments after a command: positional values and <c>--name value</c> options. Every option is declared, so a
/// mistyped one is an error and never an input file. <c>--help</c> where an option belongs asks for help (a valued
/// option takes it as its value); a lone <c>--</c> ends the options, and every argument after it is positional, even
/// one that starts with <c>--</c>.
/// </summary>
internal sealed class CliArgs
{
    private readonly Dictionary<string, List<string>> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _flags = new(StringComparer.Ordinal);

    public List<string> Positional { get; } = [];

    /// <param name="args">All arguments.</param>
    /// <param name="start">The first argument after the command.</param>
    /// <param name="valued">Options that take a value. Those in <paramref name="repeatable"/> may occur more than once.</param>
    /// <param name="flags">Options without a value.</param>
    /// <param name="repeatable">Valued options that may repeat.</param>
    /// <exception cref="CliUsageException">An unknown, repeated or incomplete option.</exception>
    /// <exception cref="CliHelpRequested"><c>--help</c> where an option belongs.</exception>
    public static CliArgs Parse(string[] args, int start, string[] valued, string[] flags, string[]? repeatable = null)
    {
        var parsed = new CliArgs();
        bool options = true;
        for (int i = start; i < args.Length; i++)
        {
            string arg = args[i];
            if (options && arg == "--")
            {
                options = false;
                continue;
            }
            if (!options || !arg.StartsWith("--", StringComparison.Ordinal))
            {
                parsed.Positional.Add(arg);
                continue;
            }
            if (arg == "--help") throw new CliHelpRequested();
            if (flags.Contains(arg))
            {
                if (!parsed._flags.Add(arg)) throw new CliUsageException($"{arg} is given twice.");
                continue;
            }
            if (!valued.Contains(arg)) throw new CliUsageException($"Unknown option '{arg}'.");
            if (i + 1 >= args.Length) throw new CliUsageException($"{arg} needs a value.");
            if (!parsed._values.TryGetValue(arg, out List<string>? list)) parsed._values.Add(arg, list = []);
            else if (repeatable == null || !repeatable.Contains(arg)) throw new CliUsageException($"{arg} is given twice.");
            list.Add(args[++i]);
        }
        return parsed;
    }

    public bool Flag(string name) => _flags.Contains(name);

    public string? Value(string name) => _values.TryGetValue(name, out List<string>? list) ? list[0] : null;

    public IReadOnlyList<string> Values(string name) => _values.TryGetValue(name, out List<string>? list) ? list : [];

    /// <exception cref="CliUsageException">Not a whole number.</exception>
    public int? Number(string name) => Value(name) is { } text ? ParseNumber(text, name) : null;

    /// <exception cref="CliUsageException">Another count of positional values.</exception>
    public void Expect(int least, int most, string usage)
    {
        if (Positional.Count < least || Positional.Count > most) throw new CliUsageException(usage);
    }

    /// <exception cref="CliUsageException">Not one of the choices.</exception>
    public string Choice(string name, string fallback, params string[] choices)
    {
        string value = Value(name) ?? fallback;
        return choices.Contains(value) ? value : throw new CliUsageException($"{name} takes {string.Join(", ", choices)}; not '{value}'.");
    }

    /// <exception cref="CliUsageException">Not a whole number.</exception>
    public static int ParseNumber(string text, string what) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value)
            ? value
            : throw new CliUsageException($"{what}: '{text}' is not a whole number.");
}

/// <summary>Paths as the user wrote them for reports, full paths for files.</summary>
internal static class CliPaths
{
    public static StringComparer Comparer { get; } =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>A path relative to <paramref name="baseDirectory"/>, or as it is when it is rooted.</summary>
    /// <exception cref="CliUsageException">Not a valid path.</exception>
    public static string Resolve(string path, string baseDirectory)
    {
        try { return Path.GetFullPath(path, baseDirectory); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new CliUsageException($"'{path}' is not a valid path.");
        }
    }

    /// <summary>The path as a report shows it: as written, with forward slashes, so that reports do not depend on the system.</summary>
    public static string Display(string path) => path.Replace('\\', '/');
}
