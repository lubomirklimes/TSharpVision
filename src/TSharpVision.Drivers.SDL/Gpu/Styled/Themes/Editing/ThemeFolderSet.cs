using TSharpVision.Drivers.SDL.Gpu.Styled;

#pragma warning disable TSVTHEME001 // The experimental document's own internal helpers.

namespace TSharpVision.Drivers.SDL.Themes;

/// <summary>
/// One read of a themes directory as the runtime discovers it, so that a document validates against what the driver
/// would see without reading the disk again on every edit.
/// </summary>
internal sealed class ThemeFolderSet
{
    internal static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly IReadOnlyList<string> _notes;
    private StyledThemeLoadResult[]? _cachedOthers;
    private string? _cachedOwn;
    private StyledThemeCatalog? _othersCatalog;

    private ThemeFolderSet(string? directory, IReadOnlyList<StyledThemeLoadResult> results, IReadOnlyList<string> notes)
    {
        Directory = directory;
        Results = results;
        _notes = notes;
        Catalog = StyledThemeCatalog.Build(results, directory, notes);
    }

    public string? Directory { get; }

    public IReadOnlyList<StyledThemeLoadResult> Results { get; }

    public StyledThemeCatalog Catalog { get; }

    public static ThemeFolderSet Read(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return new ThemeFolderSet(null, [], []);
        string full;
        try { full = Path.GetFullPath(directory); }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            throw new StyledThemeDocumentException($"'{directory}' is not a valid folder path");
        }
        var notes = new List<string>();
        List<StyledThemeLoadResult> results = StyledThemeCatalog.Scan(full, notes);
        return new ThemeFolderSet(full, results, notes);
    }

    /// <summary>The folders except <paramref name="own"/> (the document's, which the document replaces).</summary>
    public StyledThemeLoadResult[] Others(string? own)
    {
        if (_cachedOthers != null && _cachedOwn == own) return _cachedOthers;
        _cachedOwn = own;
        _othersCatalog = null;
        return _cachedOthers = own == null
            ? [.. Results]
            : Results.Where(r => !r.FolderName.Equals(own, PathComparison)).ToArray();
    }

    /// <summary>The resolved catalog of <see cref="Others"/>: where the document's parent comes from.</summary>
    public StyledThemeCatalog CatalogWithout(StyledThemeLoadResult[] others) =>
        _othersCatalog ??= StyledThemeCatalog.Build(others, Directory, _notes);

    /// <summary>Whether discovery reads the folder <paramref name="name"/> (not hidden, within the folder limit).</summary>
    public bool Contains(string name) => Results.Any(r => r.FolderName.Equals(name, PathComparison));
}
