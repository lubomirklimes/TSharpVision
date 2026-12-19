using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-4 Checkpoint D: the SDL GPU driver's public <see cref="IPresentationThemeService"/> (device-free): it lists the
/// classic presentation, every built-in and the external themes of its directory (inherited and invalid ones too),
/// applies, reloads and rescans only on request, keeps the last good theme after a failed request, refuses while the
/// driver is not running, and is found through <see cref="TDisplay.PresentationThemes"/> only while it is the driver.
/// </summary>
[Collection("SDL initialization")]
public sealed class PresentationThemeServiceTests
{
    private sealed class Scope : IDisposable
    {
        private readonly string? _savedDir = Environment.GetEnvironmentVariable(SDLGpuOptions.ThemesDirectoryVariable);
        private readonly IDriver? _savedDriver = TDisplay.driver;
        public readonly ThemeTestFiles Files = new();
        public readonly SDLGpuDriver Driver;

        public Scope(bool attach = true)
        {
            Files.Theme("acme", ThemeTestFiles.Json("acme", extra: """ "colors": { "accent": "#111111" } """, name: "ACME"));
            Files.Theme("acme-dark", ThemeTestFiles.Json("acme-dark", baseTheme: "acme", name: "ACME Dark"));
            // TV20e-7: the macOS themes are optional data: this app deploys them (they are no longer built in).
            Files.Install("fixture-lights");
            Files.Install("fixture-lights-dark");
            Files.Theme("broken", """{ "schemaVersion": 1, "id": "broken", "name": "Broken", "baseTheme": "modern-light", "colors": { "accent": "blue" } }""");
            Environment.SetEnvironmentVariable(SDLGpuOptions.ThemesDirectoryVariable, Files.Root);
            Driver = new SDLGpuDriver();
            if (attach) Driver.AttachForTest(SdlCellMetrics.ForDensity(10, 20, 1f), SdlDisplayScale.Identity, 80, 25);
        }

        public IPresentationThemeService Service => Driver;

        public void Dispose()
        {
            TDisplay.driver = _savedDriver;
            Environment.SetEnvironmentVariable(SDLGpuOptions.ThemesDirectoryVariable, _savedDir);
            Files.Dispose();
        }
    }

    [Fact]
    public void Lists_classic_every_built_in_and_the_external_themes_with_their_metadata()
    {
        using var scope = new Scope();
        IReadOnlyList<PresentationThemeInfo> themes = scope.Service.Themes;
        string[] expected = ["classic", .. StyledTheme.BuiltInIds, "acme", "acme-dark", "fixture-lights", "fixture-lights-dark", "invalid:broken"];
        Assert.Equal(expected, themes.Select(t => t.Id));
        PresentationThemeInfo classic = themes[0];
        Assert.Equal((PresentationMode.Classic, PresentationThemeSource.BuiltIn, true), (classic.Presentation, classic.Source, classic.IsValid));
        Assert.All(themes.Skip(1), t => Assert.Equal(PresentationMode.Styled, t.Presentation));
        PresentationThemeInfo mac = themes.Single(t => t.Id == "fixture-lights-dark");
        // TV20e-7: an installed data theme: External, from its folder, over modern-dark, with its description.
        Assert.Equal(("Lights dark fixture", PresentationThemeSource.External, "fixture-lights-dark", "modern-dark"), (mac.Name, mac.Source, mac.FolderName, mac.BaseThemeId));
        Assert.False(string.IsNullOrEmpty(mac.Description));
        PresentationThemeInfo dark = themes.Single(t => t.Id == "acme-dark");
        Assert.Equal((PresentationThemeSource.External, "acme", "acme-dark", true), (dark.Source, dark.BaseThemeId, dark.FolderName, dark.IsValid));
        PresentationThemeInfo broken = themes.Single(t => t.Id == "invalid:broken");
        Assert.False(broken.IsValid);
        Assert.NotEmpty(broken.Errors);
        Assert.Equal(Path.GetFullPath(scope.Files.Root), scope.Service.ThemesDirectory);
        Assert.Same(themes, scope.Service.Themes);   // one snapshot per scan
    }

