using System.Diagnostics;
using System.Text.Json;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.Semantics;
using TSharpVision.ThemeDesigner.Preview;
using TSharpVision.ThemeDesigner.Tests;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>Scripts for the designer's typed editors.</summary>
internal static class E8b1Script
{
    public static DesignerHarness Select(DesignerHarness h, string key) =>
        h.Key(Keys.kbCtrlF).Type(key).Key(Keys.kbEnter).Key(Keys.kbCtrlPgUp);

    public static DesignerHarness Number(DesignerHarness h, string key, string text) =>
        Select(h, key).Key(Keys.kbEnter).Type(text).Key(Keys.kbEnter);

    public static DesignerHarness Choice(DesignerHarness h, string key, int down) =>
        Select(h, key).Key(Keys.kbEnter).Key(Keys.kbDown, down).Key(Keys.kbEnter);

    public static DesignerHarness Font(DesignerHarness h, string key, string reference) =>
        Select(h, key).Key(Keys.kbEnter).Type(reference).Key(Keys.kbEnter);
}

/// <summary>
/// TV20e-8b-1: typed edits with the SDL GPU driver's real theme service, device-free (the GPU side is
/// <see cref="ThemeDesignerE8b1NativeTests"/>).
/// </summary>
[Collection("SDL initialization")]
public sealed class ThemeDesignerE8b1Tests
{
    [Fact]
    public void End_to_end_geometry_decoration_and_typography_reach_the_driver_and_F8_restores()
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(Path.Combine(files.Root, "staging"));
        SDLGpuDriver driver = ThemeDesignerE8aTests.AttachedDriver();
        using var h = new DesignerHarness(files.Root, () => driver);
        StyledTheme expected = StyledTheme.Light with
        {
            Id = "shapes", Name = "Shapes", Source = StyledThemeSource.External, BaseId = "modern-light",
            Metrics = StyledMetrics.Modern with { WindowRadius = 14, BorderWidth = 3 },
            Decoration = StyledDecoration.Modern with { Buttons = StyledButtonStyle.Bevel },
            Typography = StyledTypography.System with { SizeScale = 0.8f, CellFont = true },
        };

