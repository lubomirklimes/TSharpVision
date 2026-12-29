using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.Semantics;
using TSharpVision.ThemeDesigner.Tests;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R2d on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>): a preview surface that is refused or fails to
/// be built keeps the last valid picture, is not tried again for every hover or colour, and recovers with another size
/// or typography. Failures are injected and limits lowered; nothing large is allocated.
/// TV20-R3b: the limit of all surface textures together.
/// </summary>
[Collection("SDL initialization")]
public sealed class PreviewLimitsR2dNativeTests(ITestOutputHelper output)
{
    private const ushort Columns = 120, Rows = 37;

    [NativeGpuFact]
    public void A_refused_texture_is_tried_once_per_size_and_the_last_picture_stays()
    {
        int attempts = 0;
        bool refuse = false;
        WithDesigner("", (driver, renderer, h) =>
        {
            renderer.EmbeddedStepForTesting = (step, _) =>
            {
                if (step != "texture") return;
                Interlocked.Increment(ref attempts);
                if (Volatile.Read(ref refuse)) throw new InvalidOperationException("injected: out of video memory");
            };
            PreviewGeometry? before = null;
            long pictures = 0;
            h.Key(Keys.kbF9);
            Wait(h, driver, () => Current(h), "the first picture");
            h.Do(() =>
            {
                before = Frame(driver).Content.Geometry;
                pictures = renderer.EmbeddedTexturesCreated;
                attempts = 0;
                Volatile.Write(ref refuse, true);
                Narrow(h, 4);
            });
            Wait(h, driver, () => h.App.Live.Window!.View.Problem != null, "the refusal");
            for (int i = 0; i < 6; i++)
            {
                int step = i;
                h.Do(() => Colour(h, $"#{step * 20 + 16:X2}4060"));
                Render(h, driver);
            }
            h.Do(() =>
            {
                Assert.Equal(1, attempts);
                Assert.Equal(pictures, renderer.EmbeddedTexturesCreated);
                Assert.Equal((before!.Width, before.Height), renderer.EmbeddedTextureSizeForTesting);
                string problem = h.App.Live.Window!.View.Problem!;
                Assert.StartsWith("kept the last valid preview", problem);
                Assert.Contains("out of video memory", problem);

                // Another size is another try, also while it still fails.
                Narrow(h, 1);
            });
            Render(h, driver);
            Render(h, driver);
            h.Do(() =>
            {
                Assert.Equal(2, attempts);
                Volatile.Write(ref refuse, false);
                Narrow(h, 1);
            });
            Wait(h, driver, () => Current(h), "the recovery");
            h.Do(() =>
            {
                Assert.Equal(3, attempts);
                PreviewGeometry g = Frame(driver).Content.Geometry;
                Assert.Equal((g.Width, g.Height), renderer.EmbeddedTextureSizeForTesting);
                Assert.Null(h.App.Live.Window!.View.Problem);
                Assert.Equal(1, renderer.LiveEmbeddedSurfaces);
                output.WriteLine($"refused at 2 sizes: 6 content changes, {attempts} attempts in all");
                Revert(h);
            });
        });
    }

