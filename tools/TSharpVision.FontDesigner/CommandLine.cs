using System.Reflection;
using TSharpVision.FontDesigner.Cli;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Import;
using TSharpVision.FontDesigner.Mapping;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner;

/// <summary>
/// The command line: a file to open, or one noninteractive command over the operations the editor uses. Nothing here
/// starts SDL or opens a window. See docs/font-designer-cli.md.
/// </summary>
internal static class CommandLine
{
    /// <summary>The general help. Its first lines are the original usage, unchanged.</summary>
    public const string Usage = HelpText.General;

    /// <summary>The package version, without the "+commit" that SourceLink appends.</summary>
    public static string ToolVersion => typeof(CommandLine).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    /// <summary>Runs a command, or returns null when the arguments ask for the editor.</summary>
    public static int? TryRun(string[] args, TextWriter output, TextWriter error) =>
        TryRun(args, output, error, Environment.CurrentDirectory, new MappingCatalog());

    /// <param name="args">The arguments.</param>
    /// <param name="output">Results; with --json only the report.</param>
    /// <param name="error">Messages and warnings.</param>
    /// <param name="directory">Where relative paths of the command line start.</param>
    /// <param name="catalog">Where built-in mapping profiles are.</param>
    public static int? TryRun(string[] args, TextWriter output, TextWriter error, string directory, MappingCatalog catalog)
    {
        if (args.Length == 0 || (args.Length == 1 && !args[0].StartsWith('-'))) return null;
        // Messages, reports and numbers are the same on every system: a negative number never gets a culture's minus sign.
        System.Globalization.CultureInfo culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        try { return Run(args, output, error, directory, catalog); }
        finally { System.Globalization.CultureInfo.CurrentCulture = culture; }
    }

    private static int Run(string[] args, TextWriter output, TextWriter error, string directory, MappingCatalog catalog)
    {
        var context = new CliContext(output, error, directory, catalog);
        string command = args[0];
        try
        {
            // As in the other tools: only the tool name and version, and no work.
            if (command == "--version")
            {
                output.WriteLine("TSharpVision FontDesigner " + ToolVersion);
                return ExitCode.Success;
            }
            if (command is "-h" or "--help")
            {
                if (args.Length > 2) throw new CliUsageException("--help takes at most one command.");
                string? text = args.Length == 2 ? HelpText.For(args[1]) : Usage;
                if (text == null) throw new CliUsageException($"There is no command '{args[1]}'.");
                output.WriteLine(text);
                return ExitCode.Success;
            }
            // --help right after a command; elsewhere the command's parser decides whether it is an option or a value.
            if (args.Length > 1 && args[1] == "--help" && HelpText.For(command) is { } help)
            {
                output.WriteLine(help);
                return ExitCode.Success;
            }
            return command switch
            {
                // The original commands keep their syntax, output and exit codes.
                "--inspect" when args.Length == 2 => Inspect(CliPaths.Resolve(args[1], directory), output),
                "--import" when args.Length >= 2 && Formats.FormatNames.ImportFormat(args[1]) != null => Commands.InterchangeImport(context, args),
                "--import" when args.Length >= 4 => Import(args, output, directory),
                "--export" => Commands.Export(context, args),
                "--inspect" => Commands.Inspect(context, args),
                "--validate" => Commands.Validate(context, args),
                "--coverage" => Commands.Coverage(context, args),
                "--profile" => Commands.Profile(context, args),
                "--map" => Commands.Map(context, args),
                "--edit" => Commands.Edit(context, args),
                "--merge" => Commands.Merge(context, args),
                "--compare" => Commands.Compare(context, args),
                "--batch" => Commands.Batch(context, args),
                "--transform" => Commands.Transform(context, args),
                "--compose" => Commands.Compose(context, args),
                "--generate" => Commands.Generate(context, args),
                "--recipes" => Commands.Recipes(context, args),
                "--complete" => Commands.Complete(context, args),
                "--similar" => Commands.Similar(context, args),
                _ => Malformed(error, HelpText.For(command) != null ? $"{command} is incomplete." : null),
            };
        }
        catch (CliHelpRequested) when (HelpText.For(command) is { } page)
        {
            output.WriteLine(page);
            return ExitCode.Success;
        }
        catch (CliUsageException ex)
        {
            return Malformed(error, ex.Message, HelpText.For(command) is { } page && command != "--help" ? page : null);
        }
        catch (Exception ex) when (ex is FontImportException or FontEditException or TvfException or Formats.ConversionRefusedException)
        {
            error.WriteLine(ex.Message);
            return ExitCode.Failed;
        }
    }

    private static int Malformed(TextWriter error, string? message, string? help = null)
    {
        if (message != null) error.WriteLine(message);
        error.WriteLine(help ?? Usage);
        return ExitCode.Usage;
    }

    private static int Inspect(string path, TextWriter output)
    {
        TvfFont font = TvfFont.Load(FontBuilding.ReadBytes(path));
        foreach (string line in FontTasks.Describe(font)) output.WriteLine(line);
        return ExitCode.Success;
    }

    private static int Import(string[] args, TextWriter output, string directory)
    {
        // Options come in pairs after the output; --help in an option's place asks for help, as a value it is a value.
        for (int i = 4; i < args.Length; i += 2)
            if (args[i] == "--help") throw new CliHelpRequested();
        ImportProfile profile = ImportProfile.Find(args[1]) ?? throw new FontImportException($"Unknown profile '{args[1]}'.");
        string input = args[2], target = args[3];
        if (!TvfFormat.IsTvfPath(target)) throw new FontImportException("The output name must end in .tvf.");
        string full = CliPaths.Resolve(target, directory);
        if (File.Exists(full)) throw new FontImportException($"'{target}' already exists. An import never overwrites.");

        string? shape = null;
        int? baseline = null;
        for (int i = 4; i < args.Length; i += 2)
        {
            if (i + 1 == args.Length) throw new FontImportException($"{args[i]} needs a value.");
            if (!profile.Editable) throw new FontImportException($"The measures of profile {profile.Id} are fixed.");
            switch (args[i])
            {
                case "--shape":
                    if (args[i + 1].Split('x').Length != 3) throw new FontImportException("--shape takes WxHxCOUNT.");
                    shape = args[i + 1];
                    break;
                case "--baseline":
                    baseline = int.TryParse(args[i + 1], System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out int rows)
                        ? rows
                        : throw new FontImportException($"'{args[i + 1]}' is not a whole number.");
                    break;
                default:
                    throw new FontImportException($"Unknown option '{args[i]}'.");
            }
        }

        TvfFont font = FontTasks.Import(profile.Id, CliPaths.Resolve(input, directory), shape, baseline);
        new FontSession(font, unsaved: true).SaveAs(full);
        output.WriteLine($"{target}: {font.Glyphs.Count} glyphs {font.Width}x{font.Height}, {font.Unicode.Count} Unicode mappings");
        return ExitCode.Success;
    }
}
