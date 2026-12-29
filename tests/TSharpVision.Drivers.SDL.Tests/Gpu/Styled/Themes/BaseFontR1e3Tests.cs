using System.Collections.Immutable;
using TSharpVision.Config;
using TSharpVision.Drivers.SDL.Config;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>Runs where the default monospace TrueType font of this platform exists (the outline face).</summary>
public sealed class MonospaceFontFactAttribute : FactAttribute
{
    public MonospaceFontFactAttribute()
    {
        if (SdlFontLocator.ProbeFontPath() == null) Skip = "Needs a monospace TrueType font on this system.";
    }
}

/// <summary>
/// TV20-R1e.3a without a GPU: a <c>.tvf</c> bitmap font as the SDL base font. The settings (<c>[graphics] fontName</c>,
/// <c>[sdl] fontScale</c>, <c>[sdl] graphicGlyphs</c>), the native metrics and whole scale of the grid, the font's
/// validation and diagnostics, the glyph order (bitmap, built-in graphics, outline face), the CPU-compositing fallback
/// pixel for pixel, the optional outline face and the unchanged TrueType path. Every bitmap font is the project-authored
/// <see cref="PixelFontFixture"/>; no private font is used.
/// </summary>
[Collection("SDL initialization")]
public sealed class BaseFontR1e3Tests
{
    private static readonly (int W, int H, int B)[] Natives = [(6, 6, 5), (8, 8, 7), (8, 10, 8), (8, 16, 13)];

    // ── Settings ────────────────────────────────────────────────────────

    [Theory]
    [InlineData("2", 2, 2)]
    [InlineData(" 3 ", 3, 3)]
    [InlineData("2x3", 2, 3)]
    [InlineData("2X1", 2, 1)]
    [InlineData("16", 16, 16)]
    [InlineData("1x16", 1, 16)]
    public void FontScale_reads_one_or_two_whole_factors(string value, int x, int y)
    {
        var warnings = new StringWriter();
        Assert.Equal((x, y), SdlBaseFontOptions.ParseScale(value, warnings));
        Assert.Equal("", warnings.ToString());
    }

    [Theory]
    [InlineData("0")]
    [InlineData("17")]
    [InlineData("1.5")]
    [InlineData("-2")]
    [InlineData("2x")]
    [InlineData("2x3x4")]
    [InlineData("big")]
    public void An_invalid_fontScale_warns_and_is_ignored(string value)
    {
        var warnings = new StringWriter();
        Assert.Null(SdlBaseFontOptions.ParseScale(value, warnings));
        Assert.Contains("Ignoring fontScale", warnings.ToString());
    }

    [Theory]
    [InlineData(null, "BuiltIn", false)]
    [InlineData("builtIn", "BuiltIn", false)]
    [InlineData("FONTPREFERRED", "FontPreferred", false)]
    [InlineData("fontOnly", "FontOnly", false)]
    [InlineData("font", "BuiltIn", true)]
    public void GraphicGlyphs_defaults_to_builtIn(string? value, string expectedName, bool warns)
    {
        StyledGraphicGlyphs expected = Enum.Parse<StyledGraphicGlyphs>(expectedName);
        var warnings = new StringWriter();
        Assert.Equal(expected, SdlBaseFontOptions.ParseGraphics(value, warnings));
        Assert.Equal(warns, warnings.ToString().Contains("Ignoring graphicGlyphs"));
    }

    [Fact]
    public void The_settings_come_from_graphics_and_sdl_sections()
    {
        if (Environment.GetEnvironmentVariable(SdlBaseFontOptions.FontVariable) != null
            || Environment.GetEnvironmentVariable(SdlBaseFontOptions.ScaleVariable) != null
            || Environment.GetEnvironmentVariable(SdlBaseFontOptions.GraphicsVariable) != null)
            return; // an override is set in this environment: it wins, as documented

        var graphics = new GraphicsDriverConfiguration { FontName = "fonts/xl.tvf", FontSize = 24 };
        var sdl = new SdlDriverConfiguration();
        sdl.Bind(new Dictionary<string, string> { ["fontScale"] = "2x3", ["graphicGlyphs"] = "fontPreferred" });
        SdlBaseFontOptions options = SdlBaseFontOptions.From(graphics, sdl, TextWriter.Null);
        Assert.Equal(new SdlBaseFontOptions("fonts/xl.tvf", 24, (2, 3), StyledGraphicGlyphs.FontPreferred), options);
        Assert.Equal(new SdlBaseFontOptions(null), SdlBaseFontOptions.From(null, null, TextWriter.Null));
    }

