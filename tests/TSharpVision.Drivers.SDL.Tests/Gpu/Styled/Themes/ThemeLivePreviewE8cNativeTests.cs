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
/// TV20e-8c on the real GPU through the production driver and event loop (opt-in). The preview's pixels are those of an
/// application in that theme, the editor's are its own, and closing gives the very frame from before. Set
/// <c>TSV_STYLED_CAPTURE_DIR</c> to save <c>{backend}-e8c-{scene}-{columns}x{rows}-{density}x.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class ThemeLivePreviewE8cNativeTests
{
    private readonly ITestOutputHelper _output;

    public ThemeLivePreviewE8cNativeTests(ITestOutputHelper output) => _output = output;

    private sealed record Shot(string Name, GpuFrameCapture Frame, GpuEmbeddedFrame? Preview, long Renders, long FontBuilds);

    [NativeGpuFact]
    public void Preview_120x37_at_1x() => Run(120, 37, 1, "modern-light");

    [NativeGpuTheory]
    [AtariInlineData("atari-8")]
    public void Preview_120x37_at_1x_with_an_Atari_font(string font) => Run(120, 37, 1, "modern-light", font);

    [NativeGpuFact] // 26 rows: the capture limit is 16 MiB
    public void Preview_120x26_at_2x() => Run(120, 26, 2, "modern-light");

    [NativeGpuFact]
    public void Preview_80x25_at_1x_from_a_dark_editor() => Run(80, 25, 1, "modern-dark");

    [NativeGpuFact]
    public void Preview_80x25_at_2x() => Run(80, 25, 2, "modern-light");

    [NativeGpuFact]
    public void Preview_120x26_at_1x_from_a_classic_editor() => Run(120, 26, 1, "classic");

    [NativeGpuFact]
    public void A_font_that_will_not_open_is_reported_and_reopening_leaks_no_surface()
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(Path.Combine(files.Root, "staging"));
        IDriver? previous = TDisplay.driver;
        var driver = new SDLGpuDriver { ExtraWindowFlagsForTesting = SDL3.SDL.WindowFlags.Hidden };
        string? style = Environment.GetEnvironmentVariable(SDLGpuOptions.StyleVariable);
        Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, "modern-light");
        try
        {
            driver.Initialize();
            driver.SetGridSize(120, 37);
            SDLGpuRenderer renderer = driver.RendererForTesting!;
            string file = Path.Combine(files.Theme(Path.Combine("themes", "brand"), ThemeTestFiles.Json("brand",
                extra: """ "typography": { "uiFont": "broken.ttf" } """)), "theme.json");
            files.WriteFile(Path.Combine("themes", "brand"), "broken.ttf", ThemeTestFiles.FakeFont()); // signature only
            using var h = new DesignerHarness(files.Root, () => driver, file, 120, 37, driver);
            h.Key(Keys.kbF9);
            Frame();
            h.Do(() => { }).Do(() => // the renderer's report is posted
            {
                Assert.Contains("could not be opened", h.App.Live.Window!.View.Problem);
                Assert.Contains("could not be opened", h.App.Live.Window.NoteText);
                Assert.Equal(1, renderer.LiveEmbeddedSurfaces);
            });
            for (int i = 0; i < 10; i++)
            {
                h.Key(Keys.kbF8);
                Frame();
                h.Do(() => Assert.Equal(0, renderer.LiveEmbeddedSurfaces));
                h.Key(Keys.kbF9);
                Frame();
                h.Do(() => Assert.Equal(1, renderer.LiveEmbeddedSurfaces));
            }
            // A resize of the window: one surface, one new texture of the new size.
            long textures = 0;
            h.Do(() =>
            {
                textures = renderer.EmbeddedTexturesCreated;
                driver.SetGridSize(80, 25);
            });
            h.Do(() => { });
            h.Key(Keys.kbF9); // on the narrow screen it was behind the editor, which kept the focus: F9 activates it
            Frame();
            h.Do(() =>
            {
                GpuEmbeddedFrame resized = Assert.Single(driver.EmbeddedFrames);
                Assert.Equal((h.App.Live.Window!.View.size.x, h.App.Live.Window.View.size.y),
                    (resized.Content.Columns, resized.Content.Rows));
                Assert.False(h.App.Live.IsDocked);
                Assert.Equal(1, renderer.LiveEmbeddedSurfaces);
                Assert.Equal(textures + 1, renderer.EmbeddedTexturesCreated);
            });
            h.Alt('X').Run();

            void Frame()
            {
                Task<GpuFrameCapture>? pending = null;
                h.Do(() =>
                {
                    pending = renderer.RequestCaptureForTesting((uint)(renderer.CellWidth * TScreen.ScreenWidth),
                        (uint)(renderer.CellHeight * TScreen.ScreenHeight), TimeSpan.FromSeconds(10));
                    h.App.Redraw();
                });
                h.Do(() => Assert.True(renderer.Completes(pending!)));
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

    private void Run(ushort columns, ushort rows, int density, string look, string fontOf = PackagedThemes.ComputerId)
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(Path.Combine(files.Root, "staging"));
        string? style = Environment.GetEnvironmentVariable(SDLGpuOptions.StyleVariable);
        Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, look);
        IDriver? previous = TDisplay.driver;
        var driver = new SDLGpuDriver { ExtraWindowFlagsForTesting = SDL3.SDL.WindowFlags.Hidden };
        var shots = new Dictionary<string, Shot>();
        try
        {
            driver.Initialize();
            driver.SetGridSize(columns, rows);
            SDLGpuRenderer renderer = driver.RendererForTesting!;
            if (density != 1) renderer.RequestPixelDensity(density);
            string file = Path.Combine(files.Theme(Path.Combine("themes", "brand"),
                ThemeTestFiles.Json("brand", "modern-dark", name: "Brand")), "theme.json");
            files.WriteFile("downloads", "mark.png", ThemeTestFiles.Png(48, 48, 0xFFC000FF));
            string bundledFont = PackagedThemes.FontPathOf(fontOf);

            using (var h = new DesignerHarness(files.Root, () => driver, file, columns, rows, driver))
            {
                int live = -1;
                E8b1Script.Select(h, "colors.accent");
                Take(h, "editor");
                h.Key(Keys.kbF9);
                Take(h, "open");
                Take(h, "open-idle");

                // Every colour hostile and every metric extreme, on the surface alone (the editor's swatches would
                // rightly show an edit): not one pixel outside it may follow.
                h.Do(() =>
                {
                    StyledThemeDocument document = h.Editor.Session.Document;
                    document.BeginEdit();
                    foreach (string key in StyledThemeDocument.ColorKeys) document.SetColor(key, "#FF00FF");
                    foreach (string key in StyledThemeDocument.PropertyKeys)
                    {
                        StyledThemeProperty property = document.GetProperty(key);
                        if (property.Section is not "metrics") continue;
                        document.SetProperty(key, StyledThemeValue.FromNumber(property.Maximum!.Value), out _);
                    }
                    h.App.Live.Window!.View.Theme = document.CreateSnapshot();
                    document.CancelEdit();
                });
                Take(h, "hostile");
                h.Do(() => h.App.Live.Refresh());
                Take(h, "restored");

                Change(h, document => document.SetColor("cellPalette.blue", "#703090"));
                Take(h, "palette");
                h.Key(Keys.kbCtrlZ);
                Take(h, "undone");
                h.Key(Keys.kbCtrlY);
                Change(h, document => Assert.True(document.SetProperty("decoration.buttons", StyledThemeValue.FromChoice("bevel"), out _)));
                Take(h, "decoration");
                Change(h, document => Assert.True(document.SetProperty("metrics.borderWidth",
                    StyledThemeValue.FromNumber(document.GetProperty("metrics.borderWidth").Maximum!.Value), out _)));
                Take(h, "geometry");
                Change(h, document =>
                {
                    string font = document.ImportFont(bundledFont);
                    Assert.True(document.SetProperty("typography.uiFont", StyledThemeValue.FromFonts([font]), out _));
                });
                Take(h, "font");
                Change(h, document =>
                {
                    string logo = document.ImportLogo(Path.Combine(files.Root, "downloads", "mark.png"));
                    Assert.True(document.SetProperty("assets.logo.path", StyledThemeValue.FromAsset(logo), out _));
                });
                Take(h, "logo");

                // Over the editor, the picker and the preview cannot be seen together.
                if (columns >= 120)
                {
                    E8b1Script.Select(h, "colors.accent");
                    Take(h, "committed");
                    h.Key(Keys.kbEnter).Type("#FF3030");
                    Take(h, "candidate");
                    h.Key(Keys.kbEsc);
                    Take(h, "cancelled");
                }

                // Back to the state and the selection from before F9: the editor is then that editor.
                E8b1Script.Select(h, "colors.accent");
                h.Do(() =>
                {
                    h.Editor.Session.Revert();
                    h.Editor.DocumentChanged();
                    h.Editor.SetStatus("Opened. The file changes only on Save.");
                });
                h.Key(Keys.kbF8);
                Take(h, "closed");
                h.Do(() => live = renderer.LiveEmbeddedSurfaces);
                h.Alt('X').Run();

                Assert.Equal(0, live); // every GPU resource of the surface is released
                Assert.Equal(["theme.json"], Directory.GetFileSystemEntries(Path.GetDirectoryName(file)!).Select(p => Path.GetFileName(p)!));
            }

            void Change(DesignerHarness h, Action<StyledThemeDocument> edit) => h.Do(() =>
            {
                StyledThemeDocument document = h.Editor.Session.Document;
                document.BeginEdit();
                edit(document);
                document.EndEdit();
                h.Editor.DocumentChanged();
            });

            void Take(DesignerHarness h, string name)
            {
                Task<GpuFrameCapture>? pending = null;
                uint width = 0, height = 0;
                for (int attempt = 0; attempt < 2; attempt++) // a density change applies with the first frame after it
                {
                    h.Do(() =>
                    {
                        (width, height) = ((uint)(renderer.CellWidth * columns), (uint)(renderer.CellHeight * rows));
                        pending = renderer.RequestCaptureForTesting(width, height, TimeSpan.FromSeconds(10));
                        h.App.Redraw(); // a frame to present
                    }, "request " + name);
                    h.Do(() =>
                    {
                        Assert.True(renderer.Completes(pending!), "capture timed out: " + name);
                        shots[name] = new Shot(name, pending.Result, driver.EmbeddedFrames.SingleOrDefault(),
                            renderer.EmbeddedRenders, renderer.EmbeddedFontBuilds);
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

        string backend = shots["editor"].Frame.Backend;
        bool docked = columns >= 120;
        if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            foreach (Shot shot in shots.Values)
                SavePng(Path.Combine(directory, $"{backend}-e8c-{shot.Name}-{look}-{columns}x{rows}-{density}x.png"),
                    shot.Frame.Width, shot.Frame.Height, shot.Frame.Rgba);
        }

        Assert.Equal(shots["editor"].Frame.Rgba, shots["closed"].Frame.Rgba); // byte for byte
        Assert.Equal(shots["open"].Renders, shots["open-idle"].Renders);      // unchanged: composed, not drawn again
        Assert.Equal(Surface(shots["open"]), Surface(shots["restored"]));
        Assert.Equal(Surface(shots["open"]), Surface(shots["undone"]));
        Assert.Equal(shots["open"].FontBuilds, shots["geometry"].FontBuilds); // colours and geometry build no font
        var changes = new List<(string, string)> { ("open", "hostile"), ("palette", "decoration"), ("decoration", "geometry"), ("geometry", "font") };
        if (docked)
        {
            Assert.Equal(Surface(shots["committed"]), Surface(shots["cancelled"]));
            Assert.Equal(shots["committed"].FontBuilds, shots["cancelled"].FontBuilds);
            changes.Add(("committed", "candidate"));
        }
        // Only where the sample has room for its palette window; elsewhere the note says so.
        (_, bool details) = ThemeDesigner.Preview.LiveSample.Shows(shots["open"].Preview!.Content.Columns, shots["open"].Preview!.Content.Rows);
        if (details) changes.Add(("restored", "palette"));
        foreach ((string from, string to) in changes)
            Assert.False(Surface(shots[from]).AsSpan().SequenceEqual(Surface(shots[to])), $"{to} does not show");
        if (columns >= 120 && rows >= 30)
            Assert.False(Surface(shots["font"]).AsSpan().SequenceEqual(Surface(shots["logo"])), "the logo does not show");

        // No pixel of the hostile theme outside the surface: there the frame is the one from before it.
        Shot hostile = shots["hostile"];
        byte[] before = shots["open"].Frame.Rgba;
        int width0 = hostile.Frame.Width / columns, height0 = hostile.Frame.Height / rows;
        long outside = 0, inside = 0;
        for (int y = 0; y < hostile.Frame.Height; y++)
            for (int x = 0; x < hostile.Frame.Width; x++)
            {
                int i = (y * hostile.Frame.Width + x) * 4;
                bool magenta = hostile.Frame.Rgba[i] > 250 && hostile.Frame.Rgba[i + 1] < 5 && hostile.Frame.Rgba[i + 2] > 250;
                bool changed = hostile.Frame.Rgba[i] != before[i] || hostile.Frame.Rgba[i + 1] != before[i + 1]
                    || hostile.Frame.Rgba[i + 2] != before[i + 2];
                if (!magenta && !changed) continue;
                if (hostile.Preview!.Visible.Any(v => v.Contains(x / width0, y / height0)))
                {
                    if (magenta) inside++;
                }
                else if (changed) outside++;
            }
        Assert.Equal(0, outside);
        Assert.True(inside > 1000, $"{inside} hostile pixels");

        int compared = AssertSameAsAnApplicationInThatTheme(shots.Values, density);
        _output.WriteLine($"E8C {backend} {look} {columns}x{rows} {density}x: {shots.Count} frames, {compared} surfaces equal a whole screen in that theme");
    }

    // The same renderer code path: the surface's cells and scene as a whole screen in the snapshot's theme.
    private static int AssertSameAsAnApplicationInThatTheme(IEnumerable<Shot> shots, int density)
    {
        int compared = 0;
        foreach (Shot shot in shots)
        {
            if (shot.Preview is not { } preview || shot.Name is "open-idle" or "restored" or "undone" or "cancelled") continue;
            GpuEmbeddedContent content = preview.Content;
            using var fonts = new ThemeTestFiles(); // outlives the session, which holds them
            string? File_(string? path)
            {
                if (path == null || !content.Fonts.TryGetValue(path, out byte[]? bytes)) return path;
                string name = Path.GetFileName(path);
                fonts.WriteFile("fonts", name, bytes);
                return Path.Combine(fonts.Root, "fonts", name);
            }
            StyledTheme theme = content.Theme with
            {
                Typography = content.Theme.Typography with
                {
                    RegularPath = File_(content.Theme.Typography.RegularPath),
                    SemiboldPath = File_(content.Theme.Typography.SemiboldPath),
                },
            };
            using var alone = NativeThemeSession.Open();
            if (density != 1) alone.Renderer.RequestPixelDensity(density);
            alone.Renderer.SetCursor(content.CaretX, content.CaretY, content.CaretType);
            alone.Renderer.SetStyledHover(-1, -1);
            alone.Renderer.StyledEnabled = true;
            alone.Renderer.StyledTheme = theme;
            alone.Renderer.SceneFrame = new Semantics.SemanticSnapshot(1, ScreenGeneration.Current, content.Scene.Scene,
                content.Scene.ShadowUnder.ToArray(), content.Scene.CoverUnder.ToArray());
            GpuFrameCapture whole = alone.CaptureCells(content.Cells, (uint)content.Columns, (uint)content.Rows);
            Assert.True(whole.Styled);

            int cw = whole.Width / content.Columns, ch = whole.Height / content.Rows;
            long differ = 0;
            foreach (Semantics.CellRect v in preview.Visible)
                for (int y = v.Y * ch; y < v.Bottom * ch; y++)
                {
                    var shown = shot.Frame.Rgba.AsSpan((y * shot.Frame.Width + v.X * cw) * 4, v.Width * cw * 4);
                    var expected = whole.Rgba.AsSpan(((y - preview.Y * ch) * whole.Width + (v.X - preview.X) * cw) * 4, v.Width * cw * 4);
                    if (!shown.SequenceEqual(expected)) differ++;
                }
            Assert.True(differ == 0, $"{shot.Name}: {differ} pixel rows differ from the real renderer");
            compared++;
        }
        return compared;
    }

    private static byte[] Surface(Shot shot)
    {
        GpuEmbeddedFrame preview = shot.Preview!;
        GpuFrameCapture frame = shot.Frame;
        int cw = frame.Width / frame.Columns, ch = frame.Height / frame.Rows;
        var bytes = new List<byte>();
        foreach (Semantics.CellRect v in preview.Visible.OrderBy(v => v.Y).ThenBy(v => v.X))
            for (int y = v.Y * ch; y < v.Bottom * ch; y++)
                bytes.AddRange(frame.Rgba.AsSpan((y * frame.Width + v.X * cw) * 4, v.Width * cw * 4));
        return [.. bytes];
    }
}
