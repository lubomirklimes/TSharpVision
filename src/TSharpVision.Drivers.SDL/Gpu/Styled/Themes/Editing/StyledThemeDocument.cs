using System.Diagnostics.CodeAnalysis;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Themes;

/// <summary>
/// One schema-v1 <c>theme.json</c> being edited, with undo and redo: its metadata and its colour, metric, decoration,
/// typography and logo overrides over a parent theme, validated by the SDL GPU driver's own theme loader. It is what a
/// theme editor needs, and nothing of the renderer.
/// </summary>
/// <remarks>
/// <para>Experimental. UI thread only. The document owns no handle, thread or watcher, and touches the disk only in
/// <see cref="Open"/>, <see cref="Create"/>, <see cref="ListBaseThemes"/>, <see cref="Save"/>, <see cref="SaveAs"/>,
/// <see cref="GetMissingBaseThemes"/>, <see cref="ReadSavedFiles"/>, <see cref="ImportFont"/> and
/// <see cref="ImportLogo"/> and <see cref="CreateSnapshot"/> (read only), plus the referenced assets while validating.
/// It never applies a theme: <see cref="IPresentationThemeService"/> does that.</para>
/// <para>An operation that throws <see cref="StyledThemeDocumentException"/> leaves the document as it was. Everything
/// the document does not edit (<c>$schema</c>, untouched keys) is written back as it was read.</para>
/// </remarks>
[Experimental(DiagnosticId)]
public sealed partial class StyledThemeDocument
{
    internal const string DiagnosticId = "TSVTHEME001";

    private static readonly IReadOnlyList<string> s_colorKeys =
        Array.AsReadOnly(ThemeColorKeys.All.Select(k => k.Key).ToArray());

    private ThemeDocumentJson _json;
    private ThemeEditState _state;
    private string? _file;
    private byte[]? _savedBytes;
    private ThemeFolderSet _folders;
    private Evaluation? _evaluation;
    // Never created. Unique, so that nothing another process left in the temp folder can answer a relative font path.
    private readonly string _unsavedFolder = Path.Combine(Path.GetTempPath(), $".unsaved-tsharpvision-theme-{Guid.NewGuid():N}");

    private StyledThemeDocument(ThemeDocumentJson json, string? file, byte[]? savedBytes, ThemeFolderSet folders)
    {
        _json = json;
        _state = json.Saved;
        _file = file;
        _savedBytes = savedBytes;
        _folders = folders;
    }

    /// <summary>
    /// Every editable colour key, in table order: <c>colors.&lt;token&gt;</c>, then <c>cellPalette.&lt;name&gt;</c>
    /// for the 16 cell colours.
    /// </summary>
    public static IReadOnlyList<string> ColorKeys => s_colorKeys;

    /// <summary>
    /// The themes a document may extend: the built-in styled themes, then the folders of
    /// <paramref name="themesDirectory"/> (invalid ones included, with their errors).
    /// </summary>
    /// <param name="themesDirectory">A themes directory, or null for the built-in themes only.</param>
    public static IReadOnlyList<PresentationThemeInfo> ListBaseThemes(string? themesDirectory) =>
        ThemeFolderSet.Read(themesDirectory).Catalog.Entries.Where(e => !e.IsClassic).Select(SDLGpuDriver.Describe).ToArray();

