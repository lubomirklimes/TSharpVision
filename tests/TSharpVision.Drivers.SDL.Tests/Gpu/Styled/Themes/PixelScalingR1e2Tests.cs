using System.Text.Json;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using TSharpVision.Drivers.SDL.Tests.Unicode;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R1e.2 without a GPU: the whole-pixel fitting contract (<c>typography.pixelScaling</c>), TrueType pixel faces
/// with a declared grid (<c>pixelGridWidth</c>, <c>pixelGridHeight</c>) drawn exactly as the TVF of the same bitmaps,
/// the weight policy (<c>boldSynthesis</c>), cell graphics at whole factors and the theme keys. Every font is the
/// project-authored <see cref="PixelFontFixture"/> in four native sizes; no private font is used.
/// </summary>
[Collection("SDL initialization")]
public sealed class PixelScalingR1e2Tests
{
    private static readonly (int W, int H, int B)[] Natives = [(6, 6, 5), (8, 8, 7), (8, 10, 8), (8, 16, 13)];

    private static readonly StyledPixelScaling[] Whole = [StyledPixelScaling.Uniform, StyledPixelScaling.Independent];

    private static byte[]? Mask(IGpuGlyphSource source, char ch) => source.GetAlpha(source.CreateKey(ch, GlyphPhase.Zero));

    // ── The fitting contract ─────────────────────────────────────────────

    [Theory]
    // native, cell, uniform k, independent kx, ky
    [InlineData(8, 8, 12, 27, 1, 1, 3)]
    [InlineData(8, 16, 12, 27, 1, 1, 1)]
    [InlineData(8, 16, 16, 32, 2, 2, 2)]
    [InlineData(8, 16, 24, 54, 3, 3, 3)]
    [InlineData(8, 10, 24, 54, 3, 3, 5)]
    [InlineData(6, 6, 12, 27, 2, 2, 4)]
    [InlineData(8, 8, 15, 15, 1, 1, 1)]          // fractional target: never 1.875
    [InlineData(8, 16, 23, 47, 2, 2, 2)]         // just below 3x
    [InlineData(8, 8, 36, 80, 4, 4, 10)]
    public void Whole_factors_are_the_largest_that_fit(int w, int h, int cw, int ch, int k, int kx, int ky)
    {
        Assert.Equal((k, k), SdlPixelFitting.Whole(StyledPixelScaling.Uniform, w, h, cw, ch));
        Assert.Equal((kx, ky), SdlPixelFitting.Whole(StyledPixelScaling.Independent, w, h, cw, ch));
        foreach (StyledPixelScaling scaling in Whole)
        {
            SdlPixelFit fit = SdlPixelFitting.Cell(scaling, w, h, h - 2, cw, ch, ch * 3 / 4);
            Assert.Equal(scaling, fit.Effective);
            Assert.Null(fit.Fallback);
            Assert.True(fit.IsWhole);
            Assert.Equal(scaling == StyledPixelScaling.Uniform ? k * w : kx * w, fit.Width);
            Assert.Equal(scaling == StyledPixelScaling.Uniform ? k * h : ky * h, fit.Height);
            // Never clipped, never wider than the cell.
            Assert.InRange(fit.Left, 0, cw - fit.Width);
            Assert.InRange(fit.Top, 0, ch - fit.Height);
            Assert.Contains(" whole ", fit.Describe() + " ");
        }
    }

    [Fact]
    public void Square_pixels_stay_square_under_uniform_scaling_and_may_not_under_independent()
    {
        SdlPixelFit uniform = SdlPixelFitting.Cell(StyledPixelScaling.Uniform, 8, 8, 7, 12, 27, 20);
        SdlPixelFit independent = SdlPixelFitting.Cell(StyledPixelScaling.Independent, 8, 8, 7, 12, 27, 20);
        Assert.Equal(uniform.ScaleX, uniform.ScaleY);
        Assert.Equal((1f, 3f), (independent.ScaleX, independent.ScaleY));
    }

    [Theory]
    [InlineData(8, 16, 13, 12, 27, 20)]
    [InlineData(8, 8, 7, 12, 27, 20)]
    [InlineData(8, 10, 8, 17, 40, 31)]
    [InlineData(6, 6, 5, 9, 20, 15)]
    [InlineData(8, 16, 13, 24, 54, 41)]
    [InlineData(8, 8, 7, 8, 8, 7)]                // exactly one native box: no margin
    [InlineData(8, 16, 13, 8, 16, 2)]             // a baseline that would push the box out: clamped
    public void The_box_is_centred_across_and_sits_on_the_cell_baseline(int w, int h, int b, int cw, int ch, int cellBaseline)
    {
        foreach (StyledPixelScaling scaling in Whole)
        {
            SdlPixelFit fit = SdlPixelFitting.Cell(scaling, w, h, b, cw, ch, cellBaseline);
            Assert.Equal((cw - fit.Width) / 2, fit.Left);
            Assert.Equal(fit.Baseline, (int)fit.ScaleY * b);
            Assert.Equal(Math.Clamp(cellBaseline - fit.Baseline, 0, ch - fit.Height), fit.Top);
            Assert.True(fit.Top + fit.Height <= ch && fit.Left + fit.Width <= cw);
        }
    }