    // ── The grid ────────────────────────────────────────────────────────

    [Theory]
    // native, fontSize -> factor: the factor whose line is nearest fontSize x 4/3 logical pixels
    [InlineData(6, 6, 5, 20, 4)]
    [InlineData(8, 8, 7, 20, 3)]
    [InlineData(8, 10, 8, 20, 3)]
    [InlineData(8, 16, 13, 20, 2)]
    [InlineData(8, 16, 13, 12, 1)]
    [InlineData(8, 16, 13, 6, 1)]
    [InlineData(8, 8, 7, 1, 1)]
    [InlineData(8, 16, 13, 36, 3)]
    public void Without_fontScale_the_factor_follows_fontSize(int w, int h, int b, int fontSize, int k)
    {
        SdlBitmapGrid grid = SdlBitmapGrid.ForFontSize(w, h, b, fontSize);
        Assert.Equal((k, k), (grid.ScaleX, grid.ScaleY));
        Assert.Equal((w * k, h * k), (grid.LogicalWidth, grid.LogicalHeight));
        SdlCellMetrics m = grid.Metrics(1f);
        Assert.Equal((w * k, h * k, w * k, h * k), (m.LogicalWidth, m.LogicalHeight, m.PixelWidth, m.PixelHeight));
        Assert.Equal(b * k, grid.PixelBaseline(1f));
    }

    [Theory]
    // native, logical factors, density -> drawable cell; density applies once, to the whole factor
    [InlineData(8, 10, 8, 2, 2, 1.0f, 16, 20, 16)]
    [InlineData(8, 10, 8, 2, 2, 2.0f, 32, 40, 32)]
    [InlineData(8, 10, 8, 2, 2, 1.25f, 24, 30, 24)]   // round(2 x 1.25) = 3
    [InlineData(8, 10, 8, 2, 2, 1.5f, 24, 30, 24)]
    [InlineData(8, 16, 13, 1, 1, 1.25f, 8, 16, 13)]   // round(1.25) = 1
    [InlineData(8, 16, 13, 2, 1, 2.0f, 32, 32, 26)]   // independent factors
    [InlineData(6, 6, 5, 4, 4, 1.0f, 24, 24, 20)]
    [InlineData(64, 64, 60, 16, 16, 1.0f, 256, 256, 240)] // capped at 256 device pixels a side
    [InlineData(64, 64, 60, 16, 16, 3.0f, 256, 256, 240)]
    public void The_drawable_cell_is_native_times_whole_factors(int w, int h, int b, int kx, int ky, float density,
        int cellW, int cellH, int baseline)
    {
        SdlBitmapGrid grid = SdlBitmapGrid.Create(w, h, b, kx, ky);
        SdlCellMetrics m = grid.Metrics(density);
        Assert.Equal((cellW, cellH), (m.PixelWidth, m.PixelHeight));
        Assert.Equal(0, m.PixelWidth % w);
        Assert.Equal(0, m.PixelHeight % h);
        Assert.Equal((w * kx, h * ky), (m.LogicalWidth, m.LogicalHeight));
        Assert.Equal(baseline, grid.PixelBaseline(density));
        Assert.Contains($"cell={cellW}x{cellH}", grid.Describe(density));
    }

    [Fact]
    public void Factors_are_clamped_into_range()
    {
        SdlBitmapGrid grid = SdlBitmapGrid.Create(8, 8, 7, 0, 99);
        Assert.Equal((1, SdlBitmapGrid.MaxScale), (grid.ScaleX, grid.ScaleY));
        Assert.Equal((1, 1), SdlBitmapGrid.ForFontSize(8, 16, 13, 0).PixelFactors(1f));
    }

    [Theory]
    // native, reference cell, independent -> factors
    [InlineData(8, 10, 8, 16, 20, false, 2, 2)]
    [InlineData(8, 16, 13, 10, 20, false, 1, 1)]
    [InlineData(8, 8, 7, 10, 20, false, 3, 3)]     // 20 / 8 = 2.5, away from zero
    [InlineData(8, 8, 7, 10, 20, true, 1, 3)]
    [InlineData(6, 6, 5, 12, 26, true, 2, 4)]
    public void Nearest_factors_take_over_a_reference_cell(int w, int h, int b, int refW, int refH, bool independent, int kx, int ky)
    {
        SdlBitmapGrid grid = SdlBitmapGrid.Nearest(w, h, b, refW, refH, independent);
        Assert.Equal((kx, ky), (grid.ScaleX, grid.ScaleY));
    }

