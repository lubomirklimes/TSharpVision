using System.Diagnostics;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Tests;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8b-3: the whole authoring workflow with the SDL GPU driver's real theme service, device-free (the GPU side is
/// <see cref="ThemeDesignerE8b3NativeTests"/>).
/// </summary>
[Collection("SDL initialization")]
public sealed class ThemeDesignerE8b3Tests
{
    private readonly ITestOutputHelper _output;

    public ThemeDesignerE8b3Tests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void New_edit_undo_redo_contrast_import_logo_save_as_reopen_preview_and_close()
    {
        using var files = new ThemeTestFiles();
        string staging = Path.Combine(files.Root, "staging");
        using var scope = new ThemesDirectoryScope(staging);
        SDLGpuDriver driver = ThemeDesignerE8aTests.AttachedDriver();
        byte[] png = ThemeTestFiles.Png(16, 8, 0xFF00FFFF);
        files.WriteFile("downloads", "mark.png", png);
        string source = Path.Combine(files.Root, "downloads", "mark.png");

        using var h = new DesignerHarness(files.Root, () => driver);
        string saved = Path.Combine(h.Themes, "ocean", "theme.json");
        StyledTheme expected = StyledTheme.Dark with
        {
            Id = "ocean", Name = "Ocean", Source = StyledThemeSource.External, BaseId = "modern-dark",
            Accent = 0x136A8AFF, Link = 0x233040FF,
            Logo = new StyledLogo { Image = new StyledThemeImage(16, 8, StyledPngDecoder.Decode(png).Rgba), Opacity = 0.05f },
        };
        expected = expected with { Metrics = expected.Metrics with { BorderWidth = 2 } };

        h.Key(Keys.kbEnter).Type("ocean").Key(Keys.kbTab).Type("Ocean").Alt('P').Key(Keys.kbDown).Key(Keys.kbEnter);
        ThemeDesignerE8aTests.EditKey(h, "colors.accent", "#136A8A").Key(Keys.kbEnter);
        E8b1Script.Number(h, "metrics.borderWidth", "2");
        ThemeDesignerE8aTests.EditKey(h, "colors.link", "#233040").Key(Keys.kbEnter)
            .Do(() => Assert.Contains(h.Editor.Session.Problems, p => p.IsWarning && p.Key == "colors.link"))
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.DoesNotContain(h.Editor.Session.Problems, p => p.IsWarning))
            .Key(Keys.kbCtrlY)
            .Do(() => Assert.Contains(h.Editor.Session.Problems, p => p.IsWarning && p.Key == "colors.link"));
        E8b1Script.Select(h, "assets.logo.path").Key(Keys.kbEnter)
            .ClickButton("Import into theme").Type(source).Key(Keys.kbEnter).Key(Keys.kbEnter);
        E8b1Script.Number(h, "assets.logo.opacity", "0.05")
            .Key(Keys.kbF2).Key(Keys.kbEnter) // Save As; a warning does not block it
            .Key(Keys.kbF3).Type(saved).Key(Keys.kbEnter)
            .Do(() =>
            {
                StyledThemeDocument document = h.Editor.Session.Document;
                Assert.Equal("mark.png", document.GetProperty("assets.logo.path").Value!.AssetPath);
                Assert.False(document.CanUndo); // Open is a new history
                Assert.Equal(expected, StyledThemeCatalog.Discover(h.Themes).Find("ocean")!.Theme);
            })
            .Key(Keys.kbShiftF9)
            .Do(() => Assert.Equal(expected, driver.Themes.ActiveTheme))
            .Key(Keys.kbF8)
            .Do(() => Assert.Same(StyledTheme.Light, driver.Themes.ActiveTheme))
            .Alt('X').Run();

