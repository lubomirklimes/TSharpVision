using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.ThemeDesigner.Tests;
using TSharpVision.ThemeDesigner.Views;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8d-1 on the real GPU (opt-in): the workspace at large and at smaller sizes, and the switch to a live preview
/// that covers it. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save <c>{backend}-e8d1-{state}-{look}-{size}-{density}x.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class ThemeWorkspaceE8d1NativeTests
{
    private readonly ITestOutputHelper _output;
    private int _pixels;

    public ThemeWorkspaceE8d1NativeTests(ITestOutputHelper output) => _output = output;

    [NativeGpuFact]
    public void Workspace_120x37_light() => Run(120, 37, 1, "modern-light");

    [NativeGpuFact]
    public void Workspace_120x37_dark() => Run(120, 37, 1, "modern-dark");

    [NativeGpuTheory]
    [InlineData("fixture-computer")]
    [AtariInlineData("atari-8")]
    public void Workspace_120x37_computer_font(string look) => Run(120, 37, 1, look);

    [NativeGpuFact]
    public void Workspace_160x50() => Run(160, 50, 1, "modern-light");

    [NativeGpuFact] // the capture limit is 16 MiB: 3236 cells at 2x
    public void Workspace_120x26_at_2x() => Run(120, 26, 2, "modern-light");

    [NativeGpuTheory]
    [InlineData("fixture-computer")]
    [AtariInlineData("atari-8")]
    public void Workspace_100x31_at_2x(string look) => Run(100, 31, 2, look);

    [NativeGpuFact]
    public void Workspace_100x31_overlapping() => Run(100, 31, 1, "modern-dark");

    private void Run(ushort columns, ushort rows, int density, string look)
    {
        using var looks = new ThemeTestFiles(); // outlives the renderer, which holds the theme's font
        foreach (string id in PackagedThemes.ComputerIds) looks.Install(id);
        using var scope = new ThemesDirectoryScope(looks.Root);
        using var files = new ThemeTestFiles();
        string? style = Environment.GetEnvironmentVariable(SDLGpuOptions.StyleVariable);
        Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, look);
        IDriver? previous = TDisplay.driver;
        var driver = new SDLGpuDriver { ExtraWindowFlagsForTesting = SDL3.SDL.WindowFlags.Hidden };
        try
        {
            driver.Initialize();
            driver.SetGridSize(columns, rows);
            SDLGpuRenderer renderer = driver.RendererForTesting!;
            if (density != 1) renderer.RequestPixelDensity(density);
            const string logo = "images/brand/a-very-long-folder-name-for-the-artwork/the-company-mark-for-dark-desktops.png";
            string folder = files.Theme(Path.Combine("themes", "brand"), ThemeTestFiles.Json("brand", extra: $$"""
                "colors": { "accent": "#136A8A", "link": "#FFFFF0", "focusRing": "#FF000080" },
                "typography": { "uiFont": ["system:a-very-long-installed-font-family-name-semilight.ttf", "system:segoeui.ttf"] },
                "assets": { "logo": { "path": "{{logo}}" } }
                """));
            files.WriteFile(Path.Combine("themes", "brand", Path.GetDirectoryName(logo)!), Path.GetFileName(logo),
                ThemeTestFiles.Png(48, 48, 0xFFC000FF));
            using var h = new DesignerHarness(files.Root, () => driver, Path.Combine(folder, "theme.json"), columns, rows, driver);

            E8b1Script.Select(h, "colors.accent");
            h.Key(Keys.kbCtrlF).Key(Keys.kbDel).Key(Keys.kbEnter); // the whole list again, the selection kept
            Take("main", ExactSwatches);
            E8b1Script.Select(h, "colors.focusRing");
            Take("alpha", ExactSwatches);
            E8b1Script.Select(h, "cellPalette.");
            Take("palette", ExactSwatches);
            E8b1Script.Select(h, "typography.uiFont");
            Take("font");
            h.Command(ThemeDesigner.Cmd.WholeValue);
            Take("whole");
            h.Key(Keys.kbEsc);
            E8b1Script.Select(h, "description");
            h.Command(ThemeDesigner.Cmd.Choose);
            Take("text");
            h.Key(Keys.kbEsc);
            E8b1Script.Select(h, "assets.logo.path");
            Take("logo");
            E8b1Script.Select(h, "colors.accent");
            h.Key(Keys.kbF9);
            Take("live");
            long textures = 0;
            h.Do(() => textures = renderer.EmbeddedTexturesCreated);
            for (int i = 0; i < 2; i++)
            {
                h.Key(Keys.kbF6);
                Take("switched" + (2 * i));
                h.Key(Keys.kbF6);
                Take("switched" + (2 * i + 1));
            }
            h.Do(() =>
            {
                Assert.Equal(textures, renderer.EmbeddedTexturesCreated); // switching restarts no surface
                Assert.Equal(1, renderer.LiveEmbeddedSurfaces);
                _output.WriteLine($"{look} {columns}x{rows} {density}x: {_pixels} exact swatch pixels, no preview texture created by four switches");
            });
            h.Alt('X').Run();

            void ExactSwatches(GpuFrameCapture frame)
            {
                int width = frame.Width / columns, height = frame.Height / rows, shown = 0;
                foreach (RowSwatch swatch in DesignerHarness.Find<RowSwatch>(h.Editor))
                {
                    if ((swatch.state & Constants.Views.sfVisible) == 0) continue;
                    for (int x = 0; x < swatch.size.x; x++)
                    {
                        TPoint at = swatch.MakeGlobal(new TPoint(x, 0));
                        int offset = ((at.y * height + height / 2) * frame.Width + at.x * width + width / 2) * 4;
                        var pixel = new TColorRGB(frame.Rgba[offset], frame.Rgba[offset + 1], frame.Rgba[offset + 2]);
                        Assert.True(pixel == swatch.ColourAt(x), $"{look} {swatch.Key} at {at.x},{at.y}: {pixel}, not {swatch.ColourAt(x)}");
                        _pixels++;
                    }
                    shown++;
                }
                Assert.True(shown > 0, "no swatch");
            }

            void Take(string state, Action<GpuFrameCapture>? check = null)
            {
                Task<GpuFrameCapture>? pending = null;
                for (int attempt = 0; attempt < 2; attempt++) // a density change applies with the first frame after it
                {
                    bool last = attempt == 1;
                    h.Do(() =>
                    {
                        pending = renderer.RequestCaptureForTesting((uint)(renderer.CellWidth * columns),
                            (uint)(renderer.CellHeight * rows), TimeSpan.FromSeconds(10));
                        h.App.Redraw();
                    }, "request " + state);
                    h.Do(() =>
                    {
                        Assert.True(renderer.Completes(pending!), "capture timed out: " + state);
                        if (!last) return;
                        GpuFrameCapture frame = pending.Result;
                        Assert.Equal((columns, rows), ((ushort)frame.Columns, (ushort)frame.Rows));
                        if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is { Length: > 0 } directory)
                        {
                            Directory.CreateDirectory(directory);
                            SavePng(Path.Combine(directory, $"{frame.Backend}-e8d1-{state}-{look}-{columns}x{rows}-{density}x.png"),
                                frame.Width, frame.Height, frame.Rgba);
                        }
                        check?.Invoke(frame);
                    }, "read " + state);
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
    }
}
