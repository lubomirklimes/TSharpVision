using System.Text.Json;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Renderer;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using TSharpVision.Drivers.SDL.Tests.Unicode;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R1e.1 without a GPU: one classification of cell characters, the ordinary repertoire of standard fixed-pitch
/// outline faces, <c>typography.graphicGlyphs</c> in TVF and TrueType sources, and the theme key. The fonts are the
/// project-authored <see cref="PixelFontFixture"/>; the faces of the fixture themes only check that nonstandard faces keep
/// their rules.
/// </summary>
[Collection("SDL initialization")]
public sealed class GraphicGlyphsR1e1Tests
{
    private const string Key = "typography.graphicGlyphs";
    private const string NotInFont = "ЖЯ€\u2070\u0E01";            // ordinary characters the fixture does not map (€ does)

    private static readonly StyledGraphicGlyphs[] Policies =
        [StyledGraphicGlyphs.BuiltIn, StyledGraphicGlyphs.FontPreferred, StyledGraphicGlyphs.FontOnly];

    // ── One classification ───────────────────────────────────────────────

    [Fact]
    public void Graphics_are_exactly_U2500_to_U259F_for_every_path()
    {
        for (int c = 0; c <= 0xFFFF; c++)
        {
            char ch = (char)c;
            bool graphic = c is >= 0x2500 and <= 0x259F;
            Assert.Equal(graphic, CellGlyphRepertoire.IsGraphic(ch));
            Assert.Equal(graphic ? SdlFontGlyphMode.CellFill : SdlFontGlyphMode.Text, SdlCellGlyphRasterizer.ModeFor(ch));
            if (ch is not (' ' or '\0') && !Cp437GlyphGenerator.IsGenerated(ch))
                Assert.Equal(graphic ? SdlGlyphRenderClass.FontCell : SdlGlyphRenderClass.Natural, SdlGlyphRenderPolicy.Classify(ch));
        }
        // Every generated CP437 glyph is a graphic, so the generator and the policy speak of one set.
        for (int c = 0; c <= 0xFFFF; c++)
            if (Cp437GlyphGenerator.IsGenerated((char)c)) Assert.True(CellGlyphRepertoire.IsGraphic((char)c), $"U+{c:X4}");
    }

    [Theory]
    [InlineData("AzČžΩαЖ€£¥∑√∞≈≠←↑→↓☺♥►◄▲▼•\uFFFD×÷©°±ƒ", true)]
    [InlineData(" \u00A0\u2003\u0301\u0308\u200D\u200B\u00AD\u0007\u009F\uE000\uD800\uDC00\u2028\u0378", false)]
    [InlineData("中한あ\u231A\u2614\uFF21", false)]                // wide or emoji presentation
    [InlineData("─│╬░▒▓█▀▄", false)]                                 // graphics are no text
    public void One_cell_text_is_visible_narrow_BMP_text(string chars, bool expected)
    {
        foreach (char ch in chars)
            Assert.True(expected == CellGlyphRepertoire.IsSingleCellText(ch), $"U+{(int)ch:X4}");
    }

    // ── TVF ──────────────────────────────────────────────────────────────

    private const int CellWidth = 12, CellHeight = 27;

    private sealed class Fallback : IGpuGlyphSource
    {
        public static readonly byte[] Mask = Enumerable.Repeat((byte)7, CellWidth * CellHeight).ToArray();

        public GpuGlyphKey CreateKey(char ch, GlyphPhase phase) => GpuGlyphKey.PhaseIndependent(ch);

        public byte[]? GetAlpha(GpuGlyphKey key) => Mask;
    }

    private static byte[]? Mask(IGpuGlyphSource source, char ch) => source.GetAlpha(source.CreateKey(ch, GlyphPhase.Zero));

    private static SdlTvfCellGlyphs Tvf(StyledGraphicGlyphs graphics, TvfFont? font = null) =>
        new(font ?? PixelFontFixture.Tvf(), new Fallback(), CellWidth, CellHeight, baseline: 20, graphics);

