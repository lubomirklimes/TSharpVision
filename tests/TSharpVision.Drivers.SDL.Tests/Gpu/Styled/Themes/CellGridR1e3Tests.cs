using System.Reflection;
using System.Text.Json;
using TSharpVision.Config;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R1e.3b without a GPU: a theme cell font that owns the terminal cell (<c>typography.cellGrid: font</c>). The key
/// (loading, inheritance, schema, document editing), which fonts may own the cell and why others keep the base cell,
/// the grid factors, the result cache, the renderer's cell for a theme grid, and the driver's layout transaction: cell
/// metrics, columns and rows from the unchanged drawable, pointer mapping, display density and switching back. Fonts
/// are the project-authored <see cref="PixelFontFixture"/>.
/// </summary>
[Collection("SDL initialization")]
public sealed class CellGridR1e3Tests
{
    // ── The key ─────────────────────────────────────────────────────────

    private static string Typo(string body) => $$""" "typography": { {{body}} } """;

    private static StyledThemeLoadResult Load(ThemeTestFiles files, string body) =>
        StyledThemeLoader.Load(files.Theme("brand", ThemeTestFiles.Json("brand", extra: Typo(body))));

    [Fact]
    public void The_key_loads_and_defaults_to_base()
    {
        using var files = new ThemeTestFiles();
        Assert.Equal(StyledCellGrid.Font, Load(files, "\"cellGrid\": \"font\"").Definition!.Typography!.CellGrid);
        Assert.Equal(StyledCellGrid.Base, Load(files, "\"cellGrid\": \"base\"").Definition!.Typography!.CellGrid);
        Assert.Null(Load(files, "\"pixelScaling\": \"uniform\"").Definition!.Typography!.CellGrid);
        foreach (StyledTypography t in new[] { StyledTheme.Light.Typography, StyledTheme.Dark.Typography, StyledTypography.System })
            Assert.Equal(StyledCellGrid.Base, t.CellGrid);
        foreach (var entry in PackagedThemes.Catalog.Entries)
            if (entry.Theme is { } theme) Assert.Equal(StyledCellGrid.Base, theme.Typography.CellGrid);
        foreach (string json in Directory.EnumerateFiles(PackagedThemes.Directory, "theme.json", SearchOption.AllDirectories))
            Assert.DoesNotContain("cellGrid", File.ReadAllText(json));
    }

    [Theory]
    [InlineData("\"cellGrid\": \"Font\"")]
    [InlineData("\"cellGrid\": \"theme\"")]
    [InlineData("\"cellGrid\": 1")]
    [InlineData("\"cellGrid\": true")]
    public void An_invalid_value_is_an_error(string body)
    {
        using var files = new ThemeTestFiles();
        StyledThemeLoadResult result = Load(files, body);
        Assert.False(result.IsValid);
        Assert.Contains("cellGrid: expected one of base, font", Assert.Single(result.Errors));
    }

    [Fact]
    public void It_is_inherited_and_overridden()
    {
        using var files = new ThemeTestFiles();
        files.Theme("parent", ThemeTestFiles.Json("parent", extra: Typo("\"cellGrid\": \"font\"")));
        files.Theme("heir", ThemeTestFiles.Json("heir", "parent"));
        files.Theme("back", ThemeTestFiles.Json("back", "parent", Typo("\"cellGrid\": \"base\"")));
        StyledThemeCatalog catalog = StyledThemeCatalog.Discover(files.Root);
        Assert.Equal(StyledCellGrid.Font, catalog.Find("parent")!.Theme!.Typography.CellGrid);
        Assert.Equal(StyledCellGrid.Font, catalog.Find("heir")!.Theme!.Typography.CellGrid);
        Assert.Equal(StyledCellGrid.Base, catalog.Find("back")!.Theme!.Typography.CellGrid);
    }