    [Theory]
    [InlineData(8, 16, 7, 15)]
    [InlineData(8, 8, 6, 20)]
    [InlineData(8, 16, 12, 10)]
    public void A_cell_smaller_than_the_native_box_keeps_the_legacy_fit_and_says_why(int w, int h, int cw, int ch)
    {
        foreach (StyledPixelScaling scaling in Whole)
        {
            SdlPixelFit fit = SdlPixelFitting.Cell(scaling, w, h, h - 2, cw, ch, ch - 2);
            Assert.Equal(scaling, fit.Requested);
            Assert.Equal(StyledPixelScaling.Fit, fit.Effective);
            Assert.Contains($"native {w}x{h} box does not fit the {cw}x{ch} box once", fit.Fallback);
            SdlTvfScale legacy = SdlTvfScale.Fit(w, h, h - 2, cw, ch);
            Assert.Equal((legacy.Width, legacy.Height, legacy.Baseline), (fit.Width, fit.Height, fit.Baseline));
            Assert.Contains("->fit", fit.Describe());
            Assert.Contains("fallback=", fit.Describe());
        }
    }

    [Fact]
    public void Fit_is_the_legacy_rule_unchanged()
    {
        foreach ((int w, int h, int b) in Natives)
            foreach ((int cw, int ch) in new[] { (12, 27), (15, 33), (16, 32), (24, 54), (36, 80), (7, 15) })
            {
                SdlPixelFit fit = SdlPixelFitting.Cell(StyledPixelScaling.Fit, w, h, b, cw, ch, ch * 3 / 4);
                SdlTvfScale legacy = SdlTvfScale.Fit(w, h, b, cw, ch);
                Assert.Equal((legacy.Width, legacy.Height, legacy.Baseline), (fit.Width, fit.Height, fit.Baseline));
                Assert.Null(fit.Fallback);
                Assert.False(fit.IsPixel);
                foreach (float scale in new[] { 1f, 0.8f, 0.5f, 1.3f })
                {
                    SdlPixelFit text = SdlPixelFitting.Text(StyledPixelScaling.Fit, w, h, b, cw, ch, scale);
                    SdlTvfScale legacyText = SdlTvfScale.FitText(w, h, b, cw, ch, scale);
                    Assert.Equal((legacyText.Width, legacyText.Height, legacyText.Baseline), (text.Width, text.Height, text.Baseline));
                }
            }
        // The legacy rule is fractional on ordinary cells; that is what the whole-pixel modes are for.
        Assert.False(SdlPixelFitting.Cell(StyledPixelScaling.Fit, 8, 16, 13, 12, 27, 20).IsWhole);
    }

    [Theory]
    [InlineData(1, 0.8f, 1)]
    [InlineData(2, 0.8f, 2)]      // 1.6: 2 is 1.25 off, 1 is 1.6 off
    [InlineData(3, 0.8f, 2)]      // 2.4: 2 is 1.2 off, 3 is 1.25 off
    [InlineData(4, 0.5f, 2)]
    [InlineData(4, 0.6f, 2)]      // 2.4
    [InlineData(5, 0.8f, 4)]
    [InlineData(3, 0.1f, 1)]      // never below 1
    [InlineData(3, 1f, 3)]
    public void A_smaller_text_size_takes_the_nearest_whole_factor(int full, float scale, int expected) =>
        Assert.Equal(expected, SdlPixelFitting.Nearest(full, scale));

    [Fact]
    public void UI_text_at_whole_factors_follows_the_size_scale_per_axis()
    {
        // 8x8 in a 12x27 box: uniform 1, independent 1 x 3.
        Assert.Equal((8, 8), Box(SdlPixelFitting.Text(StyledPixelScaling.Uniform, 8, 8, 7, 12, 27, 1f)));
        Assert.Equal((8, 24), Box(SdlPixelFitting.Text(StyledPixelScaling.Independent, 8, 8, 7, 12, 27, 1f)));
        Assert.Equal((8, 16), Box(SdlPixelFitting.Text(StyledPixelScaling.Independent, 8, 8, 7, 12, 27, 0.8f)));
        // 8x16 in a 24x54 box: 3x, and 2x at 0.8.
        Assert.Equal((24, 48), Box(SdlPixelFitting.Text(StyledPixelScaling.Uniform, 8, 16, 13, 24, 54, 1f)));
        Assert.Equal((16, 32), Box(SdlPixelFitting.Text(StyledPixelScaling.Uniform, 8, 16, 13, 24, 54, 0.8f)));
        // Above 1 the size scale does not grow past the cell.
        Assert.Equal((24, 48), Box(SdlPixelFitting.Text(StyledPixelScaling.Uniform, 8, 16, 13, 24, 54, 1.3f)));
        SdlPixelFit text = SdlPixelFitting.Text(StyledPixelScaling.Uniform, 8, 16, 13, 24, 54, 0.8f);
        Assert.Equal(2 * 13, text.Baseline);
        Assert.Equal((0, 0), (text.Left, text.Top));

        static (int, int) Box(SdlPixelFit fit) => (fit.Width, fit.Height);
    }

    [Fact]
    public void Pixel_policy_needs_both_sides_of_the_grid_for_TrueType()
    {
        Assert.Null(new SdlPixelPolicy(StyledPixelScaling.Fit).TrueTypeProblem);
        Assert.Null(new SdlPixelPolicy(StyledPixelScaling.Uniform, 8, 16).TrueTypeProblem);
        Assert.Contains("incomplete", new SdlPixelPolicy(StyledPixelScaling.Uniform, 8, 0).TrueTypeProblem);
        Assert.Contains("incomplete", new SdlPixelPolicy(StyledPixelScaling.Independent, 0, 16).TrueTypeProblem);
        Assert.Contains("no pixel grid", new SdlPixelPolicy(StyledPixelScaling.Uniform).TrueTypeProblem);
        Assert.Equal(new SdlPixelPolicy(StyledPixelScaling.Uniform, 8, 16),
            SdlPixelPolicy.Of(StyledTypography.System with { PixelScaling = StyledPixelScaling.Uniform, PixelGridWidth = 8, PixelGridHeight = 16 }));
        Assert.Equal(default, SdlPixelPolicy.Of(StyledTypography.System));
    }

