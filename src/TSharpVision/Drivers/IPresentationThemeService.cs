namespace TSharpVision.Drivers;

/// <summary>How a theme presents the application's views.</summary>
public enum PresentationMode
{
    /// <summary>The classic character-cell presentation (Turbo Vision cells and palettes, no styled drawing).</summary>
    Classic,
    /// <summary>A styled presentation drawn by the driver over the same views (shapes, fonts, decoration).</summary>
    Styled,
}

/// <summary>Where a theme comes from.</summary>
public enum PresentationThemeSource
{
    /// <summary>Built into the driver.</summary>
    BuiltIn,
    /// <summary>A data folder in the driver's themes directory (for example <c>themes/&lt;folder&gt;/theme.json</c>).</summary>
    External,
}

/// <summary>One selectable theme as an <see cref="IPresentationThemeService"/> lists it. Immutable.</summary>
public sealed class PresentationThemeInfo
{
    /// <summary>Describes a theme.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="id"/> or <paramref name="name"/> is null.</exception>
    public PresentationThemeInfo(string id, string name, PresentationMode presentation, PresentationThemeSource source,
        bool isValid, string? description = null, string? baseThemeId = null, string? folderName = null,
        IReadOnlyList<string>? errors = null, IReadOnlyList<string>? warnings = null)
    {
        Id = id ?? throw new ArgumentNullException(nameof(id));
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Presentation = presentation;
        Source = source;
        IsValid = isValid;
        Description = description ?? "";
        BaseThemeId = baseThemeId;
        FolderName = folderName;
        Errors = errors is null ? [] : [.. errors];
        Warnings = warnings is null ? [] : [.. warnings];
    }

    /// <summary>The id <see cref="IPresentationThemeService.Apply"/> takes (stable; the configuration value).</summary>
    public string Id { get; }

    /// <summary>The display name.</summary>
    public string Name { get; }

    /// <summary>Classic cells or a styled presentation.</summary>
    public PresentationMode Presentation { get; }

    /// <summary>Built in or external.</summary>
    public PresentationThemeSource Source { get; }

    /// <summary>False when the theme failed validation (<see cref="Errors"/> says why); it cannot be applied.</summary>
    public bool IsValid { get; }

    /// <summary>A short description, or empty.</summary>
    public string Description { get; }

    /// <summary>The theme this one extends (external themes), or null.</summary>
    public string? BaseThemeId { get; }

    /// <summary>The folder an external theme was read from, or null.</summary>
    public string? FolderName { get; }

    /// <summary>Validation errors (empty for a valid theme).</summary>
    public IReadOnlyList<string> Errors { get; }

    /// <summary>Non-fatal findings, such as low contrast (the theme still applies).</summary>
    public IReadOnlyList<string> Warnings { get; }
}

/// <summary>The outcome of an <see cref="IPresentationThemeService"/> operation: success and a message for the user.</summary>
public readonly struct PresentationThemeResult
{
    /// <summary>Creates a result.</summary>
    public PresentationThemeResult(bool success, string message)
    {
        Success = success;
        _message = message;
    }

    private readonly string? _message;

    /// <summary>True when the operation did what was asked; false when it was refused and nothing changed.</summary>
    public bool Success { get; }

    /// <summary>A one-line, user-facing description of the outcome (also when it failed: why); empty for a default value.</summary>
    public string Message => _message ?? "";
}

/// <summary>
/// Optional presentation-theme capability of a screen driver: list the themes the active driver can present, apply one
/// at run time, reload the active external theme, and rescan the themes directory.
/// </summary>
/// <remarks>
/// <para>Discover it with <see cref="TDisplay.PresentationThemes"/> (or <c>TDisplay.driver as IPresentationThemeService</c>);
/// it is null on drivers without themes (the console, terminal and null drivers, the SDL renderer driver), and a driver
/// decorator hides it unless it forwards it. Do not cache it across a driver change: it belongs to the driver instance.</para>
/// <para>A theme changes only how the driver presents the views. Views, the cell buffer, focus, selection, values,
/// scroll positions, window order, application palettes, the physical palette and the display effect are not
/// touched; no view is recreated or redrawn.</para>
/// <para>Every operation is explicit: nothing watches the themes directory, polls or reloads by itself. A failed
/// <see cref="Apply"/> or <see cref="ReloadActive"/> keeps the last good theme active and reports why in its result.
/// UI thread only (between events), never concurrently with drawing.</para>
/// <para>Applications use this interface and drivers implement it. What a theme file contains is not part of it.</para>
/// </remarks>
public interface IPresentationThemeService
{
    /// <summary>The selectable themes: the classic presentation first, then built-ins, then external themes (invalid ones
    /// included, with their errors). Reflects the last scan; <see cref="Rescan"/> refreshes it.</summary>
    IReadOnlyList<PresentationThemeInfo> Themes { get; }

    /// <summary>The id of the theme in effect.</summary>
    string ActiveThemeId { get; }

    /// <summary>True when <see cref="ReloadActive"/> is meaningful (the active theme is external).</summary>
    bool CanReloadActive { get; }

    /// <summary>The absolute themes directory, or null when the driver reads none.</summary>
    string? ThemesDirectory { get; }

    /// <summary>The message of the last operation (or the active theme's name before any).</summary>
    string Status { get; }

    /// <summary>Switches to theme <paramref name="themeId"/> (an id of <see cref="Themes"/>, or an alias the driver
    /// accepts). Unknown or invalid ids, or a driver that is not running, fail and change nothing.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="themeId"/> is null.</exception>
    PresentationThemeResult Apply(string themeId);

    /// <summary>Re-reads the active external theme from disk and applies it when it is still valid; otherwise fails and
    /// keeps the last good version.</summary>
    PresentationThemeResult ReloadActive();

    /// <summary>Re-reads the themes directory (new, changed or removed folders). The active theme does not change.</summary>
    PresentationThemeResult Rescan();
}
