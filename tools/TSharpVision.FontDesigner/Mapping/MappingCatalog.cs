namespace TSharpVision.FontDesigner.Mapping;

/// <summary>A profile file that was found: the profile, or why it cannot be used.</summary>
/// <param name="Path">The file or, when the folder itself cannot be read, the folder.</param>
/// <param name="BuiltIn">It comes from the folder beside the program.</param>
/// <param name="Profile">The profile, or null.</param>
/// <param name="Error">The reason, when there is none.</param>
internal sealed record MappingChoice(string Path, bool BuiltIn, MappingProfile? Profile, string Error = "");

/// <summary>The profiles beside the program and those the user browsed to. The working directory plays no part.</summary>
internal sealed class MappingCatalog
{
    public const string FolderName = "MappingProfiles";

    private const int MostFiles = 256;

    private readonly List<string> _opened = [];

    public string Folder { get; set; } = Path.Combine(AppContext.BaseDirectory, FolderName);

    /// <summary>Every profile, read again so that an edited file is taken as it is now. One bad file costs no other.</summary>
    public List<MappingChoice> Discover()
    {
        var found = new List<MappingChoice>();
        try
        {
            string[] files = [.. Directory.EnumerateFiles(Folder, "*" + MappingProfileReader.Extension)
                .Order(StringComparer.Ordinal).Take(MostFiles)];
            found.AddRange(files.Select(file => Load(file, builtIn: true)));
            if (files.Length == 0)
                found.Add(new MappingChoice(Folder, true, null, "The folder has no profiles. Browse opens a profile from elsewhere."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            found.Add(new MappingChoice(Folder, true, null,
                $"The {FolderName} folder beside the program cannot be read. Browse still opens a file. {ex.Message}"));
        }
        found.AddRange(_opened.Select(file => Load(file, builtIn: false)));
        return found;
    }

    /// <summary>Opens a profile from anywhere. It stays listed as long as the program runs.</summary>
    /// <exception cref="MappingProfileException">Unreadable or invalid.</exception>
    public MappingChoice Open(string path)
    {
        MappingProfile profile = MappingProfileReader.ReadFile(path, Folder);
        string full = Path.GetFullPath(path);
        if (!_opened.Contains(full)) _opened.Add(full);
        return new MappingChoice(full, false, profile);
    }

    private MappingChoice Load(string file, bool builtIn)
    {
        try { return new MappingChoice(file, builtIn, MappingProfileReader.ReadFile(file, Folder)); }
        catch (MappingProfileException ex) { return new MappingChoice(file, builtIn, null, ex.Message); }
    }
}