        h.Key(Keys.kbEnter).Type("shapes").Key(Keys.kbTab).Type("Shapes").Key(Keys.kbEnter);
        E8b1Script.Number(h, "metrics.windowRadius", "14");
        E8b1Script.Number(h, "metrics.borderWidth", "3");
        E8b1Script.Choice(h, "decoration.buttons", down: 1);
        E8b1Script.Number(h, "typography.sizeScale", "0.8");
        E8b1Script.Font(h, "typography.uiFont", "cell")
            .Do(() => Assert.Same(StyledTheme.Light, driver.Themes.ActiveTheme)) // editing applies nothing
            .Key(Keys.kbF2).Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Same(StyledTheme.Light, driver.Themes.ActiveTheme); // nor does saving
                Assert.Equal(expected, StyledThemeCatalog.Discover(h.Themes).Find("shapes")!.Theme);
            })
            .Key(Keys.kbShiftF9)
            .Do(() => Assert.Equal(expected, driver.Themes.ActiveTheme))
            .Key(Keys.kbF8)
            .Do(() => Assert.Same(StyledTheme.Light, driver.Themes.ActiveTheme))
            .Alt('X');
        h.Run();
    }

    [Theory]
    [InlineData(0)] // every first value and minimum
    [InlineData(1)] // every last value and maximum
    public void Every_key_at_an_extreme_previews_projects_and_F8_puts_the_editor_back(int end)
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(files.Folder("staging"));
        SDLGpuDriver driver = ThemeDesignerE8aTests.AttachedDriver();
        var document = StyledThemeDocument.Create("extreme", "Extreme", "", "modern-light", null);
        foreach (string key in StyledThemeDocument.PropertyKeys.Where(k => !k.StartsWith("assets.", StringComparison.Ordinal)))
        {
            StyledThemeProperty property = document.GetProperty(key);
            StyledThemeValue? value = property.Kind switch
            {
                StyledThemePropertyKind.Number => StyledThemeValue.FromNumber(end == 0 ? property.Minimum!.Value : property.Maximum!.Value),
                StyledThemePropertyKind.Choice => StyledThemeValue.FromChoice(end == 0 ? property.Choices[0] : property.Choices[^1]),
                _ => key == "typography.uiFont"
                    ? StyledThemeValue.FromFonts([end == 0 ? "cell" : "system:tsv-no-such-font.ttf"])
                    : null,
            };
            if (value != null) Assert.True(document.SetProperty(key, value, out string? error), error);
        }
        string themes = Path.Combine(files.Root, "themes");
        document.SaveAs(themes, "extreme", "Extreme");
        StyledTheme expected = StyledThemeCatalog.Discover(themes).Find("extreme")!.Theme!;

        using var h = new DesignerHarness(files.Root, () => driver, document.FilePath);
        h.Key(Keys.kbShiftF9)
            .Do(() =>
            {
                Assert.Equal(expected, driver.Themes.ActiveTheme);
                SemanticSnapshot scene = SemanticCapture.BuilderFor(h.App).Capture(h.App, ScreenGeneration.Current);
                (StyledInstanceBatch batch, _) = StyledThemeRenderingTests.Project(scene, driver.Themes.ActiveTheme!);
                Assert.True(batch.Instances.Length > 0);
                foreach (StyledShapeInstance shape in batch.Instances)
                    Assert.True(float.IsFinite(shape.Radius) && float.IsFinite(shape.Border) && float.IsFinite(shape.Soft));
            })
            .Key(Keys.kbF8)
            .Do(() => Assert.Same(StyledTheme.Light, driver.Themes.ActiveTheme))
            .Alt('X');
        h.Run();
    }

    [Fact]
    public void A_bundled_font_is_staged_with_the_preview()
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(files.Folder("staging"));
        SDLGpuDriver driver = ThemeDesignerE8aTests.AttachedDriver();
        files.WriteFile("brand", "fonts/Brand.ttf", ThemeTestFiles.FakeFont());
        var document = StyledThemeDocument.Open(Path.Combine(files.Theme("brand", ThemeTestFiles.Json("brand")), StyledThemeLoader.FileName));
        Assert.True(document.SetProperty("typography.uiFont", StyledThemeValue.FromFonts(["fonts/Brand.ttf"]), out string? error), error);
        document.Save();

        string staging = Path.Combine(files.Root, "staging");
        Assert.True(new ThemePreview(() => driver, staging).Show(document).Success);
        string path = driver.Themes.ActiveTheme!.Typography.RegularPath!;
        Assert.StartsWith(staging, path, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(ThemeTestFiles.FakeFont(), File.ReadAllBytes(path));
    }

    [Fact]
    public void A_theme_broken_after_saving_fails_the_preview_and_keeps_the_last_good()
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(files.Folder("staging"));
        SDLGpuDriver driver = ThemeDesignerE8aTests.AttachedDriver();
        files.WriteFile("brand", "fonts/Brand.ttf", ThemeTestFiles.FakeFont());
        string folder = files.Theme("brand", ThemeTestFiles.Json("brand", extra: """ "typography": { "uiFont": "fonts/Brand.ttf" } """));
        var document = StyledThemeDocument.Open(Path.Combine(folder, StyledThemeLoader.FileName));
        var preview = new ThemePreview(() => driver, Path.Combine(files.Root, "staging"));
        Assert.True(preview.Show(document).Success);
        StyledTheme good = driver.Themes.ActiveTheme!;

        File.Delete(Path.Combine(folder, "fonts", "Brand.ttf"));
        Assert.False(preview.Show(document).Success);
        Assert.Same(good, driver.Themes.ActiveTheme);
        Assert.True(preview.Restore().Success);
        Assert.Same(StyledTheme.Light, driver.Themes.ActiveTheme);
    }
}

/// <summary>TV20e-8b-1 costs (Release, <c>Category=StyledPerf</c>); only the idle allocations are asserted.</summary>
[Collection("SDL initialization")]
[Trait("Category", "StyledPerf")]
public sealed class ThemeDesignerE8b1PerformanceTests
{
    private readonly ITestOutputHelper _output;

    public ThemeDesignerE8b1PerformanceTests(ITestOutputHelper output) => _output = output;