    [Fact]
    public void A_TVF_keeps_built_in_graphics_by_default()
    {
        var tvf = new SdlTvfCellGlyphs(PixelFontFixture.Tvf(), new Fallback(), CellWidth, CellHeight, baseline: 20);
        Assert.Equal(StyledGraphicGlyphs.BuiltIn, tvf.Graphics);
        foreach (char ch in PixelFontFixture.Graphics + PixelFontFixture.MissingGraphics)
        {
            Assert.False(tvf.Supplies(ch));
            Assert.Same(Fallback.Mask, Mask(tvf, ch));
        }
        // Ordinary characters are the font's whatever the policy.
        foreach (char ch in PixelFontFixture.Extended) Assert.NotSame(Fallback.Mask, Mask(tvf, ch));
    }

    [Fact]
    public void A_TVF_graphic_fills_the_cell_and_a_missing_one_is_built_in_when_preferred()
    {
        SdlTvfCellGlyphs tvf = Tvf(StyledGraphicGlyphs.FontPreferred);
        foreach (char ch in PixelFontFixture.Graphics)
        {
            Assert.True(tvf.Supplies(ch));
            byte[] mask = Mask(tvf, ch)!;
            Assert.Equal(Expected(ch), mask);
        }
        foreach (char ch in PixelFontFixture.MissingGraphics)
        {
            Assert.False(tvf.Supplies(ch));
            Assert.Same(Fallback.Mask, Mask(tvf, ch));
        }

        // The lines reach the cell's edges: a frame joins from cell to cell.
        byte[] horizontal = Mask(tvf, '─')!, vertical = Mask(tvf, '│')!;
        Assert.Contains(Enumerable.Range(0, CellHeight), y => horizontal[y * CellWidth] != 0 && horizontal[y * CellWidth + CellWidth - 1] != 0);
        Assert.Contains(Enumerable.Range(0, CellWidth), x => vertical[x] != 0 && vertical[(CellHeight - 1) * CellWidth + x] != 0);
        Assert.All(Mask(tvf, '█')!, a => Assert.Equal(255, a));

        // The whole glyph box over the whole cell, nearest neighbor.
        static byte[] Expected(char ch)
        {
            bool[,] p = PixelFontFixture.Bitmap(ch)!;
            var mask = new byte[CellWidth * CellHeight];
            for (int y = 0; y < CellHeight; y++)
                for (int x = 0; x < CellWidth; x++)
                    if (p[(2 * x + 1) * PixelFontFixture.Width / (2 * CellWidth), (2 * y + 1) * PixelFontFixture.Height / (2 * CellHeight)])
                        mask[y * CellWidth + x] = 255;
            return mask;
        }
    }

    [Fact]
    public void A_font_only_TVF_draws_its_replacement_glyph_or_blank_and_never_the_built_in_one()
    {
        SdlTvfCellGlyphs tvf = Tvf(StyledGraphicGlyphs.FontOnly);
        SdlTvfCellGlyphs text = Tvf(StyledGraphicGlyphs.BuiltIn);
        byte[] replacement = Mask(text, '\uFFFD')!;
        foreach (char ch in PixelFontFixture.MissingGraphics)
        {
            Assert.True(tvf.Supplies(ch));
            Assert.Equal(replacement, Mask(tvf, ch));
        }
        Assert.Equal(Mask(Tvf(StyledGraphicGlyphs.FontPreferred), '╬'), Mask(tvf, '╬'));

        TvfFont font = PixelFontFixture.Tvf();
        TvfFont without = FontEdits.UnmapScalar(font, 0xFFFD);
        SdlTvfCellGlyphs bare = Tvf(StyledGraphicGlyphs.FontOnly, without);
        foreach (char ch in PixelFontFixture.MissingGraphics)
            Assert.All(Mask(bare, ch)!, a => Assert.Equal(0, a));
        // Only graphics: a missing ordinary character keeps its fallback.
        Assert.Same(Fallback.Mask, Mask(bare, '\uFFFD'));
        Assert.Same(Fallback.Mask, Mask(bare, 'Ж'));
    }

