using System.Diagnostics;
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

/// <summary>The driver's themes directory for one test, restored afterwards.</summary>
internal sealed class ThemesDirectoryScope : IDisposable
{
    private readonly string? _previous = Environment.GetEnvironmentVariable(SDLGpuOptions.ThemesDirectoryVariable);

    public ThemesDirectoryScope(string directory) =>
        Environment.SetEnvironmentVariable(SDLGpuOptions.ThemesDirectoryVariable, directory);

    public void Dispose() => Environment.SetEnvironmentVariable(SDLGpuOptions.ThemesDirectoryVariable, _previous);
}

/// <summary>
/// TV20e-8a: the designer with the SDL GPU driver's real theme service, device-free (the GPU side is
/// <see cref="ThemeDesignerE8aNativeTests"/>).
/// </summary>
[Collection("SDL initialization")]
public sealed class ThemeDesignerE8aTests
{
    internal static SDLGpuDriver AttachedDriver(ushort columns = 120, ushort rows = 37)
    {
        var driver = new SDLGpuDriver();
        driver.AttachForTest(SdlCellMetrics.ForDensity(10, 20, 1f), SdlDisplayScale.Identity, columns, rows);
        Assert.True(((IPresentationThemeService)driver).Apply("modern-light").Success);
        return driver;
    }

    internal static DesignerHarness EditKey(DesignerHarness h, string key, string value) =>
        h.Key(Keys.kbCtrlF).Type(key).Key(Keys.kbEnter).Alt('V').Type(value); // TV20e-8b-4: Enter opens a colour's picker

    [Fact]
    public void End_to_end_authoring_new_edit_save_as_reopen_preview_reset_save_again()
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(Path.Combine(files.Root, "staging"));
        SDLGpuDriver driver = AttachedDriver();
        using var h = new DesignerHarness(files.Root, () => driver);
        string saved = Path.Combine(h.Themes, "ocean", "theme.json");
        StyledTheme expected = StyledTheme.Dark with
        {
            Id = "ocean", Name = "Ocean", Source = StyledThemeSource.External, BaseId = "modern-dark", Accent = 0x136A8AFF,
            CellPalette = StyledTheme.Dark.CellPalette.With(new Dictionary<int, uint> { [3] = 0x1FA0B0 }),
        };
        StyledTheme? live = null;

        h.Key(Keys.kbEnter).Type("ocean").Key(Keys.kbTab).Type("Ocean").Alt('P').Key(Keys.kbDown).Key(Keys.kbEnter);
        EditKey(h, "colors.accent", "#136A8A");
        EditKey(h, "cellPalette.cyan", "#1FA0B0")
            .Key(Keys.kbF2).Key(Keys.kbEnter) // Save As into the offered folder
            .Key(Keys.kbF3).Type(saved).Key(Keys.kbEnter) // open it again
            .Do(() =>
            {
                StyledThemeDocument document = h.Editor.Session.Document;
                Assert.Equal(("#136A8A", "#1FA0B0"), (document.GetColor("colors.accent"), document.GetColor("cellPalette.cyan")));
                Assert.Equal(["cellPalette.cyan", "colors.accent"],
                    StyledThemeDocument.ColorKeys.Where(document.IsOverridden).Order(StringComparer.Ordinal));
                Assert.Equal(expected, StyledThemeCatalog.Discover(h.Themes).Find("ocean")!.Theme);
            })
            .Key(Keys.kbShiftF9)
            .Do(() =>
            {
                Assert.Equal(expected, driver.Themes.ActiveTheme);
                live = driver.Themes.ActiveTheme;
            })
            .Key(Keys.kbShiftF9) // unchanged
            .Do(() => Assert.Same(live, driver.Themes.ActiveTheme))
            .Click(() => h.Editor.MakeGlobal(new TPoint(30, 0))); // back to the editor
        EditKey(h, "colors.accent", "#0E5670")
            .Key(Keys.kbEnter)
            .Key(Keys.kbCtrlF).Type("cellPalette.cyan").Key(Keys.kbEnter).Key(Keys.kbF4)
            .Key(Keys.kbF2).ClickButton("OK") // an opened file confirms its first overwrite
            .Do(() => Assert.Same(live, driver.Themes.ActiveTheme)) // saving applies nothing by itself
            .Key(Keys.kbShiftF9)
            .Do(() => Assert.Equal(expected with { Accent = 0x0E5670FF, CellPalette = StyledTheme.Dark.CellPalette }, driver.Themes.ActiveTheme))
            .Key(Keys.kbF8)
            .Do(() => Assert.Same(StyledTheme.Light, driver.Themes.ActiveTheme))
            .Alt('X');
        h.Run();
    }

    [Theory]
    [InlineData("fixture-bevel")]
    [InlineData("fixture-lined")]
    [AtariInlineData("atari-st-gem")]
    [InlineData("fixture-computer")]
    [AtariInlineData("atari-8")]
    [InlineData("fixture-lights")]
    [InlineData("fixture-lights-dark")]
    [InlineData("fixture-brand")]
    [InlineData("fixture-bevel-child")]
    public void An_unedited_repository_theme_previews_as_exactly_its_runtime_value(string id)
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(files.Folder("staging"));
        SDLGpuDriver driver = AttachedDriver();
        var document = StyledThemeDocument.Open(Path.Combine(PackagedThemes.FolderOf(id), "theme.json"));
        var preview = new ThemePreview(() => driver, Path.Combine(files.Root, "staging"));
        PresentationThemeResult result = preview.Show(document);
        Assert.True(result.Success, result.Message);

        StyledTheme shipped = PackagedThemes.Get(id);
        Assert.True(StyledThemeDocument.SameAppearance(shipped, driver.Themes.ActiveTheme!));
    }

    [Fact]
    public void Two_folders_with_one_id_can_be_previewed_one_after_the_other()
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(files.Folder("staging"));
        SDLGpuDriver driver = AttachedDriver();
        var preview = new ThemePreview(() => driver, Path.Combine(files.Root, "staging"));
        foreach ((string root, uint pixel, string accent) in new[] { ("one", 0xFF0000FFu, "#110000"), ("two", 0x00FF00FFu, "#001100") })
        {
            string folder = Path.Combine(root, "same");
            files.WriteFile(folder, "logo.png", ThemeTestFiles.Png(2, 2, pixel));
            files.Theme(folder, ThemeTestFiles.Json("same",
                extra: $$""" "colors": { "accent": "{{accent}}" }, "assets": { "logo": { "path": "logo.png" } } """));
            var document = StyledThemeDocument.Open(Path.Combine(files.Root, folder, "theme.json"));
            Assert.True(preview.Show(document).Success);
            Assert.Equal((byte)(pixel >> 24), driver.Themes.ActiveTheme!.Logo!.Image.Rgba[0]);
            Assert.Equal(accent, $"#{driver.Themes.ActiveTheme.Accent >> 8:X6}");
        }
    }
}

