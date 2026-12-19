using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers;

namespace TSharpVision.Drivers.SDL.Gpu;

// Data-driven themes (internal POC seam; a supported public API needs owner review). The driver owns one
// StyledThemeManager, created on first use: classic mode with no external theme configured never reads the disk.
// Applying a theme swaps one immutable StyledTheme reference (SetStyledTheme); the renderer pins it with the next scene,
// so no TView is redrawn and the cell buffer, focus, selection, values, scroll positions and z-order stay as they are.
// There is no file watcher of any kind: the themes directory is read at first use, on Rescan and on Reload only.
// The public, driver-neutral face of the manager is Core's IPresentationThemeService, implemented explicitly
// below (no new public members on the driver), so applications and TVDemo need no access to SDL internals.
public partial class SDLGpuDriver : IPresentationThemeService
{
    private StyledThemeManager? _themeManager;
    private string? _themesDirectory;

    /// <summary>
    /// The runtime theme manager of this driver (UI thread). Lists classic, the built-in modern themes and the external
    /// themes of the configured directory; <see cref="StyledThemeManager.Apply"/> switches at runtime and
    /// <see cref="StyledThemeManager.ReloadActive"/> reloads the active external theme on explicit request.
    /// </summary>
    internal StyledThemeManager Themes =>
        _themeManager ??= new StyledThemeManager(new ThemeTarget(this), ThemesDirectoryPath,
            activeId: _styledTheme?.Id ?? "classic", activeTheme: _styledTheme);

    /// <summary>
    /// The absolute themes directory: set from the driver's options at <c>Initialize</c> (<c>[sdl] themesDirectory</c> or
    /// <c>TSHARPVISION_SDLGPU_THEMES_DIR</c>), else <c>themes</c> under the application base directory.
    /// </summary>
    internal string ThemesDirectoryPath =>
        _themesDirectory ??= StyledThemeCatalog.ResolveDirectory(Environment.GetEnvironmentVariable(SDLGpuOptions.ThemesDirectoryVariable));

    /// <summary>
    /// Why a styled theme cannot take effect now (null when it can): no GPU renderer, the CPU-compositing fallback (no
    /// shader pipeline), or styled resources that failed to build. Never fatal: classic cells are shown.
    /// </summary>
    internal string? StyledThemeUnavailableReason =>
        _gpuRenderer == null ? "the SDL GPU renderer is not running"
        : !_gpuRenderer.ShaderPipelineActive ? "this GPU backend has no shader pipeline (CPU compositing): classic cells are shown"
        : _gpuRenderer.StyledUnavailableReason is { } why ? $"styled rendering failed ({why}): classic cells are shown"
        : null;

    // Initialize: the built-in, or the external theme named by the configured style (resolved from the themes
    // directory); an unknown or invalid one is reported and classic is kept.
    private StyledTheme? ResolveConfiguredStyle(SDLGpuOptions options)
    {
        _themesDirectory ??= StyledThemeCatalog.ResolveDirectory(options.ThemesDirectory);
        if (options.Style != null || !options.StyleNamesExternalTheme) return options.Style;
        string id = options.StyleId!.Trim();
        StyledThemeEntry? entry = Themes.Catalog.Find(id);
        if (entry is { IsValid: true, Theme: { } theme }) return theme;
        Console.Error.WriteLine(entry == null
            ? $"[SDLGpu] Unknown style '{id}'; using classic. Supported: classic, modern-light, modern-dark, or an external theme id."
            : $"[SDLGpu] Theme '{id}' is invalid ({entry.Errors.FirstOrDefault()}); using classic.");
        return null;
    }

    // ── IPresentationThemeService (explicit; delegates to the internal StyledThemeManager) ──────────

    IReadOnlyList<PresentationThemeInfo> IPresentationThemeService.Themes
    {
        get
        {
            StyledThemeCatalog catalog = Themes.Catalog;
            if (!ReferenceEquals(catalog, _publicThemesOf))
            {
                _publicThemes = catalog.Entries.Select(Describe).ToArray();
                _publicThemesOf = catalog;
            }
            return _publicThemes!;
        }
    }

    private StyledThemeCatalog? _publicThemesOf;
    private PresentationThemeInfo[]? _publicThemes;

    string IPresentationThemeService.ActiveThemeId => Themes.ActiveId;

    bool IPresentationThemeService.CanReloadActive => Themes.CanReload;

    string? IPresentationThemeService.ThemesDirectory => Themes.Directory;

    string IPresentationThemeService.Status => Themes.Status;

    PresentationThemeResult IPresentationThemeService.Apply(string themeId)
    {
        ArgumentNullException.ThrowIfNull(themeId);
        if (!_attached) return NotRunning();
        return Public(Themes.Apply(themeId));
    }

    PresentationThemeResult IPresentationThemeService.ReloadActive() =>
        !_attached ? NotRunning() : Public(Themes.ReloadActive());

    PresentationThemeResult IPresentationThemeService.Rescan() => Public(Themes.Rescan());

    // Before Initialize or after Shutdown there is no window to present on: refuse, change nothing.
    private static PresentationThemeResult NotRunning() =>
        new(false, "The SDL GPU driver is not running; the theme was not changed.");

    private static PresentationThemeResult Public(StyledThemeResult r) => new(r.Success, r.Message);

    internal static PresentationThemeInfo Describe(StyledThemeEntry e) => new(
        e.Id, e.Name, e.IsClassic ? PresentationMode.Classic : PresentationMode.Styled,
        e.Source == StyledThemeSource.External ? PresentationThemeSource.External : PresentationThemeSource.BuiltIn,
        e.IsValid, e.Theme?.Description, e.Theme?.BaseId, e.FolderName, e.Errors, e.Warnings);

    private sealed class ThemeTarget(SDLGpuDriver driver) : IStyledThemeTarget
    {
        public void SetTheme(StyledTheme? theme)
        {
            driver.SetStyledTheme(theme);
            if (theme != null && driver.StyledThemeUnavailableReason == null && driver._diagnosticsEnabled)
                Console.Error.WriteLine($"[SDLGpu] Theme '{theme.Id}' applied.");
        }

        public string? UnavailableReason => driver.StyledThemeUnavailableReason;
    }
}