    [Fact]
    public void A_TVF_supplies_its_Greek_math_currency_arrows_and_pictures_under_every_policy()
    {
        foreach (StyledGraphicGlyphs policy in Policies)
        {
            SdlTvfCellGlyphs tvf = Tvf(policy);
            foreach (char ch in PixelFontFixture.Extended)
            {
                Assert.True(tvf.Supplies(ch), $"{policy} U+{(int)ch:X4}");
                Assert.Contains(Mask(tvf, ch)!, a => a == 255);
            }
            foreach (char ch in NotInFont.Where(c => PixelFontFixture.Bitmap(c) == null))
                Assert.Same(Fallback.Mask, Mask(tvf, ch));
        }
    }

    // ── TrueType ─────────────────────────────────────────────────────────

    private sealed class Faces : IDisposable
    {
        public readonly SDLGpuRenderer BuiltIn;

        public Faces(int pointSize = 20)
        {
            BuiltIn = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions(), null, pointSize);
            BuiltIn.LoadFontForTesting();
        }

        public SdlThemeCellGlyphs Open(byte[] bytes, StyledGraphicGlyphs graphics,
            StyledTextRendering rendering = StyledTextRendering.Crisp) =>
            new(bytes, BuiltIn, BuiltIn.GlyphsForTesting!, rendering, graphics);

        public SdlTvfCellGlyphs OpenTvf(StyledGraphicGlyphs graphics) =>
            new(PixelFontFixture.Tvf(), BuiltIn, BuiltIn.CellWidth, BuiltIn.CellHeight, BuiltIn.GlyphsForTesting!.TextBaseline, graphics);

        public byte[]? Builtin(char ch) => Mask(BuiltIn, ch);