/// <summary>TV20e-8a costs (Release, <c>Category=StyledPerf</c>); only the idle allocations are asserted.</summary>
[Collection("SDL initialization")]
[Trait("Category", "StyledPerf")]
public sealed class ThemeDesignerE8aPerformanceTests
{
    private readonly ITestOutputHelper _output;

    public ThemeDesignerE8aPerformanceTests(ITestOutputHelper output) => _output = output;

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
        double allocated = (double)bytes / counted; // NaN, which equals no number, without a counted sample
        _output.WriteLine($"{name,-62} p50 {times[samples / 2],9:F1} us  p95 {times[samples * 95 / 100],9:F1} us  alloc {allocated,9:F0} B");
        return allocated;
    }

    [Fact]
    public void Document_preview_and_idle_costs_are_measured()
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(files.Folder("staging"));
        string themes = files.Folder("themes");
        foreach (string id in PackagedThemes.ShippedIds)
        {
            Directory.CreateDirectory(Path.Combine(themes, id));
            File.Copy(Path.Combine(PackagedThemes.FolderOf(id), "theme.json"), Path.Combine(themes, id, "theme.json"));
        }
        string file = Path.Combine(themes, "fixture-bevel", "theme.json");
        Measure("open fixture-bevel (4-theme folder, parse + validate)", () => StyledThemeDocument.Open(file), 200);

        var document = StyledThemeDocument.Open(file);
        int n = 0;
        Measure("edit one colour + revalidate (serialize, parse, resolve)", () =>
        {
            document.SetColor("colors.accent", $"#{0x100000 + n++ % 4096:X6}");
            _ = document.Errors;
        }, 1000);

        ThemeDocumentJson json = ThemeDocumentJson.Read(File.ReadAllBytes(file), StyledThemeLoader.Load(Path.GetDirectoryName(file)!).Definition!);
        Measure("serialize a full theme", () => json.Write(json.Saved), 1000);
        Measure("save (validate, write, flush, replace)", () =>
        {
            document.SetColor("colors.accent", $"#{0x200000 + n++ % 4096:X6}");
            document.Save();
        }, 50, warmup: 5);

        SDLGpuDriver driver = ThemeDesignerE8aTests.AttachedDriver();
        var preview = new ThemePreview(() => driver, Path.Combine(files.Root, "staging"));
        Assert.True(preview.Show(document).Success);
        Measure("preview, unchanged (read + compare, no service call)", () => preview.Show(document), 200);
        Measure("save + preview changed (staging, reload, swap)", () =>
        {
            document.SetColor("colors.accent", $"#{0x300000 + n++ % 4096:X6}");
            document.Save();
            preview.Show(document);
        }, 50, warmup: 5);

        using var h = new DesignerHarness(files.Root, () => null, file);
        SemanticSnapshot? snapshot = null;
        ScreenBuffer? cells = null;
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
        Assert.Equal(0, Measure("idle frame of the designer screen (projection reused)", prepare, 1000, warmup: 300));
    }
}
