using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Tests;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R1e.2 on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>): the R1e.1 specimens drawn with the
/// project-authored <see cref="PixelFontFixture"/> (8x16 and 8x8) as cell font and UI font, as TVF and as TrueType with a
/// declared grid, under each <c>typography.pixelScaling</c>. Under whole-pixel scaling the two formats give the same
/// framebuffer, and every text cell read back from the GPU is its mask exactly: one colour where the mask is inked,
/// another where it is not, nothing between. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save
/// <c>{backend}-r1e2-{name}-{density}x.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class PixelScalingR1e2NativeTests
{
    private readonly ITestOutputHelper _output;

    public PixelScalingR1e2NativeTests(ITestOutputHelper output) => _output = output;

    private sealed class Fonts : IDisposable
    {
        public readonly ThemeTestFiles Files = new();

        public (string Ttf, string Tvf) Write(PixelFont font)
        {
            string ttf = Path.Combine(Files.Root, $"pixel{font.Width}x{font.Height}.ttf");
            string tvf = Path.Combine(Files.Root, $"pixel{font.Width}x{font.Height}.tvf");
            File.WriteAllBytes(ttf, font.TtfBytes());
            File.WriteAllBytes(tvf, font.TvfBytes());
            return (ttf, tvf);
        }

        public void Dispose() => Files.Dispose();
    }

    private static StyledTheme Theme(string? font, PixelFont pixel, StyledPixelScaling scaling,
        StyledBoldSynthesis bold = StyledBoldSynthesis.Auto) => StyledTheme.Light with
        {
            CellFace = font == null ? null : new StyledCellFace(font),
            Typography = StyledTheme.Light.Typography with
            {
                RegularPath = font,
                GraphicGlyphs = StyledGraphicGlyphs.FontPreferred,
                PixelScaling = scaling,
                PixelGridWidth = pixel.Width,
                PixelGridHeight = pixel.Height,
                BoldSynthesis = bold,
            },
        };

    [NativeGpuFact]
    public void Specimens_at_1x() => Specimens(1f);

    [NativeGpuFact]
    public void Specimens_at_2x() => Specimens(2f);

    private void Specimens(float density)
    {
        using var fonts = new Fonts();
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        if (density != 1f) r.RequestPixelDensity(density);
        using var scene = new GraphicGlyphsR1e1Scene();
        ScreenBuffer screen = scene.Root.Screen;
        Take(Theme(null, PixelFontFixture.Default, StyledPixelScaling.Fit), "none", out _);

        foreach (PixelFont pixel in new[] { PixelFontFixture.Default, PixelFontFixture.Of(8, 8, 7) })
        {
            (string ttf, string tvf) = fonts.Write(pixel);
            foreach (StyledPixelScaling scaling in Enum.GetValues<StyledPixelScaling>())
            {
                string name = $"{pixel.Width}x{pixel.Height}-{SdlPixelFit.Name(scaling)}";
                GpuFrameCapture tvfFrame = Take(Theme(tvf, pixel, scaling), "tvf-" + name, out IGpuGlyphSource tvfSource);
                SdlPixelFit tvfFit = Assert.IsType<SdlTvfCellGlyphs>(tvfSource).PixelFit;
                string tvfUi = r.UiTextForTesting!.Describe();
                GpuFrameCapture ttfFrame = Take(Theme(ttf, pixel, scaling), "ttf-" + name, out IGpuGlyphSource ttfSource);
                SdlThemeCellGlyphs ttfCells = Assert.IsType<SdlThemeCellGlyphs>(ttfSource);
                string ttfUi = r.UiTextForTesting!.Describe();
                int differing = Differing(tvfFrame, ttfFrame);
                _output.WriteLine($"{density}x {name}: cell {r.CellWidth}x{r.CellHeight}, tvf {tvfFit.Describe()}");
                _output.WriteLine($"    ttf {ttfCells.PixelFit.Describe()}; {differing} pixels differ from TVF");
                _output.WriteLine($"    ui tvf: {tvfUi}");
                _output.WriteLine($"    ui ttf: {ttfUi}");
                if (scaling == StyledPixelScaling.Fit)
                {
                    Assert.False(ttfCells.PixelFit.IsPixel);
                    continue;
                }

                // One contract: the same geometry, and the same framebuffer down to the byte.
                Assert.Equal(scaling, tvfFit.Effective);
                Assert.Equal(tvfFit, ttfCells.PixelFit);
                Assert.True(tvfFit.IsWhole);
                Assert.True(r.UiTextForTesting!.RegularIsPixelTrueType, ttfUi);
                Assert.Equal(0, differing);

                // Read back from the GPU: every text cell of the specimens is its mask, pixel for pixel.
                int verified = 0;
                for (uint y = 2; y < 18; y++)  // the specimen view: below the menu bar and the window frame
                    for (uint x = 3; x < 61; x++)
                    {
                        char ch = screen.GetChar(x, y).Character;
                        if (ch == ' ' || pixel.Bitmap(ch) == null) continue;
                        byte[] mask = ttfSource.GetAlpha(ttfSource.CreateKey(ch, GlyphPhase.Zero))!;
                        AssertCellIsMask(ttfFrame, (int)x, (int)y, r.CellWidth, r.CellHeight, mask, $"{name} '{ch}' at {x},{y}");
                        verified++;
                    }
                Assert.True(verified > 200, $"{name}: only {verified} cells verified");
                _output.WriteLine($"    {verified} cells verified pixel for pixel");
            }
        }

        GpuFrameCapture Take(StyledTheme theme, string name, out IGpuGlyphSource source)
        {
            r.StyledTheme = theme;
            GpuFrameCapture frame = session.Capture(scene.Root, styled: true);
            Assert.True(frame.Styled, r.StyledUnavailableReason ?? "not styled");
            Assert.Null(r.CellFontFallbackReason);
            Assert.Null(r.UiFontFallbackReason);
            source = r.CellSourceForTesting!;
            Save(frame, name, density);
            return frame;
        }
    }

    // Two colours only, the ink exactly where the mask is inked.
    private static void AssertCellIsMask(GpuFrameCapture frame, int cx, int cy, int cw, int ch, byte[] mask, string what)
    {
        uint? ink = null, paper = null;
        for (int y = 0; y < ch; y++)
            for (int x = 0; x < cw; x++)
            {
                byte a = mask[y * cw + x];
                Assert.True(a is 0 or 255, $"{what}: mask {x},{y} is {a}");
                int at = ((cy * ch + y) * frame.Width + cx * cw + x) * 4;
                uint rgba = BitConverter.ToUInt32(frame.Rgba, at);
                uint expected = a == 255 ? ink ??= rgba : paper ??= rgba;
                Assert.True(expected == rgba, $"{what}: pixel {x},{y} (mask {a}) is {rgba:X8}, not {expected:X8}");
            }
        if (ink != null && paper != null) Assert.NotEqual(ink, paper);
    }

    private static int Differing(GpuFrameCapture a, GpuFrameCapture b)
    {
        if (a.Width != b.Width || a.Height != b.Height) return -1;
        int count = 0;
        for (int i = 0; i < a.Rgba.Length; i += 4)
            if (a.Rgba[i] != b.Rgba[i] || a.Rgba[i + 1] != b.Rgba[i + 1] || a.Rgba[i + 2] != b.Rgba[i + 2]) count++;
        return count;
    }

    [NativeGpuFact]
    public void Each_key_rebuilds_only_what_it_changes_and_switching_back_is_exact()
    {
        using var fonts = new Fonts();
        (string ttf, _) = fonts.Write(PixelFontFixture.Default);
        PixelFont pixel = PixelFontFixture.Default;
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new GraphicGlyphsR1e1Scene();

        GpuFrameCapture fit = Show(Theme(ttf, pixel, StyledPixelScaling.Fit));
        int builds = r.CellFaceBuilds, ui = r.UiTypographyRebuilds;
        Assert.Equal(fit.Rgba, Show(Theme(ttf, pixel, StyledPixelScaling.Fit)).Rgba);   // equal theme: nothing rebuilt
        Assert.Equal((builds, ui), (r.CellFaceBuilds, r.UiTypographyRebuilds));

        GpuFrameCapture uniform = Show(Theme(ttf, pixel, StyledPixelScaling.Uniform));
        Assert.Equal((builds + 1, ui + 1), (r.CellFaceBuilds, r.UiTypographyRebuilds));
        Assert.NotEqual(fit.Rgba, uniform.Rgba);

        // The weight policy is UI text only: the cell font stays.
        Show(Theme(ttf, pixel, StyledPixelScaling.Fit));
        (builds, ui) = (r.CellFaceBuilds, r.UiTypographyRebuilds);
        GpuFrameCapture none = Show(Theme(ttf, pixel, StyledPixelScaling.Fit, StyledBoldSynthesis.None));
        Assert.Equal((builds, ui + 1), (r.CellFaceBuilds, r.UiTypographyRebuilds));
        Assert.Contains("boldSynthesis=none", r.UiTextForTesting!.Describe());

        // A grid change rebuilds the cell face (a new grid is a new face) and the UI text.
        Show(Theme(ttf, pixel, StyledPixelScaling.Uniform));
        (builds, ui) = (r.CellFaceBuilds, r.UiTypographyRebuilds);
        Show(Theme(ttf, PixelFontFixture.Of(8, 8, 7), StyledPixelScaling.Uniform));     // the wrong grid: refused, reported
        Assert.Equal((builds + 1, ui + 1), (r.CellFaceBuilds, r.UiTypographyRebuilds));
        Assert.Equal(StyledPixelScaling.Fit, Assert.IsType<SdlThemeCellGlyphs>(r.CellSourceForTesting).PixelFit.Effective);
        Assert.Contains("pixelFallback=", r.UiTextForTesting!.Describe());

        // Every state comes back exactly: no glyph of another policy is kept.
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(fit.Rgba, Show(Theme(ttf, pixel, StyledPixelScaling.Fit)).Rgba);
            Assert.Equal(uniform.Rgba, Show(Theme(ttf, pixel, StyledPixelScaling.Uniform)).Rgba);
            Assert.Equal(none.Rgba, Show(Theme(ttf, pixel, StyledPixelScaling.Fit, StyledBoldSynthesis.None)).Rgba);
        }
        Save(fit, "switch-fit", 1f);
        Save(uniform, "switch-uniform", 1f);
        Save(none, "switch-fit-boldNone", 1f);

        GpuFrameCapture Show(StyledTheme theme)
        {
            r.StyledTheme = theme;
            GpuFrameCapture frame = session.Capture(scene.Root, styled: true);
            Assert.True(frame.Styled, r.StyledUnavailableReason ?? "not styled");
            return frame;
        }
    }

    [NativeGpuFact]
    public void A_reloaded_theme_file_applies_the_keys()
    {
        using var fonts = new Fonts();
        string folder = fonts.Files.Theme("brand", ThemeTestFiles.Json("brand", extra:
            """ "typography": { "cellFont": "pixel.ttf", "uiFont": "pixel.ttf", "pixelScaling": "fit", "pixelGridWidth": 8, "pixelGridHeight": 16 } """));
        File.WriteAllBytes(Path.Combine(folder, "pixel.ttf"), PixelFontFixture.TtfBytes());
        string json = Path.Combine(folder, "theme.json");
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new GraphicGlyphsR1e1Scene();

        r.StyledTheme = Reload();
        GpuFrameCapture before = session.Capture(scene.Root, styled: true);
        Assert.Null(r.CellFontFallbackReason);
        File.WriteAllText(json, File.ReadAllText(json).Replace("\"fit\"", "\"independent\""));
        StyledTheme independent = Reload();
        Assert.Equal(StyledPixelScaling.Independent, independent.Typography.PixelScaling);
        r.StyledTheme = independent;
        GpuFrameCapture after = session.Capture(scene.Root, styled: true);
        Assert.NotEqual(before.Rgba, after.Rgba);
        SdlPixelFit fit = Assert.IsType<SdlThemeCellGlyphs>(r.CellSourceForTesting).PixelFit;
        Assert.Equal(StyledPixelScaling.Independent, fit.Effective);
        Assert.True(fit.IsWhole);
        Save(before, "reload-fit", 1f);
        Save(after, "reload-independent", 1f);

        StyledTheme Reload() => StyledThemeCatalog.Discover(fonts.Files.Root).Find("brand")!.Theme!;
    }

    // The Theme Designer's F9 surface fits the cell font exactly as an application in that theme does.
    [NativeGpuFact]
    public void The_embedded_preview_follows_the_scaling_like_the_screen()
    {
        const ushort columns = 160, rows = 48;
        using var fonts = new Fonts();
        (_, string tvf) = fonts.Write(PixelFontFixture.Default);
        using var scope = new ThemesDirectoryScope(Path.Combine(fonts.Files.Root, "staging"));
        string? style = Environment.GetEnvironmentVariable(SDLGpuOptions.StyleVariable);
        Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, "modern-light");
        IDriver? previous = TDisplay.driver;
        var driver = new SDLGpuDriver { ExtraWindowFlagsForTesting = SDL3.SDL.WindowFlags.Hidden };
        var shots = new Dictionary<string, (GpuFrameCapture Frame, GpuEmbeddedFrame Preview)>();
        var sources = new Dictionary<string, IGpuGlyphSource?>();
        try
        {
            driver.Initialize();
            driver.SetGridSize(columns, rows);
            SDLGpuRenderer renderer = driver.RendererForTesting!;
            string file = Path.Combine(fonts.Files.Theme(Path.Combine("themes", "brand"),
                ThemeTestFiles.Json("brand", "modern-dark", name: "Brand")), "theme.json");
            using (var h = new DesignerHarness(fonts.Files.Root, () => driver, file, columns, rows, driver))
            {
                E8b1Script.Select(h, "typography.cellFont");
                h.Key(Keys.kbF9);
                foreach (string scaling in new[] { "fit", "uniform", "independent", "fit-again" })
                {
                    h.Do(() =>
                    {
                        StyledThemeDocument document = h.Editor.Session.Document;
                        document.BeginEdit();
                        string reference = document.ImportFont(tvf);
                        Assert.True(document.SetProperty("typography.cellFont", StyledThemeValue.FromFonts([reference]), out string? e1), e1);
                        Assert.True(document.SetProperty("typography.pixelScaling", StyledThemeValue.FromChoice(scaling.Replace("-again", "")), out string? e2), e2);
                        h.App.Live.Window!.View.Theme = document.CreateSnapshot();
                        document.CancelEdit();
                        document.DiscardUnusedImports();
                    });
                    Take(h, scaling);
                }
                h.Key(Keys.kbF8);
                h.Alt('X').Run();
            }

            void Take(DesignerHarness h, string name)
            {
                Task<GpuFrameCapture>? pending = null;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    h.Do(() =>
                    {
                        pending = renderer.RequestCaptureForTesting((uint)(renderer.CellWidth * columns),
                            (uint)(renderer.CellHeight * rows), TimeSpan.FromSeconds(10));
                        h.App.Redraw();
                    }, "request " + name);
                    h.Do(() =>
                    {
                        Assert.True(renderer.Completes(pending!), "capture timed out: " + name);
                        shots[name] = (pending.Result, driver.EmbeddedFrames.Single());
                        sources[name] = renderer.EmbeddedPipelineForTesting?.FaceSourceForTesting;
                        Assert.Null(h.App.Live.Window?.View.Problem);
                    }, "read " + name);
                }
            }
        }
        finally
        {
            TDisplay.driver = driver;
            driver.Shutdown();
            TDisplay.driver = previous;
            Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, style);
        }

        foreach ((string name, var shot) in shots) Save(shot.Frame, "preview-" + name, 1f);
        foreach (string name in new[] { "fit", "uniform", "independent" })
        {
            SdlTvfCellGlyphs source = Assert.IsType<SdlTvfCellGlyphs>(sources[name]);
            StyledPixelScaling expected = Enum.Parse<StyledPixelScaling>(name, ignoreCase: true);
            Assert.Equal(expected, shots[name].Preview.Content.Theme.Typography.PixelScaling);
            Assert.Equal(expected, source.PixelFit.Requested);
            _output.WriteLine($"preview {name}: {source.PixelFit.Describe()}");
            AssertLikeTheScreen(shots[name].Frame, shots[name].Preview, tvf);
        }
        Assert.NotSame(sources["fit"], sources["uniform"]);
        Assert.NotSame(sources["uniform"], sources["independent"]);
        Assert.Equal(shots["fit"].Frame.Rgba, shots["fit-again"].Frame.Rgba);
    }

    // The surface is what the screen draws in that theme with the font as a file.
    private static void AssertLikeTheScreen(GpuFrameCapture frame, GpuEmbeddedFrame preview, string font)
    {
        GpuEmbeddedContent content = preview.Content;
        using var alone = NativeThemeSession.Open();
        alone.Renderer.SetCursor(content.CaretX, content.CaretY, content.CaretType);
        alone.Renderer.SetStyledHover(-1, -1);
        alone.Renderer.StyledEnabled = true;
        alone.Renderer.StyledTheme = content.Theme with { CellFace = new StyledCellFace(font) };
        alone.Renderer.SceneFrame = new Semantics.SemanticSnapshot(1, ScreenGeneration.Current, content.Scene.Scene,
            content.Scene.ShadowUnder.ToArray(), content.Scene.CoverUnder.ToArray());
        GpuFrameCapture whole = alone.CaptureCells(content.Cells, (uint)content.Columns, (uint)content.Rows);
        int cw = whole.Width / content.Columns, ch = whole.Height / content.Rows;
        foreach (Semantics.CellRect v in preview.Visible)
            for (int y = v.Y * ch; y < v.Bottom * ch; y++)
            {
                var shown = frame.Rgba.AsSpan((y * frame.Width + v.X * cw) * 4, v.Width * cw * 4);
                var expected = whole.Rgba.AsSpan(((y - preview.Y * ch) * whole.Width + (v.X - preview.X) * cw) * 4, v.Width * cw * 4);
                Assert.True(shown.SequenceEqual(expected), $"pixel row {y} differs from the screen in that theme");
            }
    }

    private static void Save(GpuFrameCapture frame, string name, float density)
    {
        if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        SavePng(Path.Combine(directory, $"{frame.Backend}-r1e2-{name}-{density:0}x.png"), frame.Width, frame.Height, frame.Rgba);
    }
}
