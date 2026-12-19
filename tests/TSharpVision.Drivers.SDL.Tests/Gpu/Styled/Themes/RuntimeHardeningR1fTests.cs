using System.Diagnostics;
using System.Reflection;
using TSharpVision.Config;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using TSharpVision.Drivers.SDL.Tests.Unicode;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R1f.1 runtime hardening without a GPU: a TrueType pixel-face check that answers late never blocks a theme
/// application twice and applies its grid when it answers; a styled failure after a theme grid gives the base cell back
/// once; the TrueType glyph caches are bounded; an intentionally blank glyph of a pixel face is blank, as in a TVF; a
/// bitmap base font starts with a grid that fits the display. Fonts are the project-authored <see cref="PixelFontFixture"/>.
/// </summary>
[Collection("SDL initialization")]
public sealed class RuntimeHardeningR1fTests
{
    private static StyledTheme Theme(string? cellFont, StyledPixelScaling scaling = StyledPixelScaling.Fit,
        int? gridW = null, int? gridH = null) => StyledTheme.Light with
        {
            CellFace = cellFont == null ? null : new StyledCellFace(cellFont),
            Typography = StyledTheme.Light.Typography with
            {
                CellGrid = StyledCellGrid.Font,
                PixelScaling = scaling,
                PixelGridWidth = gridW,
                PixelGridHeight = gridH,
            },
        };