    [Fact]
    public void Apply_reload_rescan_and_failures_keep_the_last_good_theme()
    {
        using var scope = new Scope();
        IPresentationThemeService s = scope.Service;
        Assert.Equal("classic", s.ActiveThemeId);
        Assert.False(s.CanReloadActive);

        Assert.True(s.Apply("fixture-lights").Success);
        Assert.Equal("fixture-lights", s.ActiveThemeId);
        // Device-free: no GPU renderer, so the manager records the theme and the result says it is not shown yet.
        Assert.Equal(PackagedThemes.Lights, scope.Driver.Themes.ActiveTheme);   // resolved from this app's copy of the data

        PresentationThemeResult bad = s.Apply("invalid:broken");
        Assert.False(bad.Success);
        Assert.Contains("invalid", bad.Message);
        Assert.Equal("fixture-lights", s.ActiveThemeId);
        Assert.False(s.Apply("no-such-theme").Success);
        Assert.Equal("fixture-lights", s.ActiveThemeId);
        // TV20e-7: Lights fixture is external data now, so Reload is meaningful (unchanged here); a built-in has nothing to reload.
        Assert.True(s.CanReloadActive);
        PresentationThemeResult same = s.ReloadActive();
        Assert.True(same.Success);
        Assert.StartsWith("Reloaded: Lights fixture (unchanged).", same.Message);   // + "Not shown: ..." device-free
        Assert.True(s.Apply("modern-light").Success);
        Assert.False(s.ReloadActive().Success);                     // built-in: nothing to reload

        Assert.True(s.Apply("acme-dark").Success);                  // inherited external theme
        Assert.True(s.CanReloadActive);
        Assert.Equal(0x111111FFu, scope.Driver.Themes.ActiveTheme!.Accent);
        File.WriteAllText(Path.Combine(scope.Files.Root, "acme", "theme.json"),
            ThemeTestFiles.Json("acme", extra: """ "colors": { "accent": "#222222" } """, name: "ACME"));
        Assert.Equal(0x111111FFu, scope.Driver.Themes.ActiveTheme!.Accent);  // no watcher
        PresentationThemeResult reload = s.ReloadActive();
        Assert.True(reload.Success, reload.Message);
        Assert.Equal(0x222222FFu, scope.Driver.Themes.ActiveTheme!.Accent);
        Assert.Equal(reload.Message, s.Status);

        Directory.Delete(Path.Combine(scope.Files.Root, "broken"), recursive: true);
        Assert.True(s.Rescan().Success);
        Assert.DoesNotContain(s.Themes, t => t.Id == "invalid:broken");
        Assert.Equal("acme-dark", s.ActiveThemeId);                 // a rescan never changes the theme

        Assert.True(s.Apply("classic").Success);                     // back to the classic cells
        Assert.Equal("classic", s.ActiveThemeId);
        Assert.Null(scope.Driver.StyledTheme);
        Assert.Throws<ArgumentNullException>(() => s.Apply(null!));
    }

    [Fact]
    public void A_driver_that_is_not_running_lists_but_never_applies()
    {
        using var scope = new Scope(attach: false);
        IPresentationThemeService s = scope.Service;
        Assert.NotEmpty(s.Themes);
        PresentationThemeResult r = s.Apply("fixture-lights-dark");
        Assert.False(r.Success);
        Assert.Contains("not running", r.Message);
        Assert.Equal("classic", s.ActiveThemeId);
        Assert.Null(scope.Driver.StyledTheme);
        Assert.False(s.ReloadActive().Success);
        Assert.True(s.Rescan().Success);                             // a scan needs no window
    }

    [Fact]
    public void TDisplay_finds_the_capability_only_on_the_active_SDL_GPU_driver()
    {
        using var scope = new Scope();
        TDisplay.driver = scope.Driver;
        Assert.Same(scope.Driver, TDisplay.PresentationThemes);
        TDisplay.driver = new NullDriver(80, 25);
        Assert.Null(TDisplay.PresentationThemes);
        TDisplay.driver = new SDLDriver();
        Assert.Null(TDisplay.PresentationThemes);                    // the SDL renderer driver has no themes
        TDisplay.driver = null;
        Assert.Null(TDisplay.PresentationThemes);
    }
}