    // ── Resolving the font ──────────────────────────────────────────────

    private sealed class Files : IDisposable
    {
        public readonly ThemeTestFiles Root = new();

        public string Write(string name, byte[] bytes)
        {
            string path = Path.Combine(Root.Root, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        public string Write(PixelFont font) => Write($"base{font.Width}x{font.Height}.tvf", font.TvfBytes());

        public string Write(string name, TvfFont font) => Write(name, font.ToArray());

        public void Dispose() => Root.Dispose();
    }

    [Fact]
    public void A_TrueType_name_is_the_legacy_path()
    {
        Assert.Same(SdlBaseFont.TrueType, SdlBaseFont.Resolve(new SdlBaseFontOptions(null), 20));
        Assert.Same(SdlBaseFont.TrueType, SdlBaseFont.Resolve(new SdlBaseFontOptions("Cascadia Mono"), 20));
        Assert.Same(SdlBaseFont.TrueType, SdlBaseFont.Resolve(new SdlBaseFontOptions("C:/fonts/x.ttf", 20, (2, 2)), 20));
        Assert.False(SdlBaseFont.TrueType.IsBitmap);
        Assert.Null(SdlBaseFont.TrueType.Problem);
    }

    [Fact]
    public void A_bitmap_font_resolves_with_its_native_grid()
    {
        using var files = new Files();
        foreach ((int w, int h, int b) in Natives)
        {
            string path = files.Write(PixelFontFixture.Of(w, h, b));
            SdlBaseFont font = SdlBaseFont.Resolve(new SdlBaseFontOptions(path), 20);
            Assert.True(font.IsBitmap, font.Problem);
            Assert.Equal(Path.GetFullPath(path), font.BitmapPath);
            Assert.Equal(SdlBitmapGrid.ForFontSize(w, h, b, 20), font.Grid);
            Assert.Equal("fontSize 20", font.ScaleNote);

            // Another case of the path where the file system takes it, which is not a matter of the operating system alone.
            string other = path.ToUpperInvariant().Replace(".TVF", ".tvf");
            font = SdlBaseFont.Resolve(new SdlBaseFontOptions(File.Exists(other) ? other : path, 9, (3, 2)), 20);
            Assert.True(font.IsBitmap, font.Problem);
            Assert.Equal(SdlBitmapGrid.Create(w, h, b, 3, 2), font.Grid);
            Assert.Equal("fontScale", font.ScaleNote);
        }
    }

    [Fact]
    public void A_relative_name_is_found_under_the_working_directory()
    {
        using var files = new Files();
        files.Write(PixelFontFixture.Default);
        string cwd = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(files.Root.Root);
            Assert.True(SdlBaseFont.Resolve(new SdlBaseFontOptions("base8x16.tvf"), 20).IsBitmap);
        }
        finally { Directory.SetCurrentDirectory(cwd); }
    }

    [Fact]
    public void A_bitmap_font_that_cannot_be_used_is_refused_with_the_reason()
    {
        using var files = new Files();
        TvfFont good = PixelFontFixture.Tvf();
        byte[] newer = PixelFontFixture.TvfBytes();
        newer[4] = 2; // version 2
        byte[] damaged = PixelFontFixture.TvfBytes();
        damaged[^1] ^= 0xFF;

        (string Name, string Expected)[] cases =
        [
            (Path.Combine(files.Root.Root, "missing.tvf"), "not found"),
            (files.Write("text.tvf", "not a font"u8.ToArray()), "not a TVF file"),
            (files.Write("empty.tvf", []), "not a TVF file"),
            (files.Write("newer.tvf", newer), "TVF version 2 is newer than this build"),
            (files.Write("damaged.tvf", damaged), "could not be used"),
            (files.Write("unmapped.tvf", CellGridR1e3Tests.Unmapped(good)), "maps no Unicode character"),
        ];
        foreach ((string name, string expected) in cases)
        {
            SdlBaseFont font = SdlBaseFont.Resolve(new SdlBaseFontOptions(name), 20);
            Assert.False(font.IsBitmap);
            Assert.Null(font.Grid);
            Assert.NotNull(font.Problem);
            Assert.Contains(expected, font.Problem);
            Assert.Contains(Path.GetFileName(name), font.Problem);
        }
    }

