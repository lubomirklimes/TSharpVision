using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using TSharpVision.ThemeDesigner.Tests;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8a on the real GPU (opt-in): the designer's screens at density 1 and 2, every step driven by events, and one
/// run on the production driver where Preview changes presented pixels without a restart. Set
/// <c>TSV_STYLED_CAPTURE_DIR</c> to save <c>{backend}-e8a-{state}-{density}x.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class ThemeDesignerE8aNativeTests
{
    private readonly ITestOutputHelper _output;

    public ThemeDesignerE8aNativeTests(ITestOutputHelper output) => _output = output;

    private int _frames;

    // A capture holds at most 16 MiB: the default 120x37 fits at 1x, 96x30 at 2x.
    private static (ushort Columns, ushort Rows) Grid(float density) => density == 1f ? ((ushort)120, (ushort)37) : ((ushort)96, (ushort)30);

    [NativeGpuFact]
    public void Designer_screens_render_at_density_1_and_2()
    {
        foreach (float density in new[] { 1f, 2f })
        {
            using var previews = new ThemeTestFiles(); // deleted after the renderer, which holds a previewed font open
            using var native = NativeThemeSession.Open();
            if (density != 1f) native.Renderer.RequestPixelDensity(density);
            Authoring(native, density);
            Opening(native, density);
            Small(native, density);
            Previews(native, density, previews);
        }
        _output.WriteLine($"frames: {_frames}");
        Assert.Equal(2 * 19, _frames);
    }

    private void Authoring(NativeThemeSession native, float density)
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(Path.Combine(files.Root, "staging"));
        (ushort columns, ushort rows) = Grid(density);
        SDLGpuDriver driver = ThemeDesignerE8aTests.AttachedDriver(columns, rows);
        using var h = new DesignerHarness(files.Root, () => driver, columns: columns, rows: rows);
        Shot("start");
        h.Key(Keys.kbEnter);
        Shot("new");
        h.Type("ocean").Key(Keys.kbTab).Type("Ocean").Alt('P').Key(Keys.kbDown).Key(Keys.kbEnter);
        Shot("editor");
        ThemeDesignerE8aTests.EditKey(h, "colors.accent", "#136A8A");
        Shot("edit");
        h.Key(Keys.kbEnter).Key(Keys.kbCtrlF).Key(Keys.kbDel).Key(Keys.kbEnter).Alt('G').Key(Keys.kbEnd);
        Shot("groups");
        ThemeDesignerE8aTests.EditKey(h, "colors.panel", "#12G");
        Shot("validation-error");
        h.Type("").Key(Keys.kbEsc);
        ThemeDesignerE8aTests.EditKey(h, "colors.text", "#30343A");
        Shot("validation-warning");
        h.Key(Keys.kbF4).Key(Keys.kbF2);
        Shot("save-as");
        h.Key(Keys.kbEnter).Key(Keys.kbShiftF9);
        Shot("preview");
        h.Key(Keys.kbF8);
        ThemeDesignerE8aTests.EditKey(h, "colors.accent", "#0E5670").Alt('X');
        Shot("unsaved");
        h.Type("d").Run();

        void Shot(string state) => h.Do(() => Capture(native, h, driver, state, density), state);
    }

    private void Opening(NativeThemeSession native, float density)
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(Path.Combine(files.Root, "staging"));
        (ushort columns, ushort rows) = Grid(density);
        SDLGpuDriver driver = ThemeDesignerE8aTests.AttachedDriver(columns, rows);
        using var h = new DesignerHarness(files.Root, () => driver, columns: columns, rows: rows);
        string good = Copy("windows-31", h.Themes);
        string bad = Path.Combine(files.Theme(Path.Combine("bad", "broken"), "{ broken"), "theme.json");
        h.Type("o");
        h.Do(() => Capture(native, h, driver, "open", density));
        h.Type(bad).Key(Keys.kbEnter);
        h.Do(() => Capture(native, h, driver, "open-error", density));
        h.Key(Keys.kbEsc).Key(Keys.kbF3).Type(good).Key(Keys.kbEnter);
        h.Do(() => Capture(native, h, driver, "opened", density));
        h.Alt('F');
        h.Do(() => Capture(native, h, driver, "menu", density));
        h.Key(Keys.kbEsc).Alt('X').Run();
    }

    private void Small(NativeThemeSession native, float density)
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(Path.Combine(files.Root, "staging"));
        SDLGpuDriver driver = ThemeDesignerE8aTests.AttachedDriver(80, 25);
        string file = Copy("macos-light", Path.Combine(files.Root, "themes"));
        using var h = new DesignerHarness(files.Root, () => driver, file, 80, 25);
        h.Key(Keys.kbDown, 12);
        h.Do(() => Capture(native, h, driver, "editor-80x25", density));
        h.Key(Keys.kbShiftF9);
        h.Do(() => Capture(native, h, driver, "preview-80x25", density));
        h.Alt('X').Run();
    }

    // The preview of each shipped data theme: real controls through the real projection.
    private void Previews(NativeThemeSession native, float density, ThemeTestFiles files)
    {
        foreach (string id in PackagedThemes.Ids.Take(3))
        {
            string root = files.Folder("run-" + id);
            using var scope = new ThemesDirectoryScope(Path.Combine(root, "staging"));
            (ushort columns, ushort rows) = Grid(density);
            SDLGpuDriver driver = ThemeDesignerE8aTests.AttachedDriver(columns, rows);
            string file = Copy(id, Path.Combine(root, "themes"));
            using var h = new DesignerHarness(root, () => driver, file, columns, rows);
            h.Key(Keys.kbShiftF9);
            h.Do(() =>
            {
                Assert.Equal(id, driver.Themes.ActiveId);
                Capture(native, h, driver, "preview-" + id, density);
            });
            h.Alt('X').Run();
        }
    }

    private static string Copy(string id, string themes)
    {
        string folder = Path.Combine(themes, id);
        Directory.CreateDirectory(folder);
        // With its assets: since TV20e-8b-2 atari-st-gem names a font that is beside it.
        foreach (string part in Directory.GetFiles(Path.Combine(PackagedThemes.Directory, id)))
            File.Copy(part, Path.Combine(folder, Path.GetFileName(part)));
        return Path.Combine(folder, "theme.json");
    }

    private void Capture(NativeThemeSession native, DesignerHarness h, SDLGpuDriver driver, string state, float density)
    {
        SDLGpuRenderer r = native.Renderer;
        ScreenBuffer screen = TScreen.ScreenBuffer!;
        uint cols = screen.Width, rows = screen.Height;
        var cells = new ScreenBuffer((ushort)cols, (ushort)rows);
        for (uint y = 0; y < rows; y++)
            for (uint x = 0; x < cols; x++) cells.SetChar(x, y, screen.GetChar(x, y));

        TView? focus = h.App.current;
        while (focus is TGroup { current: { } child }) focus = child;
        if (focus != null && (focus.state & Views.sfCursorVis) != 0 && (focus.state & Views.sfFocused) != 0)
        {
            TPoint p = focus.MakeGlobal(focus.cursor);
            r.SetCursor(p.x, p.y, 20);
        }
        else r.SetCursor(-1, -1, 0);

        r.StyledEnabled = true;
        r.StyledTheme = driver.Themes.ActiveTheme!;
        r.SetStyledHover(-1, -1);
        r.SceneFrame = SemanticCapture.BuilderFor(h.App).Capture(h.App, ScreenGeneration.Current);
        GpuFrameCapture capture = native.CaptureCells(cells, cols, rows);
        Assert.True(capture.Styled, r.StyledUnavailableReason ?? "not styled");
        _frames++;

        if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, $"{capture.Backend}-e8a-{state}-{density:0}x.png");
        SavePng(path, capture.Width, capture.Height, capture.Rgba);
    }

    [NativeGpuFact]
    public void Preview_changes_the_pixels_the_production_driver_presents_without_a_restart()
    {
        using var files = new ThemeTestFiles();
        string staging = Path.Combine(files.Root, "staging");
        using var scope = new ThemesDirectoryScope(staging);
        string? style = Environment.GetEnvironmentVariable(SDLGpuOptions.StyleVariable);
        Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, "modern-light");
        IDriver? previous = TDisplay.driver;
        var driver = new SDLGpuDriver { ExtraWindowFlagsForTesting = SDL3.SDL.WindowFlags.Hidden };
        try
        {
            driver.Initialize();
            // Small enough for the capture limit at any display scale.
            string file = Path.Combine(files.Theme(Path.Combine("themes", "vivid"), ThemeTestFiles.Json("vivid",
                extra: """ "colors": { "panel": "#FF00FF" } """)), "theme.json");
            using var h = new DesignerHarness(files.Root, () => driver, file, screen: driver);
            SDLGpuRenderer renderer = driver.RendererForTesting!;
            Task<GpuFrameCapture>? pending = null;
            var shares = new List<double>();
            var backend = "";

            Sample();
            h.Key(Keys.kbShiftF9);
            Sample();
            h.Key(Keys.kbF8);
            Sample();
            h.Alt('X').Run();

            _output.WriteLine($"backend={backend} magenta share: {string.Join(", ", shares.Select(s => s.ToString("P1")))}");
            Assert.True(shares[0] < 0.01, $"editor: {shares[0]}");
            Assert.True(shares[1] > 0.10, $"preview: {shares[1]}");
            Assert.True(shares[2] < 0.01, $"restored: {shares[2]}");

            void Sample()
            {
                h.Do(() =>
                {
                    uint width = (uint)(renderer.CellWidth * TScreen.ScreenWidth), height = (uint)(renderer.CellHeight * TScreen.ScreenHeight);
                    pending = renderer.RequestCaptureForTesting(width, height, TimeSpan.FromSeconds(10));
                    h.App.Redraw(); // a frame to present
                }, "request a frame");
                h.Do(() =>
                {
                    Assert.True(pending!.Wait(TimeSpan.FromSeconds(20)), "capture timed out");
                    GpuFrameCapture c = pending.Result;
                    backend = c.Backend;
                    long hits = 0;
                    for (int i = 0; i < c.Rgba.Length; i += 4)
                        if (c.Rgba[i] > 250 && c.Rgba[i + 1] < 5 && c.Rgba[i + 2] > 250) hits++;
                    shares.Add(hits / (double)(c.Width * c.Height));
                }, "read the frame");
            }
        }
        finally
        {
            TDisplay.driver = driver;
            driver.Shutdown();
            TDisplay.driver = previous;
            Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, style);
        }
    }
}