    private static string WriteFont(ThemeTestFiles files, string name, byte[] bytes)
    {
        string path = Path.Combine(files.Root, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    // ── Pixel-face check: no repeated blocking, late answers collected ──────────────────────

    [Fact]
    public void A_late_pixel_face_answer_is_waited_for_once_then_collected()
    {
        using var files = new ThemeTestFiles();
        string ttf = WriteFont(files, "cell8x8.ttf", PixelFontFixture.Of(8, 8, 7).TtfBytes());
        StyledTheme theme = Theme(ttf, StyledPixelScaling.Uniform, 8, 8);
        var resolver = new SdlThemeGridResolver();
        var answer = new TaskCompletionSource<(int, string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;
        Task<(int, string?)> Start(byte[] b, int w, int h) { started++; return answer.Task; }
        TimeSpan wait = TimeSpan.FromMilliseconds(150);

        var sw = Stopwatch.StartNew();
        SdlThemeGridChoice first = resolver.Resolve(theme, 12, 27, Start, wait);
        TimeSpan firstTook = sw.Elapsed;
        Assert.Null(first.Grid);
        Assert.Contains(SdlThemeGridResolver.PendingProblem, first.Reason);
        Assert.InRange(firstTook, TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(3));
        Assert.Equal(1, resolver.PendingChecks);

        // The same theme again while the check runs: no second check and no second wait.
        sw.Restart();
        for (int i = 0; i < 20; i++) Assert.Null(resolver.Resolve(theme, 12, 27, Start, wait).Grid);
        Assert.InRange(sw.Elapsed, TimeSpan.Zero, TimeSpan.FromMilliseconds(100));
        Assert.Equal(1, started);
        Assert.Equal(1, resolver.FaceChecks);
        Assert.False(resolver.CollectFinishedChecks());

        answer.SetResult((7, null));
        Assert.True(resolver.CollectFinishedChecks());
        Assert.Equal(0, resolver.PendingChecks);
        SdlThemeGridChoice late = resolver.Resolve(theme, 12, 27, Start, wait);
        Assert.Null(late.Reason);
        Assert.Equal(SdlBitmapGrid.Nearest(8, 8, 7, 12, 27, independent: false), late.Grid);
        Assert.Equal(1, started);                         // remembered: switching back costs nothing
        Assert.False(resolver.CollectFinishedChecks());
    }

    [Fact]
    public void A_closed_renderer_or_a_timeout_is_not_remembered_but_a_refusal_is()
    {
        using var files = new ThemeTestFiles();
        string ttf = WriteFont(files, "cell8x8.ttf", PixelFontFixture.Of(8, 8, 7).TtfBytes());
        StyledTheme theme = Theme(ttf, StyledPixelScaling.Uniform, 8, 8);
        var resolver = new SdlThemeGridResolver();

        foreach (string transient in new[] { SDLGpuRenderer.PixelFaceCheckClosed, "the pixel face check timed out" })
        {
            int before = resolver.FaceChecks;
            Assert.Contains(transient, resolver.Resolve(theme, 12, 27, (_, _, _) => Task.FromResult((0, (string?)transient)), TimeSpan.Zero).Reason);
            Assert.Contains(transient, resolver.Resolve(theme, 12, 27, (_, _, _) => Task.FromResult((0, (string?)transient)), TimeSpan.Zero).Reason);
            Assert.Equal(before + 2, resolver.FaceChecks);
        }

        // A check that fails is a refusal with its message, remembered like any other.
        var failing = new SdlThemeGridResolver();
        Task<(int, string?)> Fail(byte[] b, int w, int h) => Task.FromException<(int, string?)>(new InvalidOperationException("broken face"));
        Assert.Contains("broken face", failing.Resolve(theme, 12, 27, Fail, TimeSpan.Zero).Reason);
        Assert.Contains("broken face", failing.Resolve(theme, 12, 27, Fail, TimeSpan.Zero).Reason);
        Assert.Equal(1, failing.FaceChecks);

        // A file that cannot be read now (locked while an editor saves it) is not remembered either.
        var locked = new SdlThemeGridResolver();
        Task<(int, string?)> Pass(byte[] b, int w, int h) => Task.FromResult((7, (string?)null));
        if (OperatingSystem.IsWindows())   // only Windows enforces FileShare.None against another reader
            using (new FileStream(ttf, FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.NotNull(locked.Resolve(theme, 12, 27, Pass, TimeSpan.Zero).Reason);
        Assert.NotNull(locked.Resolve(theme, 12, 27, Pass, TimeSpan.Zero).Grid);
    }

    // ── The driver: late answers and styled failure after a grid ────────────────────────────

    private static void Set(object target, string field, object? value) =>
        target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    private sealed class Scope : IDisposable
    {
        private readonly IDriver? _savedDriver = TDisplay.driver;
        private readonly ushort _width = TScreen.ScreenWidth, _height = TScreen.ScreenHeight;
        private readonly ScreenBuffer? _buffer = TScreen.ScreenBuffer;
        public readonly ThemeTestFiles Files = new();
        public readonly SDLGpuDriver Driver = new();
        public readonly SDLGpuRenderer Renderer;
        public readonly SdlCellMetrics BaseMetrics;

        public Scope()
        {
            Renderer = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions(), new SdlBaseFontOptions(null, 20), FontFitMode.Condense)
            {
                StyledAvailableForTesting = true,
            };
            Renderer.LoadFontForTesting(1f);
            BaseMetrics = Renderer.Metrics;
            Set(Driver, "_gpuRenderer", Renderer);
            Driver.AttachForTest(BaseMetrics, SdlDisplayScale.Create(960, 640, 960, 640, 1f),
                (ushort)(960 / BaseMetrics.PixelWidth), (ushort)(640 / BaseMetrics.PixelHeight));
        }

        public (ushort, ushort) Grid => (TScreen.ScreenWidth, TScreen.ScreenHeight);

        public (ushort, ushort) GridOf(SdlCellMetrics m) => ((ushort)(960 / m.PixelWidth), (ushort)(640 / m.PixelHeight));

        public void Dispose()
        {
            Driver.SetStyledTheme(null);
            Renderer.Dispose();
            Files.Dispose();
            TDisplay.driver = _savedDriver;
            (TScreen.ScreenWidth, TScreen.ScreenHeight, TScreen.ScreenBuffer) = (_width, _height, _buffer);
        }
    }

    [MonospaceFontFact]
    public void A_pending_check_keeps_the_base_cell_and_its_late_answer_applies_the_grid()
    {
        using var scope = new Scope();
        SDLGpuDriver d = scope.Driver;
        var answer = new TaskCompletionSource<(int, string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        int checks = 0;
        d.PixelFaceCheckForTesting = (_, _, _) => { checks++; return answer.Task; };
        string ttf = WriteFont(scope.Files, "cell8x8.ttf", PixelFontFixture.Of(8, 8, 7).TtfBytes());
        StyledTheme theme = Theme(ttf, StyledPixelScaling.Uniform, 8, 8);

        var sw = Stopwatch.StartNew();
        d.SetStyledTheme(theme);
        Assert.InRange(sw.Elapsed, TimeSpan.Zero, SDLGpuDriver.PixelFaceFirstWait + TimeSpan.FromSeconds(2));
        Assert.Null(d.GridChoice.Grid);
        Assert.Contains(SdlThemeGridResolver.PendingProblem, d.GridFallbackReason);
        Assert.Equal(scope.BaseMetrics, d.CellMetrics);
        Assert.Equal(0, d.GridChanges);

        // Nothing has answered: each loop costs no wait and changes nothing.
        sw.Restart();
        for (int i = 0; i < 50; i++) d.ServiceGridState();
        Assert.InRange(sw.Elapsed, TimeSpan.Zero, TimeSpan.FromMilliseconds(200));
        Assert.Equal(0, d.GridChanges);
        Assert.Equal(1, checks);

        answer.SetResult((7, null));
        d.ServiceGridState();
        (int bw, int bh) = scope.Renderer.BaseLogicalCell;
        SdlBitmapGrid expected = SdlBitmapGrid.Nearest(8, 8, 7, bw, bh, independent: false);
        Assert.Null(d.GridFallbackReason);
        Assert.Equal(expected, d.GridChoice.Grid);
        Assert.Equal(expected.Metrics(1f), d.CellMetrics);
        Assert.Equal(scope.GridOf(expected.Metrics(1f)), scope.Grid);
        Assert.Equal(1, d.GridChanges);
        d.ServiceGridState();
        Assert.Equal(1, d.GridChanges);
        Assert.Equal(1, checks);
    }

    [MonospaceFontFact]
    public void A_late_answer_for_a_theme_no_longer_shown_changes_nothing()
    {
        using var scope = new Scope();
        SDLGpuDriver d = scope.Driver;
        var answer = new TaskCompletionSource<(int, string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        d.PixelFaceCheckForTesting = (_, _, _) => answer.Task;
        string ttf = WriteFont(scope.Files, "cell8x8.ttf", PixelFontFixture.Of(8, 8, 7).TtfBytes());

        d.SetStyledTheme(Theme(ttf, StyledPixelScaling.Uniform, 8, 8));
        d.SetStyledTheme(StyledTheme.Light);
        answer.SetResult((7, null));
        d.ServiceGridState();
        Assert.Null(d.GridChoice.Grid);
        Assert.Equal(scope.BaseMetrics, d.CellMetrics);
        Assert.Equal(0, d.GridChanges);
    }

    [MonospaceFontFact]
    public void A_styled_failure_after_a_theme_grid_gives_the_base_cell_back_once_and_repeatedly()
    {
        using var scope = new Scope();
        SDLGpuDriver d = scope.Driver;
        string tvf = WriteFont(scope.Files, "cell8x10.tvf", PixelFontFixture.Of(8, 10, 8).TvfBytes());
        (int bw, int bh) = scope.Renderer.BaseLogicalCell;
        SdlBitmapGrid grid = SdlBitmapGrid.Nearest(8, 10, 8, bw, bh, independent: false);

        for (int round = 1; round <= 3; round++)
        {
            scope.Renderer.StyledAvailableForTesting = true;
            d.SetStyledTheme(Theme(tvf));                        // a new theme instance: applied again
            Assert.Equal(grid, d.GridChoice.Grid);
            Assert.Equal(grid.Metrics(1f), d.CellMetrics);
            int changes = d.GridChanges;

            // Styled rendering fails after the grid was applied (the renderer could not build the styled pipeline).
            scope.Renderer.StyledAvailableForTesting = false;
            d.ServiceGridState();
            Assert.Null(d.GridChoice.Grid);
            Assert.Null(scope.Renderer.RequestedGrid);
            Assert.Contains("unavailable", d.GridFallbackReason);
            Assert.Equal(scope.BaseMetrics, d.CellMetrics);
            Assert.Equal(scope.GridOf(scope.BaseMetrics), scope.Grid);
            Assert.Equal((960, 640), (d.DisplayScale.PixelWidth, d.DisplayScale.PixelHeight));
            Assert.Equal(new TPoint { x = 3, y = 2 },
                d.WindowToCellForTest(3 * scope.BaseMetrics.LogicalWidth + 1, 2 * scope.BaseMetrics.LogicalHeight + 1));
            Assert.Equal(changes + 1, d.GridChanges);
            Assert.Equal(round, d.GridFailureReverts);

            // No repeat, and no automatic re-application when styled rendering comes back (no flip-flop).
            d.ServiceGridState();
            scope.Renderer.StyledAvailableForTesting = true;
            d.ServiceGridState();
            Assert.Null(d.GridChoice.Grid);
            Assert.Equal(changes + 1, d.GridChanges);

            // A later re-application of the same theme instance (a late check, a density change) does not request the
            // grid that failed again: the rebuilt pipeline reports styled rendering available, so it would flip-flop.
            typeof(SDLGpuDriver).GetMethod("ApplyThemeGrid", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(d, null);
            Assert.Null(d.GridChoice.Grid);
            Assert.Equal(SDLGpuDriver.GridFailedReason, d.GridFallbackReason);
            Assert.Equal(changes + 1, d.GridChanges);
        }
    }

    [MonospaceFontFact]
    public void A_refused_density_does_not_take_the_grid_that_is_in_place()
    {
        using var scope = new Scope();
        SDLGpuDriver d = scope.Driver;
        d.SetStyledTheme(Theme(WriteFont(scope.Files, "cell8x10.tvf", PixelFontFixture.Of(8, 10, 8).TvfBytes())));
        SdlBitmapGrid grid = d.GridChoice.Grid!.Value;
        SdlCellMetrics metrics = d.CellMetrics;
        MethodInfo keep = typeof(SDLGpuDriver).GetMethod("KeepRendererCell", BindingFlags.Instance | BindingFlags.NonPublic)!;

        keep.Invoke(d, [new SDLGpuRenderer.CellRefusal("the pixel density could not be changed (injected)", false)]);
        Assert.Equal((grid, metrics, 0), (d.GridChoice.Grid!.Value, d.CellMetrics, d.GridFailureReverts));
        Assert.Null(d.GridFallbackReason);

        // The renderer went back to the base cell: now it is the grid that was refused.
        scope.Renderer.RequestGrid(null);
        keep.Invoke(d, [new SDLGpuRenderer.CellRefusal("the cell could not be built (injected)", true)]);
        Assert.Null(d.GridChoice.Grid);
        Assert.Contains("injected", d.GridFallbackReason);
        Assert.Equal((scope.BaseMetrics, 1), (d.CellMetrics, d.GridFailureReverts));
    }

    // TV20-R3b.3 (M5, L6): a density and a grid asked for together. What the renderer does when it cannot build the cell is
    // done here by hand: it asks for the cell it has again and reports what was refused.
    [MonospaceFontFact]
    public void A_density_that_came_with_a_refused_grid_is_asked_for_again_without_it()
    {
        using var scope = new Scope();
        SDLGpuDriver d = scope.Driver;
        SDLGpuRenderer r = scope.Renderer;
        MethodInfo keep = typeof(SDLGpuDriver).GetMethod("KeepRendererCell", BindingFlags.Instance | BindingFlags.NonPublic)!;
        StyledTheme theme = Theme(WriteFont(scope.Files, "cell8x10.tvf", PixelFontFixture.Of(8, 10, 8).TvfBytes()));
        SdlDisplayScale twice = SdlDisplayScale.Create(960, 640, 1920, 1280, 2f);
        void Refuse(SdlBitmapGrid? kept, float density, bool grid)
        {
            r.RequestGrid(kept);
            r.RequestPixelDensity(density);
            keep.Invoke(d, [new SDLGpuRenderer.CellRefusal("injected", grid)]);
        }

        // A new theme's grid and the density: the grid goes, the density is asked for alone.
        d.SetStyledTheme(theme);
        d.ApplyDisplayScale(twice);
        Refuse(null, 1f, grid: true);
        Assert.Null(d.GridChoice.Grid);
        Assert.Equal((r.MetricsFor(2f, null), r.MetricsFor(2f, null)), (r.RequestedMetrics, d.CellMetrics));
        // The density alone is refused as well: asked for no more.
        Refuse(null, 1f, grid: false);
        d.ApplyDisplayScale(twice);
        Assert.Equal((scope.BaseMetrics, scope.BaseMetrics), (r.RequestedMetrics, d.CellMetrics));

        // The grid is in place at density 1 and is taken away together with a new density; the base cell is refused.
        d.ApplyDisplayScale(SdlDisplayScale.Create(960, 640, 960, 640, 1f));
        d.SetStyledTheme(null);
        d.SetStyledTheme(Theme(Path.Combine(scope.Files.Root, "cell8x10.tvf")));
        SdlBitmapGrid grid = d.GridChoice.Grid!.Value;
        d.SetStyledTheme(null);
        d.ApplyDisplayScale(twice);
        Refuse(grid, 1f, grid: true);
        Assert.Equal((r.MetricsFor(2f, grid), r.MetricsFor(2f, grid)), (r.RequestedMetrics, d.CellMetrics)); // the density was not blamed
        Refuse(grid, 1f, grid: false);
        Assert.Equal((r.MetricsFor(1f, grid), r.MetricsFor(1f, grid)), (r.RequestedMetrics, d.CellMetrics)); // the end: two builds
        r.StyledAvailableForTesting = false;
        int changes = d.GridChanges;
        d.ServiceGridState();
        Assert.Equal(changes, d.GridChanges); // the refused base cell is not asked for in every pump
    }

    [MonospaceFontFact]
    public void The_grid_kept_instead_of_a_refused_one_is_given_back_when_styled_rendering_fails()
    {
        using var scope = new Scope();
        SDLGpuDriver d = scope.Driver;
        MethodInfo keep = typeof(SDLGpuDriver).GetMethod("KeepRendererCell", BindingFlags.Instance | BindingFlags.NonPublic)!;
        d.SetStyledTheme(Theme(WriteFont(scope.Files, "a.tvf", PixelFontFixture.Of(8, 10, 8).TvfBytes())));
        SdlBitmapGrid first = d.GridChoice.Grid!.Value;
        d.SetStyledTheme(Theme(WriteFont(scope.Files, "b.tvf", PixelFontFixture.Of(8, 16, 12).TvfBytes())));
        Assert.NotEqual(first, d.GridChoice.Grid!.Value);
        scope.Renderer.RequestGrid(first);
        keep.Invoke(d, [new SDLGpuRenderer.CellRefusal("injected", true)]);
        Assert.Equal((null, first), (d.GridChoice.Grid, scope.Renderer.RequestedGrid!.Value));

        scope.Renderer.StyledAvailableForTesting = false;
        d.ServiceGridState();
        Assert.Null(scope.Renderer.RequestedGrid);
        Assert.Equal(scope.BaseMetrics, d.CellMetrics);
    }

    // ── Bounded caches ───────────────────────────────────────────────────────────────────────

    [SystemFontsFact]
    public void The_TrueType_cell_masks_are_bounded_and_drawn_identically_after_a_reset()
    {
        using var r = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions(), null, 20);
        r.LoadFontForTesting(1f);
        using var cells = new SdlThemeCellGlyphs(PixelFontFixture.TtfBytes(), r, r.GlyphsForTesting!, StyledTextRendering.Crisp)
        {
            MaskLimit = 16,
        };
        string text = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789" + PixelFontFixture.Extended;
        var first = new Dictionary<char, byte[]?>();
        foreach (char c in text) first[c] = cells.GetAlpha(cells.CreateKey(c, GlyphPhase.Zero))?.ToArray();
        Assert.InRange(cells.MaskCount, 1, 16);
        Assert.True(cells.MaskResets > 0);
        foreach (char c in text) Assert.Equal(first[c], cells.GetAlpha(cells.CreateKey(c, GlyphPhase.Zero)));
        Assert.Equal(4096, SdlThemeCellGlyphs.MostMasks);
    }

    [SystemFontsFact]
    public void A_pixel_face_keeps_at_most_its_glyph_limit()
    {
        using var r = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions(), null, 20);
        r.LoadFontForTesting(1f);   // SDL_ttf is initialised by the renderer
        using SdlTtfPixelFace face = SdlTtfPixelFace.TryOpen(PixelFontFixture.TtfBytes(), 8, 16, out string? problem)!;
        Assert.Null(problem);
        bool[,] a = PixelFontFixture.Bitmap('A')!;
        for (int scalar = 0; scalar < SdlTtfPixelFace.MostGlyphs + 1000; scalar++) face.Glyph(scalar);
        Assert.InRange(face.GlyphCount, 1, SdlTtfPixelFace.MostGlyphs);
        TSharpVision.Tvf.TvfGlyph glyph = face.Glyph('A')!;
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 8; x++) Assert.Equal(a[x, y], glyph[x, y]);
    }

    // ── Glyph resolution: intentionally blank glyphs ────────────────────────────────────────

    [SystemFontsFact]
    public void An_intentionally_blank_glyph_of_a_pixel_face_is_blank_as_in_a_TVF()
    {
        const string blanks = "ª┄";   // a letter and a graphic, both mapped to blank glyphs
        PixelFont font = PixelFontFixture.WithBlanks(blanks);
        using var r = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions(), null, 20);
        r.LoadFontForTesting(1f);
        int cw = r.CellWidth, ch = r.CellHeight, baseline = r.GlyphsForTesting!.TextBaseline;
        byte[] blank = new byte[cw * ch];
        foreach (StyledPixelScaling scaling in new[] { StyledPixelScaling.Uniform, StyledPixelScaling.Independent })
            foreach (StyledGraphicGlyphs graphics in new[] { StyledGraphicGlyphs.FontPreferred, StyledGraphicGlyphs.FontOnly })
            {
                var pixels = new SdlPixelPolicy(scaling, font.Width, font.Height);
                var tvf = new SdlTvfCellGlyphs(font.Tvf(), r, cw, ch, baseline, graphics, pixels);
                using var ttf = new SdlThemeCellGlyphs(font.TtfBytes(), r, r.GlyphsForTesting!, StyledTextRendering.Crisp, graphics, pixels);
                Assert.NotNull(ttf.PixelFace);
                foreach (char c in blanks)
                {
                    Assert.True(tvf.Supplies(c), $"tvf {c}");
                    Assert.True(ttf.Supplies(c), $"ttf {c} {scaling} {graphics}");
                    Assert.Equal(blank, tvf.GetAlpha(tvf.CreateKey(c, GlyphPhase.Zero)));
                    Assert.Equal(blank, ttf.GetAlpha(ttf.CreateKey(c, GlyphPhase.Zero)));
                }
                // An unmapped character still falls back, and a mapped one with ink is unchanged.
                Assert.False(ttf.Supplies('ǅ'));
                Assert.Equal(tvf.GetAlpha(tvf.CreateKey('Č', GlyphPhase.Zero)), ttf.GetAlpha(ttf.CreateKey('Č', GlyphPhase.Zero)));
            }

        // An outline face (no pixel grid) cannot tell a blank glyph from a placeholder: it keeps the built-in one.
        using var outline = new SdlThemeCellGlyphs(font.TtfBytes(), r, r.GlyphsForTesting!, StyledTextRendering.Crisp);
        Assert.False(outline.Supplies('ª'));
    }

    // ── Startup geometry of a bitmap base font ──────────────────────────────────────────────

    [Fact]
    public void A_bitmap_base_font_starts_with_a_grid_that_fits_the_display()
    {
        SdlCellMetrics cell = SdlCellMetrics.ForDensity(24, 48, 1f);   // an 8x16 font at 3x
        SdlDisplayScale scale = SdlDisplayScale.Create(1, 1, 1, 1, 1f);
        // 120x37 cells need 2880x1776: too large for 1920x1032 usable.
        Assert.Equal(((ushort)80, (ushort)21), SdlStartupGeometry.StartupGrid(true, 120, 37, cell, scale, (1920, 1032), "test"));
        // TrueType: unchanged whatever the display.
        Assert.Equal(((ushort)120, (ushort)37), SdlStartupGeometry.StartupGrid(false, 120, 37, cell, scale, (1920, 1032), "test"));
        // Fits, or the display is unknown: unchanged.
        Assert.Equal(((ushort)60, (ushort)20), SdlStartupGeometry.StartupGrid(true, 60, 20, cell, scale, (1920, 1032), "test"));
        Assert.Equal(((ushort)120, (ushort)37), SdlStartupGeometry.StartupGrid(true, 120, 37, cell, scale, null, "test"));
        // Never below the grid floor.
        Assert.Equal(((ushort)2, (ushort)1), SdlStartupGeometry.StartupGrid(true, 120, 37, cell, scale, (10, 10), "test"));
        // At a fractional window scale the window size is what is compared.
        SdlCellMetrics dense = SdlCellMetrics.ForDensity(24, 48, 2f);
        SdlDisplayScale hiDpi = SdlDisplayScale.Create(1000, 1000, 2000, 2000, 2f);
        (ushort c, ushort rows) = SdlStartupGeometry.StartupGrid(true, 120, 37, dense, hiDpi, (1920, 1032), "test");
        (int w, int h) = dense.WindowSizeForGrid(c, rows, hiDpi);
        Assert.True(w <= 1920 && h <= 1032);
        Assert.True(dense.WindowSizeForGrid(c + 1, rows, hiDpi).Width > 1920);
    }
}
