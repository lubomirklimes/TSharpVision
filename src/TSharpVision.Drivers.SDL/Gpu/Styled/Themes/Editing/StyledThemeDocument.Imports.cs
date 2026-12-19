using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Themes;

// Imported fonts; And logos. They stay in memory until a save writes the ones the theme
// references, so a cancelled, discarded or failed edit has nothing on disk to clean up. One that only the history
// references stays in memory for undo and redo; equal content is one array.
public sealed partial class StyledThemeDocument
{
    // Theme-relative paths with checked content: imports are plain names in the folder's root. An asset that Save As
    // left behind and only the history references keeps its path.
    private readonly Dictionary<string, byte[]> _imports = new(StringComparer.FromComparison(ThemeFolderSet.PathComparison));

    /// <summary>
    /// Reads a <c>.ttf</c>, <c>.otf</c>, <c>.ttc</c> or <c>.tvf</c> file to be copied into the theme, and returns the theme-relative
    /// reference to set with <see cref="SetProperty"/>. Nothing is written until <see cref="Save"/> or
    /// <see cref="SaveAs"/>, which copy the imports the theme references. The source file is only read.
    /// </summary>
    /// <remarks>
    /// The file name is kept where it is a safe one (its extension in lower case). Equal content reuses the file;
    /// different content never replaces one: the import becomes <c>name-2.ttf</c>, <c>name-3.ttf</c> and so on. A file
    /// that is already inside the theme's folder is referenced where it is.
    /// </remarks>
    /// <param name="sourcePath">The font file.</param>
    /// <exception cref="StyledThemeDocumentException">
    /// Unreadable, a link, larger than the runtime's font limit, or not a TrueType/OpenType font or valid TVF.
    /// </exception>
    public string ImportFont(string sourcePath) => Import(sourcePath, ThemeFiles.ReadFont, "font");

    /// <summary>
    /// Reads a <c>.png</c> file to be copied into the theme as its logo, and returns the theme-relative path to set on
    /// <c>assets.logo.path</c>. It is checked by the runtime's decoder (8-bit, not interlaced, at most 1 MiB and
    /// 1024 x 1024). Naming, saving and discarding are as for <see cref="ImportFont"/>.
    /// </summary>
    /// <param name="sourcePath">The image file.</param>
    /// <exception cref="StyledThemeDocumentException">Unreadable, a link, too large, or not an image the runtime reads.</exception>
    public string ImportLogo(string sourcePath) => Import(sourcePath, ThemeFiles.ReadLogo, "logo");

    private string Import(string sourcePath, Func<string, byte[]> read, string fallbackName)
    {
        ArgumentNullException.ThrowIfNull(sourcePath);
        string source;
        try { source = Path.GetFullPath(sourcePath); }
        catch (Exception ex) when (ThemeFiles.IsFailure(ex))
        {
            throw new StyledThemeDocumentException($"'{sourcePath}' is not a valid file path");
        }
        byte[] bytes = read(source);

        try
        {
            string[] existing = [];
            if (_file != null)
            {
                string folder = Path.GetFullPath(Folder);
                if (source.StartsWith(folder + Path.DirectorySeparatorChar, ThemeFolderSet.PathComparison))
                {
                    string inside = Path.GetRelativePath(folder, source).Replace('\\', '/');
                    if (!_imports.ContainsKey(inside) && StyledThemePaths.TryResolveAsset(folder, inside, out _, out _))
                        return inside;
                }
                existing = System.IO.Directory.GetFileSystemEntries(folder);
            }

            // Names collide without regard to case: a theme folder moves between operating systems.
            (string stem, string extension) = ThemeFiles.SafeName(Path.GetFileName(source), fallbackName);
            for (int n = 1; ; n++)
            {
                string name = n == 1 ? stem + extension : $"{stem}-{n}{extension}";
                if (_imports.Keys.FirstOrDefault(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } staged)
                {
                    if (_imports[staged].AsSpan().SequenceEqual(bytes)) return staged;
                    continue;
                }
                if (existing.FirstOrDefault(e => Path.GetFileName(e).Equals(name, StringComparison.OrdinalIgnoreCase)) is { } there)
                {
                    if (ThemeFiles.Holds(there, bytes)) return Path.GetFileName(there);
                    continue;
                }
                Stage(name, bytes);
                return name;
            }
        }
        catch (Exception ex) when (ThemeFiles.IsFailure(ex))
        {
            throw new StyledThemeDocumentException($"cannot import '{source}': {ThemeFiles.Describe(ex)}");
        }
    }

    /// <summary>
    /// Forgets the imports that neither the theme nor its undo and redo history references, as after a cancelled edit.
    /// No disk write.
    /// </summary>
    public void DiscardUnusedImports()
    {
        if (_imports.Count == 0) return;
        foreach (string unused in _imports.Keys.Where(name => !InUse(name)).ToArray()) _imports.Remove(unused);
        _evaluation = null;
    }

    internal IReadOnlyDictionary<string, byte[]> StagedImports => _imports;

    private bool HasImportToSave => _imports.Count > 0 && _imports.Keys.Any(name => References(_state, name));

    private List<(string Name, byte[] Bytes)> ImportsToSave(ThemeEditState state) =>
        _imports.Where(i => References(state, i.Key)).Select(i => (i.Key, i.Value)).ToList();

    private static bool References(ThemeEditState state, string name) =>
        ReferencedFiles(state).Any(file => file.Equals(name, ThemeFolderSet.PathComparison));

    private static IEnumerable<string> ReferencedFiles(ThemeEditState state)
    {
        if (state.Properties.Count == 0) yield break;
        if (state.Properties.GetValueOrDefault(StyledThemeProperties.LogoPath.Key) is { } logo) yield return logo.AssetPath;
        foreach (StyledFontSpec key in StyledThemeProperties.Fonts)
            if (state.Properties.GetValueOrDefault(key.Key) is { } value)
                foreach (string font in value.Fonts)
                    if (font != "cell" && !font.StartsWith("system:", StringComparison.Ordinal))
                        yield return font;
    }

    private void Stage(string name, byte[] bytes)
    {
        _imports[name] = _imports.Values.FirstOrDefault(held => held.AsSpan().SequenceEqual(bytes)) ?? bytes;
        _evaluation = null;
    }

    // Before Save As leaves a folder: the files there that only undo or redo would need again.
    private List<(string Name, byte[] Bytes)> ReadHistoryAssets()
    {
        var found = new List<(string Name, byte[] Bytes)>();
        if (_file == null) return found;
        foreach (string name in History.SelectMany(ReferencedFiles).Distinct(StringComparer.Ordinal))
        {
            if (_imports.ContainsKey(name) || !StyledThemePaths.TryResolveAsset(Folder, name, out string full, out _)) continue;
            try
            {
                found.Add((name, StyledThemePaths.IsFontExtension(name) ? ThemeFiles.ReadFont(full) : ThemeFiles.ReadLogo(full)));
            }
            // A file the runtime would refuse: undoing to it shows that as an error, as it would without Save As.
            catch (StyledThemeDocumentException) { }
        }
        return found;
    }

    // A font of the evaluated theme, where Save will put it: staged content, else the file.
    private byte[] ReadEditedFont(string path) => StagedFont(path) ?? File.ReadAllBytes(path);

    private byte[]? StagedFont(string path) =>
        _imports.Count == 0 ? null : _imports.FirstOrDefault(i => Path.GetFullPath(Path.Combine(Folder, i.Key))
            .Equals(Path.GetFullPath(path), ThemeFolderSet.PathComparison)).Value;
}