        public void Dispose() => BuiltIn.Dispose();
    }

    // A computer font and a display font; the Atari themes' as well while they are there.
    private static string[] NonstandardFaces =>
    [
        PackagedThemes.ComputerFontPath, PackagedThemes.LinedFontPath,
        .. AtariAssets.Among("atari-8", "atari-st-gem").Select(id => PackagedThemes.Get(id).CellFace!.Path),
    ];

    [SystemFontsFact]
    public void The_fixture_is_a_standard_fixed_pitch_face()
    {
        using var faces = new Faces();
        using SdlThemeCellGlyphs face = faces.Open(PixelFontFixture.TtfBytes(), StyledGraphicGlyphs.BuiltIn);
        Assert.True(face.IsStandard);
        Assert.True(face.IsFixedPitch);
        Assert.True(face.SuppliesExtended);
        Assert.Equal(StyledGraphicGlyphs.BuiltIn, face.Graphics);
        for (char c = '!'; c <= '~'; c++) Assert.True(face.Supplies(c), $"'{c}'");
    }

    [SystemFontsFact]
    public void A_standard_fixed_pitch_face_supplies_mapped_characters_beyond_Latin()
    {
        using var faces = new Faces();
        using SdlThemeCellGlyphs face = faces.Open(PixelFontFixture.TtfBytes(), StyledGraphicGlyphs.BuiltIn);
        (int w, int h) = (faces.BuiltIn.CellWidth, faces.BuiltIn.CellHeight);
        foreach (char ch in PixelFontFixture.Extended)
        {
            Assert.True(face.Supplies(ch), $"U+{(int)ch:X4}");
            byte[] mask = Mask(face, ch)!;
            Assert.Equal(w * h, mask.Length);
            Assert.Contains(mask, a => a != 0);
            Assert.DoesNotContain(mask, a => a is not (0 or 255)); // crisp
            Assert.NotEqual(faces.Builtin(ch), mask);
        }
        // Not mapped, not one cell, or blank: the built-in font, byte for byte.
        foreach (char ch in string.Concat(NotInFont.Where(c => PixelFontFixture.Bitmap(c) == null)) + "\u0301中\u00A0 ")
        {
            Assert.False(face.Supplies(ch), $"U+{(int)ch:X4}");
            Assert.Equal(faces.Builtin(ch), Mask(face, ch));
        }
    }

    [SystemFontsFact]
    public void Nonstandard_and_proportional_faces_keep_their_rules_under_every_policy()
    {
        using var faces = new Faces();
        foreach (string file in NonstandardFaces)
            foreach (StyledGraphicGlyphs policy in Policies)
            {
                using SdlThemeCellGlyphs face = faces.Open(File.ReadAllBytes(file), policy);
                Assert.False(face.SuppliesExtended);
                using SdlThemeCellGlyphs reference = faces.Open(File.ReadAllBytes(file), StyledGraphicGlyphs.BuiltIn);
                for (char c = '!'; c <= '\u017F'; c++) Assert.Equal(reference.Supplies(c), face.Supplies(c));
                foreach (char ch in "Ω≈√←€☺\uFFFD") Assert.False(face.Supplies(ch), $"{Path.GetFileName(file)} {policy} U+{(int)ch:X4}");
                foreach (char ch in PixelFontFixture.Graphics)
                {
                    if (policy == StyledGraphicGlyphs.FontOnly)
                        Assert.All(Mask(face, ch)!, a => Assert.Equal(0, a)); // no suitable graphic, no replacement: blank
                    else
                        Assert.Equal(faces.Builtin(ch), Mask(face, ch));
                }
            }
    }

    [SystemFontsFact]
    public void Built_in_is_the_default_and_draws_the_built_in_graphics()
    {
        using var faces = new Faces();
        using SdlThemeCellGlyphs face = new(PixelFontFixture.TtfBytes(), faces.BuiltIn, faces.BuiltIn.GlyphsForTesting!,
            StyledTextRendering.Crisp);
        Assert.Equal(StyledGraphicGlyphs.BuiltIn, face.Graphics);
        foreach (char ch in PixelFontFixture.Graphics + PixelFontFixture.MissingGraphics)
        {
            Assert.False(face.Supplies(ch));
            Assert.Equal(faces.Builtin(ch), Mask(face, ch));
        }
    }

    [SystemFontsFact]
    public void Font_preferred_draws_the_fonts_graphics_over_the_whole_cell_and_built_in_ones_it_lacks()
    {
        using var faces = new Faces();
        foreach (StyledTextRendering rendering in new[] { StyledTextRendering.Crisp, StyledTextRendering.Smooth })
        {
            using SdlThemeCellGlyphs face = faces.Open(PixelFontFixture.TtfBytes(), StyledGraphicGlyphs.FontPreferred, rendering);
            (int w, int h) = (faces.BuiltIn.CellWidth, faces.BuiltIn.CellHeight);
            foreach (char ch in PixelFontFixture.Graphics)
            {
                Assert.True(face.Supplies(ch), $"U+{(int)ch:X4}");
                byte[] mask = Mask(face, ch)!;
                // Whole and half blocks are the same pixels from either source; lines and shades are not.
                if (!"█▀▄▌▐".Contains(ch)) Assert.NotEqual(faces.Builtin(ch), mask);
                if (rendering == StyledTextRendering.Crisp) Assert.DoesNotContain(mask, a => a is not (0 or 255));
                // Each cell pixel is the share of ink in its part of the 8x16 design: a quarter-cell band is a quarter.
                // One-bit rounding of fine checkerboards moves more than anti-aliasing does.
                double slack = rendering == StyledTextRendering.Crisp ? 0.4 : 0.2;
                Assert.InRange(Coverage(mask, w, h), (1 - slack) * Design(ch), (1 + slack) * Design(ch) + 0.02);
            }
            foreach (char ch in PixelFontFixture.MissingGraphics)
            {
                Assert.False(face.Supplies(ch));
                Assert.Equal(faces.Builtin(ch), Mask(face, ch));
            }

            // Lines reach the edges they should, and no other.
            byte[] cross = Mask(face, '┼')!, corner = Mask(face, '┌')!;
            Assert.True(Edge(cross, w, h, "top") && Edge(cross, w, h, "bottom") && Edge(cross, w, h, "left") && Edge(cross, w, h, "right"));
            Assert.True(Edge(corner, w, h, "bottom") && Edge(corner, w, h, "right"));
            Assert.False(Edge(corner, w, h, "top") || Edge(corner, w, h, "left"));
            byte[] full = Mask(face, '█')!, upper = Mask(face, '▀')!;
            int least = rendering == StyledTextRendering.Crisp ? 255 : 192;
            Assert.All(full, a => Assert.InRange(a, least, 255));
            Assert.InRange(upper[0], least, 255);
            Assert.InRange(upper[^1], 0, 255 - least);
        }

        static double Design(char ch)
        {
            bool[,] p = PixelFontFixture.Bitmap(ch)!;
            int ink = 0;
            foreach (bool b in p) if (b) ink++;
            return (double)ink / p.Length;
        }
    }

    [SystemFontsFact]
    public void Font_only_draws_the_fonts_replacement_glyph_for_a_graphic_it_lacks()
    {
        using var faces = new Faces();
        using SdlThemeCellGlyphs only = faces.Open(PixelFontFixture.TtfBytes(), StyledGraphicGlyphs.FontOnly);
        using SdlThemeCellGlyphs preferred = faces.Open(PixelFontFixture.TtfBytes(), StyledGraphicGlyphs.FontPreferred);
        byte[] replacement = Mask(only, '\uFFFD')!;
        Assert.NotEqual(faces.Builtin('\uFFFD'), replacement);
        foreach (char ch in PixelFontFixture.MissingGraphics)
        {
            Assert.True(only.Supplies(ch));
            Assert.Equal(replacement, Mask(only, ch));
            Assert.NotEqual(faces.Builtin(ch), Mask(only, ch));
        }
        foreach (char ch in PixelFontFixture.Graphics) Assert.Equal(Mask(preferred, ch), Mask(only, ch));
    }

    [Fact]
    public void Crisp_graphics_keep_a_stroke_the_fit_splits_and_dither_an_even_tone()
    {
        const int w = 8, h = 16;
        // A one-pixel line split evenly between rows 7 and 8: both rows survive, in every column.
        var split = new byte[w * h];
        for (int x = 0; x < w; x++) split[7 * w + x] = split[8 * w + x] = 128 - 1;
        byte[] line = SdlThemeCellGlyphs.CrispGraphic(split, w, h)!;
        for (int x = 0; x < w; x++) Assert.True(line[7 * w + x] == 255 && line[8 * w + x] == 255, $"column {x}");
        Assert.Equal(2 * w, line.Count(a => a == 255));
        // Split unevenly: only the brighter row.
        for (int x = 0; x < w; x++) (split[7 * w + x], split[8 * w + x]) = (100, 150);
        line = SdlThemeCellGlyphs.CrispGraphic(split, w, h)!;
        Assert.Equal(w, line.Count(a => a == 255));
        Assert.All(Enumerable.Range(0, w), x => Assert.Equal(255, line[8 * w + x]));
        // An even quarter tone (a light shade) is dithered to a quarter: not lost, not filled.
        byte[] shade = SdlThemeCellGlyphs.CrispGraphic(Enumerable.Repeat((byte)64, w * h).ToArray(), w, h)!;
        Assert.Equal(w * h / 4, shade.Count(a => a == 255));
        // Even half and three-quarter tones likewise; a full one is solid, and nothing visible is null.
        Assert.Equal(w * h / 2, SdlThemeCellGlyphs.CrispGraphic(Enumerable.Repeat((byte)128, w * h).ToArray(), w, h)!.Count(a => a == 255));
        Assert.Equal(w * h * 3 / 4, SdlThemeCellGlyphs.CrispGraphic(Enumerable.Repeat((byte)192, w * h).ToArray(), w, h)!.Count(a => a == 255));
        Assert.All(SdlThemeCellGlyphs.CrispGraphic(Enumerable.Repeat((byte)255, w * h).ToArray(), w, h)!, a => Assert.Equal(255, a));
        Assert.Null(SdlThemeCellGlyphs.CrispGraphic(new byte[w * h], w, h));
        Assert.Null(SdlThemeCellGlyphs.CrispGraphic(Enumerable.Repeat((byte)4, w * h).ToArray(), w, h));
    }

    // An outline face whose strokes do not fall on cell pixels (review finding H1/H2): what it supplies it draws, with
    // ink, never the replacement glyph; what it does not supply is built-in under fontPreferred; lines stay unbroken.
    [SystemFontsFact]
    public void An_outline_monospace_face_draws_every_graphic_it_supplies()
    {
        string? consolas = StyledThemePaths.FindSystemFont("consola.ttf");
        Assert.NotNull(consolas);
        foreach (int size in new[] { 14, 20, 28 })
        {
            using var faces = new Faces(size);
            (int w, int h) = (faces.BuiltIn.CellWidth, faces.BuiltIn.CellHeight);
            foreach (StyledTextRendering rendering in new[] { StyledTextRendering.Crisp, StyledTextRendering.Smooth })
            {
                using SdlThemeCellGlyphs preferred = faces.Open(File.ReadAllBytes(consolas), StyledGraphicGlyphs.FontPreferred, rendering);
                using SdlThemeCellGlyphs only = faces.Open(File.ReadAllBytes(consolas), StyledGraphicGlyphs.FontOnly, rendering);
                Assert.True(preferred.SuppliesExtended);
                byte[] replacement = Mask(only, '\uFFFD')!;
                int own = 0;
                for (char ch = CellGlyphRepertoire.FirstGraphic; ch <= CellGlyphRepertoire.LastGraphic; ch++)
                {
                    string at = $"{size}pt {rendering} U+{(int)ch:X4}";
                    byte[] mask = Mask(preferred, ch)!;
                    if (!preferred.Supplies(ch))
                    {
                        Assert.Equal(faces.Builtin(ch), mask);
                        continue;
                    }
                    own++;
                    Assert.True(mask.Any(a => a != 0), at);
                    Assert.NotEqual(replacement, mask);
                    Assert.Equal(mask, Mask(only, ch)); // the same glyph under either policy
                }
                Assert.True(own >= 100, $"{size}pt {rendering}: {own} graphics from the face");
                // Unbroken: every column (row) holds at least half a pixel of the line; anti-aliased, it may be split.
                foreach (char ch in "─═")
                {
                    byte[] mask = Mask(preferred, ch)!;
                    for (int x = 0; x < w; x++)
                        Assert.True(Enumerable.Range(0, h).Sum(y => mask[y * w + x]) >= 128, $"{size}pt {rendering} U+{(int)ch:X4} column {x}");
                }
                foreach (char ch in "│║")
                {
                    byte[] mask = Mask(preferred, ch)!;
                    for (int y = 0; y < h; y++)
                        Assert.True(Enumerable.Range(0, w).Sum(x => mask[y * w + x]) >= 128, $"{size}pt {rendering} U+{(int)ch:X4} row {y}");
                }
            }
        }
    }

    [SystemFontsFact]
    public void TVF_and_TrueType_of_the_same_font_choose_the_same_source()
    {
        using var faces = new Faces();
        string all = PixelFontFixture.Extended + PixelFontFixture.Graphics + PixelFontFixture.MissingGraphics
            + "AZaz09ČšΩ" + NotInFont;
        foreach (StyledGraphicGlyphs policy in Policies)
        {
            using SdlThemeCellGlyphs ttf = faces.Open(PixelFontFixture.TtfBytes(), policy);
            SdlTvfCellGlyphs tvf = faces.OpenTvf(policy);
            foreach (char ch in all)
                Assert.True(ttf.Supplies(ch) == tvf.Supplies(ch), $"{policy} U+{(int)ch:X4}: ttf {ttf.Supplies(ch)}, tvf {tvf.Supplies(ch)}");
        }
    }

    [SystemFontsFact]
    public void A_resident_glyph_of_any_kind_allocates_nothing()
    {
        using var faces = new Faces();
        using SdlThemeCellGlyphs face = faces.Open(PixelFontFixture.TtfBytes(), StyledGraphicGlyphs.FontOnly);
        char[] used = [.. "AžΩ€→☺", .. PixelFontFixture.Graphics, .. PixelFontFixture.MissingGraphics, .. "ЖЯ"];
        foreach (char ch in used) Mask(face, ch);
        Assert.Equal(0, AllocationMeter.Measure(() =>
        {
            for (int round = 0; round < 100; round++)
                foreach (char ch in used) Mask(face, ch);
        }));
    }

    private static double Coverage(byte[] mask, int w, int h) => mask.Sum(a => (double)a) / (255.0 * w * h);

    private static bool Edge(byte[] mask, int w, int h, string side) => side switch
    {
        "top" => Enumerable.Range(0, w).Any(x => mask[x] >= 128),
        "bottom" => Enumerable.Range(0, w).Any(x => mask[(h - 1) * w + x] >= 128),
        "left" => Enumerable.Range(0, h).Any(y => mask[y * w] >= 128),
        _ => Enumerable.Range(0, h).Any(y => mask[y * w + w - 1] >= 128),
    };

    // ── Theme key ────────────────────────────────────────────────────────

    private static string Typo(string body) => $$""" "typography": { {{body}} } """;

    [Theory]
    [InlineData("\"builtIn\"", 0)]
    [InlineData("\"fontPreferred\"", 1)]
    [InlineData("\"fontOnly\"", 2)]
    public void Each_value_loads(string value, int expectedValue)
    {
        var expected = (StyledGraphicGlyphs)expectedValue;
        using var files = new ThemeTestFiles();
        StyledThemeLoadResult result = StyledThemeLoader.Load(
            files.Theme("brand", ThemeTestFiles.Json("brand", extra: Typo($"\"graphicGlyphs\": {value}"))));
        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        Assert.Equal(expected, result.Definition!.Typography!.GraphicGlyphs);
    }

    [Theory]
    [InlineData("\"FontPreferred\"")]
    [InlineData("\"font\"")]
    [InlineData("1")]
    [InlineData("null")]
    [InlineData("true")]
    public void An_invalid_value_is_an_error(string value)
    {
        using var files = new ThemeTestFiles();
        StyledThemeLoadResult result = StyledThemeLoader.Load(
            files.Theme("brand", ThemeTestFiles.Json("brand", extra: Typo($"\"graphicGlyphs\": {value}"))));
        Assert.False(result.IsValid);
        Assert.Contains("graphicGlyphs: expected one of builtIn, fontPreferred, fontOnly", Assert.Single(result.Errors));
    }

    [Fact]
    public void Absent_is_built_in_everywhere_and_the_shipped_themes_do_not_set_it()
    {
        Assert.Equal(StyledGraphicGlyphs.BuiltIn, StyledTheme.Light.Typography.GraphicGlyphs);
        Assert.Equal(StyledGraphicGlyphs.BuiltIn, StyledTheme.Dark.Typography.GraphicGlyphs);
        Assert.Equal(StyledGraphicGlyphs.BuiltIn, StyledTypography.System.GraphicGlyphs);
        foreach (var entry in PackagedThemes.Catalog.Entries)
            if (entry.Theme is { } theme) Assert.Equal(StyledGraphicGlyphs.BuiltIn, theme.Typography.GraphicGlyphs);
        foreach (string json in Directory.EnumerateFiles(PackagedThemes.Directory, "theme.json", SearchOption.AllDirectories))
            Assert.DoesNotContain("graphicGlyphs", File.ReadAllText(json));
    }

    [Fact]
    public void It_is_inherited_and_overridden_like_every_typography_key()
    {
        using var files = new ThemeTestFiles();
        files.Theme("parent", ThemeTestFiles.Json("parent", extra: Typo("\"graphicGlyphs\": \"fontPreferred\"")));
        files.Theme("heir", ThemeTestFiles.Json("heir", "parent"));
        files.Theme("own", ThemeTestFiles.Json("own", "parent", Typo("\"graphicGlyphs\": \"fontOnly\"")));
        files.Theme("own-heir", ThemeTestFiles.Json("own-heir", "own", Typo("\"rendering\": \"crisp\"")));
        files.Theme("back", ThemeTestFiles.Json("back", "own", Typo("\"graphicGlyphs\": \"builtIn\"")));
        StyledThemeCatalog catalog = StyledThemeCatalog.Discover(files.Root);
        StyledGraphicGlyphs Of(string id) => catalog.Find(id)!.Theme!.Typography.GraphicGlyphs;
        Assert.Equal(StyledGraphicGlyphs.FontPreferred, Of("parent"));
        Assert.Equal(StyledGraphicGlyphs.FontPreferred, Of("heir"));
        Assert.Equal(StyledGraphicGlyphs.FontOnly, Of("own"));
        Assert.Equal(StyledGraphicGlyphs.FontOnly, Of("own-heir"));
        Assert.Equal(StyledGraphicGlyphs.BuiltIn, Of("back"));
        Assert.Equal(StyledTextRendering.Crisp, catalog.Find("own-heir")!.Theme!.Typography.Rendering);
    }

    [Fact]
    public void The_document_edits_saves_and_resets_it()
    {
        using var files = new ThemeTestFiles();
        files.Theme("parent", ThemeTestFiles.Json("parent", extra: Typo("\"graphicGlyphs\": \"fontPreferred\"")));
        string folder = files.Theme("child", ThemeTestFiles.Json("child", "parent"));
        Assert.Contains(Key, StyledThemeDocument.PropertyKeys);

        StyledThemeDocument document = StyledThemeDocument.Open(Path.Combine(folder, "theme.json"));
        Assert.False(document.SetProperty(Key, StyledThemeValue.FromChoice("sometimes"), out string? refused));
        Assert.Contains("expected one of builtIn, fontPreferred, fontOnly", refused);
        Assert.True(document.SetProperty(Key, StyledThemeValue.FromChoice("fontOnly"), out string? error), error);
        document.Save();
        Assert.Contains("\"graphicGlyphs\": \"fontOnly\"", File.ReadAllText(Path.Combine(folder, "theme.json")));
        Assert.Equal(StyledGraphicGlyphs.FontOnly,
            StyledThemeCatalog.Discover(files.Root).Find("child")!.Theme!.Typography.GraphicGlyphs);

        document.ResetProperty(Key);
        document.Save();
        Assert.DoesNotContain("graphicGlyphs", File.ReadAllText(Path.Combine(folder, "theme.json")));
        Assert.Equal(StyledGraphicGlyphs.FontPreferred,
            StyledThemeCatalog.Discover(files.Root).Find("child")!.Theme!.Typography.GraphicGlyphs);
    }

    [Fact]
    public void The_schema_documents_the_same_values()
    {
        using JsonDocument schema = JsonDocument.Parse(File.ReadAllText(PackagedThemes.SchemaPath));
        JsonElement property = Find(schema.RootElement, "graphicGlyphs")
            ?? throw new Xunit.Sdk.XunitException("graphicGlyphs is not in the schema");
        string[] values = property.GetProperty("enum").EnumerateArray().Select(v => v.GetString()!).ToArray();
        Assert.Equal(["builtIn", "fontPreferred", "fontOnly"], values);
        Assert.True(StyledThemeProperties.TryGet(StyledThemeProperties.Typography, "graphicGlyphs", out StyledChoiceSpec spec));
        Assert.Equal(values, spec.Names);

        static JsonElement? Find(JsonElement e, string name)
        {
            if (e.ValueKind == JsonValueKind.Object)
                foreach (JsonProperty p in e.EnumerateObject())
                {
                    if (p.Name == name && p.Value.ValueKind == JsonValueKind.Object && p.Value.TryGetProperty("enum", out _)) return p.Value;
                    if (Find(p.Value, name) is { } found) return found;
                }
            else if (e.ValueKind == JsonValueKind.Array)
                foreach (JsonElement item in e.EnumerateArray())
                    if (Find(item, name) is { } found) return found;
            return null;
        }
    }

    [Fact]
    public void The_policy_alone_never_changes_the_UI_typography_identity_but_does_change_the_theme()
    {
        StyledTypography a = StyledTheme.Light.Typography;
        StyledTypography b = a with { GraphicGlyphs = StyledGraphicGlyphs.FontPreferred };
        Assert.NotEqual(a, b);
        Assert.Equal(a, b with { GraphicGlyphs = a.GraphicGlyphs });
    }
}
