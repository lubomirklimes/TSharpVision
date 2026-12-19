using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.FontDesigner;
using TSharpVision.FontDesigner.Dialogs;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.HelpSystem;
using TSharpVision.FontDesigner.Tests;
using TSharpVision.FontDesigner.Views;
using TSharpVision.FontDesigner.Wizard;
using TSharpVision.Tvf;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8e: the stabilized Font Designer states on the production SDL GPU driver, scripted, in a hidden window: the
/// editor and a raw import at 80 columns (legend, mapping notice), Undo inside Compare, and the new help text. Every
/// glyph comes from the original sample. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save
/// <c>{backend}-e8e-{state}-{columns}x{rows}-{density}x.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class FontDesignerE8eNativeTests
{
    [NativeGpuFact]
    public void The_editor_and_a_raw_import_at_80_columns() => Run(80, 25, 1, wide: false);

    [NativeGpuFact]
    public void Compare_undo_and_help_at_120_columns() => Run(120, 37, 1, wide: true);

    [NativeGpuFact] // 26 rows: the capture limit is 16 MiB
    public void Compare_undo_and_help_at_2x() => Run(120, 26, 2, wide: true);

    private static void Run(ushort columns, ushort rows, int density, bool wide)
    {
        using var files = new ThemeTestFiles();
        TvfFont sample = TvfReader.ReadFile(FontDesignerE8d4NativeTests.SampleFont);
        string working = Path.Combine(files.Root, "working.tvf");
        File.WriteAllBytes(working, TvfWriter.Write(FontEdits.UnmapScalar(sample, 'B')));
        string donor = Path.Combine(files.Root, "sample-donor.tvf");
        File.WriteAllBytes(donor, TvfWriter.Write(sample));
        byte[] raw = new byte[128 * sample.Height];
        byte[] inked = [.. sample.Glyphs.Values.SelectMany(g => g.Rows.ToArray())];
        inked.CopyTo(raw, 0);
        string bitmap = Path.Combine(files.Root, "sample-rows.bin");
        File.WriteAllBytes(bitmap, raw);

        string? style = Environment.GetEnvironmentVariable(SDLGpuOptions.StyleVariable);
        Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, "modern-light");
        IDriver? previous = TDisplay.driver;
        var driver = new SDLGpuDriver { ExtraWindowFlagsForTesting = SDL3.SDL.WindowFlags.Hidden };
        var shots = new Dictionary<string, GpuFrameCapture>();
        try
        {
            driver.Initialize();
            driver.SetGridSize(columns, rows);
            SDLGpuRenderer renderer = driver.RendererForTesting!;
            if (density != 1) renderer.RequestPixelDensity(density);

            using (var h = new FontDesignerHarness(wide ? working : null, columns, rows, driver))
            {
                if (!wide)
                {
                    h.Key(Keys.kbF9).Type(bitmap).Key(Keys.kbEnter)
                        .WaitFor(() => h.Modal() is InterpretStep { Preview.Result: not null })
                        .Key(Keys.kbEnter).WaitForPreview()
                        .Key(Keys.kbEnter).Key(Keys.kbEnter)
                        .Do(() => Assert.Contains(FontWindow.NoMappingsNotice, h.Screen()));
                    Take(h, "raw-import");
                    h.Key(Keys.kbF3).Type(working).Key(Keys.kbEnter).ClickButton("No")
                        .Do(() =>
                        {
                            Assert.Contains("amber = no Unicode", h.Screen()); // whole, no longer cut
                            Assert.DoesNotContain("by ID:", h.Screen());
                        });
                    Take(h, "editor");
                    h.Key(Keys.kbAltX).Run();
                }
                else
                {
                    h.Key(Keys.kbF7).Type(donor).Key(Keys.kbEnter).Key(Keys.kbShiftF7).Key(Keys.kbCtrlZ)
                        .Do(() => Assert.Contains("No merge here to undo",
                            Assert.IsType<CompareDialog>(h.Modal()).ReportText));
                    Take(h, "compare-undo");
                    h.Key(Keys.kbEsc).Key(Keys.kbF1)
                        .Do(() => h.App.Manual.Window!.Viewer!.NavigateTo(HelpTopics.Troubleshooting));
                    Take(h, "help-troubleshooting");
                    h.Do(() => h.App.Manual.Window!.Viewer!.NavigateTo(HelpTopics.Overview));
                    Take(h, "help-overview");
                    h.Key(Keys.kbEsc).Key(Keys.kbAltX).Run();
                }
            }

            void Take(FontDesignerHarness h, string name)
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
                        Assert.True(pending!.Wait(TimeSpan.FromSeconds(20)), "capture timed out: " + name);
                        shots[name] = pending.Result;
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

        Assert.Equal(wide ? 3 : 2, shots.Count);
        if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            foreach ((string name, GpuFrameCapture frame) in shots)
                SavePng(Path.Combine(directory, $"{frame.Backend}-e8e-{name}-{columns}x{rows}-{density}x.png"),
                    frame.Width, frame.Height, frame.Rgba);
        }
    }
}
