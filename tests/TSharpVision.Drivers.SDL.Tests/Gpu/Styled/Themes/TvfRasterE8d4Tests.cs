using System.Diagnostics;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using TSharpVision.Drivers.SDL.Tests.Unicode;
using TSharpVision.Tvf;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>TV20e-8d-4b without a GPU: how a TVF becomes cell masks and UI text runs.</summary>
[Collection("SDL initialization")]
public sealed class TvfRasterE8d4Tests
{
    private const string Czech = "ěščřžýáíéůúďťňĚŠČŘŽÝÁÍÉŮÚĎŤŇÓó";

    private readonly ITestOutputHelper _output;

    public TvfRasterE8d4Tests(ITestOutputHelper output) => _output = output;

    private static TvfFont Sample => TvfReader.ReadFile(FontDesignerE8d4NativeTests.SampleFont);

    private static TvfFont Font(int width, int height, int baseline)
    {
        var font = new TvfFont { Width = width, Height = height, Baseline = baseline, Metadata = new TvfMetadata("T") };
        return font with { Glyphs = font.Glyphs.Add(0, TvfGlyph.Create(width, height, (x, y) => ((x * 7 + y * 3) & 5) == 1)) };
    }

    private sealed class Fallback : IGpuGlyphSource
    {
        public static readonly byte[] Mask = Enumerable.Repeat((byte)7, 12 * 27).ToArray();

        public GpuGlyphKey CreateKey(char ch, GlyphPhase phase) => GpuGlyphKey.PhaseIndependent(ch);

        public byte[]? GetAlpha(GpuGlyphKey key) => Mask;
    }

    private static byte[]? Mask(IGpuGlyphSource source, char ch) => source.GetAlpha(source.CreateKey(ch, GlyphPhase.Zero));

    // ── Scale ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(6, 6, 5, 12, 27, 12, 18)]
    [InlineData(6, 6, 5, 24, 54, 24, 36)]
    [InlineData(8, 8, 7, 12, 27, 12, 16)]
    [InlineData(8, 8, 7, 24, 54, 24, 32)]
    [InlineData(8, 12, 10, 12, 27, 12, 24)]
    [InlineData(8, 12, 10, 24, 54, 24, 48)]
    [InlineData(8, 16, 14, 12, 27, 12, 24)]
    [InlineData(8, 16, 14, 24, 54, 24, 48)]
    [InlineData(8, 8, 7, 9, 20, 8, 8)]
    public void The_documented_sizes(int w, int h, int baseline, int cellWidth, int cellHeight, int width, int height)
    {
        SdlTvfScale scale = SdlTvfScale.Fit(Font(w, h, baseline), cellWidth, cellHeight);
        Assert.Equal((width, height), (scale.Width, scale.Height));
    }

    [Fact]
    public void No_size_of_font_or_cell_leaves_the_cell()
    {
        int[] sides = [1, 2, 5, 6, 8, 12, 16, 33, 64];
        foreach (int w in sides)
            foreach (int h in sides)
                foreach ((int cw, int ch) in new[] { (4, 8), (7, 15), (8, 16), (9, 20), (12, 27), (24, 54), (48, 108) })
                    foreach (float size in new[] { 1f, 0.9f, 0.8f, 0.7f, 0.42f })
                    {
                        TvfFont font = Font(w, h, h);
                        SdlTvfScale scale = SdlTvfScale.FitText(font, cw, ch, size);
                        string what = $"{w}x{h} in {cw}x{ch} at {size}: {scale}";
                        Assert.True(scale.Width >= 1 && scale.Width <= cw, what);
                        Assert.True(scale.Height >= 1 && scale.Height <= ch, what);
                        Assert.True(scale.Baseline >= 1 && scale.Baseline <= scale.Height, what);
                    }
    }