    // ── Glyph selection ─────────────────────────────────────────────────

    private static byte[] Expanded(bool[,] pixels, int k) => Expanded(pixels, k, k);

    // The source bitmap at whole factors, top-left aligned (the drawable cell is exactly native x factors).
    private static byte[] Expanded(bool[,] pixels, int kx, int ky)
    {
        int w = pixels.GetLength(0), h = pixels.GetLength(1);
        var mask = new byte[w * kx * h * ky];
        for (int y = 0; y < h * ky; y++)
            for (int x = 0; x < w * kx; x++)
                if (pixels[x / kx, y / ky]) mask[y * w * kx + x] = 255;
        return mask;
    }

    [Fact]
    public void Partial_coverage_blank_glyphs_and_a_missing_replacement_glyph()
    {
        TvfFont full = PixelFontFixture.Tvf();
        // Only ASCII letters and the space; no U+FFFD.
        TvfFont partial = full.Edit(b =>
        {
            foreach (int scalar in full.Unicode.Keys)
                if (scalar is not (' ' or (>= 'A' and <= 'Z') or '─')) b.UnmapUnicode(scalar);
        });
        var masks = new SdlTvfCellMasks(partial, 16, 32, 26, StyledGraphicGlyphs.FontOnly, new SdlPixelPolicy(StyledPixelScaling.Independent));

        Assert.True(masks.TryGetMask('A', out byte[]? a));
        Assert.Equal(Expanded(PixelFontFixture.Bitmap('A')!, 2), a);
        Assert.True(masks.TryGetMask(' ', out byte[]? blank));                 // a blank glyph is drawn: no fallback
        Assert.All(blank!, p => Assert.Equal(0, p));
        Assert.False(masks.TryGetMask('a', out _));                             // unmapped text: the outline face draws it
        Assert.False(masks.TryGetMask('\u4E00', out _));
        Assert.True(masks.TryGetMask('─', out _));                              // a mapped graphic under fontOnly
        Assert.True(masks.TryGetMask('│', out byte[]? none));                   // fontOnly, no glyph and no U+FFFD: blank
        Assert.All(none!, p => Assert.Equal(0, p));

        var builtIn = new SdlTvfCellMasks(partial, 16, 32, 26, StyledGraphicGlyphs.BuiltIn, new SdlPixelPolicy(StyledPixelScaling.Independent));
        Assert.False(builtIn.TryGetMask('─', out _));                           // builtIn: graphics are the generator's
        var preferred = new SdlTvfCellMasks(partial, 16, 32, 26, StyledGraphicGlyphs.FontPreferred, new SdlPixelPolicy(StyledPixelScaling.Independent));
        Assert.True(preferred.TryGetMask('─', out _));
        Assert.False(preferred.TryGetMask('│', out _));                         // not in the font: built-in
    }

    // ── The renderer (CPU, no GPU device) ───────────────────────────────

    private static SDLGpuRenderer Renderer(SdlBaseFontOptions options, string? outline = "", float density = 1f)
    {
        var r = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions(), options, FontFitMode.Condense) { OutlineFontPathForTesting = outline };
        r.LoadFontForTesting(density);
        return r;
    }

    private static byte[]? Mask(SDLGpuRenderer r, char ch) => r.GetAlpha(r.CreateKey(ch, GlyphPhase.Zero));

    [Fact]
    public void A_bitmap_base_font_starts_without_any_TrueType_font()
    {
        using var files = new Files();
        foreach ((int w, int h, int b) in Natives)
        {
            PixelFont pixel = PixelFontFixture.Of(w, h, b);
            using SDLGpuRenderer r = Renderer(new SdlBaseFontOptions(files.Write(pixel)));
            int k = SdlBitmapGrid.ForFontSize(w, h, b, 20).ScaleX;
            Assert.True(r.BaseFont.IsBitmap);
            Assert.Equal("", r.FontPathForTesting);
            Assert.Null(r.GlyphsForTesting);
            Assert.Null(r.ClustersForTesting);
            Assert.Equal((w * k, h * k), (r.CellWidth, r.CellHeight));
            Assert.Equal((w * k, h * k), (r.Metrics.LogicalWidth, r.Metrics.LogicalHeight));
            Assert.Equal(b * k, r.CellTextBaseline);
            foreach (char c in "AZaz09~ČΩ€\uFFFD")
                Assert.Equal(Expanded(pixel.Bitmap(c)!, k), Mask(r, c));
            Assert.Null(Mask(r, '\u4E00'));                                     // unmapped, no outline face: not drawn
            Assert.NotNull(Mask(r, '─'));                                       // built-in graphics need no font
        }
    }