        string folder = Path.GetDirectoryName(saved)!;
        Assert.Equal(["mark.png", "theme.json"], Directory.GetFileSystemEntries(folder).Select(e => Path.GetFileName(e)!).Order());
        Assert.Equal([folder], Directory.GetFileSystemEntries(h.Themes)); // no temporary folder
        Assert.Equal(png, File.ReadAllBytes(source));
        Assert.DoesNotContain(Directory.GetFiles(staging, "*", SearchOption.AllDirectories),
            f => f.EndsWith(".tmp", StringComparison.Ordinal) || f.EndsWith(".hlp", StringComparison.Ordinal));
        Directory.Delete(staging, recursive: true); // nothing holds a file open
    }

    [Fact]
    public void The_SDL_drivers_key_events_undo_and_redo_with_either_shortcut()
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(Path.Combine(files.Root, "staging"));
        SDLGpuDriver driver = ThemeDesignerE8aTests.AttachedDriver();
        string folder = files.Theme(Path.Combine("themes", "brand"), ThemeTestFiles.Json("brand"));
        using var h = new DesignerHarness(files.Root, () => driver, Path.Combine(folder, "theme.json"));
        ThemeDesignerE8aTests.EditKey(h, "colors.accent", "#123456").Key(Keys.kbEnter);

        Press('z', SdlKeyTranslator.SDL_KMOD_LCTRL, own: false);
        Press('z', SdlKeyTranslator.SDL_KMOD_LCTRL | SdlKeyTranslator.SDL_KMOD_LSHIFT, own: true);
        Press('z', SdlKeyTranslator.SDL_KMOD_RCTRL, own: false);
        Press('y', SdlKeyTranslator.SDL_KMOD_LCTRL, own: true);
        Press('z', SdlKeyTranslator.SDL_KMOD_LCTRL, own: false);
        h.Alt('X').Run();

        void Press(char letter, int modifiers, bool own)
        {
            h.Do(() =>
            {
                Assert.True(SdlKeyTranslator.TryTranslate(letter, (ushort)modifiers, '\0', out TEvent key));
                TEventQueue.Enqueue(key);
            }, $"SDL {letter} with 0x{modifiers:X}");
            h.Do(() => Assert.Equal(own, h.Editor.Session.Document.IsOverridden("colors.accent")));
        }
    }

    [Fact]
    public void Asking_whether_there_is_an_undo_allocates_nothing()
    {
        var document = StyledThemeDocument.Create("x", "X", "", "modern-light", null);
        document.BeginEdit();
        document.SetColor("colors.accent", "#123456");
        int seen = 0;
        for (int round = 0; round < 3; round++) Ask();
        long before = GC.GetAllocatedBytesForCurrentThread();
        Ask();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.True(seen > 0);

        void Ask()
        {
            for (int i = 0; i < 1000; i++)
            {
                if (document.CanUndo) seen++;
                if (document.CanRedo) seen++;
            }
        }
    }

    [Fact]
    public void Costs_of_an_edit_with_diagnostics_are_reported()
    {
        using var files = new ThemeTestFiles();
        files.WriteFile("large", "logo.png", ThemeTestFiles.Png(1024, 1024));
        string large = files.Theme("large", ThemeTestFiles.Json("large", extra: """ "assets": { "logo": { "path": "logo.png" } } """));
        Report("edit + contrast, no logo", StyledThemeDocument.Create("x", "X", "", "modern-light", null));
        Report("edit + contrast, 1024 x 1024 logo", StyledThemeDocument.Open(Path.Combine(large, "theme.json")));

        void Report(string what, StyledThemeDocument document)
        {
            var times = new List<double>();
            for (int i = 0; i < 24; i++)
            {
                long start = Stopwatch.GetTimestamp();
                document.SetColor("colors.accent", $"#{0x200000 + i:X6}");
                Assert.Empty(document.Errors);
                Assert.NotEmpty(document.GetContrast()!);
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
            times.Sort();
            _output.WriteLine($"{what}: p50 {times[times.Count / 2]:0.00} ms, max {times[^1]:0.00} ms");
        }
    }
}
