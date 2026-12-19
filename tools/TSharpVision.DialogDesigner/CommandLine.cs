using System.Reflection;
using TSharpVision.DialogDesigner.Document;
using TSharpVision.DialogDesigner.Workspace;
using TSharpVision.ResourceCompiler;

namespace TSharpVision.DialogDesigner;

/// <summary>
/// The command line of <c>svdlgdsn</c>. Without options it starts the designer; <c>--help</c>, <c>--version</c> and
/// <c>--check</c> run without a screen driver, so they also work where no terminal is attached (scripts, CI).
/// </summary>
internal static class CommandLine
{
    /// <summary>The .NET tool command name.</summary>
    public const string CommandName = "svdlgdsn";

    /// <summary>The product name printed by <c>--version</c> and shown in About.</summary>
    public const string ProductName = "TSharpVision DialogDesigner";

    /// <summary>What <see cref="Parse"/> decided.</summary>
    public enum Action { Run, Help, Version, Check, UsageError }

    /// <summary>Parsed arguments: the action, the script and, for <c>--check</c>, an optional output file.</summary>
    public sealed record Request(Action Action, string Script = null, string Output = null, string Error = null);

    public static Request Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0) return new Request(Action.Run);
        string first = args[0];
        if (args.Count == 1 && first is "--help" or "-h" or "-?" or "/?") return new Request(Action.Help);
        if (args.Count == 1 && first == "--version") return new Request(Action.Version);
        if (first == "--check")
        {
            if (args.Count is < 2 or > 3)
                return new Request(Action.UsageError, Error: "--check needs a script and optionally an output .tvr file.");
            return new Request(Action.Check, args[1], args.Count == 3 ? args[2] : null);
        }
        if (first.StartsWith("--", StringComparison.Ordinal) || first is "-h" or "-?")
            return new Request(Action.UsageError, Error: $"Unknown option '{first}'.");
        if (args.Count > 1)
            return new Request(Action.UsageError, Error: "Only one script can be opened.");
        return new Request(Action.Run, first);
    }

    public static readonly string Usage =
        $"""
        {ProductName}: visual designer for .trc resource scripts.

        Usage:
          {CommandName}                          start with a new script
          {CommandName} <script.trc>             open a script (a missing file is reported in the designer)
          {CommandName} --check <script.trc> [<output.tvr>]
                                            open the script without a screen, check that it loads,
                                            saves back unchanged, compiles, and that every resource
                                            reads back as a runtime object; write <output.tvr> if given
          {CommandName} --help | -h              print this help
          {CommandName} --version                print the name and version

        The designer uses the text-mode screen driver of the platform: the Windows console on
        Windows, an ANSI terminal on Linux and macOS. Set TSHARPVISION_DRIVER to choose one
        (Win32ConsoleDriver, AnsiTerminalDriver). Exit codes: 0 success, 1 the script has
        errors or cannot be read or written, 2 usage error.
        """;

    /// <summary>The package version: AssemblyInformationalVersion without the "+commit" build metadata.</summary>
    public static string ToolVersion()
    {
        var assembly = typeof(CommandLine).Assembly;
        string version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString(3)
            ?? "0.0.0";
        int metadata = version.IndexOf('+');
        return metadata < 0 ? version : version[..metadata];
    }

    /// <summary>
    /// Runs the headless check of <paramref name="script"/> with the code the designer itself uses (session open,
    /// lossless render, compile, runtime read-back as in Try). Returns the process exit code.
    /// </summary>
    public static int Check(string script, string output, TextWriter stdout, TextWriter stderr)
    {
        if (!File.Exists(script))
        {
            stderr.WriteLine($"error: The file '{script}' does not exist.");
            return 1;
        }

        DesignDocumentSession session;
        try
        {
            session = DesignDocumentSession.Open(script);
        }
        catch (Exception ex) when (ex is TrcLoadException or IOException or UnauthorizedAccessException or Io.DesignDocumentFormatException)
        {
            stderr.WriteLine($"error: {ex.Message}");
            return 1;
        }

        int failures = 0;
        string text;
        try
        {
            text = session.RenderText();
        }
        catch (TrcWriteException ex)
        {
            stderr.WriteLine($"error: The script cannot be written back: {ex.Message}");
            return 1;
        }
        bool unchanged = File.ReadAllText(session.FilePath) == text;
        stdout.WriteLine($"{Path.GetFileName(session.FilePath)}: {session.Document.Resources.Count} resource(s), {session.Document.Constants.Count} constant(s)");
        stdout.WriteLine(unchanged ? "  save:    unchanged text (lossless)" : "  save:    the text would change");
        if (!unchanged) failures++;

        foreach (var diagnostic in session.Validate())
        {
            stderr.WriteLine(script + diagnostic);
            failures++;
        }

        if (failures == 0)
        {
            foreach (var resource in session.Document.Resources)
            {
                var preview = RuntimePreview.Load(text, resource.Key);
                if (preview.Success)
                {
                    stdout.WriteLine($"  preview: {resource.Key} -> {preview.View.GetType().Name}");
                }
                else
                {
                    stderr.WriteLine($"error: {resource.Key}: {preview.Error}");
                    failures++;
                }
            }
        }

        if (failures == 0 && output != null)
        {
            var result = session.CompileTo(output);
            if (result.Success)
            {
                stdout.WriteLine($"  compile: {Path.GetFullPath(output)}");
            }
            else
            {
                foreach (var diagnostic in result.Diagnostics)
                    stderr.WriteLine(output + diagnostic);
                failures++;
            }
        }

        stdout.WriteLine(failures == 0 ? "OK" : "FAILED");
        return failures == 0 ? 0 : 1;
    }
}
