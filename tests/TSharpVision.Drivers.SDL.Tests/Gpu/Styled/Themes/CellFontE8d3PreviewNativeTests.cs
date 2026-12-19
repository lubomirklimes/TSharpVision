using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Tests;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8d-3 F9 on the real GPU, through the production driver and event loop: an unsaved cell font shows in the
/// preview alone, the editor around it keeps every pixel, and F8 gives the frame from before. Set
/// <c>TSV_STYLED_CAPTURE_DIR</c> to save <c>{backend}-e8d3-f9-{state}-{density}x.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class CellFontE8d3PreviewNativeTests
{
    private sealed record Shot(GpuFrameCapture Frame, GpuEmbeddedFrame? Preview, int FaceBuilds);

    [NativeGpuTheory]
    [InlineData("fixture-computer")]
    [AtariInlineData("atari-8")]
    public void An_unsaved_cell_font_at_1x(string fontOf) => Run(160, 48, 1, fontOf);

    [NativeGpuTheory] // 26 rows: the capture limit is 16 MiB
    [InlineData("fixture-computer")]
    [AtariInlineData("atari-8")]
    public void An_unsaved_cell_font_at_2x(string fontOf) => Run(120, 26, 2, fontOf);

    private static void Run(ushort columns, ushort rows, int density, string fontOf)
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(Path.Combine(files.Root, "staging"));
        string? style = Environment.GetEnvironmentVariable(SDLGpuOptions.StyleVariable);
        Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, "modern-light");
        IDriver? previous = TDisplay.driver;
        var driver = new SDLGpuDriver { ExtraWindowFlagsForTesting = SDL3.SDL.WindowFlags.Hidden };
        var shots = new Dictionary<string, Shot>();
        string font = PackagedThemes.FontPathOf(fontOf);
        try
        {
            driver.Initialize();
            driver.SetGridSize(columns, rows);
            SDLGpuRenderer renderer = driver.RendererForTesting!;
            if (density != 1) renderer.RequestPixelDensity(density);
            string file = Path.Combine(files.Theme(Path.Combine("themes", "brand"),
                ThemeTestFiles.Json("brand", "modern-dark", name: "Brand")), "theme.json");

            using (var h = new DesignerHarness(files.Root, () => driver, file, columns, rows, driver))
            {
                E8b1Script.Select(h, "typography.cellFont");
                Take(h, "editor");
                h.Key(Keys.kbF9);
                Take(h, "open");

                // The candidate on the surface alone, as a picker's: the editor's own rows would rightly show an edit.
                h.Do(() =>
                {
                    StyledThemeDocument document = h.Editor.Session.Document;
                    document.BeginEdit();
                    string reference = document.ImportFont(font);
                    Assert.True(document.SetProperty("typography.cellFont", StyledThemeValue.FromFonts([reference]), out _));
                    h.App.Live.Window!.View.Theme = document.CreateSnapshot();
                    document.CancelEdit();
                    document.DiscardUnusedImports();
                });
                Take(h, "candidate");
                h.Do(() => h.App.Live.Refresh());
                Take(h, "restored");

                h.Do(() =>
                {
                    StyledThemeDocument document = h.Editor.Session.Document;
                    string reference = document.ImportFont(font);
                    Assert.True(document.SetProperty("typography.cellFont", StyledThemeValue.FromFonts([reference]), out _));
                    h.Editor.DocumentChanged();
                });
                Take(h, "unsaved");
                h.Do(() => Assert.True(h.Editor.Session.Document.SetColor("colors.accent", "#FF8800")));
                h.Do(() => h.Editor.DocumentChanged());
                Take(h, "color");

                h.Do(() =>
                {
                    h.Editor.Session.Revert();
                    h.Editor.DocumentChanged();
                    h.Editor.SetStatus("Opened. The file changes only on Save.");
                });
                for (int i = 0; i < 10; i++)
                {
                    h.Key(Keys.kbF8);
                    h.Key(Keys.kbF9);
                }
                h.Key(Keys.kbF8);
                Take(h, "closed");
                h.Do(() => Assert.Equal(0, renderer.LiveEmbeddedSurfaces));
                h.Alt('X').Run();
                Assert.Equal([file], Directory.GetFileSystemEntries(Path.GetDirectoryName(file)!));
            }

            void Take(DesignerHarness h, string name)
            {
                Task<GpuFrameCapture>? pending = null;
                for (int attempt = 0; attempt < 2; attempt++) // a density change applies with the first frame after it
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
                        shots[name] = new Shot(pending.Result, driver.EmbeddedFrames.SingleOrDefault(), renderer.CellFaceBuilds);
                        Assert.Null(h.App.Live.Window?.View.Problem);
                        Assert.Null(renderer.CellFaceForTesting); // never the host's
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

        if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            foreach ((string name, Shot shot) in shots)
                SavePng(Path.Combine(directory, $"{shot.Frame.Backend}-e8d3-f9-{name}-{density}x.png"),
                    shot.Frame.Width, shot.Frame.Height, shot.Frame.Rgba);
        }

        Assert.Equal(shots["editor"].Frame.Rgba, shots["closed"].Frame.Rgba);
        Assert.Equal(shots["open"].Frame.Rgba, shots["restored"].Frame.Rgba);
        Assert.Equal(shots["unsaved"].FaceBuilds, shots["color"].FaceBuilds); // a color builds no face

        (long inside, long outside) = Changed(shots["open"], shots["candidate"], columns, rows);
        Assert.Equal(0, outside);
        Assert.True(inside > 500, $"{inside} changed pixels");

        AssertIsThatFont(shots["candidate"], font, density);
        AssertIsThatFont(shots["unsaved"], font, density);
    }

    private static (long Inside, long Outside) Changed(Shot from, Shot to, int columns, int rows)
    {
        GpuFrameCapture a = from.Frame, b = to.Frame;
        int cw = a.Width / columns, ch = a.Height / rows;
        long inside = 0, outside = 0;
        for (int y = 0; y < a.Height; y++)
            for (int x = 0; x < a.Width; x++)
            {
                int i = (y * a.Width + x) * 4;
                if (a.Rgba.AsSpan(i, 4).SequenceEqual(b.Rgba.AsSpan(i, 4))) continue;
                if (to.Preview!.Visible.Any(v => v.Contains(x / cw, y / ch))) inside++;
                else outside++;
            }
        return (inside, outside);
    }

    // The surface is what an application in that theme draws with the font as a file.
    private static void AssertIsThatFont(Shot shot, string font, int density)
    {
        GpuEmbeddedFrame preview = shot.Preview!;
        GpuEmbeddedContent content = preview.Content;
        using var alone = NativeThemeSession.Open();
        if (density != 1) alone.Renderer.RequestPixelDensity(density);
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
                var shown = shot.Frame.Rgba.AsSpan((y * shot.Frame.Width + v.X * cw) * 4, v.Width * cw * 4);
                var expected = whole.Rgba.AsSpan(((y - preview.Y * ch) * whole.Width + (v.X - preview.X) * cw) * 4, v.Width * cw * 4);
                Assert.True(shown.SequenceEqual(expected), $"pixel row {y} differs from an application in that theme");
            }
    }
}