    // ── TVF cells at whole factors ───────────────────────────────────────

    private sealed class Fallback(int width, int height) : IGpuGlyphSource
    {
        public readonly byte[] Mask = Enumerable.Repeat((byte)7, width * height).ToArray();

        public GpuGlyphKey CreateKey(char ch, GlyphPhase phase) => GpuGlyphKey.PhaseIndependent(ch);

        public byte[]? GetAlpha(GpuGlyphKey key) => Mask;
    }

    // The glyph's source pixels, each a whole kx x ky block at the fit's place; nothing else.
    private static byte[] Expected(bool[,] pixels, in SdlPixelFit fit, int cw, int ch)
    {
        var mask = new byte[cw * ch];
        int kx = fit.Width / fit.NativeWidth, ky = fit.Height / fit.NativeHeight;
        for (int y = 0; y < fit.Height; y++)
            for (int x = 0; x < fit.Width; x++)
                if (pixels[x / kx, y / ky]) mask[(fit.Top + y) * cw + fit.Left + x] = 255;
        return mask;
    }

    [Theory]
    [InlineData(12, 27, 20)]
    [InlineData(16, 32, 26)]
    [InlineData(24, 54, 41)]
    [InlineData(36, 80, 61)]
    public void A_TVF_cell_is_every_source_pixel_as_one_whole_block(int cw, int ch, int baseline)
    {
        foreach ((int w, int h, int b) in Natives)
        {
            PixelFont font = PixelFontFixture.Of(w, h, b);
            foreach (StyledPixelScaling scaling in Whole)
            {
                var cells = new SdlTvfCellGlyphs(font.Tvf(), new Fallback(cw, ch), cw, ch, baseline,
                    StyledGraphicGlyphs.BuiltIn, new SdlPixelPolicy(scaling));
                SdlPixelFit fit = cells.PixelFit;
                Assert.Equal(SdlPixelFitting.Cell(scaling, w, h, b, cw, ch, baseline), fit);
                Assert.Equal(scaling, fit.Effective);
                foreach (char c in "0AZaz~ČšΩ∑€")
                {
                    byte[] mask = Mask(cells, c)!;
                    Assert.Equal(Expected(font.Bitmap(c)!, fit, cw, ch), mask);
                }
            }
        }
    }

    [Fact]
    public void A_TVF_without_a_whole_fit_and_the_default_draw_as_before()
    {
        PixelFont font = PixelFontFixture.Default;
        var legacy = new SdlTvfCellGlyphs(font.Tvf(), new Fallback(12, 27), 12, 27, 20);
        Assert.Equal(default, legacy.Pixels);
        Assert.Equal(StyledPixelScaling.Fit, legacy.PixelFit.Effective);
        Assert.Null(legacy.PixelFit.Fallback);

        // 7x15 cannot hold 8x16 once: the uniform request draws exactly what fit draws.
        var small = new SdlTvfCellGlyphs(font.Tvf(), new Fallback(7, 15), 7, 15, 11, StyledGraphicGlyphs.BuiltIn,
            new SdlPixelPolicy(StyledPixelScaling.Uniform));
        var smallFit = new SdlTvfCellGlyphs(font.Tvf(), new Fallback(7, 15), 7, 15, 11);
        Assert.Equal(StyledPixelScaling.Fit, small.PixelFit.Effective);
        Assert.NotNull(small.PixelFit.Fallback);
        foreach (char c in "0Ažé") Assert.Equal(Mask(smallFit, c), Mask(small, c));
    }

    [Theory]
    [InlineData(12, 27, 20)]
    [InlineData(24, 54, 41)]
    public void Cell_graphics_at_whole_factors_keep_their_pixels_and_join_across_the_margin(int cw, int ch, int baseline)
    {
        foreach ((int w, int h, int b) in Natives)
        {
            PixelFont font = PixelFontFixture.Of(w, h, b);
            foreach (StyledPixelScaling scaling in Whole)
            {
                var cells = new SdlTvfCellGlyphs(font.Tvf(), new Fallback(cw, ch), cw, ch, baseline,
                    StyledGraphicGlyphs.FontPreferred, new SdlPixelPolicy(scaling));
                SdlPixelFit fit = cells.PixelFit;
                foreach (char g in PixelFontFixture.Graphics)
                {
                    byte[] mask = Mask(cells, g)!;
                    Assert.All(mask, a => Assert.True(a is 0 or 255));
                    // Inside the box the glyph is exactly the text rule.
                    byte[] text = Expected(font.Bitmap(g)!, fit, cw, ch);
                    for (int y = fit.Top; y < fit.Top + fit.Height; y++)
                        for (int x = fit.Left; x < fit.Left + fit.Width; x++)
                            Assert.Equal(text[y * cw + x], mask[y * cw + x]);
                }
                // Lines that reach the box edge reach the cell edge: frames join from cell to cell.
                byte[] horizontal = Mask(cells, '─')!, vertical = Mask(cells, '│')!, cross = Mask(cells, '╬')!;
                Assert.Contains(Enumerable.Range(0, ch), y => horizontal[y * cw] == 255 && horizontal[y * cw + cw - 1] == 255);
                Assert.Contains(Enumerable.Range(0, cw), x => vertical[x] == 255 && vertical[(ch - 1) * cw + x] == 255);
                Assert.Contains(Enumerable.Range(0, ch), y => cross[y * cw] == 255);
                Assert.All(Mask(cells, '█')!, a => Assert.Equal(255, a));
                // A shade keeps its density over the whole cell (periodic, not smeared from an edge).
                foreach (char shade in "░▒▓")
                {
                    byte[] mask = Mask(cells, shade)!;
                    double inBox = Coverage(mask, cw, fit.Left, fit.Top, fit.Width, fit.Height);
                    double whole = Coverage(mask, cw, 0, 0, cw, ch);
                    Assert.InRange(whole, inBox - 0.15, inBox + 0.15);
                }
            }
        }

        static double Coverage(byte[] mask, int stride, int x0, int y0, int w, int h)
        {
            int on = 0;
            for (int y = y0; y < y0 + h; y++)
                for (int x = x0; x < x0 + w; x++)
                    if (mask[y * stride + x] != 0) on++;
            return (double)on / (w * h);
        }
    }