    /// <summary>Starts an unsaved theme that inherits every value from <paramref name="baseThemeId"/>.</summary>
    /// <param name="id">The new theme's id.</param>
    /// <param name="name">Its display name.</param>
    /// <param name="description">An optional description (empty for none).</param>
    /// <param name="baseThemeId">A built-in id, or the id of a theme in <paramref name="baseThemesDirectory"/>.</param>
    /// <param name="baseThemesDirectory">Where external parents are resolved, or null for built-in parents only.</param>
    /// <exception cref="StyledThemeDocumentException">The metadata or the parent is invalid.</exception>
    public static StyledThemeDocument Create(string id, string name, string description, string baseThemeId, string? baseThemesDirectory)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(description);
        ArgumentNullException.ThrowIfNull(baseThemeId);
        string parent = StyledTheme.FromId(baseThemeId)?.Id ?? baseThemeId;
        var document = new StyledThemeDocument(ThemeDocumentJson.Create(id, name, description, parent),
            file: null, savedBytes: null, ThemeFolderSet.Read(baseThemesDirectory));
        Evaluation evaluation = document.Current;
        if (evaluation.Errors.Count > 0) throw new StyledThemeDocumentException([.. evaluation.Errors]);
        return document;
    }

    /// <summary>The theme id (change it with <see cref="SetId"/> before the first save, else with <see cref="SaveAs"/>).</summary>
    public string Id => _state.Id;

    /// <summary>The display name. An invalid value is kept and reported by <see cref="Errors"/>.</summary>
    public string Name
    {
        get => _state.Name;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            Change(_state with { Name = value });
        }
    }

    /// <summary>The description (empty for none; never inherited). An invalid value is reported by <see cref="Errors"/>.</summary>
    public string Description
    {
        get => _state.Description;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            Change(_state with { Description = value });
        }
    }

    /// <summary>The id of the theme this one extends.</summary>
    public string BaseThemeId => _state.BaseTheme;

    /// <summary>The absolute <c>theme.json</c> path, or null before the first save.</summary>
    public string? FilePath => _file;

    /// <summary>The directory parents are resolved in: the saved theme's own, or the one given to <see cref="Create"/>.</summary>
    public string? ThemesDirectory => _folders.Directory;

    /// <summary>
    /// True when there is something to save: an unsaved new theme, a difference from the file as read, or a referenced
    /// import that is not in the theme's folder yet.
    /// </summary>
    public bool IsDirty => _file == null || !_state.SameAs(_json.Saved) || HasImportToSave;

    /// <summary>What blocks saving (empty when the document is valid).</summary>
    public IReadOnlyList<string> Errors => Current.Errors;

    /// <summary>
    /// What does not block saving: what the runtime warns about when it loads the theme (a font that is not installed,
    /// the main low-contrast pairs, typography combinations that cannot behave as asked) and lost comments.
    /// <see cref="GetContrast"/> has every pair. An entry that starts with <c>note: </c> describes intended or harmless
    /// behaviour (for example an inherited value that has no effect here) rather than a problem.
    /// </summary>
    public IReadOnlyList<string> Warnings => Current.Warnings;

    /// <summary>
    /// Measures the colour pairs the renderer draws with this theme's styles, over the resolved theme with its unsaved
    /// edits, in a fixed order. Pairs that reach their minimum are included.
    /// </summary>
    /// <returns>The pairs, or null while the theme does not resolve (see <see cref="Errors"/>).</returns>
    public IReadOnlyList<StyledThemeContrast>? GetContrast()
    {
        if (Current.Theme is not { } theme) return null;
        return StyledContrastRules.All.Where(rule => rule.IsDrawnBy(theme))
            .Select(rule => new StyledThemeContrast(rule.UsageIn(theme), rule.Ink, rule.Background, rule.Ratio(theme), rule.Minimum, rule.Advisory))
            .ToArray();
    }

    /// <summary>Sets the id of a theme that was never saved. An invalid value is reported by <see cref="Errors"/>.</summary>
    /// <exception cref="StyledThemeDocumentException">The theme is saved (use <see cref="SaveAs"/>).</exception>
    public void SetId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (_file != null)
            throw new StyledThemeDocumentException("the id of a saved theme is fixed, because other themes may extend it; use Save As");
        Change(_state with { Id = id });
    }

    /// <summary>Extends another theme of <see cref="ThemesDirectory"/> or a built-in. The explicit overrides stay.</summary>
    /// <exception cref="StyledThemeDocumentException">The parent is missing, invalid or would form a cycle.</exception>
    public void SetBaseTheme(string baseThemeId)
    {
        ArgumentNullException.ThrowIfNull(baseThemeId);
        ThemeEditState next = _state with { BaseTheme = StyledTheme.FromId(baseThemeId)?.Id ?? baseThemeId };
        Evaluation evaluation = Evaluate(next, _folders);
        if (evaluation.Parent == null || evaluation.ResolutionError != null)
            throw new StyledThemeDocumentException(evaluation.ResolutionError
                ?? evaluation.Errors.FirstOrDefault() ?? $"'{baseThemeId}' cannot be a base theme");
        Change(next);
    }

    /// <summary>The colour in effect (override or inherited) as <c>#RRGGBB</c> or <c>#RRGGBBAA</c>; null when nothing resolves.</summary>
    /// <exception cref="ArgumentException"><paramref name="key"/> is not one of <see cref="ColorKeys"/>.</exception>
    public string? GetColor(string key)
    {
        ThemeColorKey k = ThemeColorKeys.Require(key);
        return _state.Overrides.TryGetValue(key, out string? text) && k.TryParse(text, out uint rgba)
            ? k.Format(rgba)
            : GetInheritedColor(key);
    }

    /// <summary>The parent's colour, or null when the parent does not resolve.</summary>
    /// <exception cref="ArgumentException"><paramref name="key"/> is not one of <see cref="ColorKeys"/>.</exception>
    public string? GetInheritedColor(string key)
    {
        ThemeColorKey k = ThemeColorKeys.Require(key);
        return Current.Parent is { } parent ? k.Format(k.Get(parent)) : null;
    }

    /// <summary>True when this theme sets the colour itself, also when it equals the parent's.</summary>
    /// <exception cref="ArgumentException"><paramref name="key"/> is not one of <see cref="ColorKeys"/>.</exception>
    public bool IsOverridden(string key)
    {
        ThemeColorKeys.Require(key);
        return _state.Overrides.ContainsKey(key);
    }

    /// <summary>True when the entry differs from the saved file (or, before the first save, from inheriting).</summary>
    /// <exception cref="ArgumentException"><paramref name="key"/> is not one of <see cref="ColorKeys"/>.</exception>
    public bool IsEdited(string key)
    {
        ThemeColorKeys.Require(key);
        return _state.Overrides.GetValueOrDefault(key) != _json.Saved.Overrides.GetValueOrDefault(key);
    }

    /// <summary>
    /// Overrides one colour. An override the file already has stays explicit, even at the parent's value; an edit that
    /// returns an inherited entry to the parent's value leaves no override.
    /// </summary>
    /// <param name="key">One of <see cref="ColorKeys"/>.</param>
    /// <param name="value"><c>#RRGGBB</c>, or <c>#RRGGBBAA</c> for <c>colors</c> keys; not trimmed or repaired.</param>
    /// <returns>False, changing nothing, when the value is not such a colour.</returns>
    /// <exception cref="ArgumentException"><paramref name="key"/> is not one of <see cref="ColorKeys"/>.</exception>
    public bool SetColor(string key, string value)
    {
        ThemeColorKey k = ThemeColorKeys.Require(key);
        if (!k.TryParse(value, out uint rgba)) return false;

        string? next;
        if (_json.Saved.Overrides.TryGetValue(key, out string? saved))
            next = k.TryParse(saved, out uint before) && before == rgba ? saved : k.Format(rgba); // same colour: the file's own spelling
        else
            next = GetInheritedColor(key) == k.Format(rgba) ? null : k.Format(rgba);
        SetOverride(key, next);
        return true;
    }

    /// <summary>Removes this theme's override, so that the colour is inherited.</summary>
    /// <exception cref="ArgumentException"><paramref name="key"/> is not one of <see cref="ColorKeys"/>.</exception>
    public void ResetColor(string key)
    {
        ThemeColorKeys.Require(key);
        SetOverride(key, null);
    }

    /// <summary>
    /// Discards the edits and imports since the file was read or saved (or since <see cref="Create"/>) and starts a new
    /// undo history, so that nothing discarded can come back. No disk write.
    /// </summary>
    public void Revert()
    {
        ClearHistory();
        _imports.Clear();
        Restore(_json.Saved);
    }

    private void SetOverride(string key, string? value)
    {
        if (_state.Overrides.GetValueOrDefault(key) == value) return;
        var overrides = new Dictionary<string, string>(_state.Overrides, StringComparer.Ordinal);
        if (value == null) overrides.Remove(key);
        else overrides[key] = value;
        Change(_state with { Overrides = overrides });
    }

    // An edit: one step, or part of the open one.
    private void Change(ThemeEditState next)
    {
        if (next.SameAs(_state)) return;
        ThemeEditState before = _state;
        Restore(next);
        if (_editStart is { } start) _openChange = !start.SameAs(next);
        else Record(before);
    }

    // Not an edit: undo, redo, revert and what a save wrote.
    private void Restore(ThemeEditState state)
    {
        _state = state;
        _evaluation = null;
    }

    // ── Validation: the runtime loader and catalog over the bytes a save would write ─────────────────────────────

    private sealed record Evaluation(byte[] Bytes, StyledThemeDefinition? Definition, StyledTheme? Theme, StyledTheme? Parent,
        string? ResolutionError, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings);

    private Evaluation Current => _evaluation ??= Evaluate(_state, _folders);

    // The theme folder; before the first save a path that does not exist (a new document has no assets).
    private string Folder => _file != null ? Path.GetDirectoryName(_file)! : _unsavedFolder;

    // The folder the document replaces while resolving; null before the first save.
    private string? OwnFolder => _file == null ? null : Path.GetFileName(Folder);

    private Evaluation Evaluate(ThemeEditState state, ThemeFolderSet folders, bool uniqueId = true)
    {
        byte[] bytes = _json.Write(state);
        StyledThemeLoadResult own = StyledThemeLoader.Load(Folder, bytes, _imports);
        StyledThemeLoadResult[] others = folders.Others(OwnFolder);
        StyledTheme? parent = folders.CatalogWithout(others).Find(state.BaseTheme)?.Theme;

        var errors = own.Errors.Select(Qualify).ToList();
        var warnings = new List<string>();
        StyledTheme? theme = null;
        string? resolutionError = null;
        if (own.IsValid)
        {
            // The document first: it stands for its own file, and it wins a duplicate id while resolving.
            StyledThemeCatalog catalog = StyledThemeCatalog.Build([own, .. others], folders.Directory, []);
            StyledThemeEntry entry = catalog.Entries.First(e => e.Id == own.Definition!.Id && e.FolderName == own.FolderName);
            if (entry.IsValid)
            {
                theme = entry.Theme;
                warnings.AddRange(entry.Warnings);
                // Typography notes (TV20-R2b) are listed after the warnings, marked so that an editor shows them as notes.
                warnings.AddRange(entry.Notes.Select(note => StyledTypographyDiagnostics.NotePrefix + note));
            }
            else
            {
                resolutionError = entry.Errors[0];
                errors.Add(resolutionError);
            }
            if (uniqueId && others.FirstOrDefault(o => o.Definition?.Id == state.Id) is { } twin)
                errors.Add($"duplicate id '{state.Id}' (already defined in folder '{twin.FolderName}')");
        }
        if (_json.HasComments) warnings.Add("the file has JSON comments; saving a change removes them");
        return new Evaluation(bytes, own.Definition, theme, parent, resolutionError, errors, warnings);
    }
}
