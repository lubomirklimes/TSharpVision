using TSharpVision.Drivers;

namespace TSharpVision.Samples.TVDemo;

// TVDemo's theme seam over Core's public, driver-neutral IPresentationThemeService (it replaces the earlier
// SdlDemoThemeController, which reached the SDL GPU driver's internals through InternalsVisibleTo). Compiled into
// TSharpVision.Tests too, which drives it with a fake service.
internal sealed class PresentationThemeController : IDemoThemeController
{
    private readonly IPresentationThemeService _service;
    private (string Id, string Name, string? Folder) _lastGood; // the active theme as it was last listed as valid

    public PresentationThemeController(IPresentationThemeService service)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        Remember();
    }

    /// <summary>A controller when the active driver offers themes (<see cref="TDisplay.PresentationThemes"/>), else null
    /// (no theme menu items).</summary>
    public static IDemoThemeController? TryCreate()
    {
        if (TDisplay.PresentationThemes is not { } service) return null;
        DemoPresentation.Styled = IsStyled(service);
        return new PresentationThemeController(service);
    }

    /// <summary>
    /// The service's themes. The active one stays in the list when its file is invalid or gone: the driver keeps
    /// showing its last good version, and the entry says so. Applying that entry is refused, like any invalid one.
    /// </summary>
    public IReadOnlyList<DemoThemeInfo> Themes
    {
        get
        {
            string active = ActiveEntryId;
            List<DemoThemeInfo> all = [.. _service.Themes.Select(Describe)];
            int at = all.FindIndex(t => t.Id == active);
            if (at < 0)
            {
                string source = _lastGood.Folder is { } folder ? $"external: {folder}" : "external";
                all.Add(new DemoThemeInfo(active, _lastGood.Name, source, false,
                    "Active: its last good version is still shown.\n\nIt is no longer in the themes folder.", _lastGood.Folder));
            }
            else if (!all[at].Valid)
            {
                all[at] = all[at] with
                {
                    Detail = $"Active: the last good version of \"{_lastGood.Name}\" is still shown.\n\nThe file now:\n{all[at].Detail}",
                };
            }
            return all;
        }
    }

    public string ActiveId => _service.ActiveThemeId;

    public string ActiveEntryId
    {
        get
        {
            string id = _service.ActiveThemeId;
            if (_service.Themes.Any(t => t.Id == id) || _lastGood.Folder is not { } folder) return id;
            // A file that cannot be read has lost its id: the driver lists it by its folder.
            return _service.Themes.FirstOrDefault(t => !t.IsValid && t.FolderName == folder)?.Id ?? id;
        }
    }

    private void Remember()
    {
        string id = _service.ActiveThemeId;
        if (_service.Themes.FirstOrDefault(t => t.Id == id && t.IsValid) is { } t) _lastGood = (id, t.Name, t.FolderName);
        else if (_lastGood.Id != id) _lastGood = (id, id, null);
    }

    public bool CanReload => _service.CanReloadActive;
    public string Status => _service.Status;
    public string? Directory => _service.ThemesDirectory;

    public (bool Ok, string Message) Apply(string id)
    {
        (bool Ok, string) result = Result(_service.Apply(id));
        Remember();
        // Only a switch changes it: while the active theme's file is broken the service does not list the theme on screen.
        if (result.Ok) DemoPresentation.Styled = IsStyled(_service);
        return result;
    }

    private static bool IsStyled(IPresentationThemeService service) =>
        service.Themes.FirstOrDefault(t => t.Id == service.ActiveThemeId) is { Presentation: not PresentationMode.Classic };

    public (bool Ok, string Message) Reload() => Remembered(_service.ReloadActive());
    public (bool Ok, string Message) Rescan() => Remembered(_service.Rescan());

    private (bool, string) Remembered(PresentationThemeResult result)
    {
        Remember();
        return Result(result);
    }

    private static (bool, string) Result(PresentationThemeResult r) => (r.Success, r.Message);

    internal static DemoThemeInfo Describe(PresentationThemeInfo t)
    {
        bool classic = t.Presentation == PresentationMode.Classic;
        string source = classic ? "built-in (cell renderer)"
            : t.Source == PresentationThemeSource.BuiltIn ? "built-in" : $"external: {t.FolderName}";
        string detail = t.Errors.Count > 0 ? string.Join("\n", t.Errors)
            : t.Warnings.Count > 0 ? string.Join("\n", t.Warnings) + (t.Description is { Length: > 0 } about ? $"\n\n{about}" : "")
            : classic ? "Classic Turbo Vision cells."
            // A theme's own description first (the Windows 3.1, GEM and macOS themes are external data now and
            // keep the text they had as built-ins), then its base.
            : t.Description is { Length: > 0 } description ? description
            : t.BaseThemeId is { } b ? $"Extends {b}."
            : "Modern styled presentation.";
        return new DemoThemeInfo(t.Id, t.Name, source, t.IsValid, detail, t.FolderName);
    }
}

/// <summary>
/// Whether the active presentation is a styled theme (set by <see cref="PresentationThemeController"/> when it
/// is created and after every Apply; false without a theme service). TVDemo's showcase dialogs with a hand-picked classic
/// look (Calendar's cyan, Puzzle's blue, Calculator's green keys) use it through <see cref="ShowcasePalette.ClassicLook"/>:
/// under a styled theme they use the standard dialog roles instead, so the theme draws them like every other dialog.
/// </summary>
internal static class DemoPresentation
{
    public static bool Styled { get; set; }
}
