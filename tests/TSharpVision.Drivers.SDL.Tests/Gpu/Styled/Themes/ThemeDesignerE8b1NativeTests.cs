using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.Semantics;
using TSharpVision.ThemeDesigner.Tests;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8b-1 on the real GPU (opt-in): the typed editors at density 1 and 2, what each key changes in the preview,
/// and runs on the production driver. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save
/// <c>{backend}-e8b1-{state}-{density}x.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class ThemeDesignerE8b1NativeTests
{
    private readonly ITestOutputHelper _output;

    public ThemeDesignerE8b1NativeTests(ITestOutputHelper output) => _output = output;

    private int _frames;

    // A capture holds at most 16 MiB: the default 120x37 fits at 1x, 96x30 at 2x.
    private static (ushort Columns, ushort Rows) Grid(float density) => density == 1f ? ((ushort)120, (ushort)37) : ((ushort)96, (ushort)30);

    // ── Screens ──────────────────────────────────────────────────────────────

    [NativeGpuFact]
    public void Typed_editor_screens_render_at_density_1_and_2()
    {
        foreach (float density in new[] { 1f, 2f })
        {
            using var native = NativeThemeSession.Open();
            if (density != 1f) native.Renderer.RequestPixelDensity(density);
            (ushort columns, ushort rows) = Grid(density);
            Screens(native, density, columns, rows, "modern-light", "");
            Screens(native, density, 80, 25, "modern-light", "-80x25");
            Screens(native, density, columns, rows, "modern-dark", "-dark");
            Screens(native, density, 80, 25, "modern-dark", "-dark-80x25");
        }
        _output.WriteLine($"frames: {_frames}");
        Assert.Equal(2 * 4 * 12, _frames);
    }

    private void Screens(NativeThemeSession native, float density, ushort columns, ushort rows, string look, string suffix)
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(Path.Combine(files.Root, "staging"));
        SDLGpuDriver driver = ThemeDesignerE8aTests.AttachedDriver(columns, rows);
        Assert.True(((IPresentationThemeService)driver).Apply(look).Success);
        string folder = Path.Combine(files.Root, "themes", "fixture-bevel");
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "theme.json");
        File.Copy(Path.Combine(PackagedThemes.Directory, "fixture-bevel", "theme.json"), file);
        using var h = new DesignerHarness(files.Root, () => driver, file, columns, rows);

        E8b1Script.Select(h, "metrics.windowRadius");
        Shot("metric-auto");
        h.Key(Keys.kbEnter).Type("12");
        Shot("metric-edit");
        E8b1Script.Select(h, "metrics.horizontalScrollBarThickness").Key(Keys.kbEnter).Type("99");
        Shot("metric-invalid");
        h.Key(Keys.kbEsc);
        E8b1Script.Select(h, "decoration.windowButtonPlacement");
        Shot("decoration-row");
        h.Key(Keys.kbEnter);
        Shot("choice");
        h.Key(Keys.kbEsc).Key(Keys.kbShiftF1);
        Shot("about");
        h.Key(Keys.kbEsc).Alt('G').Key(Keys.kbCtrlPgUp).Key(Keys.kbDown, ThemeDesigner.Editing.ThemeProperties.Groups.ToList().IndexOf("Metrics"));
        Shot("group-metrics");
        h.Key(Keys.kbDown);
        Shot("group-decoration");
        h.Key(Keys.kbDown, 4);
        Shot("group-typography");
        E8b1Script.Select(h, "typography.uiFont");
        Shot("font-row");
        h.Key(Keys.kbEnter);
        Shot("fonts");
        h.Type("missing.ttf").Key(Keys.kbEnter);
        Shot("fonts-error");
        h.Key(Keys.kbEsc).Key(Keys.kbEsc).Alt('X').Type("d").Run();

        void Shot(string state) => h.Do(() =>
        {
            GpuFrameCapture capture = Capture(native, h, driver.Themes.ActiveTheme!, caret: true);
            _frames++;
            Save(capture, $"{state}{suffix}", density);
        }, state);
    }

    // ── What each key changes ────────────────────────────────────────────────

    // What a key needs to be drawn at all (for example the inset of a frame-placed button).
    private static (string Key, StyledThemeValue Value)[] Context(string key) => key switch
    {
        "metrics.windowCloseInset" or "metrics.windowZoomInset" =>
            [("decoration.windowButtonPlacement", StyledThemeValue.FromChoice("frame"))],
        "typography.titleSizeScale" => [("typography.titleWeight", StyledThemeValue.FromChoice("regular"))],
        // Text as high as the row is clamped to it: there is nowhere to move the caption.
        "typography.titleCentering" or "typography.titleOffset" =>
            [("typography.sizeScale", StyledThemeValue.FromNumber(0.7))],
        "typography.uiFontSemibold" => [("typography.uiFont", StyledThemeValue.FromFonts(["system:arial.ttf"]))],
        _ => [],
    };

    private static StyledThemeValue Different(StyledThemeProperty property)
    {
        if (property.Kind == StyledThemePropertyKind.Choice)
            return StyledThemeValue.FromChoice(property.Choices.Last(c => c != property.Value?.Choice));
        if (property.Kind == StyledThemePropertyKind.Font)
            return StyledThemeValue.FromFonts([property.Key == "typography.uiFont" ? "cell" : "system:times.ttf"]);
        // Thicknesses and Auto values are largest at their maximum, so the minimum shows.
        bool atMinimum = property.Value?.Number == property.Minimum;
        bool large = atMinimum || property.Key is "metrics.windowRadius" or "metrics.menuRadius" or "metrics.shadowOffset"
            or "metrics.borderWidth" or "metrics.focusRingWidth" or "metrics.focusRingGap" or "typography.titleOffset";
        return StyledThemeValue.FromNumber(large ? property.Maximum!.Value : property.Minimum!.Value);
    }

    [NativeGpuFact]
    public void Each_key_changes_the_pixels_of_the_preview_sample()
    {
        using var native = NativeThemeSession.Open();
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(Path.Combine(files.Root, "staging"));
        string variants = files.Folder("variants");
        var themes = new List<(string Key, string Plain, string Edited)>();
        int n = 0;
        // TV20-R2b: appearance is metadata (OD-R2-3) and changes no pixel by design.
        foreach (string key in StyledThemeDocument.PropertyKeys.Where(k => !k.StartsWith("assets.", StringComparison.Ordinal) && k != "appearance"))
        {
            var document = StyledThemeDocument.Create("probe", "Probe", "", "modern-light", null);
            foreach ((string needed, StyledThemeValue value) in Context(key)) Assert.True(document.SetProperty(needed, value, out _));
            // TV20-R2c: cellGrid needs a cell font that can own the cell (a project fixture), and the font's grid is
            // applied as the screen applies it (Capture).
            if (key == "typography.cellGrid")
            {
                string tvf = Path.Combine(files.Root, "cell8x10.tvf");
                if (!File.Exists(tvf)) File.WriteAllBytes(tvf, PixelFontFixture.Of(8, 10, 8).TvfBytes());
                Assert.True(document.SetProperty("typography.cellFont", StyledThemeValue.FromFonts([document.ImportFont(tvf)]), out string? font), font);
            }
            // Modern draws the pattern in the desktop's own colour.
            if (key == "decoration.desktopPattern") Assert.True(document.SetColor("colors.desktopPattern", "#000000"));
            string plain = $"plain-{n}", edited = $"edited-{n++}";
            StyledThemeValue change = Different(document.GetProperty(key));
            document.SaveAs(variants, plain, plain);
            Assert.True(document.SetProperty(key, change, out string? error), error);
            document.SaveAs(variants, edited, edited);
            themes.Add((key, plain, edited));
            if (n % 10 == 0) variants = files.Folder($"variants{n}"); // a themes directory holds at most 64 folders
        }
        var resolved = new Dictionary<string, StyledTheme>();
        foreach (string directory in Directory.GetDirectories(files.Root, "variants*"))
            foreach (StyledThemeEntry entry in StyledThemeCatalog.Discover(directory).Entries)
                if (entry.Source == StyledThemeSource.External) resolved[entry.Id] = entry.Theme!;

        SDLGpuDriver driver = ThemeDesignerE8aTests.AttachedDriver();
        string folder = files.Theme(Path.Combine("themes", "sample"), ThemeTestFiles.Json("sample"));
        using var h = new DesignerHarness(files.Root, () => driver, Path.Combine(folder, "theme.json"));
        var changed = themes.ToDictionary(t => t.Key, _ => 0L);
        bool fontInstalled = StyledThemePaths.FindSystemFont("times.ttf") != null && StyledThemePaths.FindSystemFont("arial.ttf") != null;

        h.Key(Keys.kbShiftF9).Do(Compare, "preview");
        h.Key(Keys.kbTab).Do(Compare, "preview, focus on a check item");
        h.Alt('L').Do(Compare, "preview, list with its scroll bar");
        h.Alt('M').Do(Compare, "preview, menu open");
        h.Key(Keys.kbEsc).Key(Keys.kbEsc).Key(Keys.kbF8).Alt('X').Run();

        var unseen = new List<string>();
        foreach ((string key, _, _) in themes)
        {
            _output.WriteLine($"changed pixels {key,-40} {changed[key],9}");
            // Without the Windows fonts the changed fonts are not there, and with another UI font both ways of centring can
            // round to the same row.
            if (key is "typography.uiFontSemibold" or "typography.cellFont" or "typography.titleCentering" && !fontInstalled) continue;
            // TV20-R1e.1: the probe theme has no cell font, so the policy has nothing to choose from; and with one (tried
            // with Consolas) the sample still shows no change, because its frames and scroll bars are styled GPU shapes.
            // GraphicGlyphsR1e1NativeTests checks that the preview follows the policy like the screen does.
            if (key == "typography.graphicGlyphs") continue;
            // TV20-R1e.2: pixel scaling acts on pixel fonts and the grid on TrueType pixel fonts, which the probe theme
            // does not use; bold synthesis needs semibold text without a semibold file, and the probe's system UI font
            // has one. PixelScalingR1e2NativeTests checks that the preview follows them like the screen does.
            // TV20-R2c: the cell grid is no longer excluded: a preview has a geometry of its own and applies the font's
            // grid (PreviewGeometryR2cNativeTests compares it with an application in that theme pixel for pixel).
            if (key is "typography.pixelScaling" or "typography.pixelGridWidth" or "typography.pixelGridHeight"
                or "typography.boldSynthesis") continue;
            if (changed[key] == 0) unseen.Add(key);
        }
        Assert.True(unseen.Count == 0, "no change in the preview: " + string.Join(", ", unseen));

        void Compare()
        {
            foreach ((string key, string plain, string edited) in themes)
            {
                GpuFrameCapture a = Capture(native, h, resolved[plain]);
                GpuFrameCapture b = Capture(native, h, resolved[edited]);
                long different = 0;
                if (a.Rgba.Length != b.Rgba.Length) different = Math.Max(a.Rgba.Length, b.Rgba.Length) / 4; // another cell
                else for (int i = 0; i < a.Rgba.Length; i += 4)
                    if (!a.Rgba.AsSpan(i, 4).SequenceEqual(b.Rgba.AsSpan(i, 4))) different++;
                changed[key] += different;
            }
        }
    }

    // ── Production driver ────────────────────────────────────────────────────

    [NativeGpuFact]
    public void A_saved_border_width_edit_thickens_the_presented_lines_after_F9()
    {
        // Only lines are magenta, so their area measures the width.
        const string extra = """
            "colors": { "panelBorder": "#FF00FF", "buttonBorder": "#FF00FF", "fieldBorder": "#FF00FF", "listBorder": "#FF00FF", "menuBorder": "#FF00FF" },
            "decoration": { "corners": "square" }
            """;
        Production(extra, (h, renderer, sample) =>
        {
            h.Key(Keys.kbShiftF9);
            sample("border-before");
            h.Key(Keys.kbF8);
            E8b1Script.Number(h, "metrics.borderWidth", "4");
            h.Key(Keys.kbF2).ClickButton("OK").Key(Keys.kbShiftF9);
            sample("border-after");
            h.Key(Keys.kbF8);
            sample("border-restored");
        }, frames =>
        {
            long[] lines = frames.Select(f => Count(f, (r, g, b) => r > 250 && g < 5 && b > 250)).ToArray();
            _output.WriteLine($"border: magenta pixels {string.Join(" -> ", lines)}");
            Assert.True(lines[0] > 0, "no magenta line before");
            Assert.True(lines[1] > 2 * lines[0], $"{lines[0]} -> {lines[1]}");
            Assert.Equal(0, lines[2]);
        });
    }

    [NativeGpuFact]
    public void A_saved_text_size_and_cell_font_reach_the_presented_text_after_F9()
    {
        var faces = new List<(string Regular, float Size)>();
        Production("""
            "colors": { "text": "#00C000", "titleText": "#00C000", "buttonText": "#00C000", "fieldText": "#00C000", "barText": "#00C000" }
            """, (h, renderer, sample) =>
        {
            h.Key(Keys.kbShiftF9);
            sample("text-before");
            Face();
            h.Key(Keys.kbF8);
            E8b1Script.Number(h, "typography.sizeScale", "0.7");
            h.Key(Keys.kbF2).ClickButton("OK").Key(Keys.kbShiftF9);
            sample("text-small");
            Face();
            h.Key(Keys.kbF8);
            E8b1Script.Font(h, "typography.uiFont", "cell").Key(Keys.kbF2).Key(Keys.kbShiftF9);
            sample("text-cell-font");
            Face();
            h.Key(Keys.kbF8);
            sample("text-restored");
            Face();

            void Face() => h.Do(() =>
            {
                var text = renderer.UiTextForTesting!;
                faces.Add((text.RegularPath, text.PointSize));
            }, "read the UI face");
        }, frames =>
        {
            long[] ink = frames.Select(f => Count(f, (r, g, b) => g > 120 && r < 60 && b < 60)).ToArray();
            _output.WriteLine($"text: ink {string.Join(" -> ", ink)}; faces {string.Join(" -> ", faces)}");
            Assert.True(ink[0] > 0 && ink[1] < ink[0], $"{ink[0]} -> {ink[1]}");
            Assert.True(faces[1].Size < faces[0].Size);
            Assert.NotEqual(faces[1].Regular, faces[2].Regular);
            Assert.NotEqual(0, ink[2]);
            Assert.Equal(0, ink[3]);
            Assert.Equal(faces[0], faces[3]); // the editor's own face and size
        });
    }

    [NativeGpuFact]
    public void F8_presents_the_editor_byte_for_byte_after_a_hostile_theme()
    {
        // Valid for the loader and as bad as it gets: extreme geometry, no contrast, a font file that does not open.
        const string extra = """
            "colors": { "panel": "#FFFFFF", "text": "#FFFFFF", "titleText": "#FFFFFF", "list": "#FFFFFF", "listText": "#FFFFFF" },
            "metrics": { "controlRadius": 24, "windowRadius": 24, "menuRadius": 24, "borderWidth": 4, "focusRingWidth": 4, "focusRingGap": 6, "shadowOffset": 16 },
            "typography": { "uiFont": "broken.ttf", "sizeScale": 0.7, "rendering": "crisp", "titleWeight": "regular", "titleSizeScale": 0.6, "titleOffset": -4 }
            """;
        Production(extra, (h, renderer, sample) =>
        {
            h.Do(() => h.Editor.SetStatus("Comparing the editor's look."));
            sample("hostile-editor");
            h.Key(Keys.kbShiftF9);
            sample("hostile-preview");
            h.Key(Keys.kbF8);
            h.Do(() => h.Editor.SetStatus("Comparing the editor's look."));
            sample("hostile-restored");
        }, frames =>
        {
            Assert.NotEqual(frames[0].Rgba, frames[1].Rgba);
            Assert.Equal(frames[0].Rgba, frames[2].Rgba);
        }, folder => File.WriteAllBytes(Path.Combine(folder, "broken.ttf"), ThemeTestFiles.FakeFont()));
    }

    private void Production(string extra, Action<DesignerHarness, SDLGpuRenderer, Action<string>> script,
        Action<IReadOnlyList<GpuFrameCapture>> verify, Action<string>? prepare = null)
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(Path.Combine(files.Root, "staging"));
        string? style = Environment.GetEnvironmentVariable(SDLGpuOptions.StyleVariable);
        Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, "modern-light");
        IDriver? previous = TDisplay.driver;
        var driver = new SDLGpuDriver { ExtraWindowFlagsForTesting = SDL3.SDL.WindowFlags.Hidden };
        try
        {
            driver.Initialize();
            string folder = files.Folder(Path.Combine("themes", "probe"));
            prepare?.Invoke(folder);
            files.Theme(Path.Combine("themes", "probe"), ThemeTestFiles.Json("probe", extra: extra));
            using var h = new DesignerHarness(files.Root, () => driver, Path.Combine(folder, "theme.json"), screen: driver);
            SDLGpuRenderer renderer = driver.RendererForTesting!;
            var frames = new List<GpuFrameCapture>();
            Task<GpuFrameCapture>? pending = null;

            script(h, renderer, Sample);
            h.Alt('X').Run();
            verify(frames);

            void Sample(string state)
            {
                h.Do(() =>
                {
                    uint width = (uint)(renderer.CellWidth * TScreen.ScreenWidth), height = (uint)(renderer.CellHeight * TScreen.ScreenHeight);
                    pending = renderer.RequestCaptureForTesting(width, height, TimeSpan.FromSeconds(10));
                    h.App.Redraw(); // a frame to present
                }, "request a frame");
                h.Do(() =>
                {
                    Assert.True(renderer.Completes(pending!), "capture timed out");
                    frames.Add(pending.Result);
                    Save(pending.Result, "production-" + state, 1);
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

    private static long Count(GpuFrameCapture frame, Func<byte, byte, byte, bool> matches)
    {
        long count = 0;
        for (int i = 0; i < frame.Rgba.Length; i += 4)
            if (matches(frame.Rgba[i], frame.Rgba[i + 1], frame.Rgba[i + 2])) count++;
        return count;
    }

    private static GpuFrameCapture Capture(NativeThemeSession native, DesignerHarness h, StyledTheme theme, bool caret = false)
    {
        SDLGpuRenderer r = native.Renderer;
        ScreenBuffer screen = TScreen.ScreenBuffer!;
        uint columns = screen.Width, rows = screen.Height;
        var cells = new ScreenBuffer((ushort)columns, (ushort)rows);
        for (uint y = 0; y < rows; y++)
            for (uint x = 0; x < columns; x++) cells.SetChar(x, y, screen.GetChar(x, y));

        TView? focus = h.App.current;
        while (focus is TGroup { current: { } child }) focus = child;
        if (caret && focus != null && (focus.state & Views.sfCursorVis) != 0 && (focus.state & Views.sfFocused) != 0)
        {
            TPoint p = focus.MakeGlobal(focus.cursor);
            r.SetCursor(p.x, p.y, 20);
        }
        else r.SetCursor(-1, -1, 0);

        r.StyledEnabled = true;
        // TV20-R2c: a font-owned grid, as the screen's resolver decides it (TVF only here: no pixel-face check).
        (int bw, int bh) = r.BaseLogicalCell;
        SdlCellMetrics cell = r.RequestGrid(new TSharpVision.Drivers.SDL.Rendering.Fonts.SdlThemeGridResolver()
            .Resolve(theme, bw, bh, (_, _, _) => (0, "no TrueType check here")).Grid);
        r.StyledTheme = theme;
        r.SetStyledHover(-1, -1);
        r.SceneFrame = SemanticCapture.BuilderFor(h.App).Capture(h.App, ScreenGeneration.Current);
        GpuFrameCapture capture = native.CaptureCells(cells, columns, rows);
        if (capture.Height != cell.PixelHeight * rows) capture = native.CaptureCells(cells, columns, rows);
        Assert.True(capture.Styled, r.StyledUnavailableReason ?? "not styled");
        return capture;
    }

    private static void Save(GpuFrameCapture capture, string state, float density)
    {
        if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        SavePng(Path.Combine(directory, $"{capture.Backend}-e8b1-{state}-{density:0}x.png"), capture.Width, capture.Height, capture.Rgba);
    }
}