    [NativeGpuFact]
    public void A_cell_that_fails_is_built_again_only_for_another_typography()
    {
        int attempts = 0;
        bool refuse = false;
        PixelFont pixel = PixelFontFixture.Of(8, 10, 8);
        WithDesigner(""" "typography": { "cellFont": "cell.tvf", "graphicGlyphs": "fontPreferred" } """, (driver, renderer, h) =>
        {
            renderer.EmbeddedStepForTesting = (step, _) =>
            {
                if (step != "cell") return;
                Interlocked.Increment(ref attempts);
                if (Volatile.Read(ref refuse)) throw new InvalidOperationException("injected: no font set");
            };
            h.Key(Keys.kbF9);
            Wait(h, driver, () => Current(h), "the first picture");
            h.Do(() =>
            {
                attempts = 0;
                Volatile.Write(ref refuse, true);
                Set(h, "typography.cellGrid", StyledThemeValue.FromChoice("font"));
            });
            Wait(h, driver, () => h.App.Live.Window!.View.Problem != null, "the failure");
            for (int i = 0; i < 4; i++)
            {
                int step = i;
                h.Do(() => Colour(h, $"#{step * 20 + 16:X2}4060"));
                Render(h, driver);
            }
            h.Do(() =>
            {
                Assert.Equal(1, attempts);
                Assert.StartsWith("kept the last valid preview", h.App.Live.Window!.View.Problem);
                Assert.Equal(0, renderer.OwnedEmbeddedFontSets);
                Volatile.Write(ref refuse, false);
                Set(h, "typography.graphicGlyphs", StyledThemeValue.FromChoice("builtIn"));
            });
            Wait(h, driver, () => Current(h), "the recovery");
            h.Do(() =>
            {
                Assert.Equal(2, attempts);
                Assert.Equal("applied", h.App.Live.Diagnostics!.GridState);
                Assert.Equal(1, renderer.OwnedEmbeddedFontSets);
                Revert(h);
            });
        }, pixel.TvfBytes(), "cell.tvf");
    }

    [NativeGpuFact]
    public void Vertex_buffers_that_cannot_grow_keep_the_old_ones_and_the_picture()
    {
        WithDesigner("", (driver, renderer, h) =>
        {
            int capacity = 0;
            h.Key(Keys.kbF9);
            Wait(h, driver, () => Current(h), "the first picture");
            h.Do(() =>
            {
                TerminalGpuPipeline pipeline = renderer.EmbeddedPipelineForTesting!;
                capacity = pipeline.CellCapacity;
                pipeline.BuffersGrowingForTesting = () => throw new InvalidOperationException("injected: no buffer memory");
                Assert.Throws<InvalidOperationException>(() => Grow(pipeline));
                Assert.Equal(capacity, pipeline.CellCapacity);
                Colour(h, "#104060"); // drawn with the buffers that stayed
            });
            Wait(h, driver, () => Current(h), "a picture after the failure");
            h.Do(() =>
            {
                TerminalGpuPipeline pipeline = renderer.EmbeddedPipelineForTesting!;
                Assert.True(pipeline.LastFrameDrawn);
                pipeline.BuffersGrowingForTesting = null;
                Grow(pipeline);
                Assert.True(pipeline.CellCapacity > capacity);
                Colour(h, "#406010");
            });
            Wait(h, driver, () => Current(h), "a picture with the larger buffers");
            h.Do(() => Revert(h));

            void Grow(TerminalGpuPipeline pipeline) => pipeline.EnsureCapacity((uint)capacity + 1, 1);
        });
    }

    [NativeGpuFact]
    public void A_surface_over_the_limit_is_refused_before_anything_is_built()
    {
        WithDesigner("", (driver, renderer, h) =>
        {
            var link = new GpuEmbeddedLink(() => { });
            long textures = 0, cells = 0;
            h.Key(Keys.kbF9);
            Wait(h, driver, () => Current(h), "the first picture");
            h.Do(() =>
            {
                (textures, cells) = (renderer.EmbeddedTexturesCreated, renderer.EmbeddedCellChanges);
                GpuEmbeddedFrame shown = Frame(driver);
                var cell = SdlCellMetrics.ForDensity(100, 100, 1f);
                GpuEmbeddedContent huge = shown.Content with { Geometry = PreviewGeometry.Compute(160, 160, cell, cell, null, null) };
                driver.SetEmbeddedFrame(link, new GpuEmbeddedFrame(link, huge, 0, 0, [new CellRect(0, 0, 1, 1)]));
            });
            Render(h, driver);
            h.Do(() =>
            {
                Assert.Contains("too large: 16000x16000 px", link.Failure);
                Assert.DoesNotContain("kept the last valid preview", link.Failure); // it has no earlier picture
                Assert.Equal((textures, cells), (renderer.EmbeddedTexturesCreated, renderer.EmbeddedCellChanges));
                driver.SetEmbeddedFrame(link, null);
            });
        });
    }

