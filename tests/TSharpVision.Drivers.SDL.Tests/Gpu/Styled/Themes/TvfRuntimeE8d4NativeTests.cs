using System.Diagnostics;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8d-4b on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>): the original sample TVF as cell font
/// and as UI font. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save
/// <c>{backend}-e8d4-tvf-{state}-{theme}-{fonts}-{density}x.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class TvfRuntimeE8d4NativeTests
{
    private readonly ITestOutputHelper _output;

    public TvfRuntimeE8d4NativeTests(ITestOutputHelper output) => _output = output;

    private static string Font => FontDesignerE8d4NativeTests.SampleFont;

    private static StyledTheme WithCell(StyledTheme theme, string font) =>
        theme with { CellFace = new StyledCellFace(font) };

    private static StyledTheme WithUi(StyledTheme theme, string font, string? semibold = null) =>
        theme with { Typography = theme.Typography with { CellFont = false, RegularPath = font, SemiboldPath = semibold } };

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
        (int Width, int Height) cell = (r.CellWidth, r.CellHeight);
        TvfFont font = TvfFont.Load(Font);

        foreach ((string state, Action arrange) in new (string, Action)[]
                 {
                     ("input", scene.FocusInput), ("memo", scene.FocusMemo), ("editor", scene.FocusEditor),
                     ("menu", () => scene.Root.OpenFileMenu()),
                 })
        {
            arrange();
            foreach ((string id, StyledTheme plain) in ((string, StyledTheme)[])
                     [
                         ("modern-light", StyledTheme.Light),
                         .. PackagedThemes.ComputerIds.Select(id => (id, PackagedThemes.Get(id) with { CellFace = null })),
                     ])
            {
                GpuFrameCapture off = Take(plain, $"{state}-{id}-off");
                Assert.Null(r.CellSourceForTesting);

                GpuFrameCapture cells = Take(WithCell(plain, Font), $"{state}-{id}-cell");
                Assert.Null(r.CellFontFallbackReason);
                var source = Assert.IsType<SdlTvfCellGlyphs>(r.CellSourceForTesting);
                Assert.Equal(cell, (r.CellWidth, r.CellHeight));
                Assert.Equal((off.Width, off.Height), (cells.Width, cells.Height));
                int changed = OnlySuppliedCellsChanged(scene.Root.Screen, off, cells, cell, source);
                Assert.True(changed > 100, $"{id} {state}: only {changed} cells changed");
                if (state == "input")
                {
                    AssertExactPixels(scene.Root.Screen, cells, cell, source, "ABCDEFGHIJKLMNOPQRSTUVWXYZ");
                    AssertExactPixels(scene.Root.Screen, cells, cell, source, "žluťoučký");
                    _output.WriteLine($"{id} {density}x: cell {cell}, glyph {source.Scale}, {changed} cells changed");
                }

                GpuFrameCapture ui = Take(WithUi(plain, Font), $"{state}-{id}-ui");
                Assert.Null(r.UiFontFallbackReason);
                Assert.Null(r.CellSourceForTesting); // the two keys are independent
                Assert.NotEqual(off.Rgba, ui.Rgba);
                Assert.Equal(Font, r.UiTextForTesting!.RegularPath);
                Assert.True(r.UiTextForTesting.TextLineHeight <= cell.Height);

                GpuFrameCapture both = Take(WithUi(WithCell(plain, Font), Font), $"{state}-{id}-both");
                Assert.NotEqual(cells.Rgba, both.Rgba);
                Assert.NotEqual(ui.Rgba, both.Rgba);
            }
        }

        // A whole-pixel font does not depend on the rendering.
        StyledTheme crisp = WithCell(StyledTheme.Light, Font);
        crisp = crisp with { Typography = crisp.Typography with { Rendering = StyledTextRendering.Crisp } };
        Show(crisp);
        var crispSource = Assert.IsType<SdlTvfCellGlyphs>(r.CellSourceForTesting);
        byte[] crispMask = crispSource.GetAlpha(crispSource.CreateKey('R', GlyphPhase.Zero))!;
        Show(WithCell(StyledTheme.Light, Font));
        var smoothSource = Assert.IsType<SdlTvfCellGlyphs>(r.CellSourceForTesting);
        Assert.Equal(crispMask, smoothSource.GetAlpha(smoothSource.CreateKey('R', GlyphPhase.Zero)));
        Assert.Equal(125, font.Unicode.Count);

        scene.Dispose();
        using var again = new CellFontE8d3Scene();
        r.StyledTheme = StyledTheme.Light;
        Assert.Equal(modern.Rgba, session.Capture(again.Root, styled: true).Rgba);
        Assert.Null(r.PipelineForTesting!.FaceAtlasForTesting);
        r.StyledTheme = WithUi(WithCell(StyledTheme.Light, Font), Font);
        session.Capture(again.Root, styled: true);
        Assert.Equal(classic.Rgba, session.Capture(again.Root, styled: false).Rgba);
        Assert.Null(r.CellSourceForTesting);

        GpuFrameCapture Show(StyledTheme theme)
        {
            r.StyledTheme = theme;
            return session.Capture(scene.Root, styled: true);
        }

        GpuFrameCapture Take(StyledTheme theme, string name)
        {
            GpuFrameCapture frame = Show(theme);
            Assert.True(frame.Styled, r.StyledUnavailableReason ?? "not styled");
            Save(frame, name, density);
            return frame;
        }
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
                         ("help", () => new THelpWindow(scene.HelpFile(), 2)),
                         ("table", () => VisualClosureE6bScene.TableWindow(out _)),
                     })
            {
                scene.Show(view());
                scene.Settle();
                StyledTheme plain = StyledTheme.Dark;
                GpuFrameCapture off = ControlsE6aNativeCaptureTests.Capture(session, scene.Screen, scene.Caret(), plain, scene.Capture());
                GpuFrameCapture on = ControlsE6aNativeCaptureTests.Capture(session, scene.Screen, scene.Caret(),
                    WithUi(WithCell(plain, Font), Font), scene.Capture());
                Assert.True(on.Styled);
                Assert.NotEqual(off.Rgba, on.Rgba);
                Save(on, $"{state}-modern-dark-both", density);
            }
        }
    }

    [NativeGpuTheory]
    [InlineData("fixture-computer")]
    [AtariInlineData("atari-8")]
    public void Twenty_switches_rebuild_once_each_and_leave_nothing_behind(string computer)
    {
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new CellFontE8d3Scene();
        StyledTheme tvf = WithUi(WithCell(StyledTheme.Dark, Font), Font), ttf = PackagedThemes.Get(computer);
        GpuFrameCapture bitmap = Show(tvf), outline = Show(ttf), modern = Show(StyledTheme.Light), classic = Classic();

        int builds = r.CellFaceBuilds;
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < 20; i++)
        {
            Assert.Equal(bitmap.Rgba, Show(tvf).Rgba);
            Assert.IsType<SdlTvfCellGlyphs>(r.CellSourceForTesting);
            Assert.Equal(outline.Rgba, Show(ttf).Rgba);
            Assert.IsType<SdlThemeCellGlyphs>(r.CellSourceForTesting);
            Assert.Equal(modern.Rgba, Show(StyledTheme.Light).Rgba);
            Assert.Null(r.CellSourceForTesting);
            Assert.Null(r.PipelineForTesting!.FaceAtlasForTesting);
            Assert.Equal(classic.Rgba, Classic().Rgba);
        }
        Assert.Equal(builds + 40, r.CellFaceBuilds);
        _output.WriteLine($"20 cycles, 80 captures in {watch.ElapsedMilliseconds} ms");

        Show(tvf);
        (builds, int ui) = (r.CellFaceBuilds, r.UiTypographyRebuilds);
        TerminalAtlas atlas = r.PipelineForTesting!.FaceAtlasForTesting!;
        for (int i = 0; i < 5; i++) Show(tvf with { Accent = 0xFF0000FF + ((uint)i << 16) });
        Assert.Equal((builds, ui), (r.CellFaceBuilds, r.UiTypographyRebuilds));
        Assert.Same(atlas, r.PipelineForTesting.FaceAtlasForTesting);

        GpuFrameCapture Show(StyledTheme theme)
        {
            r.StyledTheme = theme;
            return session.Capture(scene.Root, styled: true);
        }

        GpuFrameCapture Classic() => session.Capture(scene.Root, styled: false);
    }

    [NativeGpuFact]
    public void A_density_change_rebuilds_at_the_new_size_and_back()
    {
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new CellFontE8d3Scene();
        r.StyledTheme = WithUi(WithCell(StyledTheme.Light, Font), Font);
        GpuFrameCapture one = session.Capture(scene.Root, styled: true);
        SdlTvfScale small = Assert.IsType<SdlTvfCellGlyphs>(r.CellSourceForTesting).Scale;

        r.RequestPixelDensity(2f);
        GpuFrameCapture two = session.Capture(scene.Root, styled: true);
        SdlTvfScale large = Assert.IsType<SdlTvfCellGlyphs>(r.CellSourceForTesting).Scale;
        Assert.True(two.Width > one.Width && large.Height > small.Height);

        r.RequestPixelDensity(1f);
        Assert.Equal(one.Rgba, session.Capture(scene.Root, styled: true).Rgba);
    }

    [NativeGpuFact]
    public void A_replaced_file_arrives_without_holding_it_and_a_broken_one_is_reported_once()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("brand", ThemeTestFiles.Json("brand",
            extra: """ "typography": { "uiFont": "f.tvf", "cellFont": "f.tvf" } """));
        string file = Path.Combine(folder, "f.tvf");
        File.Copy(Font, file);

        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new CellFontE8d3Scene();
        GpuFrameCapture before = Show(StyledThemeCatalog.Discover(files.Root).Find("brand")!.Theme!);

        TvfFont font = TvfFont.Load(file);
        font = FontEdits.Invert(font, font.Unicode['A']);
        File.WriteAllBytes(file, font.ToArray()); // the renderer holds no file open
        GpuFrameCapture after = Show(StyledThemeCatalog.Discover(files.Root).Find("brand")!.Theme!);
        Assert.NotEqual(before.Rgba, after.Rgba);

        string broken = Path.Combine(files.Root, "broken.tvf");
        File.WriteAllBytes(broken, [1, 2, 3, 4, 5]);
        GpuFrameCapture plain = Show(StyledTheme.Light);
        StyledTheme bad = WithUi(WithCell(StyledTheme.Light, broken), broken);
        GpuFrameCapture fallen = Show(bad);
        Assert.Contains("signature", r.CellFontFallbackReason);
        Assert.Contains("signature", r.UiFontFallbackReason);
        Assert.Equal(plain.Rgba, fallen.Rgba); // the system UI font and the built-in cell font
        int builds = r.CellFaceBuilds;
        Assert.Equal(fallen.Rgba, Show(bad).Rgba);
        Assert.Equal(builds, r.CellFaceBuilds);

        GpuFrameCapture Show(StyledTheme theme)
        {
            r.StyledTheme = theme;
            return session.Capture(scene.Root, styled: true);
        }
    }

    private static int OnlySuppliedCellsChanged(ScreenBuffer screen, GpuFrameCapture off, GpuFrameCapture on,
        (int Width, int Height) cell, SdlTvfCellGlyphs source)
    {
        int changed = 0;
        for (uint y = 0; y < screen.Height; y++)
            for (uint x = 0; x < screen.Width; x++)
            {
                bool same = true;
                for (int row = (int)y * cell.Height; same && row < ((int)y + 1) * cell.Height; row++)
                {
                    int at = (row * off.Width + (int)x * cell.Width) * 4;
                    same = off.Rgba.AsSpan(at, cell.Width * 4).SequenceEqual(on.Rgba.AsSpan(at, cell.Width * 4));
                }
                if (same) continue;
                changed++;
                char ch = screen.GetChar(x, y).Character;
                Assert.True(source.Supplies(ch), $"cell {x},{y} U+{(int)ch:X4} changed"); // no border and no block
            }
        return changed;
    }

    // The frame's pixels are the mask's: two colors, split exactly by it. Nothing is shifted, scaled again or softened.
    private static void AssertExactPixels(ScreenBuffer screen, GpuFrameCapture frame, (int Width, int Height) cell,
        SdlTvfCellGlyphs source, string text)
    {
        for (uint y = 0; y < screen.Height; y++)
        {
            string row = string.Concat(Enumerable.Range(0, (int)screen.Width).Select(x => screen.GetChar((uint)x, y).Character));
            int at = row.IndexOf(text, StringComparison.Ordinal);
            if (at < 0) continue;
            for (int i = 0; i < text.Length; i++)
            {
                byte[] mask = source.GetAlpha(source.CreateKey(text[i], GlyphPhase.Zero))!;
                uint? ink = null, paper = null;
                for (int py = 0; py < cell.Height; py++)
                    for (int px = 0; px < cell.Width; px++)
                    {
                        int o = ((((int)y * cell.Height) + py) * frame.Width + (at + i) * cell.Width + px) * 4;
                        uint color = BitConverter.ToUInt32(frame.Rgba, o);
                        if (mask[py * cell.Width + px] != 0) Assert.Equal(ink ??= color, color);
                        else Assert.Equal(paper ??= color, color);
                    }
                Assert.NotEqual(ink, paper);
            }
            return;
        }
        Assert.Fail($"'{text}' is not on the screen");
    }

    private static void Save(GpuFrameCapture frame, string name, float density)
    {
        if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        SavePng(Path.Combine(directory, $"{frame.Backend}-e8d4-tvf-{name}-{density:0}x.png"), frame.Width, frame.Height, frame.Rgba);
    }
}
