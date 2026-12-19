using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.FontDesigner.Mapping;
using TSharpVision.FontDesigner.Tests;
using TSharpVision.FontDesigner.Wizard;
using TSharpVision.Tvf;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8d-4d: the mapping wizard on the production SDL GPU driver, scripted, in a hidden window, and the mapped
/// font as a theme's cell font. Every captured glyph is the original sample's or an invented mark. Set
/// <c>TSV_STYLED_CAPTURE_DIR</c> to save <c>{backend}-e8d4d-{state}-{density}x.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class FontDesignerE8d4dNativeTests
{
    private const ushort Columns = 100;

    [NativeGpuFact]
    public void The_mapping_wizard_at_1x() => Run(30, 1);

    [NativeGpuFact] // 25 rows: the capture limit is 16 MiB
    public void The_mapping_wizard_at_2x() => Run(25, 2);

    [NativeGpuFact]
    public void A_font_that_a_profile_mapped_draws_text_in_a_theme()
    {
        using var files = new ThemeTestFiles();
        TvfFont sample = TvfReader.ReadFile(FontDesignerE8d4NativeTests.SampleFont);
        TvfFont raw = TSharpVision.FontDesigner.Import.BitmapImport.ImportRaw(ScreenLayoutFont.Bytes(sample),
            new TSharpVision.FontDesigner.Import.ImportShape(8, 8, 128, 7),
            TSharpVision.FontDesigner.Import.ImportLayout.Rows, 0,
            TSharpVision.FontDesigner.Import.BitOrder.MostSignificantFirst, "screen.bin").Font;
        string folder = Path.Combine(AppContext.BaseDirectory, MappingCatalog.FolderName);
        MappingProfile profile = MappingProfileReader.ReadFile(Path.Combine(folder, "atari8-standard.tvmap.json"));
        string path = Path.Combine(files.Root, "mapped.tvf");
        File.WriteAllBytes(path, TvfWriter.Write(new MappingProposal(raw, profile, MappingAddress.For(raw, profile)).Result()));

        using var session = NativeThemeSession.Open();
        SDLGpuRenderer renderer = session.Renderer;
        using var scene = new CellFontE8d3Scene();
        scene.FocusInput();
        renderer.StyledTheme = StyledTheme.Light;
        GpuFrameCapture plain = session.Capture(scene.Root, styled: true);

        renderer.StyledTheme = StyledTheme.Light with { CellFace = new StyledCellFace(path) };
        GpuFrameCapture mapped = session.Capture(scene.Root, styled: true);

        Assert.Null(renderer.CellFontFallbackReason);
        var source = Assert.IsType<SdlTvfCellGlyphs>(renderer.CellSourceForTesting);
        foreach (char c in "Hello 0123") Assert.True(source.Supplies(c), $"'{c}'");
        Assert.False(source.Supplies('č'));
        Assert.NotEqual(plain.Rgba, mapped.Rgba);
    }

    private static void Run(ushort rows, int density)
    {
        using var files = new ThemeTestFiles();
        TvfFont sample = TvfReader.ReadFile(FontDesignerE8d4NativeTests.SampleFont);
        string bitmap = Path.Combine(files.Root, "screen.bin");
        File.WriteAllBytes(bitmap, ScreenLayoutFont.Bytes(sample));

        string? style = Environment.GetEnvironmentVariable(SDLGpuOptions.StyleVariable);
        Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, "modern-light");
        IDriver? previous = TDisplay.driver;
        var driver = new SDLGpuDriver { ExtraWindowFlagsForTesting = SDL3.SDL.WindowFlags.Hidden };
        var shots = new Dictionary<string, (GpuFrameCapture Frame, int Layers)>();
        try
        {
            driver.Initialize();
            driver.SetGridSize(Columns, rows);
            SDLGpuRenderer renderer = driver.RendererForTesting!;
            if (density != 1) renderer.RequestPixelDensity(density);

            using (var h = new FontDesignerHarness(null, Columns, rows, driver))
            {
                h.Key(Keys.kbF9).Type(bitmap).Key(Keys.kbEnter)
                    .WaitFor(() => h.Modal() is InterpretStep { Preview.Result: not null })
                    .Key(Keys.kbEnter).FinishImport();
                Take(h, "imported");
                h.Key(Keys.kbShiftF8);
                Take(h, "profile");
                h.Key(Keys.kbF1);
                Take(h, "help");
                h.Key(Keys.kbEsc);
                h.Key(Keys.kbDown, 2).Key(Keys.kbEnter);
                Take(h, "wrong-profile");
                h.Key(Keys.kbAltK).Key(Keys.kbUp, 2).Key(Keys.kbEnter);
                Take(h, "match");
                h.Key(Keys.kbAltK).Key(Keys.kbDown).Key(Keys.kbEnter).Key(Keys.kbEnter);
                Take(h, "review-international");
                h.Key(Keys.kbAltK).Key(Keys.kbAltK).Key(Keys.kbUp).Key(Keys.kbEnter).Key(Keys.kbEnter);
                Take(h, "review");
                h.Key(Keys.kbEnter);
                Take(h, "apply");
                h.Key(Keys.kbEnter)
                    .Do(() => Assert.Equal(0x21, h.Editor.Session.Current.Unicode['A']))
                    .Do(() =>
                    {
                        h.Editor.Text.SetData("Hello 0123");
                        h.Editor.Refresh();
                        h.Editor.SelectGlyph(0x21);
                    });
                Take(h, "applied");
                h.Key(Keys.kbAltX).ClickButton("No").Run();
            }
            Assert.Equal(0, driver.GraphicsLayerCount); // every pane took its layer along

            void Take(FontDesignerHarness h, string name)
            {
                Task<GpuFrameCapture>? pending = null;
                for (int attempt = 0; attempt < 2; attempt++) // a density change applies with the first frame after it
                {
                    h.Do(() =>
                    {
                        pending = renderer.RequestCaptureForTesting((uint)(renderer.CellWidth * Columns),
                            (uint)(renderer.CellHeight * rows), TimeSpan.FromSeconds(10));
                        h.App.Redraw();
                    }, "request " + name);
                    h.Do(() =>
                    {
                        Assert.True(pending!.Wait(TimeSpan.FromSeconds(20)), "capture timed out: " + name);
                        shots[name] = (pending.Result, driver.GraphicsLayerCount);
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
            foreach ((string name, (GpuFrameCapture frame, _)) in shots)
                SavePng(Path.Combine(directory, $"{frame.Backend}-e8d4d-{name}-{density}x.png"), frame.Width, frame.Height, frame.Rgba);
        }

        foreach (string name in new[] { "imported", "match", "review", "review-international", "apply", "applied" })
        {
            Assert.True(shots[name].Layers > 0, $"{name}: no bitmap layer");
            Assert.True(CountInk(shots[name].Frame) > 100, $"{name}: the glyph bitmaps are not on the screen");
        }
    }

    private static int CountInk(GpuFrameCapture frame)
    {
        int count = 0;
        ReadOnlySpan<byte> ink = [0xF4, 0xF1, 0xE4];
        for (int i = 0; i + 3 < frame.Rgba.Length; i += 4)
            if (frame.Rgba.AsSpan(i, 3).SequenceEqual(ink)) count++;
        return count;
    }
}