    [Fact]
    public void The_limit_of_all_surfaces_leaves_room_to_replace_the_largest_one()
    {
        Assert.Equal(75_497_472, SDLGpuRenderer.MaxSurfacesArea);
        Assert.Equal(2 * PreviewGeometry.MaxSurfaceArea, SDLGpuRenderer.MaxSurfacesArea);
    }

    [NativeGpuFact]
    public void A_new_size_that_does_not_fit_beside_the_old_texture_keeps_the_picture_until_there_is_room()
    {
        WithDesigner("", (driver, renderer, h) =>
        {
            (int Width, int Height) size = default;
            (long Textures, long Cells) before = default;
            h.Key(Keys.kbF9);
            Wait(h, driver, () => Current(h), "the first picture");
            h.Do(() =>
            {
                size = renderer.EmbeddedTextureSizeForTesting;
                renderer.SurfacesAreaLimitForTesting = renderer.SurfacesArea + 1000; // the old and the new one overlap
                Narrow(h, 4);
            });
            // A smaller one is allowed all the same: making a preview smaller is how room is made.
            Wait(h, driver, () => Current(h) && renderer.EmbeddedTextureSizeForTesting.Width < size.Width, "the smaller picture");
            h.Do(() =>
            {
                size = renderer.EmbeddedTextureSizeForTesting;
                before = (renderer.EmbeddedTexturesCreated, renderer.EmbeddedCellChanges);
                Assert.Equal((long)size.Width * size.Height, renderer.SurfacesArea);
                renderer.SurfacesAreaLimitForTesting = renderer.SurfacesArea + 1000;
                Narrow(h, -4);
            });
            Wait(h, driver, () => h.App.Live.Window!.View.Problem != null, "the refusal");
            h.Do(() =>
            {
                Assert.StartsWith("kept the last valid preview (the previews are too large together", h.App.Live.Window!.View.Problem);
                Assert.Equal(before, (renderer.EmbeddedTexturesCreated, renderer.EmbeddedCellChanges));
                Assert.Equal(size, renderer.EmbeddedTextureSizeForTesting);
                Colour(h, "#104060");
            });
            Render(h, driver);
            h.Do(() =>
            {
                Assert.NotNull(h.App.Live.Window!.View.Problem); // a colour needs no texture, but its content has the new size
                renderer.SurfacesAreaLimitForTesting = SDLGpuRenderer.MaxSurfacesArea;
            });
            Wait(h, driver, () => Current(h), "the recovery without another change");
            h.Do(() =>
            {
                (int width, int height) = renderer.EmbeddedTextureSizeForTesting;
                Assert.NotEqual(size, (width, height));
                Assert.Equal((long)width * height, renderer.SurfacesArea); // the old one was given back

                // A texture that was not created is not counted.
                renderer.EmbeddedStepForTesting = (step, _) => { if (step == "texture") throw new InvalidOperationException("injected"); };
                Narrow(h, 1);
            });
            Wait(h, driver, () => h.App.Live.Window!.View.Problem != null, "the injected failure");
            h.Do(() =>
            {
                (int width, int height) = renderer.EmbeddedTextureSizeForTesting;
                Assert.Equal((long)width * height, renderer.SurfacesArea);
                renderer.EmbeddedStepForTesting = null;
                Revert(h);
            });
        });
    }

