namespace TSharpVision.ThemeDesigner.Dialogs;

/// <summary>
/// Where an import dialog starts: the folder of the last file that was imported, else the theme's own folder, else
/// where Core's file dialog starts by itself. A folder that is gone is passed over. Kept for this run only.
/// </summary>
internal sealed class ImportFolder
{
    private string? _last;

    /// <param name="themeFolder">The open theme's folder, or null for a theme without a file.</param>
    public string? Start(string? themeFolder) =>
        Directory.Exists(_last) ? _last : Directory.Exists(themeFolder) ? themeFolder : null;

    /// <summary>The file was taken into a theme. A refused or cancelled one does not count.</summary>
    public void Used(string file) => _last = Path.GetDirectoryName(file);
}

/// <summary>Fonts and logos seldom come from one folder, so each kind has its own.</summary>
internal sealed class ImportFolders
{
    public ImportFolder Fonts { get; } = new();

    public ImportFolder Logos { get; } = new();
}
