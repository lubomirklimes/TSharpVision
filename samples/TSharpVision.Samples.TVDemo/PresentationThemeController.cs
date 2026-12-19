using TSharpVision.Drivers;

namespace TSharpVision.Samples.TVDemo;

// TVDemo's theme seam over Core's public, driver-neutral IPresentationThemeService (it replaces the earlier
// SdlDemoThemeController, which reached the SDL GPU driver's internals through InternalsVisibleTo). Compiled into
// TSharpVision.Tests too, which drives it with a fake service.
internal sealed class PresentationThemeController : IDemoThemeController
{
    private readonly IPresentationThemeService _service;

    public PresentationThemeController(IPresentationThemeService service) =>
        _service = service ?? throw new ArgumentNullException(nameof(service));

    /// <summary>A controller when the active driver offers themes (<see cref="TDisplay.PresentationThemes"/>), else null
    /// (no theme menu items).</summary>
    public static IDemoThemeController? TryCreate()
    {
        if (TDisplay.PresentationThemes is not { } service) return null;
        DemoPresentation.Styled = IsStyled(service);
        return new PresentationThemeController(service);
    }

    public IReadOnlyList<DemoThemeInfo> Themes => _service.Themes.Select(Describe).ToArray();
    public string ActiveId => _service.ActiveThemeId;
    public bool CanReload => _service.CanReloadActive;
    public string Status => _service.Status;
    public string? Directory => _service.ThemesDirectory;

    public (bool Ok, string Message) Apply(string id)
    {
        (bool, string) result = Result(_service.Apply(id));
        DemoPresentation.Styled = IsStyled(_service);
        return result;
    }

    private static bool IsStyled(IPresentationThemeService service) =>
        service.Themes.FirstOrDefault(t => t.Id == service.ActiveThemeId) is { Presentation: not PresentationMode.Classic };
    public (bool Ok, string Message) Reload() => Result(_service.ReloadActive());
    public (bool Ok, string Message) Rescan() => Result(_service.Rescan());

    private static (bool, string) Result(PresentationThemeResult r) => (r.Success, r.Message);

    internal static DemoThemeInfo Describe(PresentationThemeInfo t)
    {
        bool classic = t.Presentation == PresentationMode.Classic;
        string source = classic ? "built-in (cell renderer)"
            : t.Source == PresentationThemeSource.BuiltIn ? "built-in" : $"external: {t.FolderName}";
        string detail = t.Errors.Count > 0 ? string.Join("\n", t.Errors.Take(3))
            : t.Warnings.Count > 0 ? string.Join("\n", t.Warnings.Take(3))
            : classic ? "Classic Turbo Vision cells."
            // A theme's own description first (the Windows 3.1, GEM and macOS themes are external data now and
            // keep the text they had as built-ins), then its base.
            : t.Description is { Length: > 0 } description ? description
            : t.BaseThemeId is { } b ? $"Extends {b}."
            : "Modern styled presentation.";
        return new DemoThemeInfo(t.Id, t.Name, source, t.IsValid, detail);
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