    [NativeGpuFact]
    public void A_second_surface_over_the_common_limit_is_refused_and_drawn_once_the_first_is_gone()
    {
        WithDesigner("", (driver, renderer, h) =>
        {
            var link = new GpuEmbeddedLink(() => { });
            long first = 0, textures = 0, cells = 0;
            h.Key(Keys.kbF9);
            Wait(h, driver, () => Current(h), "the first picture");
            h.Do(() =>
            {
                (first, textures, cells) = (renderer.SurfacesArea, renderer.EmbeddedTexturesCreated, renderer.EmbeddedCellChanges);
                renderer.SurfacesAreaLimitForTesting = first * 3 / 2;
                driver.SetEmbeddedFrame(link, new GpuEmbeddedFrame(link, Frame(driver).Content, 0, 0, [new CellRect(0, 0, 1, 1)]));
            });
            Render(h, driver);
            h.Do(() =>
            {
                Assert.StartsWith("the previews are too large together", link.Failure);
                Assert.Equal((first, textures, cells), (renderer.SurfacesArea, renderer.EmbeddedTexturesCreated, renderer.EmbeddedCellChanges));
                Assert.Null(h.App.Live.Window!.View.Problem); // the one that was there is untouched
            });
            h.Do(() => h.App.Live.Close());
            Wait(h, driver, () => link.Failure == null, "the second surface after the first was closed");
            h.Do(() =>
            {
                Assert.Equal((1, first), (renderer.LiveEmbeddedSurfaces, renderer.SurfacesArea));
                driver.SetEmbeddedFrame(link, null);
            });
            Render(h, driver);
            h.Do(() => Assert.Equal((0, 0L), (renderer.LiveEmbeddedSurfaces, renderer.SurfacesArea)));
        });
    }

    [NativeGpuFact]
    public void Colour_edits_build_no_font()
    {
        PixelFont pixel = PixelFontFixture.Of(8, 10, 8);
        WithDesigner(""" "typography": { "cellFont": "cell.tvf", "cellGrid": "font", "graphicGlyphs": "fontOnly" } """, (driver, renderer, h) =>
        {
            (long Sets, long Text, long Cells, long Reports) before = default;
            long renders = 0;
            h.Key(Keys.kbF9);
            Wait(h, driver, () => Current(h) && h.App.Live.Diagnostics!.GridState == "applied", "the first picture");
            h.Do(() =>
            {
                before = Counts();
                renders = renderer.EmbeddedRenders;
            });
            for (int i = 0; i < 5; i++)
            {
                int step = i;
                h.Do(() => Colour(h, $"#{step * 20 + 16:X2}4060"));
                Wait(h, driver, () => Current(h), "a colour");
            }
            h.Do(() =>
            {
                Assert.Equal(before, Counts());
                Assert.True(renderer.EmbeddedRenders >= renders + 5);
                Revert(h);
            });

            (long, long, long, long) Counts() =>
                (renderer.EmbeddedFontSetBuilds, renderer.EmbeddedFontBuilds, renderer.EmbeddedCellChanges, renderer.EmbeddedReports);
        }, pixel.TvfBytes(), "cell.tvf");
    }

