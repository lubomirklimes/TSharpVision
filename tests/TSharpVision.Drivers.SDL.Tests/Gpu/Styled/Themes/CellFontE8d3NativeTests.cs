using System.Diagnostics;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8d-3 on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>): real controls with and without the cell
/// font at density 1 and 2. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save
/// <c>{backend}-e8d3-{state}-{theme}-{on|off}-{density}x.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class CellFontE8d3NativeTests
{
    private readonly ITestOutputHelper _output;

    public CellFontE8d3NativeTests(ITestOutputHelper output) => _output = output;

    // Themes with a computer and a display cell font: the fixtures, and the Atari ones while they are there.
    private static string[] WithCellFont =>
        [PackagedThemes.ComputerId, PackagedThemes.LinedId, .. AtariAssets.Among("atari-8", "atari-st-gem")];

    [NativeGpuFact]
    public void Controls_at_1x() => Controls(1f);

    [NativeGpuFact]
    public void Controls_at_2x() => Controls(2f);

    private void Controls(float density)
    {
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        if (density != 1f) r.RequestPixelDensity(density);
        using var scene = new CellFontE8d3Scene();

        r.StyledTheme = StyledTheme.Light;
        GpuFrameCapture modern = session.Capture(scene.Root, styled: true);
        GpuFrameCapture classic = session.Capture(scene.Root, styled: false);
        Save(modern, "input-modern-light", density);
        Save(classic, "input-classic", density);
        (int Width, int Height) cell = (r.CellWidth, r.CellHeight);

        foreach ((string state, Action arrange) in new (string, Action)[]
        {
            ("input", scene.FocusInput), ("memo", scene.FocusMemo), ("editor", scene.FocusEditor),
            ("menu", () => scene.Root.OpenFileMenu()),
        })
        {
            arrange();
            foreach (string id in WithCellFont)
            {
                StyledTheme with = PackagedThemes.Get(id);
                Assert.NotNull(with.CellFace);
                GpuFrameCapture off = Take(with with { CellFace = null }, $"{state}-{id}-off");
                Assert.Null(r.CellFaceForTesting);
                Assert.Null(r.PipelineForTesting!.FaceAtlasForTesting);
                GpuFrameCapture on = Take(with, $"{state}-{id}-on");
                Assert.Null(r.CellFontFallbackReason);
                SdlThemeCellGlyphs face = r.CellFaceForTesting!;
                Assert.NotNull(face);
                Assert.Equal(cell, (r.CellWidth, r.CellHeight));
                Assert.Equal((off.Width, off.Height), (on.Width, on.Height));

                // A cell changes only where the face supplies its character, and then inside that cell alone.
                ScreenBuffer screen = scene.Root.Screen;
                int changed = 0;
                for (uint y = 0; y < screen.Height; y++)
                    for (uint x = 0; x < screen.Width; x++)
                    {
                        if (SameCell(off, on, (int)x, (int)y, cell)) continue;
                        changed++;
                        char ch = screen.GetChar(x, y).Character;
                        Assert.True(face.Supplies(ch), $"{id} {state}: cell {x},{y} U+{(int)ch:X4} changed");
                    }
                Assert.True(changed > 100, $"{id} {state}: only {changed} cells changed");
                if (state == "input")
                    _output.WriteLine($"{id} {density}x: cell {cell}, {face.PointSize} pt, dpiX {face.HorizontalDpi}, "
                        + $"fixed {face.IsFixedPitch}, standard {face.IsStandard}, {changed} cells changed, "
                        + $"{r.PipelineForTesting!.FaceAtlasForTesting!.AllocatedSlots} atlas slots");
            }
        }

        // Modern and Classic on a scene as it was: the very pixels, and nothing of the face is kept.
        GpuFrameCapture Take(StyledTheme theme, string name)
        {
            r.StyledTheme = theme;
            GpuFrameCapture frame = session.Capture(scene.Root, styled: true);
            Assert.True(frame.Styled, r.StyledUnavailableReason ?? "not styled");
            Save(frame, name, density);
            return frame;
        }

        scene.Dispose();
        using var again = new CellFontE8d3Scene();
        r.StyledTheme = StyledTheme.Light;
        Assert.Equal(modern.Rgba, session.Capture(again.Root, styled: true).Rgba);
        Assert.Null(r.PipelineForTesting!.FaceAtlasForTesting);
        foreach (string id in PackagedThemes.ComputerIds)
        {
            r.StyledTheme = PackagedThemes.Get(id);
            session.Capture(again.Root, styled: true);
            Assert.Equal(classic.Rgba, session.Capture(again.Root, styled: false).Rgba);
        }
        Assert.Null(r.CellFaceForTesting);
    }

    [NativeGpuFact]
    public void Help_and_table_at_1x_and_2x()
    {
        foreach (float density in new[] { 1f, 2f })
        {
            using var session = NativeThemeSession.Open();
            if (density != 1f) session.Renderer.RequestPixelDensity(density);
            using var scene = new VisualClosureE6bScene();
            foreach ((string state, Func<TView> view) in new (string, Func<TView>)[]
            {
                ("help-index", scene.HelpWindow),
                ("help-topic", () => new THelpWindow(scene.HelpFile(), 2)),
                ("table", () => VisualClosureE6bScene.TableWindow(out _)),
            })
            {
                scene.Show(view());
                scene.Settle();
                foreach (string id in WithCellFont)
                {
                    StyledTheme with = PackagedThemes.Get(id);
                    GpuFrameCapture off = ControlsE6aNativeCaptureTests.Capture(session, scene.Screen, scene.Caret(),
                        with with { CellFace = null }, scene.Capture());
                    GpuFrameCapture on = ControlsE6aNativeCaptureTests.Capture(session, scene.Screen, scene.Caret(),
                        with, scene.Capture());
                    Assert.True(on.Styled);
                    Assert.NotEqual(off.Rgba, on.Rgba);
                    Save(off, $"{state}-{id}-off", density);
                    Save(on, $"{state}-{id}-on", density);
                }
            }
        }
    }

    [NativeGpuTheory]
    [InlineData("fixture-computer", "fixture-lined")]
    [AtariInlineData("atari-8", "atari-st-gem")]
    public void Switches_in_one_process_rebuild_once_and_leave_nothing_behind(string computer, string lined)
    {
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new CellFontE8d3Scene();
        StyledTheme one = PackagedThemes.Get(computer), other = PackagedThemes.Get(lined);
        GpuFrameCapture first = Show(one);
        GpuFrameCapture second = Show(other);
        GpuFrameCapture modern = Show(StyledTheme.Light);
        Assert.Null(r.CellFaceForTesting);
        GpuFrameCapture back = Show(one);
        Assert.Equal(first.Rgba, back.Rgba);
        Save(first, $"switch-1-{computer}", 1f);
        Save(second, $"switch-2-{lined}", 1f);
        Save(modern, "switch-3-modern", 1f);
        Save(back, $"switch-4-{computer}", 1f);

        var watch = Stopwatch.StartNew();
        int builds = r.CellFaceBuilds;
        for (int i = 0; i < 20; i++)
        {
            Assert.Equal(second.Rgba, Show(other).Rgba);
            Assert.Equal(modern.Rgba, Show(StyledTheme.Light).Rgba);
            Assert.Equal(first.Rgba, Show(one).Rgba);
        }
        Assert.Equal(builds + 40, r.CellFaceBuilds);
        _output.WriteLine($"60 switches with captures in {watch.ElapsedMilliseconds} ms");

        // Neither a frame nor a color rebuilds the face or the UI text.
        (builds, int ui) = (r.CellFaceBuilds, r.UiTypographyRebuilds);
        TerminalAtlas atlas = r.PipelineForTesting!.FaceAtlasForTesting!;
        for (int i = 0; i < 5; i++) Show(one);
        Show(one with { Accent = 0xFF00FFFF });
        Assert.Equal(builds, r.CellFaceBuilds);
        Assert.Same(atlas, r.PipelineForTesting.FaceAtlasForTesting);

        // The cell font alone rebuilds no UI text.
        Show(one with { CellFace = other.CellFace });
        Assert.Equal(builds + 1, r.CellFaceBuilds);
        Assert.Equal(ui, r.UiTypographyRebuilds);

        GpuFrameCapture Show(StyledTheme theme)
        {
            r.StyledTheme = theme;
            return session.Capture(scene.Root, styled: true);
        }
    }

    [NativeGpuTheory]
    [InlineData("fixture-computer", "fixture-lined")]
    [AtariInlineData("atari-8", "atari-st-gem")]
    public void A_replaced_file_arrives_on_reload_and_a_face_that_will_not_open_is_reported_once(string computer, string lined)
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("brand", ThemeTestFiles.Json("brand", extra: """ "typography": { "cellFont": "face.ttf" } """));
        string file = Path.Combine(folder, "face.ttf");
        File.Copy(PackagedThemes.FontPathOf(computer), file);

        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new CellFontE8d3Scene();
        GpuFrameCapture before = Show(StyledThemeCatalog.Discover(files.Root).Find("brand")!.Theme!);

        File.Copy(PackagedThemes.FontPathOf(lined), file, overwrite: true); // the renderer holds no file open
        GpuFrameCapture after = Show(StyledThemeCatalog.Discover(files.Root).Find("brand")!.Theme!);
        Assert.NotEqual(before.Rgba, after.Rgba);

        string broken = Path.Combine(files.Root, "broken.ttf");
        File.WriteAllBytes(broken, ThemeTestFiles.FakeFont());
        StyledTheme bad = StyledTheme.Light with { CellFace = new StyledCellFace(broken) };
        GpuFrameCapture fallen = Show(bad);
        Assert.Contains("could not be opened", r.CellFontFallbackReason);
        int builds = r.CellFaceBuilds;
        Assert.Equal(fallen.Rgba, Show(bad).Rgba);
        Assert.Equal(builds, r.CellFaceBuilds);
        Assert.Equal(fallen.Rgba, Show(StyledTheme.Light).Rgba);

        GpuFrameCapture Show(StyledTheme theme)
        {
            r.StyledTheme = theme;
            return session.Capture(scene.Root, styled: true);
        }
    }

    private static bool SameCell(GpuFrameCapture a, GpuFrameCapture b, int x, int y, (int Width, int Height) cell)
    {
        for (int row = y * cell.Height; row < (y + 1) * cell.Height; row++)
        {
            int at = (row * a.Width + x * cell.Width) * 4;
            if (!a.Rgba.AsSpan(at, cell.Width * 4).SequenceEqual(b.Rgba.AsSpan(at, cell.Width * 4))) return false;
        }
        return true;
    }

    private static void Save(GpuFrameCapture frame, string name, float density)
    {
        if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        SavePng(Path.Combine(directory, $"{frame.Backend}-e8d3-{name}-{density:0}x.png"), frame.Width, frame.Height, frame.Rgba);
    }
}
