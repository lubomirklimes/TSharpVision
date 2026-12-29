using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.FontDesigner;
using TSharpVision.FontDesigner.Dialogs;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Tests;
using TSharpVision.FontDesigner.Wizard;
using TSharpVision.Tvf;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8d-4c: the Font Designer's workflows on the production SDL GPU driver, scripted, in a hidden window. Every
/// captured glyph comes from the original sample. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save
/// <c>{backend}-e8d4c-{state}-{density}x.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class FontDesignerE8d4cNativeTests
{
    private const ushort Columns = 120;

    [NativeGpuFact]
    public void The_workflows_at_1x() => Run(37, 1);

    [NativeGpuFact] // 26 rows: the capture limit is 16 MiB
    public void The_workflows_at_2x() => Run(26, 2);

    private static void Run(ushort rows, int density)
    {
        using var files = new ThemeTestFiles();
        TvfFont sample = TvfFont.Load(FontDesignerE8d4NativeTests.SampleFont);
        string donor = Path.Combine(files.Root, "sample-donor.tvf");
        File.WriteAllBytes(donor, sample.ToArray());

        int a = sample.Unicode['A'];
        TvfGlyph drawn = sample.Glyphs[a];
        TvfFont target = FontEdits.SetGlyph(sample, a, // the crossbar two rows higher
            TvfGlyph.Create(drawn.Width, drawn.Height, (x, y) => y == 5 ? x is >= 1 and <= 5 : y != 7 ? drawn[x, y] : x is 1 or 5));
        target = FontEdits.UnmapScalar(FontEdits.MapScalar(target, 0x391, a), 'č'); // a shared A, and a missing č
        target = FontEdits.SetMetadata(target, target.Metadata with { Family = "Working font" });
        string working = Path.Combine(files.Root, "working.tvf");
        File.WriteAllBytes(working, target.ToArray());

        // The sample's own rows, padded to 128 glyphs, as an extracted bitmap.
        byte[] raw = new byte[128 * sample.Height];
        byte[] inked = [.. sample.Glyphs.Values.SelectMany(g => g.Rows.ToArray())];
        inked.CopyTo(raw, 0);
        string bitmap = Path.Combine(files.Root, "sample-rows.bin");
        File.WriteAllBytes(bitmap, raw);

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
                Take(h, "welcome");
                h.Command(Cmd.GettingStarted);
                Take(h, "getting-started");
                h.Key(Keys.kbEsc);

                h.Key(Keys.kbF9).Type(bitmap).Key(Keys.kbEnter)
                    .WaitFor(() => h.Modal() is InterpretStep { Preview.Result: not null });
                Take(h, "candidates");
                h.Key(Keys.kbDown).WaitFor(() => h.Modal() is InterpretStep { Preview.Result: not null });
                Take(h, "candidates-wrong"); // 8x16 fits the size as well, and is wrong
                h.Key(Keys.kbUp);
                h.Key(Keys.kbEnter).WaitForPreview()
                    .Do(() => ((ConfigureStep)h.Modal()!).Atlas.Select(a));
                Take(h, "configure-raw");
                h.Key(Keys.kbEnter);
                Take(h, "destination");
                h.Key(Keys.kbEnter)
                    .Do(() => Assert.Equal(128, h.Editor.Session.Current.Glyphs.Count));

                // A conversion on a worker while this renderer draws with the same SDL_ttf. Not captured.
                foreach (string ttf in (string[])[PackagedThemes.OutlineFontPath, .. AtariAssets.Among("atari-8").Select(PackagedThemes.FontPathOf)])
                {
                    h.Key(Keys.kbF9).Type(ttf).Key(Keys.kbEnter).Key(Keys.kbEnter);
                    for (int i = 0; i < 8; i++) h.Do(() => h.App.Redraw());
                    h.WaitForPreview().Key(Keys.kbEsc);
                }

                h.Key(Keys.kbF3).Type(working).Key(Keys.kbEnter).ClickButton("No");
                h.Key(Keys.kbF7).Type(donor).Key(Keys.kbEnter);
                h.Key(Keys.kbShiftF7).Do(() =>
                {
                    var compare = (CompareDialog)h.Modal()!;
                    compare.List.Show(compare.List.range, compare.Shown.ToList().FindIndex(row => row.Key == 'A'));
                });
                Take(h, "compare");
                h.Key(Keys.kbAltR);
                Take(h, "review-conflict");
                h.Key(Keys.kbDown).Key(Keys.kbEnter).Key(Keys.kbAltA);
                h.ClickButton("OK");
                h.Key(Keys.kbAltM).Key(Keys.kbAltA)
                    .Do(() => Assert.True(h.Editor.Session.Current.Unicode.ContainsKey('č')));
                h.Key(Keys.kbEsc);
                Take(h, "merged");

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
                        Assert.True(renderer.Completes(pending!), "capture timed out: " + name);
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
                SavePng(Path.Combine(directory, $"{frame.Backend}-e8d4c-{name}-{density}x.png"), frame.Width, frame.Height, frame.Rgba);
        }

        Assert.Equal(0, shots["welcome"].Layers);
        foreach (string name in new[] { "candidates", "configure-raw", "compare", "review-conflict", "merged" })
        {
            Assert.True(shots[name].Layers > 0, $"{name}: no bitmap layer");
            Assert.True(CountInk(shots[name].Frame) > 300, $"{name}: the glyph bitmaps are not on the screen");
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