    [NativeGpuFact]
    public void A_graphics_policy_edit_builds_the_cell_font_and_nothing_else()
    {
        WithDesigner(""" "typography": { "cellFont": "cell.ttf", "cellGrid": "font", "graphicGlyphs": "fontPreferred", "pixelScaling": "uniform", "pixelGridWidth": 8, "pixelGridHeight": 16 } """,
            (driver, renderer, h) =>
            {
                (long Sets, long Text, long Cells) before = default;
                var times = new List<string>();
                h.Key(Keys.kbF9);
                Wait(h, driver, () => Current(h) && h.App.Live.Diagnostics!.GridState == "applied", "the first picture");
                h.Do(() => before = (renderer.EmbeddedFontSetBuilds, renderer.EmbeddedFontBuilds, renderer.EmbeddedCellChanges));
                for (int i = 0; i < 6; i++)
                {
                    string value = i % 2 == 0 ? "fontOnly" : "fontPreferred";
                    var clock = new System.Diagnostics.Stopwatch();
                    h.Do(() =>
                    {
                        clock.Start();
                        Set(h, "typography.graphicGlyphs", StyledThemeValue.FromChoice(value));
                    });
                    Render(h, driver);
                    h.Do(() =>
                    {
                        times.Add($"{value} {clock.Elapsed.TotalMilliseconds:0.0}");
                        Assert.True(Current(h));
                    });
                }
                h.Do(() =>
                {
                    Assert.Equal(before, (renderer.EmbeddedFontSetBuilds, renderer.EmbeddedFontBuilds, renderer.EmbeddedCellChanges));
                    output.WriteLine($"edit to drawn and read back (ms): {string.Join(", ", times)}");
                    Revert(h);
                });
            }, PixelFontFixture.Default.TtfBytes(), "cell.ttf");
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────────────────────────────────────

    private static GpuEmbeddedFrame Frame(SDLGpuDriver driver) => Assert.Single(driver.EmbeddedFrames);

    private static bool Current(DesignerHarness h) => h.App.Live.Diagnostics is { IsCurrent: true };

    private static void Narrow(DesignerHarness h, int columns)
    {
        TWindow window = h.App.Live.Window!;
        TRect bounds = window.GetBounds();
        bounds.a.x += columns;
        window.Locate(bounds);
    }

    private static void Set(DesignerHarness h, string key, StyledThemeValue value)
    {
        Assert.True(h.Editor.Session.Document.SetProperty(key, value, out string? error), error);
        h.Editor.DocumentChanged();
    }

    private static void Colour(DesignerHarness h, string colour)
    {
        Assert.True(h.Editor.Session.Document.SetColor("colors.accent", colour));
        h.Editor.DocumentChanged();
    }

    // Nothing to save when the application quits.
    private static void Revert(DesignerHarness h)
    {
        while (h.Editor.Session.Document.UndoDepth > 0) h.Editor.Session.Document.Undo();
        h.Editor.DocumentChanged();
    }

    private static void WithDesigner(string extra, Action<SDLGpuDriver, SDLGpuRenderer, DesignerHarness> script, byte[]? font = null, string? fontName = null)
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
            string folder = files.Theme(Path.Combine("themes", "brand"), ThemeTestFiles.Json("brand", extra: extra));
            if (font != null) File.WriteAllBytes(Path.Combine(folder, fontName!), font);
            using var h = new DesignerHarness(files.Root, () => driver, Path.Combine(folder, "theme.json"), Columns, Rows, driver);
            script(driver, driver.RendererForTesting!, h);
            h.Alt('X').Run();
        }
        finally
        {
            TDisplay.driver = driver;
            driver.Shutdown();
            TDisplay.driver = previous;
            Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, style);
        }
    }

    // One frame of what the window shows now: a hidden window may present nothing, so it is captured.
    private static void Render(DesignerHarness h, SDLGpuDriver driver, Func<bool>? done = null)
    {
        SDLGpuRenderer renderer = driver.RendererForTesting!;
        Task<GpuFrameCapture>? pending = null;
        h.Do(() =>
        {
            if (done?.Invoke() == true) return;
            driver.ServiceGridState();
            PixelGraphicsSynchronization.BeforePresent(h.App);
            pending = renderer.RequestCaptureForTesting((uint)(renderer.CellWidth * Columns), (uint)(renderer.CellHeight * Rows), TimeSpan.FromSeconds(10));
            h.App.Redraw();
        }, "request a frame");
        h.Do(() =>
        {
            if (pending is { } p) Assert.True(renderer.Completes(p), "capture timed out");
        }, "read a frame");
    }

    private static void Wait(DesignerHarness h, SDLGpuDriver driver, Func<bool> done, string what)
    {
        for (int i = 0; i < 20; i++) Render(h, driver, done);
        h.Do(() => Assert.True(done(), $"never got there: {what}; {h.App.Live.Window?.View.Problem}"));
    }
}