    [Fact]
    public void The_margin_repeats_the_edge_or_the_period()
    {
        // A 4x4 cell, a 2x2 box at 1,1: column 1 inked, row 1 of the box half inked.
        byte[] Box() => [0, 0, 0, 0,
                         0, 255, 0, 0,
                         0, 255, 255, 0,
                         0, 0, 0, 0];
        byte[] edge = Box();
        SdlPixelFitting.Extend(edge, 4, 4, 1, 1, 2, 2, periodic: false);
        Assert.Equal(new byte[] { 255, 255, 0, 0, 255, 255, 0, 0, 255, 255, 255, 255, 255, 255, 255, 255 }, edge);
        byte[] period = Box();
        SdlPixelFitting.Extend(period, 4, 4, 1, 1, 2, 2, periodic: true);
        // x: 0 <- 2, 3 <- 1; y: 0 <- 2, 3 <- 1.
        Assert.Equal(new byte[] { 255, 255, 255, 255, 0, 255, 0, 255, 255, 255, 255, 255, 0, 255, 0, 255 }, period);
    }

    [Fact]
    public void Shades_are_the_only_periodic_graphics()
    {
        for (int c = 0x2500; c <= 0x259F; c++)
            Assert.Equal(c is >= 0x2591 and <= 0x2593, CellGlyphRepertoire.IsShade((char)c));
        Assert.False(CellGlyphRepertoire.IsShade('A'));
    }

    [Fact]
    public void The_built_in_graphics_and_the_R1e1_policy_are_untouched_by_pixel_scaling()
    {
        var builtIn = new Fallback(12, 27);
        foreach (StyledPixelScaling scaling in Enum.GetValues<StyledPixelScaling>())
        {
            var cells = new SdlTvfCellGlyphs(PixelFontFixture.Tvf(), builtIn, 12, 27, 20, StyledGraphicGlyphs.BuiltIn, new SdlPixelPolicy(scaling));
            foreach (char g in PixelFontFixture.Graphics + PixelFontFixture.MissingGraphics)
            {
                Assert.False(cells.Supplies(g));
                Assert.Same(builtIn.Mask, Mask(cells, g));
            }
            var only = new SdlTvfCellGlyphs(PixelFontFixture.Tvf(), builtIn, 12, 27, 20, StyledGraphicGlyphs.FontOnly, new SdlPixelPolicy(scaling));
            foreach (char g in PixelFontFixture.MissingGraphics)
                Assert.Equal(Mask(only, '\uFFFD'), Mask(only, g));
        }
    }

    // ── TrueType pixel faces ─────────────────────────────────────────────

    private sealed class Renderer : IDisposable
    {
        public readonly SDLGpuRenderer R;

        public Renderer(float density = 1f, int pointSize = 20)
        {
            R = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions(), null, pointSize);
            R.LoadFontForTesting(density);
        }

        public int CellWidth => R.CellWidth;
        public int CellHeight => R.CellHeight;
        public int Baseline => R.GlyphsForTesting!.TextBaseline;

        public SdlThemeCellGlyphs Ttf(PixelFont font, StyledPixelScaling scaling, StyledGraphicGlyphs graphics = StyledGraphicGlyphs.BuiltIn,
            int? gridW = null, int? gridH = null) =>
            new(font.TtfBytes(), R, R.GlyphsForTesting!, StyledTextRendering.Crisp, graphics,
                new SdlPixelPolicy(scaling, gridW ?? font.Width, gridH ?? font.Height));

        public SdlTvfCellGlyphs Tvf(PixelFont font, StyledPixelScaling scaling, StyledGraphicGlyphs graphics = StyledGraphicGlyphs.BuiltIn) =>
            new(font.Tvf(), R, CellWidth, CellHeight, Baseline, graphics, new SdlPixelPolicy(scaling, font.Width, font.Height));