    [Fact]
    public void Whole_steps_repeat_every_pixel_exactly()
    {
        TvfFont font = Font(8, 8, 7);
        TvfGlyph glyph = font.Glyphs[0];
        SdlTvfScale scale = SdlTvfScale.Fit(font, 24, 54); // 3 across, 4 down
        var pixels = new byte[24 * 32];
        scale.Draw(glyph, pixels, 24, 1, 0, 0);
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 24; x++)
                Assert.Equal(glyph[x / 3, y / 4] ? 255 : 0, pixels[y * 24 + x]);
    }

    [Fact]
    public void Reducing_keeps_a_one_pixel_stroke()
    {
        for (int column = 0; column < 16; column++)
        {
            TvfGlyph stroke = TvfGlyph.Create(16, 16, (x, _) => x == column);
            SdlTvfScale scale = new(7, 15, 13);
            var pixels = new byte[7 * 15];
            scale.Draw(stroke, pixels, 7, 1, 0, 0);
            for (int y = 0; y < 15; y++) Assert.Contains((byte)255, pixels[(y * 7)..(y * 7 + 7)]);
        }
    }

    [Fact]
    public void A_size_scale_takes_the_nearest_step()
    {
        TvfFont font = Font(8, 12, 10);
        Assert.Equal(24, SdlTvfScale.FitText(font, 12, 27, 1f).Height);
        Assert.Equal(24, SdlTvfScale.FitText(font, 12, 27, 0.8f).Height);
        Assert.Equal(12, SdlTvfScale.FitText(font, 12, 27, 0.6f).Height);
        Assert.Equal(36, SdlTvfScale.FitText(font, 24, 54, 0.8f).Height);
    }

    // ── Cells ────────────────────────────────────────────────────────────────

    [Fact]
    public void Only_the_Unicode_map_selects_a_glyph()
    {
        TvfFont font = Font(8, 8, 7);
        TvfGlyph logo = font.Glyphs[0];
        TvfLegacyMap screen = TvfLegacyMap.Empty("atari-screen", TvfInversePolicy.HighBitInverse);
        font = font with
        {
            Glyphs = font.Glyphs.Add('A', logo.Inverted()), // the ID is no character
            Maps = font.Maps.Add(screen.Name, screen with { Entries = screen.Entries.Add('B', 0).Add('@', 0) }),
        };
        var unmapped = new SdlTvfCellGlyphs(font, new Fallback(), 12, 27, 21);
        foreach (char ch in "AB@\0Á") Assert.Same(Fallback.Mask, Mask(unmapped, ch));

        font = font with { Unicode = font.Unicode.Add('@', 0) };
        var mapped = new SdlTvfCellGlyphs(font, new Fallback(), 12, 27, 21);
        var expected = new byte[12 * 27];
        mapped.Scale.Draw(logo, expected, 12, 1, 0, 21 - mapped.Scale.Baseline);
        Assert.Equal(expected, Mask(mapped, '@'));
        Assert.Same(Fallback.Mask, Mask(mapped, 'B'));
    }

    [Fact]
    public void A_mapped_blank_takes_no_fallback()
    {
        TvfFont font = Font(8, 8, 7);
        font = font with
        {
            Glyphs = font.Glyphs.Add(1, TvfGlyph.Blank(8, 8)),
            Unicode = font.Unicode.Add(0xA0, 1).Add(' ', 1).Add('x', 1),
        };
        var source = new SdlTvfCellGlyphs(font, new Fallback(), 12, 27, 21);
        foreach (char ch in " x ")
        {
            byte[] mask = Mask(source, ch)!;
            Assert.Equal(12 * 27, mask.Length);
            Assert.All(mask, value => Assert.Equal(0, value));
        }
    }

    [Fact]
    public void Borders_and_blocks_stay_built_in_also_when_mapped()
    {
        TvfFont font = Font(8, 8, 7);
        for (int scalar = 0x24FF; scalar <= 0x25A0; scalar++) font = font with { Unicode = font.Unicode.Add(scalar, 0) };
        var source = new SdlTvfCellGlyphs(font, new Fallback(), 12, 27, 21);
        for (char ch = '─'; ch <= '▟'; ch++) Assert.Same(Fallback.Mask, Mask(source, ch));
        Assert.NotSame(Fallback.Mask, Mask(source, '⓿'));
        Assert.NotSame(Fallback.Mask, Mask(source, '■'));
    }

    [Fact]
    public void Ink_stands_on_the_cells_baseline_and_centered()
    {
        var font = new TvfFont { Width = 8, Height = 8, Baseline = 7, Metadata = new TvfMetadata("T") };
        font = font with { Glyphs = font.Glyphs.Add(0, TvfGlyph.Create(8, 8, (_, y) => y == 6)), Unicode = font.Unicode.Add('_', 0) };

        byte[] mask = Mask(new SdlTvfCellGlyphs(font, new Fallback(), 12, 27, 21), '_')!;
        Assert.Equal(new[] { 19, 20 }, Enumerable.Range(0, 27).Where(y => mask[y * 12 + 5] != 0));

        byte[] narrow = Mask(new SdlTvfCellGlyphs(font, new Fallback(), 9, 20, 16), '_')!;
        Assert.Equal(Enumerable.Range(0, 8), Enumerable.Range(0, 9).Where(x => narrow[15 * 9 + x] != 0));
    }

    [Fact]
    public void A_resident_lookup_allocates_nothing()
    {
        TvfFont font = Sample;
        var source = new SdlTvfCellGlyphs(font, new Fallback(), 12, 27, 21);
        char[] used = ("ABC xyz 019 ~@" + Czech + "─│░").ToCharArray();
        foreach (char ch in used) Mask(source, ch);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int round = 0; round < 100; round++)
            foreach (char ch in used) Mask(source, ch);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Initialization_cost_is_measured()
    {
        byte[] bytes = File.ReadAllBytes(FontDesignerE8d4NativeTests.SampleFont);
        var parse = new double[21];
        var raster = new double[21];
        for (int round = 0; round < parse.Length; round++)
        {
            long t0 = Stopwatch.GetTimestamp();
            TvfFont font = TvfReader.Read(bytes);
            long t1 = Stopwatch.GetTimestamp();
            var source = new SdlTvfCellGlyphs(font, new Fallback(), 24, 54, 42);
            foreach (int scalar in font.Unicode.Keys) Mask(source, (char)scalar);
            parse[round] = Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds;
            raster[round] = Stopwatch.GetElapsedTime(t1).TotalMilliseconds;
        }
        Array.Sort(parse);
        Array.Sort(raster);
        _output.WriteLine($"{bytes.Length} bytes: parse and CRC median {parse[10]:0.000} ms, all 125 masks at 24x54 median {raster[10]:0.000} ms");
    }

    // ── UI text ──────────────────────────────────────────────────────────────

    private static SdlUiTextRasterizer Text(string fontPath, StyledTextRendering rendering = StyledTextRendering.Crisp,
        float sizeScale = 1f, float? titleScale = null, IReadOnlyDictionary<string, byte[]>? memory = null)
    {
        string mono = SdlFontLocator.ProbeFontPath()!;
        return new SdlUiTextRasterizer(fontPath, null, mono, 20 * sizeScale, 27, SdlFallbackFontChain.Resolve(), rendering,
            titleScale, themeFontCellWidth: 12, memoryFonts: memory, sizeScale: sizeScale);
    }

    [SystemFontsFact]
    public void Text_is_the_glyphs_at_a_fixed_advance_on_one_baseline()
    {
        Assert.True(SDL3.TTF.Init());
        try
        {
            TvfFont font = Sample;
            string path = FontDesignerE8d4NativeTests.SampleFont;
            SdlTvfScale scale = SdlTvfScale.Fit(font, 12, 27);
            using SdlUiTextRasterizer text = Text(path);

            string line = "Save " + Czech;
            StyledTextRaster run = text.RasterizeText(line, StyledFontWeight.Regular, 0, -1, 0)!;

            Assert.Equal(line.Length * scale.Width, run.Width);
            Assert.True(run.Height <= 27);
            Assert.Equal(text.TextBaseline, run.Baseline);
            var expected = new byte[run.Width * run.Height * 4];
            for (int i = 0; i < line.Length; i++)
                scale.Draw(font.GlyphForScalar(line[i])!, expected, run.Width * 4, 4, i * scale.Width, run.Baseline - scale.Baseline);
            Assert.Equal(expected, run.Rgba);
        }
        finally { SDL3.TTF.Quit(); }
    }

    [SystemFontsFact]
    public void Smooth_does_not_soften_it_and_bold_is_not_made_up()
    {
        Assert.True(SDL3.TTF.Init());
        try
        {
            string path = FontDesignerE8d4NativeTests.SampleFont;
            using SdlUiTextRasterizer crisp = Text(path), smooth = Text(path, StyledTextRendering.Smooth);
            byte[] regular = smooth.RasterizeText("Options", StyledFontWeight.Regular, 0, -1, 0)!.Rgba;
            Assert.Equal(crisp.RasterizeText("Options", StyledFontWeight.Regular, 0, -1, 0)!.Rgba, regular);
            Assert.Equal(regular, smooth.RasterizeText("Options", StyledFontWeight.Semibold, 0, -1, 0)!.Rgba);
            for (int i = 3; i < regular.Length; i += 4) Assert.True(regular[i] is 0 or 255);
        }
        finally { SDL3.TTF.Quit(); }
    }

    [SystemFontsFact]
    public void Hotkey_ellipsis_and_size_steps_use_the_layout()
    {
        Assert.True(SDL3.TTF.Init());
        try
        {
            string path = FontDesignerE8d4NativeTests.SampleFont;
            using SdlUiTextRasterizer text = Text(path, titleScale: 0.6f);

            StyledTextRaster hot = text.RasterizeText("Save as", StyledFontWeight.Regular, 0, 5, 1)!;
            Assert.Equal((5 * 12, 6 * 12), (hot.HotkeyX0, hot.HotkeyX1));

            StyledTextRaster cut = text.RasterizeText("A very long caption", StyledFontWeight.Regular, 100, -1, 0)!;
            Assert.True(cut.Ellipsized);
            Assert.True(cut.Width <= 100);

            StyledTextRaster title = text.RasterizeText("Title", StyledFontWeight.Title, 0, -1, 0)!;
            Assert.Equal((5 * 8, text.TextLineHeight, text.TextBaseline), (title.Width, title.Height, title.Baseline));
        }
        finally { SDL3.TTF.Quit(); }
    }

    [SystemFontsFact]
    public void What_is_not_mapped_comes_from_the_fallback_whole()
    {
        Assert.True(SDL3.TTF.Init());
        try
        {
            TvfFont font = Sample;
            TvfFont part = font with { Unicode = font.Unicode.Remove('Č') };
            var memory = new Dictionary<string, byte[]>
            {
                ["memory-full/f.tvf"] = TvfWriter.Write(font),
                ["memory-part/f.tvf"] = TvfWriter.Write(part),
            };
            using SdlUiTextRasterizer full = Text("memory-full/f.tvf", memory: memory), partial = Text("memory-part/f.tvf", memory: memory);
            string mono = SdlFontLocator.ProbeFontPath()!;
            IReadOnlyList<SdlFallbackFont> chain = SdlFallbackFontChain.Resolve();

            Assert.NotEqual(full.RasterizeText("Č", StyledFontWeight.Regular, 0, -1, 0)!.Rgba,
                partial.RasterizeText("Č", StyledFontWeight.Regular, 0, -1, 0)!.Rgba);
            foreach (string cluster in new[] { "Č", "Ω" })
            {
                StyledTextRaster fallback = partial.RasterizeText(cluster, StyledFontWeight.Regular, 0, -1, 0)!;
                // The oracle is the face the documented rule picks (Latin from the cell font, anything else from the
                // first fallback font that has it), at the theme's size and never shrunk, so "whole" means no row cut.
                // Which monospace font and which fallback fonts are installed differs between machines (Windows Server
                // runners have Consolas but no Cascadia or JetBrains Mono), so the face is looked up, not assumed.
                string source = FallbackSource(cluster, mono, chain);
                using var reference = new SdlUiTextRasterizer(source, null, mono, 20, 64, chain, StyledTextRendering.Crisp);
                Assert.Equal(20f, reference.TitlePointSize);
                int whole = InkRows(reference.RasterizeText(cluster, StyledFontWeight.Regular, 0, -1, 0)!);
                Assert.True(whole == InkRows(fallback),
                    $"'{cluster}' from {Path.GetFileName(source)}: {whole} ink rows whole, {InkRows(fallback)} in the TVF run");
            }
            // A combining sequence is not stacked into a cell of the bitmap font.
            Assert.NotEqual(full.RasterizeText("č", StyledFontWeight.Regular, 0, -1, 0)!.Rgba,
                full.RasterizeText("c", StyledFontWeight.Regular, 0, -1, 0)!.Rgba);
            Assert.NotNull(partial.RasterizeText("A Č B 字", StyledFontWeight.Regular, 0, -1, 0));
        }
        finally { SDL3.TTF.Quit(); }
    }

    [SystemFontsFact]
    public void A_character_beyond_the_BMP_is_one_advance()
    {
        Assert.True(SDL3.TTF.Init());
        try
        {
            TvfFont font = Sample;
            font = font with { Unicode = font.Unicode.Add(0x10400, font.Unicode['A']) };
            var memory = new Dictionary<string, byte[]> { ["memory-x/f.tvf"] = TvfWriter.Write(font) };
            using SdlUiTextRasterizer text = Text("memory-x/f.tvf", memory: memory);
            Assert.Equal(text.RasterizeText("A", StyledFontWeight.Regular, 0, -1, 0)!.Rgba,
                text.RasterizeText("\U00010400", StyledFontWeight.Regular, 0, -1, 0)!.Rgba);
        }
        finally { SDL3.TTF.Quit(); }
    }

    [SystemFontsFact]
    public void A_damaged_file_says_why()
    {
        Assert.True(SDL3.TTF.Init());
        try
        {
            var memory = new Dictionary<string, byte[]> { ["memory-bad/f.tvf"] = [1, 2, 3, 4, 5] };
            Assert.Contains("signature", Assert.Throws<InvalidOperationException>(() => Text("memory-bad/f.tvf", memory: memory)).Message);
        }
        finally { SDL3.TTF.Quit(); }
    }

    // Where SdlUiTextRasterizer takes a character that a theme face lacks (docs/styled-themes.md, "Fitting").
    private static string FallbackSource(string cluster, string mono, IReadOnlyList<SdlFallbackFont> chain)
    {
        int scalar = char.ConvertToUtf32(cluster, 0);
        if (scalar < 0x250) return mono;
        foreach (SdlFallbackFont f in chain)
        {
            if (f.Role == SdlFallbackFontRole.Emoji) continue;
            IntPtr handle = SDL3.TTF.OpenFont(f.Path, 20);
            if (handle == IntPtr.Zero) continue;
            try { if (SDL3.TTF.FontHasGlyph(handle, (uint)scalar)) return f.Path; }
            finally { SDL3.TTF.CloseFont(handle); }
        }
        return mono;
    }

    private static int InkRows(StyledTextRaster raster)
    {
        int rows = 0;
        for (int y = 0; y < raster.Height; y++)
            for (int x = 0; x < raster.Width; x++)
                if (raster.Rgba[(y * raster.Width + x) * 4 + 3] != 0)
                {
                    rows++;
                    break;
                }
        return rows;
    }
}