    private double Measure(string name, Action operation, int samples, int warmup = 30)
    {
        for (int i = 0; i < warmup; i++) operation();
        var times = new double[samples];
        long bytes = 0;
        int counted = 0; // samples that no collection paused
        for (int i = 0; i < samples; i++)
        {
            AllocationMeter meter = AllocationMeter.Start();
            long start = Stopwatch.GetTimestamp();
            operation();
            long end = Stopwatch.GetTimestamp();
            if (meter.TryStop(out long allocations)) (bytes, counted) = (bytes + allocations, counted + 1);
            times[i] = (end - start) * 1e6 / Stopwatch.Frequency;
        }
        Array.Sort(times);
        double allocated = (double)bytes / counted;
        _output.WriteLine($"e8b1: {name,-60} p50 {times[samples / 2],9:F1} us  p95 {times[samples * 95 / 100],9:F1} us  alloc {allocated,9:F0} B");
        return allocated;
    }

    [Fact]
    public void Typed_edit_save_preview_and_idle_costs_are_measured()
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(files.Folder("staging"));
        string themes = files.Folder("themes");
        foreach (string id in PackagedThemes.ShippedIds)
        {
            Directory.CreateDirectory(Path.Combine(themes, id));
            File.Copy(Path.Combine(PackagedThemes.Directory, id, "theme.json"), Path.Combine(themes, id, "theme.json"));
        }
        string file = Path.Combine(themes, "fixture-bevel", "theme.json");
        var document = StyledThemeDocument.Open(file);
        int n = 0;
        StyledThemeValue[] radii = [StyledThemeValue.FromNumber(3), StyledThemeValue.FromNumber(4)];
        StyledThemeValue[] corners = [StyledThemeValue.FromChoice("rounded"), StyledThemeValue.FromChoice("square")];
        StyledThemeValue[] fonts =
            [StyledThemeValue.FromFonts(["system:arial.ttf", "system:micross.ttf"]), StyledThemeValue.FromFonts(["cell"])];

        Measure("edit a metric + revalidate", () =>
        {
            document.SetProperty("metrics.controlRadius", radii[n++ % 2], out _);
            _ = document.Errors;
        }, 1000);
        Measure("edit a decoration + revalidate", () =>
        {
            document.SetProperty("decoration.corners", corners[n++ % 2], out _);
            _ = document.Errors;
        }, 1000);
        Measure("edit a font list + revalidate (loader check, system lookup)", () =>
        {
            document.SetProperty("typography.uiFont", fonts[n++ % 2], out _);
            _ = document.Errors;
        }, 500);
        Measure("snapshot of all properties", () =>
        {
            foreach (string key in StyledThemeDocument.PropertyKeys) _ = document.GetProperty(key);
        }, 1000);
        Measure("save a metric (validate, write, flush, replace)", () =>
        {
            document.SetProperty("metrics.controlRadius", radii[n++ % 2], out _);
            document.Save();
        }, 50, warmup: 5);

        SDLGpuDriver driver = ThemeDesignerE8aTests.AttachedDriver();
        var preview = new ThemePreview(() => driver, Path.Combine(files.Root, "staging"));
        Assert.True(preview.Show(document).Success);
        Measure("save + preview a changed metric", () =>
        {
            document.SetProperty("metrics.controlRadius", radii[n++ % 2], out _);
            document.Save();
            preview.Show(document);
        }, 50, warmup: 5);

        using var h = new DesignerHarness(files.Root, () => null, file);
        SemanticSnapshot? snapshot = null;
        ScreenBuffer? cells = null;
        E8b1Script.Select(h, "decoration.windowButtons");
        h.Do(() =>
        {
            snapshot = SemanticCapture.BuilderFor(h.App).Capture(h.App, ScreenGeneration.Current);
            cells = TScreen.ScreenBuffer;
        }).Alt('X');
        h.Run();

        int cw = StyledClassicParityTests.CellW, ch = StyledClassicParityTests.CellH;
        var state = new TerminalGpuPipeline.StyledCpuState { Text = new StyledTextAtlas(new FakeTextRasterizer()) };
        StyledTheme theme = driver.Themes.ActiveTheme!;
        Action prepare = () => TerminalGpuPipeline.PrepareStyledCpu(
            snapshot!, theme, cells!, cells!.Width, cells.Height, cw, ch, 1f, -1, -1, 0, state);
        Assert.Equal(0, Measure("idle frame with a typed property selected", prepare, 1000, warmup: 300));
    }
}