        public void Dispose() => R.Dispose();
    }

    [SystemFontsFact]
    public void A_TrueType_pixel_face_reads_its_native_grid()
    {
        using var renderer = new Renderer();
        foreach ((int w, int h, int b) in Natives)
        {
            PixelFont font = PixelFontFixture.Of(w, h, b);
            Assert.Equal(h * 128, SdlTtfPixelFace.TrueTypeUnitsPerEm(font.TtfBytes()));
            using SdlTtfPixelFace face = SdlTtfPixelFace.TryOpen(font.TtfBytes(), w, h, out string? problem)!;
            Assert.True(face != null, problem);
            Assert.Equal((w, h, b), (face.Width, face.Height, face.Baseline));
            Assert.Equal(w * 128, face.AdvanceUnits);
            Assert.Equal(0, face.OffGridGlyphs);
            foreach (char c in "0AZaz~ČšΩ∑€" + PixelFontFixture.Graphics)
            {
                TvfGlyph glyph = face.Glyph(c)!;
                TvfGlyph expected = font.Tvf().GetGlyph(c)!;
                Assert.True(expected.Equals(glyph), $"{w}x{h} '{c}'");
            }
            Assert.Equal(0, face.OffGridGlyphs);
        }
    }

    [SystemFontsFact]
    public void A_TrueType_face_that_is_not_on_the_declared_grid_is_refused_with_the_reason()
    {
        using var renderer = new Renderer();
        byte[] ttf = PixelFontFixture.Default.TtfBytes();
        Assert.Null(SdlTtfPixelFace.TryOpen(ttf, 8, 8, out string? lineProblem));
        Assert.Contains("is not 8 rows", lineProblem);
        Assert.Null(SdlTtfPixelFace.TryOpen(ttf, 6, 16, out string? gridProblem));
        Assert.NotNull(gridProblem);
        Assert.Null(SdlTtfPixelFace.TryOpen(ttf, 0, 16, out string? none));
        Assert.Contains("no pixel grid", none);
        Assert.Null(SdlTtfPixelFace.TryOpen([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13], 8, 16, out string? junk));
        Assert.Contains("head", junk);
        Assert.Null(SdlTtfPixelFace.TrueTypeUnitsPerEm([]));

        // An outline font with real curves is not a pixel face.
        string? outline = SdlFontLocator.ProbeFontPath();
        if (outline != null)
            Assert.Null(SdlTtfPixelFace.TryOpen(File.ReadAllBytes(outline), 8, 16, out _));
    }

    [SystemFontsFact]
    public void TVF_and_TrueType_cells_are_byte_identical_at_one_two_and_three_times()
    {
        var factors = new HashSet<int>();
        foreach (float density in new[] { 1f, 2f, 3f })
        {
            using var renderer = new Renderer(density);
            foreach ((int w, int h, int b) in Natives)
            {
                PixelFont font = PixelFontFixture.Of(w, h, b);
                foreach (StyledPixelScaling scaling in Whole)
                    foreach (StyledGraphicGlyphs graphics in new[] { StyledGraphicGlyphs.BuiltIn, StyledGraphicGlyphs.FontPreferred })
                    {
                        using SdlThemeCellGlyphs ttf = renderer.Ttf(font, scaling, graphics);
                        SdlTvfCellGlyphs tvf = renderer.Tvf(font, scaling, graphics);
                        Assert.Equal(tvf.PixelFit, ttf.PixelFit);
                        Assert.Equal(scaling, ttf.PixelFit.Effective);
                        factors.Add(ttf.PixelFit.Width / w);
                        foreach (char c in "0AZaz~ČšΩ∑€\uFFFD" + PixelFontFixture.Graphics)
                            Assert.True(Mask(tvf, c)!.AsSpan().SequenceEqual(Mask(ttf, c)),
                                $"{density}x {w}x{h} {scaling} {graphics} '{c}'");
                    }
            }
        }
        Assert.Superset(new HashSet<int> { 1, 2, 3 }, factors);
    }

    [SystemFontsFact]
    public void A_TrueType_face_without_a_usable_grid_keeps_the_legacy_cell_and_reports_it()
    {
        using var renderer = new Renderer();
        PixelFont font = PixelFontFixture.Default;
        using SdlThemeCellGlyphs legacy = renderer.Ttf(font, StyledPixelScaling.Fit);
        foreach ((int? gw, int? gh, string why) in new (int?, int?, string)[] { (8, 0, "incomplete"), (0, 0, "no pixel grid"), (8, 8, "rows") })
        {
            using SdlThemeCellGlyphs face = renderer.Ttf(font, StyledPixelScaling.Uniform, gridW: gw, gridH: gh);
            Assert.Equal(StyledPixelScaling.Fit, face.PixelFit.Effective);
            Assert.Contains(why, face.PixelFit.Fallback);
            foreach (char c in "0Až") Assert.Equal(Mask(legacy, c), Mask(face, c));
        }
        // The default policy: no pixel face, the R1e.1 masks.
        Assert.Equal(StyledPixelScaling.Fit, legacy.PixelFit.Effective);
        Assert.Null(legacy.PixelFit.Fallback);
    }

    // ── UI text ──────────────────────────────────────────────────────────

    private static SdlUiTextRasterizer Ui(Renderer renderer, PixelFont font, string format, StyledPixelScaling scaling,
        float sizeScale = 1f, StyledBoldSynthesis bold = StyledBoldSynthesis.Auto, string? semibold = null,
        Dictionary<string, byte[]>? extra = null)
    {
        var fonts = new Dictionary<string, byte[]> { ["fixture.tvf"] = font.TvfBytes(), ["fixture.ttf"] = font.TtfBytes() };
        if (extra != null) foreach ((string k, byte[] v) in extra) fonts[k] = v;
        return new SdlUiTextRasterizer("fixture." + format, semibold, SdlFontLocator.ProbeFontPath()!,
            renderer.R.GlyphsForTesting!.UniformPointSize * sizeScale, renderer.CellHeight, [], StyledTextRendering.Crisp, null,
            StyledTitleWeight.Regular, themeFontCellWidth: renderer.CellWidth, memoryFonts: fonts, sizeScale: sizeScale,
            pixels: new SdlPixelPolicy(scaling, font.Width, font.Height), boldSynthesis: bold);
    }

    private const string Sample = "0Az~Hello, World! 123";

    [SystemFontsFact]
    public void TVF_and_TrueType_UI_text_share_line_baseline_advance_and_pixels()
    {
        foreach (float density in new[] { 1f, 2f, 3f })
        {
            using var renderer = new Renderer(density);
            foreach ((int w, int h, int b) in Natives)
            {
                PixelFont font = PixelFontFixture.Of(w, h, b);
                foreach (StyledPixelScaling scaling in Whole)
                    foreach (float sizeScale in new[] { 1f, 0.8f })
                    {
                        using SdlUiTextRasterizer tvf = Ui(renderer, font, "tvf", scaling, sizeScale);
                        using SdlUiTextRasterizer ttf = Ui(renderer, font, "ttf", scaling, sizeScale);
                        string at = $"{density}x {w}x{h} {scaling} {sizeScale}";
                        Assert.True(ttf.RegularIsPixelTrueType, at + ": " + ttf.Describe());
                        Assert.Equal(tvf.RegularPixelFit, ttf.RegularPixelFit);
                        Assert.Equal(scaling, ttf.RegularPixelFit!.Value.Effective);
                        Assert.Equal((tvf.TextLineHeight, tvf.TextBaseline, tvf.TextCapTop), (ttf.TextLineHeight, ttf.TextBaseline, ttf.TextCapTop));
                        StyledTextRaster a = tvf.RasterizeText(Sample, StyledFontWeight.Regular, 0, -1, 0)!;
                        StyledTextRaster c = ttf.RasterizeText(Sample, StyledFontWeight.Regular, 0, -1, 0)!;
                        Assert.Equal((a.Width, a.Height), (c.Width, c.Height));
                        Assert.True(a.Rgba.AsSpan().SequenceEqual(c.Rgba), at);
                        Assert.Equal(Sample.Length * ttf.RegularPixelFit!.Value.Width, c.Width);
                        // Every pixel is fully on or off.
                        for (int i = 3; i < c.Rgba.Length; i += 4) Assert.True(c.Rgba[i] is 0 or 255, at);
                    }
            }
        }
    }

    [SystemFontsFact]
    public void A_smaller_size_scale_takes_a_smaller_whole_factor_and_never_a_fraction()
    {
        using var renderer = new Renderer(2f);    // a 24-wide cell: 8x16 at 3x, 2x at 0.8
        PixelFont font = PixelFontFixture.Default;
        using SdlUiTextRasterizer full = Ui(renderer, font, "ttf", StyledPixelScaling.Uniform);
        using SdlUiTextRasterizer small = Ui(renderer, font, "ttf", StyledPixelScaling.Uniform, 0.8f);
        SdlPixelFit f = full.RegularPixelFit!.Value, s = small.RegularPixelFit!.Value;
        Assert.True(f.IsWhole && s.IsWhole);
        Assert.Equal(SdlPixelFitting.Nearest((int)f.ScaleX, 0.8f), (int)s.ScaleX);
        Assert.True(s.Height <= f.Height);
        Assert.Contains("sizeScale=0.8", small.Describe());
    }

    [SystemFontsFact]
    public void Fit_keeps_the_legacy_UI_text()
    {
        using var renderer = new Renderer();
        PixelFont font = PixelFontFixture.Default;
        using SdlUiTextRasterizer ttf = Ui(renderer, font, "ttf", StyledPixelScaling.Fit);
        using SdlUiTextRasterizer tvf = Ui(renderer, font, "tvf", StyledPixelScaling.Fit);
        Assert.False(ttf.RegularIsPixelTrueType);
        Assert.Null(ttf.RegularPixelFit);
        Assert.Equal(StyledPixelScaling.Fit, tvf.RegularPixelFit!.Value.Effective);
        Assert.Contains("format=ttf ", ttf.Describe());
        Assert.Contains("pixelScaling=continuous", ttf.Describe());
        Assert.Contains("format=tvf ", tvf.Describe());
    }

    // ── Weight ───────────────────────────────────────────────────────────

    [SystemFontsFact]
    public void Synthetic_bold_follows_bold_synthesis_and_never_touches_pixel_faces()
    {
        using var renderer = new Renderer();
        PixelFont font = PixelFontFixture.Default;
        (string Kind, bool Differs) Weight(string format, StyledPixelScaling scaling, StyledBoldSynthesis bold)
        {
            using SdlUiTextRasterizer text = Ui(renderer, font, format, scaling, bold: bold);
            StyledTextRaster regular = text.RasterizeText(Sample, StyledFontWeight.Regular, 0, -1, 0)!;
            StyledTextRaster semibold = text.RasterizeText(Sample, StyledFontWeight.Semibold, 0, -1, 0)!;
            Assert.Contains($"boldSynthesis={(bold == StyledBoldSynthesis.None ? "none" : "auto")}", text.Describe());
            return (text.SemiboldKind, regular.Width != semibold.Width || !regular.Rgba.AsSpan().SequenceEqual(semibold.Rgba));
        }

        // The default stays as before: an outline face without a semibold file is emboldened.
        Assert.Equal(("synthetic bold", true), Weight("ttf", StyledPixelScaling.Fit, StyledBoldSynthesis.Auto));
        Assert.Equal(("regular face (no synthesis)", false), Weight("ttf", StyledPixelScaling.Fit, StyledBoldSynthesis.None));
        foreach (StyledPixelScaling scaling in Whole)
            foreach (StyledBoldSynthesis bold in Enum.GetValues<StyledBoldSynthesis>())
            {
                Assert.Equal(("regular bitmap (never emboldened)", false), Weight("ttf", scaling, bold));
                Assert.Equal(("regular bitmap (never emboldened)", false), Weight("tvf", scaling, bold));
            }
        Assert.Equal(("regular bitmap (never emboldened)", false), Weight("tvf", StyledPixelScaling.Fit, StyledBoldSynthesis.Auto));
        Assert.Equal(StyledBoldSynthesis.Auto, StyledTypography.System.BoldSynthesis);
    }

    [SystemFontsFact]
    public void An_own_semibold_file_is_used_whatever_bold_synthesis_says()
    {
        using var renderer = new Renderer();
        PixelFont font = PixelFontFixture.Default, heavy = PixelFontFixture.Of(8, 16, 12);
        var extra = new Dictionary<string, byte[]> { ["heavy.ttf"] = heavy.TtfBytes() };
        foreach (StyledBoldSynthesis bold in Enum.GetValues<StyledBoldSynthesis>())
            foreach (StyledPixelScaling scaling in Enum.GetValues<StyledPixelScaling>())
            {
                using SdlUiTextRasterizer text = Ui(renderer, font, "ttf", scaling, bold: bold, semibold: "heavy.ttf", extra: extra);
                Assert.Equal(scaling == StyledPixelScaling.Fit ? "own file" : "own bitmap file", text.SemiboldKind);
                StyledTextRaster regular = text.RasterizeText(Sample, StyledFontWeight.Regular, 0, -1, 0)!;
                StyledTextRaster semibold = text.RasterizeText(Sample, StyledFontWeight.Semibold, 0, -1, 0)!;
                Assert.False(regular.Rgba.AsSpan().SequenceEqual(semibold.Rgba));
            }
    }

    // ── Theme keys ───────────────────────────────────────────────────────

    private static string Typo(string body) => $$""" "typography": { {{body}} } """;

    private static StyledThemeLoadResult Load(ThemeTestFiles files, string body) =>
        StyledThemeLoader.Load(files.Theme("brand", ThemeTestFiles.Json("brand", extra: Typo(body))));

    [Fact]
    public void The_keys_load()
    {
        using var files = new ThemeTestFiles();
        StyledThemeLoadResult result = Load(files,
            "\"pixelScaling\": \"independent\", \"pixelGridWidth\": 8, \"pixelGridHeight\": 10, \"boldSynthesis\": \"none\"");
        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        StyledTypographyOverride t = result.Definition!.Typography!;
        Assert.Equal(StyledPixelScaling.Independent, t.PixelScaling);
        Assert.Equal(8f, t.PixelGridWidth);
        Assert.Equal(10f, t.PixelGridHeight);
        Assert.Equal(StyledBoldSynthesis.None, t.BoldSynthesis);
        foreach ((string value, StyledPixelScaling expected) in new[] { ("fit", StyledPixelScaling.Fit), ("uniform", StyledPixelScaling.Uniform) })
            Assert.Equal(expected, Load(files, $"\"pixelScaling\": \"{value}\"").Definition!.Typography!.PixelScaling);
        Assert.Equal(StyledBoldSynthesis.Auto, Load(files, "\"boldSynthesis\": \"auto\"").Definition!.Typography!.BoldSynthesis);
    }

    [Theory]
    [InlineData("\"pixelScaling\": \"Uniform\"", "pixelScaling: expected one of fit, uniform, independent")]
    [InlineData("\"pixelScaling\": 1", "pixelScaling: expected one of fit, uniform, independent")]
    [InlineData("\"boldSynthesis\": \"off\"", "boldSynthesis: expected one of auto, none")]
    [InlineData("\"pixelGridWidth\": 0", "pixelGridWidth: expected an integer from 1 to 64")]
    [InlineData("\"pixelGridWidth\": 65", "pixelGridWidth: expected an integer from 1 to 64")]
    [InlineData("\"pixelGridHeight\": 8.5", "pixelGridHeight: expected an integer from 1 to 64")]
    [InlineData("\"pixelGridHeight\": \"16\"", "pixelGridHeight: expected an integer from 1 to 64")]
    public void An_invalid_value_is_an_error(string body, string message)
    {
        using var files = new ThemeTestFiles();
        StyledThemeLoadResult result = Load(files, body);
        Assert.False(result.IsValid);
        Assert.Contains(message, Assert.Single(result.Errors));
    }

    [Fact]
    public void Absent_is_the_legacy_behavior_and_the_shipped_themes_do_not_set_them()
    {
        foreach (StyledTypography t in new[] { StyledTheme.Light.Typography, StyledTheme.Dark.Typography, StyledTypography.System })
        {
            Assert.Equal(StyledPixelScaling.Fit, t.PixelScaling);
            Assert.Null(t.PixelGridWidth);
            Assert.Null(t.PixelGridHeight);
            Assert.Equal(StyledBoldSynthesis.Auto, t.BoldSynthesis);
        }
        foreach (var entry in PackagedThemes.Catalog.Entries)
            if (entry.Theme is { } theme) Assert.Equal(default, SdlPixelPolicy.Of(theme.Typography));
        foreach (string json in Directory.EnumerateFiles(PackagedThemes.Directory, "theme.json", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(json);
            foreach (string key in new[] { "pixelScaling", "pixelGridWidth", "pixelGridHeight", "boldSynthesis" })
                Assert.DoesNotContain(key, text);
        }
    }

    [Fact]
    public void They_are_inherited_and_overridden_key_by_key()
    {
        using var files = new ThemeTestFiles();
        files.Theme("parent", ThemeTestFiles.Json("parent", extra: Typo(
            "\"pixelScaling\": \"uniform\", \"pixelGridWidth\": 8, \"pixelGridHeight\": 16, \"boldSynthesis\": \"none\"")));
        files.Theme("heir", ThemeTestFiles.Json("heir", "parent"));
        files.Theme("own", ThemeTestFiles.Json("own", "parent", Typo("\"pixelScaling\": \"independent\", \"pixelGridHeight\": 10")));
        files.Theme("back", ThemeTestFiles.Json("back", "own", Typo("\"pixelScaling\": \"fit\", \"boldSynthesis\": \"auto\"")));
        StyledThemeCatalog catalog = StyledThemeCatalog.Discover(files.Root);
        StyledTypography Of(string id) => catalog.Find(id)!.Theme!.Typography;
        Assert.Equal(new SdlPixelPolicy(StyledPixelScaling.Uniform, 8, 16), SdlPixelPolicy.Of(Of("parent")));
        Assert.Equal(new SdlPixelPolicy(StyledPixelScaling.Uniform, 8, 16), SdlPixelPolicy.Of(Of("heir")));
        Assert.Equal(new SdlPixelPolicy(StyledPixelScaling.Independent, 8, 10), SdlPixelPolicy.Of(Of("own")));
        Assert.Equal(StyledBoldSynthesis.None, Of("own").BoldSynthesis);
        Assert.Equal(new SdlPixelPolicy(StyledPixelScaling.Fit, 8, 10), SdlPixelPolicy.Of(Of("back")));
        Assert.Equal(StyledBoldSynthesis.Auto, Of("back").BoldSynthesis);
    }

    [Fact]
    public void The_document_edits_saves_and_resets_them()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("child", ThemeTestFiles.Json("child", "modern-dark"));
        string json = Path.Combine(folder, "theme.json");
        StyledThemeDocument document = StyledThemeDocument.Open(json);
        foreach (string key in new[] { "typography.pixelScaling", "typography.pixelGridWidth", "typography.pixelGridHeight", "typography.boldSynthesis" })
            Assert.Contains(key, StyledThemeDocument.PropertyKeys);

        Assert.False(document.SetProperty("typography.pixelScaling", StyledThemeValue.FromChoice("stretch"), out string? refused));
        Assert.Contains("expected one of fit, uniform, independent", refused);
        Assert.False(document.SetProperty("typography.pixelGridWidth", StyledThemeValue.FromNumber(2.5), out refused));
        Assert.Contains("integer", refused);
        Assert.False(document.SetProperty("typography.pixelGridWidth", StyledThemeValue.FromNumber(0), out _));
        Assert.True(document.SetProperty("typography.pixelScaling", StyledThemeValue.FromChoice("uniform"), out string? e1), e1);
        Assert.True(document.SetProperty("typography.pixelGridWidth", StyledThemeValue.FromNumber(8), out string? e2), e2);
        Assert.True(document.SetProperty("typography.pixelGridHeight", StyledThemeValue.FromNumber(16), out string? e3), e3);
        Assert.True(document.SetProperty("typography.boldSynthesis", StyledThemeValue.FromChoice("none"), out string? e4), e4);
        document.Save();

        using (JsonDocument saved = JsonDocument.Parse(File.ReadAllText(json)))
        {
            JsonElement t = saved.RootElement.GetProperty("typography");
            Assert.Equal("uniform", t.GetProperty("pixelScaling").GetString());
            Assert.Equal(8, t.GetProperty("pixelGridWidth").GetInt32());
            Assert.Equal(16, t.GetProperty("pixelGridHeight").GetInt32());
            Assert.Equal("none", t.GetProperty("boldSynthesis").GetString());
        }
        StyledTypography loaded = StyledThemeCatalog.Discover(files.Root).Find("child")!.Theme!.Typography;
        Assert.Equal(new SdlPixelPolicy(StyledPixelScaling.Uniform, 8, 16), SdlPixelPolicy.Of(loaded));
        Assert.Equal(StyledBoldSynthesis.None, loaded.BoldSynthesis);

        StyledThemeDocument again = StyledThemeDocument.Open(json);
        foreach (string key in new[] { "typography.pixelScaling", "typography.pixelGridWidth", "typography.pixelGridHeight", "typography.boldSynthesis" })
            again.ResetProperty(key);
        again.Save();
        string text = File.ReadAllText(json);
        Assert.DoesNotContain("pixelScaling", text);
        Assert.DoesNotContain("boldSynthesis", text);
        Assert.DoesNotContain("pixelGrid", text);
    }

    [Fact]
    public void The_schema_lists_the_keys_with_the_loader_values()
    {
        string schema = PackagedThemes.SchemaPath;
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(schema));
        JsonElement typography = Find(doc.RootElement, "typography");
        JsonElement props = typography.GetProperty("properties");
        Assert.Equal(["fit", "uniform", "independent"], Values(props.GetProperty("pixelScaling")));
        Assert.Equal(["auto", "none"], Values(props.GetProperty("boldSynthesis")));
        foreach (string grid in new[] { "pixelGridWidth", "pixelGridHeight" })
        {
            JsonElement p = props.GetProperty(grid);
            Assert.Equal("integer", p.GetProperty("type").GetString());
            Assert.Equal(1, p.GetProperty("minimum").GetInt32());
            Assert.Equal(StyledTypography.MaxPixelGrid, p.GetProperty("maximum").GetInt32());
        }

        static string[] Values(JsonElement e) => e.GetProperty("enum").EnumerateArray().Select(v => v.GetString()!).ToArray();

        static JsonElement Find(JsonElement e, string name)
        {
            if (e.ValueKind == JsonValueKind.Object)
            {
                if (e.TryGetProperty("properties", out JsonElement p) && p.TryGetProperty(name, out JsonElement hit)
                    && hit.TryGetProperty("properties", out _)) return hit;
                foreach (JsonProperty child in e.EnumerateObject())
                    if (Find(child.Value, name) is { ValueKind: not JsonValueKind.Undefined } found) return found;
            }
            return default;
        }
    }

    [Fact]
    public void The_typography_identity_changes_with_each_key()
    {
        StyledTypography a = StyledTypography.System;
        Assert.NotEqual(a, a with { PixelScaling = StyledPixelScaling.Uniform });
        Assert.NotEqual(a, a with { PixelGridWidth = 8 });
        Assert.NotEqual(a, a with { PixelGridHeight = 16 });
        Assert.NotEqual(a, a with { BoldSynthesis = StyledBoldSynthesis.None });
        Assert.NotEqual(new SdlPixelPolicy(StyledPixelScaling.Uniform, 8, 16), new SdlPixelPolicy(StyledPixelScaling.Independent, 8, 16));
        Assert.NotEqual(new SdlPixelPolicy(StyledPixelScaling.Uniform, 8, 16), new SdlPixelPolicy(StyledPixelScaling.Uniform, 8, 10));
    }
}
