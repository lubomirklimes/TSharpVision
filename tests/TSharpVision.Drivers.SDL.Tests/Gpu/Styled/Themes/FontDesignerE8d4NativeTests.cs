using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.FontDesigner;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Tests;
using TSharpVision.Tvf;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8d-4a: the real Font Designer on the production SDL GPU driver, scripted, in a hidden window. Every glyph in
/// it is the original sample's. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save
/// <c>{backend}-e8d4-designer-{state}-{density}x.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class FontDesignerE8d4NativeTests
{
    private const ushort Columns = 120;

    internal static string SampleFont => Path.GetFullPath(Path.Combine(PackagedThemes.Directory, "..",
        "tools", "TSharpVision.FontDesigner", "Samples", "tsharpvision-sample.tvf"));

    [NativeGpuFact]
    public void The_workspace_at_1x() => Run(37, 1);

    [NativeGpuFact] // 26 rows: the capture limit is 16 MiB
    public void The_workspace_at_2x() => Run(26, 2);

    private static void Run(ushort rows, int density)
    {
        using var files = new ThemeTestFiles();
        TvfFont font = TvfReader.ReadFile(SampleFont);
        font = FontEdits.AddMap(font, "raw");
        for (int code = 0; code < 125; code += 1)
            if (code % 17 != 5) font = FontEdits.MapCode(font, "raw", code, code);
        font = FontEdits.ToggleInverse(font, "raw");
        string path = Path.Combine(files.Root, "sample.tvf");
        File.WriteAllBytes(path, TvfWriter.Write(font));
        int caron = font.Unicode['č'];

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

            using (var h = new FontDesignerHarness(path, Columns, rows, driver))
            {
                h.Do(() => h.Editor.SelectGlyph(caron));
                h.Key(Keys.kbEnter).Key(Keys.kbDown).Key(Keys.kbRight, 3);
                Take(h, "before");
                h.Key(Keys.kbIns);
                Take(h, "edited");
                h.Key(Keys.kbF4);
                h.Do(() => h.Editor.Grid.Select(0xA1));
                Take(h, "codes");
                h.Key(Keys.kbF4);
                h.Key(Keys.kbF7).Type(path).Key(Keys.kbEnter);
                Take(h, "reference");
                h.Key(Keys.kbF6);
                h.Do(() =>
                {
                    TvfFont bare = CzechDiacritics.Letters.Aggregate(h.Editor.Session.Current,
                        (current, letter) => FontEdits.UnmapScalar(current, letter));
                    h.Editor.Session.Apply(bare);
                });
                h.Key(Keys.kbF8).Key(Keys.kbDown, 16);
                Take(h, "czech");
                h.Key(Keys.kbEsc);
                h.Command(Cmd.HelpContents);
                Take(h, "help");
                h.Key(Keys.kbEsc);
                // Still panes: no layer changes while nothing is edited, however often the loop turns.
                object? settled = null;
                h.Do(() => { });
                h.Do(() => settled = driver.GraphicsFrameForTesting);
                for (int i = 0; i < 5; i++) h.Do(() => Assert.Same(settled, driver.GraphicsFrameForTesting));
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
                SavePng(Path.Combine(directory, $"{frame.Backend}-e8d4-designer-{name}-{density}x.png"), frame.Width, frame.Height, frame.Rgba);
        }

        Assert.True(shots["before"].Layers >= 3, "grid and both previews");
        Assert.NotEqual(shots["before"].Frame.Rgba, shots["edited"].Frame.Rgba);
        Assert.NotEqual(shots["edited"].Frame.Rgba, shots["codes"].Frame.Rgba);
        Assert.True(CountInk(shots["edited"].Frame) > 2000, "the glyph bitmaps are not on the screen");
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