    [Fact]
    public void The_document_edits_saves_and_resets_it()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("child", ThemeTestFiles.Json("child", "modern-dark"));
        string json = Path.Combine(folder, "theme.json");
        StyledThemeDocument document = StyledThemeDocument.Open(json);
        Assert.Contains("typography.cellGrid", StyledThemeDocument.PropertyKeys);
        Assert.False(document.SetProperty("typography.cellGrid", StyledThemeValue.FromChoice("cell"), out string? refused));
        Assert.Contains("expected one of base, font", refused);
        Assert.True(document.SetProperty("typography.cellGrid", StyledThemeValue.FromChoice("font"), out string? error), error);
        document.Save();
        using (JsonDocument saved = JsonDocument.Parse(File.ReadAllText(json)))
            Assert.Equal("font", saved.RootElement.GetProperty("typography").GetProperty("cellGrid").GetString());
        Assert.Equal(StyledCellGrid.Font, StyledThemeCatalog.Discover(files.Root).Find("child")!.Theme!.Typography.CellGrid);

        StyledThemeDocument again = StyledThemeDocument.Open(json);
        again.ResetProperty("typography.cellGrid");
        again.Save();
        Assert.DoesNotContain("cellGrid", File.ReadAllText(json));
    }

    [Fact]
    public void The_schema_lists_the_loader_values()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(PackagedThemes.SchemaPath));
        JsonElement cellGrid = doc.RootElement.GetProperty("properties").GetProperty("typography").GetProperty("properties").GetProperty("cellGrid");
        Assert.Equal(["base", "font"], cellGrid.GetProperty("enum").EnumerateArray().Select(v => v.GetString()!).ToArray());
        Assert.Contains("An embedded theme preview lays the theme's own cell out", cellGrid.GetProperty("description").GetString()); // TV20-R2c
    }

    [Fact]
    public void The_typography_identity_changes_but_UI_text_ignores_it()
    {
        StyledTypography a = StyledTypography.System;
        Assert.NotEqual(a, a with { CellGrid = StyledCellGrid.Font });
        Assert.Equal(a, (a with { CellGrid = StyledCellGrid.Font }) with { CellGrid = a.CellGrid });
    }

    // ── Which fonts may own the cell ────────────────────────────────────

    private sealed class Fonts : IDisposable
    {
        public readonly ThemeTestFiles Files = new();

        public string Tvf(PixelFont font, string? name = null)
        {
            string path = Path.Combine(Files.Root, name ?? $"cell{font.Width}x{font.Height}.tvf");
            File.WriteAllBytes(path, font.TvfBytes());
            return path;
        }

        public string Ttf(PixelFont font)
        {
            string path = Path.Combine(Files.Root, $"cell{font.Width}x{font.Height}.ttf");
            File.WriteAllBytes(path, font.TtfBytes());
            return path;
        }

        public void Dispose() => Files.Dispose();
    }

    private static StyledTheme Theme(string? cellFont, StyledCellGrid grid = StyledCellGrid.Font,
        StyledPixelScaling scaling = StyledPixelScaling.Fit, int? gridW = null, int? gridH = null) => StyledTheme.Light with
        {
            CellFace = cellFont == null ? null : new StyledCellFace(cellFont),
            Typography = StyledTheme.Light.Typography with
            {
                CellGrid = grid,
                PixelScaling = scaling,
                PixelGridWidth = gridW,
                PixelGridHeight = gridH,
            },
        };

    private static (int, string?) NoFaceCheck(byte[] bytes, int w, int h) => throw new InvalidOperationException("no check expected");

    [Fact]
    public void Base_themes_and_themes_without_a_cell_font_keep_the_base_cell()
    {
        var resolver = new SdlThemeGridResolver();
        Assert.Equal(SdlThemeGridChoice.Base, resolver.Resolve(null, 10, 20, NoFaceCheck));
        Assert.Equal(SdlThemeGridChoice.Base, resolver.Resolve(StyledTheme.Light, 10, 20, NoFaceCheck));
        Assert.Equal(SdlThemeGridChoice.Base, resolver.Resolve(Theme("x.tvf", StyledCellGrid.Base), 10, 20, NoFaceCheck));
        SdlThemeGridChoice none = resolver.Resolve(Theme(null), 10, 20, NoFaceCheck);
        Assert.Null(none.Grid);
        Assert.Contains("no cellFont", none.Reason);
    }

    [Theory]
    // native, base logical cell, scaling -> factors
    [InlineData(8, 10, 8, 10, 20, "Fit", 2, 2)]
    [InlineData(8, 16, 13, 10, 20, "Fit", 1, 1)]
    [InlineData(8, 16, 13, 16, 32, "Uniform", 2, 2)]
    [InlineData(8, 8, 7, 10, 20, "Fit", 3, 3)]          // 20 / 8 = 2.5: away from zero
    [InlineData(8, 8, 7, 10, 20, "Independent", 1, 3)]
    [InlineData(6, 6, 5, 12, 24, "Independent", 2, 4)]
    [InlineData(6, 6, 5, 12, 24, "Uniform", 4, 4)]
    public void A_bitmap_cell_font_owns_the_cell_at_the_nearest_whole_factors(int w, int h, int b, int refW, int refH,
        string scaling, int kx, int ky)
    {
        using var fonts = new Fonts();
        var resolver = new SdlThemeGridResolver();
        SdlThemeGridChoice choice = resolver.Resolve(Theme(fonts.Tvf(PixelFontFixture.Of(w, h, b)), scaling: Enum.Parse<StyledPixelScaling>(scaling)),
            refW, refH, NoFaceCheck);
        Assert.Null(choice.Reason);
        Assert.Equal(SdlBitmapGrid.Create(w, h, b, kx, ky), choice.Grid);
        Assert.StartsWith("tvf '", choice.Source);
    }

    /// <summary>The file of a font without its Unicode map.</summary>
    internal static byte[] Unmapped(TvfFont font) => font.Edit(b =>
    {
        foreach (int scalar in font.Unicode.Keys) b.UnmapUnicode(scalar);
    }).ToArray();

    [Fact]
    public void A_bitmap_cell_font_that_cannot_be_used_keeps_the_base_cell()
    {
        using var fonts = new Fonts();
        var resolver = new SdlThemeGridResolver();
        string broken = Path.Combine(fonts.Files.Root, "broken.tvf");
        File.WriteAllText(broken, "not a font");
        TvfFont font = PixelFontFixture.Tvf();
        string unmapped = Path.Combine(fonts.Files.Root, "unmapped.tvf");
        File.WriteAllBytes(unmapped, Unmapped(font));

        foreach ((string path, string reason) in new[]
                 {
                     (Path.Combine(fonts.Files.Root, "missing.tvf"), "was not found"),
                     (broken, "not a TVF file"),
                     (unmapped, "maps no Unicode character"),
                 })
        {
            SdlThemeGridChoice choice = resolver.Resolve(Theme(path), 10, 20, NoFaceCheck);
            Assert.Null(choice.Grid);
            Assert.Contains(reason, choice.Reason);
            Assert.Contains(Path.GetFileName(path), choice.Reason);
        }
    }

    [Fact]
    public void A_TrueType_cell_font_owns_the_cell_only_as_a_valid_pixel_face()
    {
        using var fonts = new Fonts();
        var resolver = new SdlThemeGridResolver();
        string ttf = fonts.Ttf(PixelFontFixture.Default);
        int checks = 0;
        (int, string?) Valid(byte[] bytes, int w, int h) { checks++; return (13, null); }
        (int, string?) Invalid(byte[] bytes, int w, int h) { checks++; return (0, "ascent plus descent is 18 rows, not 16"); }

        SdlThemeGridChoice fit = resolver.Resolve(Theme(ttf), 10, 20, Valid);
        Assert.Null(fit.Grid);
        Assert.Contains("only as a pixel face", fit.Reason);
        SdlThemeGridChoice undeclared = resolver.Resolve(Theme(ttf, scaling: StyledPixelScaling.Uniform), 10, 20, Valid);
        Assert.Contains("pixelGridWidth and pixelGridHeight", undeclared.Reason);
        Assert.Equal(0, checks);

        SdlThemeGridChoice face = resolver.Resolve(Theme(ttf, scaling: StyledPixelScaling.Uniform, gridW: 8, gridH: 16), 16, 32, Valid);
        Assert.Null(face.Reason);
        Assert.Equal(SdlBitmapGrid.Create(8, 16, 13, 2, 2), face.Grid);
        Assert.StartsWith("ttf-pixel '", face.Source);
        Assert.Equal(1, checks);
        // The same content again: answered from the cache.
        Assert.Equal(face, resolver.Resolve(Theme(ttf, scaling: StyledPixelScaling.Uniform, gridW: 8, gridH: 16), 16, 32, Invalid));
        Assert.Equal((1, 1), (checks, resolver.FaceChecks));

        SdlThemeGridChoice wrong = resolver.Resolve(Theme(ttf, scaling: StyledPixelScaling.Independent, gridW: 8, gridH: 18), 16, 32, Invalid);
        Assert.Null(wrong.Grid);
        Assert.Contains("no pixel face of 8x18", wrong.Reason);
        Assert.Contains("18 rows", wrong.Reason);
    }

    [Fact]
    public void Results_are_kept_per_content_and_a_changed_file_is_read_again()
    {
        using var fonts = new Fonts();
        var resolver = new SdlThemeGridResolver();
        string path = fonts.Tvf(PixelFontFixture.Of(8, 10, 8), "cell.tvf");
        for (int i = 0; i < 3; i++) Assert.Equal(SdlBitmapGrid.Create(8, 10, 8, 2, 2), resolver.Resolve(Theme(path), 16, 20, NoFaceCheck).Grid);
        Assert.Equal(1, resolver.BitmapReads);
        File.WriteAllBytes(path, PixelFontFixture.Of(8, 8, 7).TvfBytes());
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(SdlBitmapGrid.Create(8, 8, 7, 3, 3), resolver.Resolve(Theme(path), 16, 20, NoFaceCheck).Grid); // 20 / 8, away from zero
        Assert.Equal(2, resolver.BitmapReads);

        // A timed-out face check is not remembered.
        string ttf = fonts.Ttf(PixelFontFixture.Default);
        StyledTheme theme = Theme(ttf, scaling: StyledPixelScaling.Uniform, gridW: 8, gridH: 16);
        Assert.Contains("timed out", resolver.Resolve(theme, 16, 32, (_, _, _) => (0, "the pixel face check timed out")).Reason);
        Assert.Null(resolver.Resolve(theme, 16, 32, (_, _, _) => (13, null)).Reason);
        Assert.Equal(2, resolver.FaceChecks);
    }

    // ── The renderer's cell for a theme grid ────────────────────────────

    [MonospaceFontFact]
    public void The_renderer_draws_a_theme_grid_cell_and_switches_back_exactly()
    {
        using var r = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions(), new SdlBaseFontOptions(null, 20), FontFitMode.Condense);
        r.LoadFontForTesting(1f);
        SdlCellMetrics baseMetrics = r.Metrics;
        int baseBaseline = r.CellTextBaseline;
        byte[]? baseA = r.GetAlpha(r.CreateKey('A', GlyphPhase.Zero))?.ToArray();
        (int bw, int bh) = r.BaseLogicalCell;
        Assert.Equal((bw, bh), (baseMetrics.LogicalWidth, baseMetrics.LogicalHeight));

        SdlBitmapGrid grid = SdlBitmapGrid.Nearest(8, 10, 8, bw, bh, independent: false);
        Assert.Equal(grid.Metrics(1f), r.RequestGrid(grid));
        Assert.Equal(grid, r.RequestedGrid);
        Assert.Equal(baseMetrics, r.Metrics);           // nothing changes before a frame is drawn with it
        r.LoadFontForTesting(1f, grid);
        Assert.Equal(grid.Metrics(1f), r.Metrics);
        Assert.Equal(grid.PixelBaseline(1f), r.CellTextBaseline);
        Assert.Equal(grid, r.ActiveGridForTesting);
        byte[]? a = r.GetAlpha(r.CreateKey('A', GlyphPhase.Zero));
        Assert.Equal(r.CellWidth * r.CellHeight, a!.Length);   // the outline face, fitted into the font's cell
        Assert.Contains(a, p => p != 0);
        Assert.Equal(grid.Metrics(2f), r.MetricsFor(2f, grid));

        Assert.Equal(baseMetrics, r.RequestGrid(null));
        r.LoadFontForTesting(1f, null);
        Assert.Equal(baseMetrics, r.Metrics);
        Assert.Equal(baseBaseline, r.CellTextBaseline);
        Assert.Equal(baseA, r.GetAlpha(r.CreateKey('A', GlyphPhase.Zero)));
    }

    // ── The driver's layout transaction ─────────────────────────────────

    private static void Set(object target, string field, object? value) =>
        target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    private sealed class Scope : IDisposable
    {
        private readonly IDriver? _savedDriver = TDisplay.driver;
        private readonly ushort _width = TScreen.ScreenWidth, _height = TScreen.ScreenHeight;
        private readonly ScreenBuffer? _buffer = TScreen.ScreenBuffer;
        public readonly Fonts Fonts = new();
        public readonly SDLGpuDriver Driver = new();
        public readonly SDLGpuRenderer Renderer;
        public readonly SdlCellMetrics BaseMetrics;

        public Scope(bool styledAvailable = true, string? baseFont = null)
        {
            Renderer = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions(), new SdlBaseFontOptions(baseFont, 20), FontFitMode.Condense)
            {
                StyledAvailableForTesting = styledAvailable,
                OutlineFontPathForTesting = baseFont == null ? null : "",
            };
            Renderer.LoadFontForTesting(1f);
            BaseMetrics = Renderer.Metrics;
            Set(Driver, "_gpuRenderer", Renderer);
            // A 960 x 640 drawable at 1x.
            Driver.AttachForTest(BaseMetrics, SdlDisplayScale.Create(960, 640, 960, 640, 1f),
                (ushort)(960 / BaseMetrics.PixelWidth), (ushort)(640 / BaseMetrics.PixelHeight));
        }

        public (ushort, ushort) Grid => (TScreen.ScreenWidth, TScreen.ScreenHeight);

        public void Dispose()
        {
            Driver.SetStyledTheme(null);
            Renderer.Dispose();
            Fonts.Dispose();
            TDisplay.driver = _savedDriver;
            (TScreen.ScreenWidth, TScreen.ScreenHeight, TScreen.ScreenBuffer) = (_width, _height, _buffer);
        }
    }

    [MonospaceFontFact]
    public void A_font_grid_changes_the_layout_and_the_window_keeps_its_size()
    {
        using var scope = new Scope();
        SDLGpuDriver d = scope.Driver;
        string tvf = scope.Fonts.Tvf(PixelFontFixture.Of(8, 10, 8));
        (int bw, int bh) = scope.Renderer.BaseLogicalCell;
        SdlBitmapGrid expected = SdlBitmapGrid.Nearest(8, 10, 8, bw, bh, independent: false);

        d.SetStyledTheme(Theme(tvf));
        Assert.Null(d.GridFallbackReason);
        Assert.Equal(expected, d.GridChoice.Grid);
        Assert.Equal(expected, scope.Renderer.RequestedGrid);
        Assert.Equal(expected.Metrics(1f), d.CellMetrics);
        Assert.Equal(((ushort)(960 / expected.LogicalWidth), (ushort)(640 / expected.LogicalHeight)), scope.Grid);
        Assert.Equal((960, 640), (d.DisplayScale.PixelWidth, d.DisplayScale.PixelHeight));
        Assert.Equal(1, d.GridChanges);

        // The pointer maps through the new cell at once.
        Assert.Equal(new TPoint { x = 3, y = 2 },
            d.WindowToCellForTest(3 * expected.LogicalWidth + 1, 2 * expected.LogicalHeight + 1));

        // A colour-only change of the same theme touches nothing.
        d.SetStyledTheme(Theme(tvf) with { Accent = 0xFF0000FF, Desktop = 0x102030FF });
        Assert.Equal(1, d.GridChanges);

        // Density: the theme grid stays, at whole device-pixel factors.
        d.ApplyDisplayScale(SdlDisplayScale.Create(960, 640, 1920, 1280, 2f));
        Assert.Equal(expected.Metrics(2f), d.CellMetrics);
        Assert.Equal(((ushort)(1920 / (8 * expected.PixelFactors(2f).X)), (ushort)(1280 / (10 * expected.PixelFactors(2f).Y))), scope.Grid);
        d.ApplyDisplayScale(SdlDisplayScale.Create(960, 640, 960, 640, 1f));

        // Back to a base theme, and off: the base cell exactly.
        d.SetStyledTheme(StyledTheme.Light);
        Assert.Equal(scope.BaseMetrics, d.CellMetrics);
        Assert.Null(scope.Renderer.RequestedGrid);
        Assert.Equal(((ushort)(960 / scope.BaseMetrics.PixelWidth), (ushort)(640 / scope.BaseMetrics.PixelHeight)), scope.Grid);
        d.SetStyledTheme(Theme(tvf));
        Assert.Equal(expected.Metrics(1f), d.CellMetrics);
        d.SetStyledTheme(null);
        Assert.Equal(scope.BaseMetrics, d.CellMetrics);
        Assert.Equal(4, d.GridChanges);
        Assert.Equal(1, d.GridResolverForTesting.BitmapReads);
    }

    [MonospaceFontFact]
    public void Without_a_working_styled_presentation_the_base_cell_is_kept_with_the_reason()
    {
        using var scope = new Scope(styledAvailable: false);
        scope.Driver.SetStyledTheme(Theme(scope.Fonts.Tvf(PixelFontFixture.Default)));
        Assert.Equal(scope.BaseMetrics, scope.Driver.CellMetrics);
        Assert.Contains("styled presentation is unavailable", scope.Driver.GridFallbackReason);
        Assert.Equal(0, scope.Driver.GridChanges);
    }

    [MonospaceFontFact]
    public void An_ineligible_cell_font_keeps_the_base_cell_with_the_reason()
    {
        using var scope = new Scope();
        scope.Driver.SetStyledTheme(Theme(scope.Fonts.Ttf(PixelFontFixture.Default)));
        Assert.Equal(scope.BaseMetrics, scope.Driver.CellMetrics);
        Assert.Contains("only as a pixel face", scope.Driver.GridFallbackReason);
        scope.Driver.SetStyledTheme(StyledTheme.Light);
        Assert.Null(scope.Driver.GridFallbackReason);
    }

    [MonospaceFontFact]
    public void A_TrueType_pixel_face_owns_the_cell_after_its_check()
    {
        using var scope = new Scope();
        string ttf = scope.Fonts.Ttf(PixelFontFixture.Of(8, 8, 7));
        scope.Driver.SetStyledTheme(Theme(ttf, scaling: StyledPixelScaling.Uniform, gridW: 8, gridH: 8));
        (int bw, int bh) = scope.Renderer.BaseLogicalCell;
        Assert.Null(scope.Driver.GridFallbackReason);
        Assert.Equal(SdlBitmapGrid.Nearest(8, 8, 7, bw, bh, independent: false), scope.Driver.GridChoice.Grid);
        Assert.StartsWith("ttf-pixel", scope.Driver.GridChoice.Source);
    }

    [Fact]
    public void A_bitmap_base_font_is_the_reference_of_a_theme_grid()
    {
        using var fonts = new Fonts();
        string baseTvf = fonts.Tvf(PixelFontFixture.Of(8, 8, 7), "base.tvf");
        using var r = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions(), new SdlBaseFontOptions(baseTvf, 20), FontFitMode.Condense)
        {
            OutlineFontPathForTesting = "",
        };
        r.LoadFontForTesting(1f);
        Assert.Equal((24, 24), r.BaseLogicalCell);       // 8x8 at 3x
        SdlBitmapGrid grid = SdlBitmapGrid.Nearest(8, 16, 13, 24, 24, independent: false);
        Assert.Equal(SdlBitmapGrid.Create(8, 16, 13, 2, 2), grid);
        r.LoadFontForTesting(1f, grid);
        Assert.Equal((16, 32), (r.CellWidth, r.CellHeight));
        // The base bitmap font still draws in the theme's cell, at its own whole factor.
        byte[] mask = r.GetAlpha(r.CreateKey('A', GlyphPhase.Zero))!;
        Assert.Equal(16 * 32, mask.Length);
        Assert.Contains(mask, p => p != 0);
    }
}