    [Theory]
    [InlineData(1f, 2)]
    [InlineData(2f, 4)]
    [InlineData(1.25f, 3)]
    [InlineData(1.5f, 3)]
    public void The_density_scales_the_whole_factor(float density, int factor)
    {
        using var files = new Files();
        using SDLGpuRenderer r = Renderer(new SdlBaseFontOptions(files.Write(PixelFontFixture.Default), 20), density: density);
        Assert.Equal((8 * factor, 16 * factor), (r.CellWidth, r.CellHeight));
        Assert.Equal((16, 32), (r.Metrics.LogicalWidth, r.Metrics.LogicalHeight));
        Assert.Equal(Expanded(PixelFontFixture.Bitmap('Q')!, factor), Mask(r, 'Q'));
        Assert.Equal(r.Metrics, r.MetricsFor(density, null));
    }

    [Fact]
    public void FontScale_overrides_fontSize_and_may_differ_per_axis()
    {
        using var files = new Files();
        using SDLGpuRenderer r = Renderer(new SdlBaseFontOptions(files.Write(PixelFontFixture.Of(8, 10, 8)), 40, (2, 3)));
        Assert.Equal((16, 30), (r.CellWidth, r.CellHeight));
        Assert.Equal(24, r.CellTextBaseline);
        Assert.Equal(Expanded(PixelFontFixture.Of(8, 10, 8).Bitmap('g')!, 2, 3), Mask(r, 'g'));
    }

    [Theory]
    [InlineData("BuiltIn")]
    [InlineData("FontPreferred")]
    [InlineData("FontOnly")]
    public void The_graphics_policy_picks_the_source_of_cell_graphics(string policy)
    {
        StyledGraphicGlyphs graphics = Enum.Parse<StyledGraphicGlyphs>(policy);
        using var files = new Files();
        string path = files.Write(PixelFontFixture.Default);
        using SDLGpuRenderer builtIn = Renderer(new SdlBaseFontOptions(path));
        using SDLGpuRenderer r = Renderer(new SdlBaseFontOptions(path, Graphics: graphics));
        foreach (char g in "─║╬█▀")
        {
            byte[] font = Expanded(PixelFontFixture.Bitmap(g)!, 2);
            if (graphics != StyledGraphicGlyphs.BuiltIn) Assert.Equal(font, Mask(r, g));
            else if (g is not '█' and not '▀') Assert.NotEqual(font, Mask(r, g)); // the fixture's lines are thicker
        }
        foreach (char g in PixelFontFixture.MissingGraphics)
        {
            if (graphics == StyledGraphicGlyphs.FontOnly) Assert.Equal(Mask(r, '\uFFFD'), Mask(r, g));
            else Assert.Equal(Mask(builtIn, g), Mask(r, g));                   // the built-in generator draws it
        }
    }

    [Fact]
    public void The_CPU_composite_draws_the_bitmap_font_pixel_for_pixel()
    {
        using var files = new Files();
        using SDLGpuRenderer r = Renderer(new SdlBaseFontOptions(files.Write(PixelFontFixture.Of(8, 10, 8)), 20));
        const string text = "Hello, ČΩ!";
        var screen = new ScreenBuffer((ushort)text.Length, 1);
        for (int i = 0; i < text.Length; i++) screen.SetChar((uint)i, 0, new TScreenChar(text[i], (TColorAttr)0x0F));
        byte[] frame = r.CompositeForTesting(screen, (uint)text.Length, 1);
        int cw = r.CellWidth, ch = r.CellHeight, width = cw * text.Length;
        Assert.Equal((24, 30), (cw, ch));
        Assert.Equal(width * ch * 4, frame.Length);
        for (int i = 0; i < text.Length; i++)
        {
            byte[] expected = Expanded(PixelFontFixture.Of(8, 10, 8).Bitmap(text[i])!, 3);
            for (int y = 0; y < ch; y++)
                for (int x = 0; x < cw; x++)
                {
                    int o = (y * width + i * cw + x) * 4;
                    byte want = expected[y * cw + x];
                    Assert.True(frame[o] == want && frame[o + 1] == want && frame[o + 2] == want && frame[o + 3] == 255,
                        $"'{text[i]}' pixel {x},{y}: {frame[o]},{frame[o + 1]},{frame[o + 2]} not {want}");
                }
        }
    }

