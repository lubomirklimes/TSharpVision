using System.Diagnostics;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Tests;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R2c on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>; the backend from
/// <c>TSHARPVISION_SDLGPU_BACKEND</c>), through the production driver, designer and event loop: a theme whose cell font
/// owns the grid is drawn in the live preview, in the preview's own cells, exactly as an application in that theme draws
/// it; the editor keeps its cell; the surface's own font set lives as long as the preview. Project fixtures only
/// (<see cref="PixelFontFixture"/>), no private font. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save
/// <c>{backend}-r2c-{font}.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class PreviewGeometryR2cNativeTests
{
    private const ushort Columns = 120, Rows = 37;

    private readonly ITestOutputHelper _output;

    public PreviewGeometryR2cNativeTests(ITestOutputHelper output) => _output = output;

    private sealed record Shot(GpuFrameCapture Frame, GpuEmbeddedFrame Preview, StyledThemePreviewDiagnostics Diagnostics);

    [NativeGpuTheory]
    [InlineData(6, 6, 5, "tvf")]
    [InlineData(8, 8, 7, "tvf")]
    [InlineData(8, 10, 8, "tvf")]
    [InlineData(8, 16, 13, "tvf")]
    [InlineData(8, 16, 13, "ttf")]
    public void A_font_owned_grid_is_drawn_in_the_preview_like_an_application_in_that_theme(int w, int h, int b, string format)
    {
        PixelFont pixel = PixelFontFixture.Of(w, h, b);
        string extra = format == "ttf"
            ? $$""" "typography": { "cellFont": "cell.ttf", "cellGrid": "font", "graphicGlyphs": "fontPreferred", "pixelScaling": "uniform", "pixelGridWidth": {{w}}, "pixelGridHeight": {{h}} } """
            : """ "typography": { "cellFont": "cell.tvf", "cellGrid": "font", "graphicGlyphs": "fontPreferred" } """;
        string name = $"{format}-{w}x{h}";
        byte[] font = format == "ttf" ? pixel.TtfBytes() : pixel.TvfBytes();
        Shot? shot = null;
        WithDesigner(extra, font, $"cell.{format}", (driver, renderer, harness, _) =>
        {
            harness.Key(Keys.kbF9);
            WaitForPreview(harness, driver, d => d.GridState == "applied");
            harness.Do(() => { }); // one more frame with the final content
            Take(harness, driver, renderer, s => shot = s, name);
            harness.Do(() =>
            {
                Shot s = shot!;
                PreviewGeometry g = s.Preview.Content.Geometry;
                Assert.Equal(PreviewGridState.Applied, s.Preview.Content.Grid.State);
                Assert.NotNull(g.Grid);
                (int kx, int ky) = g.Grid!.Value.PixelFactors(g.Density);
                Assert.Equal((w * kx, h * ky), (g.CellWidth, g.CellHeight));
                Assert.Equal((renderer.CellWidth, renderer.CellHeight), (g.HostCellWidth, g.HostCellHeight)); // the editor's cell
                Assert.Null(renderer.ActiveGridForTesting);                                                 // is untouched
                Assert.True(s.Diagnostics.IsCurrent, "the report is not of the shown content");
                Assert.Empty(s.Diagnostics.Findings);
                Assert.Equal(g.SameCellAsHost ? 0 : 1, renderer.OwnedEmbeddedFontSets);
                Assert.Equal((g.Width, g.Height), renderer.EmbeddedTextureSizeForTesting);
                _output.WriteLine($"{s.Frame.Backend} {name}: host {g.HostCellWidth}x{g.HostCellHeight}, preview cell " +
                    $"{g.CellWidth}x{g.CellHeight}, {g.Columns}x{g.Rows} cells, margin {g.MarginX}x{g.MarginY}");
            });
            harness.Key(Keys.kbF8);
            WaitForRelease(harness, driver);
            harness.Do(() =>
            {
                Assert.Equal(0, renderer.LiveEmbeddedSurfaces);
                Assert.Equal(0, renderer.OwnedEmbeddedFontSets);
            });
            harness.Alt('X');
        });

        // After the designer's driver has shut down: a second SDL renderer does not share SDL with it.
        using var files = new ThemeTestFiles();
        string fontPath = Path.Combine(files.Root, $"cell.{format}");
        File.WriteAllBytes(fontPath, font);
        AssertLikeAnApplication(shot!, fontPath, name);
    }

    [NativeGpuFact]
    public void Switching_the_grid_and_reopening_hold_their_resources_and_report_once_per_change()
    {
        PixelFont pixel = PixelFontFixture.Of(8, 10, 8);
        WithDesigner(""" "typography": { "cellFont": "cell.tvf", "graphicGlyphs": "fontPreferred" } """, pixel.TvfBytes(), "cell.tvf",
            (driver, renderer, harness, _) =>
            {
                long changes = 0, reports = 0, sets = 0;
                var times = new List<double>();
                harness.Key(Keys.kbF9);
                WaitForPreview(harness, driver, d => d.GridState == "not requested");
                for (int i = 0; i < 4; i++)
                {
                    string value = i % 2 == 0 ? "font" : "base";
                    var clock = new Stopwatch();
                    harness.Do(() =>
                    {
                        changes = renderer.EmbeddedCellChanges;
                        clock.Start();
                        Assert.True(harness.Editor.Session.Document.SetProperty("typography.cellGrid", StyledThemeValue.FromChoice(value), out string? error), error);
                        harness.Editor.DocumentChanged();
                    });
                    WaitForPreview(harness, driver, d => d.GridState == (value == "font" ? "applied" : "not requested"));
                    harness.Do(() =>
                    {
                        clock.Stop();
                        times.Add(clock.Elapsed.TotalMilliseconds);
                        Assert.Equal(changes + 1, renderer.EmbeddedCellChanges);
                        Assert.Equal(value == "font" ? 1 : 0, renderer.OwnedEmbeddedFontSets);
                        Assert.True(renderer.OwnedEmbeddedFontSets <= 1);
                        reports = renderer.EmbeddedReports;
                    });
                    // Frames that change nothing build no report and no font.
                    for (int f = 0; f < 5; f++)
                        harness.Do(() =>
                        {
                            Assert.Single(driver.EmbeddedFrames);
                            PixelGraphicsSynchronization.BeforePresent(harness.App);
                            harness.App.Redraw();
                        });
                    harness.Do(() =>
                    {
                        Assert.Equal(reports, renderer.EmbeddedReports);
                        sets = renderer.EmbeddedFontSetBuilds;
                    });
                }
                for (int i = 0; i < 10; i++) harness.Key(Keys.kbF8).Key(Keys.kbF9);
                harness.Key(Keys.kbF8);
                WaitForRelease(harness, driver);
                harness.Do(() =>
                {
                    Assert.Equal(0, renderer.LiveEmbeddedSurfaces);
                    Assert.Equal(0, renderer.OwnedEmbeddedFontSets);
                    _output.WriteLine($"cell changes {renderer.EmbeddedCellChanges}, font sets built {renderer.EmbeddedFontSetBuilds}, " +
                        $"reports {renderer.EmbeddedReports}; edit to drawn (ms) {string.Join(", ", times.Select(t => t.ToString("0.0")))}");
                });
                harness.Alt('X'); // the last edit restores the opened value: nothing to save
            });
    }

    /// <summary>TV20-R2d-B (A3): the Cell grid note follows what the renderer did, not the setting.</summary>
    [NativeGpuFact]
    public void The_cell_grid_note_tells_refused_applied_and_stale_apart()
    {
        PixelFont pixel = PixelFontFixture.Of(8, 8, 7);
        WithDesigner(""" "typography": { "cellFont": "cell.ttf", "cellGrid": "font", "graphicGlyphs": "fontPreferred" } """,
            pixel.TtfBytes(), "cell.ttf", (driver, _, harness, _) =>
            {
                string Note() => harness.App.Live.Window!.NoteText;
                void Set(string key, StyledThemeValue value) => harness.Do(() =>
                {
                    Assert.True(harness.Editor.Session.Document.SetProperty(key, value, out string? error), error);
                    harness.Editor.DocumentChanged();
                });
                harness.Do(() => harness.Editor.ShowProperty("typography.cellGrid")).Key(Keys.kbF9);
                WaitForPreview(harness, driver, d => d.GridState == "refused");
                harness.Do(() => { }).Do(() => Assert.Equal("Font grid refused, base cell; Ctrl+T.", Note()));
                Set("typography.pixelGridWidth", StyledThemeValue.FromNumber(8));
                Set("typography.pixelGridHeight", StyledThemeValue.FromNumber(8));
                Set("typography.pixelScaling", StyledThemeValue.FromChoice("uniform"));
                WaitForPreview(harness, driver, d => d.GridState == "applied");
                harness.Do(() => { }).Do(() => Assert.Equal("The font's cell, own grid; Ctrl+T.", Note()));
                // An entry that is no value: the sample keeps the last valid state, and the note says so.
                harness.Do(() => harness.Editor.ShowProperty("metrics.controlRadius")).Alt('V').Type("x").Key(Keys.kbEnter)
                    .Do(() => harness.Editor.ShowProperty("typography.cellGrid"))
                    .Do(() => { }).Do(() =>
                    {
                        Assert.StartsWith("STALE", harness.App.Live.Window!.StateText);
                        Assert.Equal("Last valid state: font grid; Ctrl+T.", Note());
                    })
                    .Key(Keys.kbCtrlZ, 4) // the entry, then the three settings
                    .Alt('X');
            });
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────────────────────────────────────

    private static void WithDesigner(string extra, byte[] font, string fontName,
        Action<SDLGpuDriver, SDLGpuRenderer, DesignerHarness, string> script)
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
            driver.SetGridSize(Columns, Rows);
            SDLGpuRenderer renderer = driver.RendererForTesting!;
            string folder = files.Theme(Path.Combine("themes", "brand"), ThemeTestFiles.Json("brand", extra: extra));
            string fontPath = Path.Combine(folder, fontName);
            File.WriteAllBytes(fontPath, font);
            using var h = new DesignerHarness(files.Root, () => driver, Path.Combine(folder, "theme.json"), Columns, Rows, driver);
            script(driver, renderer, h, fontPath);
            h.Run(); // each script ends with Alt+X
        }
        finally
        {
            TDisplay.driver = driver;
            driver.Shutdown();
            TDisplay.driver = previous;
            Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, style);
        }
    }

    // Steps until the preview's report is current and passes (a TrueType pixel face is checked by the renderer).
    // A hidden window may present nothing (Vulkan acquires no swapchain image for it): each step requests a captured
    // frame, which renders whatever the window shows, and the next step waits for it.
    private static void Frame(DesignerHarness h, SDLGpuDriver driver, Func<bool> done, string what)
    {
        SDLGpuRenderer renderer = driver.RendererForTesting!;
        Task<GpuFrameCapture>? pending = null;
        h.Do(() =>
        {
            if (done()) return;
            driver.ServiceGridState();
            PixelGraphicsSynchronization.BeforePresent(h.App);
            pending = renderer.RequestCaptureForTesting((uint)(renderer.CellWidth * Columns),
                (uint)(renderer.CellHeight * Rows), TimeSpan.FromSeconds(10));
            h.App.Redraw();
        }, "request " + what);
        h.Do(() =>
        {
            if (pending is { } p) Assert.True(renderer.Completes(p), "capture timed out: " + what);
            pending = null;
        }, "read " + what);
    }

    private static void WaitForPreview(DesignerHarness h, SDLGpuDriver driver, Func<StyledThemePreviewDiagnostics, bool> ready)
    {
        bool Ready() => h.App.Live.Diagnostics is { IsCurrent: true } d && ready(d);
        for (int i = 0; i < 40; i++) Frame(h, driver, Ready, "wait for the preview");
        h.Do(() => Assert.True(Ready(), $"the preview never got there: {string.Join(" | ", h.App.Live.Diagnostics?.Details ?? [])}"));
    }

    // The renderer releases a withdrawn surface when it draws the next frame without it. One frame is always drawn
    // first (TV20-R2d): with none, a frame taken before the close could still build its surface after the count was 0.
    private static void WaitForRelease(DesignerHarness h, SDLGpuDriver driver)
    {
        SDLGpuRenderer renderer = driver.RendererForTesting!;
        Frame(h, driver, () => false, "draw without the preview");
        for (int i = 0; i < 10; i++) Frame(h, driver, () => renderer.LiveEmbeddedSurfaces == 0, "wait for the release");
    }

    private static void Take(DesignerHarness h, SDLGpuDriver driver, SDLGpuRenderer renderer, Action<Shot> taken, string name)
    {
        Task<GpuFrameCapture>? pending = null;
        h.Do(() =>
        {
            pending = renderer.RequestCaptureForTesting((uint)(renderer.CellWidth * Columns), (uint)(renderer.CellHeight * Rows),
                TimeSpan.FromSeconds(10));
            h.App.Redraw();
        }, "request " + name);
        h.Do(() =>
        {
            Assert.True(renderer.Completes(pending!), "capture timed out: " + name);
            GpuFrameCapture frame = pending.Result;
            Save(frame, name);
            taken(new Shot(frame, Assert.Single(driver.EmbeddedFrames), h.App.Live.Diagnostics!));
        }, "read " + name);
    }

    // The preview's grid, pixel for pixel, is what a renderer that applies the same grid draws for the same theme,
    // scene and cells. Only the visible host cells are compared, and in them only the grid (the margin is letterbox).
    private void AssertLikeAnApplication(Shot shot, string fontPath, string name)
    {
        GpuEmbeddedFrame preview = shot.Preview;
        GpuEmbeddedContent content = preview.Content;
        PreviewGeometry g = content.Geometry;
        using var alone = NativeThemeSession.Open();
        SDLGpuRenderer r = alone.Renderer;
        r.RequestGrid(g.Grid);
        r.SetCursor(content.CaretX, content.CaretY, content.CaretType);
        r.SetStyledHover(-1, -1);
        r.StyledEnabled = true;
        r.StyledTheme = content.Theme with { CellFace = content.Theme.CellFace! with { Path = fontPath } }; // the file, not the snapshot
        r.SceneFrame = new Semantics.SemanticSnapshot(1, ScreenGeneration.Current, content.Scene.Scene,
            content.Scene.ShadowUnder.ToArray(), content.Scene.CoverUnder.ToArray());
        GpuFrameCapture whole = alone.CaptureCells(content.Cells, (uint)content.Columns, (uint)content.Rows);
        if (whole.Height != g.CellHeight * content.Rows) whole = alone.CaptureCells(content.Cells, (uint)content.Columns, (uint)content.Rows);
        Save(whole, name + "-application");
        Assert.Equal((g.CellWidth * content.Columns, g.CellHeight * content.Rows), (whole.Width, whole.Height));

        int ox = preview.X * g.HostCellWidth, oy = preview.Y * g.HostCellHeight;
        int gridRight = ox + g.Columns * g.CellWidth, gridBottom = oy + g.Rows * g.CellHeight;
        long compared = 0;
        foreach (Semantics.CellRect v in preview.Visible)
        {
            int x0 = Math.Max(v.X * g.HostCellWidth, ox), x1 = Math.Min(v.Right * g.HostCellWidth, gridRight);
            int y0 = Math.Max(v.Y * g.HostCellHeight, oy), y1 = Math.Min(v.Bottom * g.HostCellHeight, gridBottom);
            for (int y = y0; y < y1; y++)
            {
                if (x1 <= x0) break;
                var shown = shot.Frame.Rgba.AsSpan((y * shot.Frame.Width + x0) * 4, (x1 - x0) * 4);
                var expected = whole.Rgba.AsSpan(((y - oy) * whole.Width + (x0 - ox)) * 4, (x1 - x0) * 4);
                if (!shown.SequenceEqual(expected))
                {
                    int at = 0;
                    while (shown.Slice(at * 4, 4).SequenceEqual(expected.Slice(at * 4, 4))) at++;
                    Assert.Fail($"{name}: pixel ({x0 + at}, {y}) differs from an application in that theme " +
                        $"(preview cell {(x0 + at - ox) / g.CellWidth},{(y - oy) / g.CellHeight})");
                }
                compared += x1 - x0;
            }
        }
        Assert.True(compared > 10_000, $"{name}: only {compared} pixels compared");
        _output.WriteLine($"{name}: {compared} pixels equal to the application's");
    }

    private static void Save(GpuFrameCapture frame, string name)
    {
        if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        SavePng(Path.Combine(directory, $"{frame.Backend}-r2c-{name}.png"), frame.Width, frame.Height, frame.Rgba);
    }
}
