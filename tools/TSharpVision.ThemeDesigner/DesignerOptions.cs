using System.Reflection;

namespace TSharpVision.ThemeDesigner;

/// <summary>The command line: an optional file to open and the folder offered for parents, Open and Save As.</summary>
internal sealed record DesignerOptions(string ThemesDirectory, string? OpenPath = null, bool ShowUsage = false,
    string? DefaultSaveDirectory = null, bool ShowVersion = false)
{
    /// <summary>
    /// Where Save As starts: the folder that was asked for, else one of the user's own. Never the copies next to the
    /// designer, which a rebuild replaces.
    /// </summary>
    public string SaveDirectory => DefaultSaveDirectory ?? ThemesDirectory;

    public const string Usage =
        "Usage: svtd [path/to/theme.json] [--themes <directory>]\n"
        + "  --themes   folder offered for parent themes, Open and Save As\n"
        + "             (default: TSHARPVISION_SDLGPU_THEMES_DIR; without it parents come from the themes folder next\n"
        + "             to the designer and Save As starts in Documents/TSharpVision Themes)\n"
        + "  --version  print the version";

    /// <summary>The package version, without the "+commit" that SourceLink appends.</summary>
    public static string ToolVersion =>
        typeof(DesignerOptions).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    /// <exception cref="ArgumentException">An unknown option, a missing value or a second file.</exception>
    public static DesignerOptions Parse(string[] args, string? configuredDirectory, string appBase)
    {
        string? directory = null, file = null;
        bool usage = false, version = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-h" or "--help":
                    usage = true;
                    break;
                case "--version":
                    version = true;
                    break;
                case "--themes":
                    if (++i == args.Length) throw new ArgumentException("--themes needs a directory.");
                    directory = Path.GetFullPath(args[i]);
                    break;
                default:
                    if (args[i].StartsWith('-')) throw new ArgumentException($"Unknown option '{args[i]}'.");
                    if (file != null) throw new ArgumentException("Give one theme.json file.");
                    file = Path.GetFullPath(args[i]);
                    break;
            }
        }
        bool chosen = directory != null || !string.IsNullOrWhiteSpace(configuredDirectory);
        // A relative configured value is relative to the application, as for the driver.
        directory ??= Path.GetFullPath(
            string.IsNullOrWhiteSpace(configuredDirectory) ? "themes" : configuredDirectory.Trim(), appBase);
        return new DesignerOptions(directory, file, usage, chosen ? directory : UserThemesDirectory(), version);
    }

    private static string UserThemesDirectory()
    {
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (documents.Length == 0) documents = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(documents, "TSharpVision Themes");
    }
}