    [Fact]
    public void A_TrueType_base_needs_a_TrueType_font()
    {
        var r = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions(), new SdlBaseFontOptions(null), FontFitMode.Condense)
        {
            OutlineFontPathForTesting = "",
        };
        using (r)
        {
            // This step alone: loading starts SDL_ttf first, and its library does not load on every system.
            var ex = Assert.Throws<InvalidOperationException>(() => r.ResolveBaseFont(20));
            Assert.Contains("No suitable monospace font found", ex.Message);
            if (!OperatingSystem.IsWindows()) return;
            ex = Assert.Throws<InvalidOperationException>(() => r.LoadFontForTesting(1f));
            Assert.Contains("No suitable monospace font found", ex.Message);
        }
    }

    [MonospaceFontFact]
    public void A_bitmap_base_font_draws_unmapped_characters_with_the_outline_face()
    {
        using var files = new Files();
        using SDLGpuRenderer r = Renderer(new SdlBaseFontOptions(files.Write(PixelFontFixture.Default)), outline: null);
        Assert.NotEqual("", r.FontPathForTesting);
        Assert.NotNull(r.GlyphsForTesting);
        Assert.Equal((16, 32), (r.CellWidth, r.CellHeight));
        Assert.Equal(26, r.CellTextBaseline);                                  // the bitmap font's baseline, not the face's
        Assert.Equal(Expanded(PixelFontFixture.Bitmap('A')!, 2), Mask(r, 'A'));
        byte[]? outline = Mask(r, 'ж');                                         // not in the fixture: the outline face
        Assert.NotNull(outline);
        Assert.Contains(outline!, p => p != 0);
        Assert.Equal(16 * 32, outline!.Length);
    }

    [MonospaceFontFact]
    public void A_bitmap_font_that_cannot_be_used_falls_back_to_the_default_TrueType_font()
    {
        using var files = new Files();
        string broken = files.Write("broken.tvf", "not a font"u8.ToArray());
        using SDLGpuRenderer plain = Renderer(new SdlBaseFontOptions(null), outline: null);
        TextWriter error = Console.Error;
        var captured = new StringWriter();
        Console.SetError(captured);
        SDLGpuRenderer r;
        try { r = Renderer(new SdlBaseFontOptions(broken), outline: null); }
        finally { Console.SetError(error); }
        using (r)
        {
            Assert.False(r.BaseFont.IsBitmap);
            Assert.Contains("broken.tvf", captured.ToString());
            Assert.Contains("falling back to the default monospace font", captured.ToString());
            Assert.Equal(plain.FontPathForTesting, r.FontPathForTesting);
            Assert.Equal(plain.Metrics, r.Metrics);
        }
    }

    [MonospaceFontFact]
    public void The_TrueType_path_is_unchanged()
    {
        // The legacy constructor and the base-font constructor give the same cell and the same masks.
        foreach (float density in new[] { 1f, 1.25f, 2f })
        {
            using var legacy = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions(), null, 20, FontFitMode.Condense);
            legacy.LoadFontForTesting(density);
            using SDLGpuRenderer r = Renderer(new SdlBaseFontOptions(null, 20, (3, 3), StyledGraphicGlyphs.FontOnly), outline: null, density: density);
            Assert.False(r.BaseFont.IsBitmap);
            Assert.Null(r.BaseCellsForTesting);
            Assert.Equal(legacy.Metrics, r.Metrics);
            Assert.Equal(legacy.FontPathForTesting, r.FontPathForTesting);
            Assert.Equal(legacy.GlyphsForTesting!.TextBaseline, r.CellTextBaseline);
            foreach (char c in "Ag─█░\uFFFD")
                Assert.Equal(legacy.GetAlpha(legacy.CreateKey(c, GlyphPhase.Zero)), Mask(r, c));
        }
    }
}
