using System.Globalization;
using System.Text;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>Runs only with <c>TSV_R1E2_MEASURE_DIR</c> set to a folder: the report tables of TV20-R1e.2.</summary>
public sealed class MeasureFactAttribute : FactAttribute
{
    public const string EnvironmentVariable = "TSV_R1E2_MEASURE_DIR";

    public MeasureFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(EnvironmentVariable)))
            Skip = $"Measurement for the TV20-R1e.2 report: set {EnvironmentVariable} to an output folder.";
    }
}

/// <summary>
/// TV20-R1e.2 measurements (not assertions): the geometry that the current code gives the project-authored pixel fonts
/// at the representative sizes, densities and policies, written as CSV for the analysis report. Observed values only.
/// </summary>
[Collection("SDL initialization")]
public sealed class FontMetricsR1e2Measurements
{
    private static readonly (int W, int H, int B)[] Natives = [(6, 6, 5), (8, 8, 7), (8, 10, 8), (8, 16, 13)];
    private static readonly int[] Sizes = [13, 20, 26, 40, 60];
    private static readonly float[] Densities = [1f, 1.25f, 1.5f, 2f];

    private static string Out => Environment.GetEnvironmentVariable(MeasureFactAttribute.EnvironmentVariable)!;

    private static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    // One CSV field, quoted, with its own quotes doubled.
    private static string Q(string v) => "\"" + v.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static byte[]? Mask(IGpuGlyphSource source, char ch) => source.GetAlpha(source.CreateKey(ch, GlyphPhase.Zero));

    // The box of ink in a cell mask, and how many pixels are neither empty nor full.
    private static (int X0, int Y0, int X1, int Y1, int Partial) Ink(byte[] mask, int width)
    {
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1, partial = 0;
        for (int i = 0; i < mask.Length; i++)
        {
            if (mask[i] == 0) continue;
            if (mask[i] != 255) partial++;
            int x = i % width, y = i / width;
            (x0, x1, y0, y1) = (Math.Min(x0, x), Math.Max(x1, x), Math.Min(y0, y), Math.Max(y1, y));
        }
        return (x0, y0, x1 + 1, y1 + 1, partial);
    }

    [MeasureFact]
    public void Cell_geometry()
    {
        var csv = new StringBuilder("format,native,baselineRows,ptSize,density,cellW,cellH,cellBaseline,policy,glyphW,glyphH,scaleX,scaleY,glyphLeft,glyphTop,glyphBaseline,markerInkTop,markerInkBottom,partialPixels,effective,detail\n");
        foreach (float density in Densities)
            foreach (int size in Sizes)
            {
                if (density != 1f && size != 20) continue;
                using var renderer = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions(), null, size);
                renderer.LoadFontForTesting(density);
                int cw = renderer.CellWidth, ch = renderer.CellHeight, baseline = renderer.GlyphsForTesting!.TextBaseline;
                foreach ((int w, int h, int b) in Natives)
                {
                    PixelFont font = PixelFontFixture.Of(w, h, b);
                    foreach (StyledPixelScaling policy in Enum.GetValues<StyledPixelScaling>())
                    {
                        var pixels = new SdlPixelPolicy(policy, w, h);
                        // TVF
                        var tvf = new SdlTvfCellGlyphs(font.Tvf(), renderer, cw, ch, baseline, StyledGraphicGlyphs.BuiltIn, pixels);
                        Row("tvf", tvf.PixelFit, Mask(tvf, '0')!);
                        // TrueType
                        using var ttf = new SdlThemeCellGlyphs(font.TtfBytes(), renderer, renderer.GlyphsForTesting!,
                            StyledTextRendering.Crisp, StyledGraphicGlyphs.BuiltIn, pixels);
                        Row("ttf", ttf.PixelFit, Mask(ttf, '0')!, $"legacyPt={F(ttf.PointSize)} dpiX={ttf.HorizontalDpi}");

                        void Row(string format, SdlPixelFit fit, byte[] mask, string extra = "")
                        {
                            (int x0, int y0, int x1, int y1, int partial) = Ink(mask, cw);
                            // The marker column of the fixture (column W-1, rows 1..H-2): its ink rows show the vertical scale.
                            csv.Append(CultureInfo.InvariantCulture,
                                $"{format},{w}x{h},{b},{size},{F(density)},{cw},{ch},{baseline},{policy},{fit.Width},{fit.Height},{F(fit.ScaleX)},{F(fit.ScaleY)},{fit.Left},{fit.Top},{fit.Baseline},{y0},{y1},{partial},{fit.Effective},{Q(fit.Describe() + " " + extra)}\n");
                        }
                    }
                }
            }
        File.WriteAllText(Path.Combine(Out, "cell-geometry.csv"), csv.ToString());
    }

    [MeasureFact]
    public void Ui_text_geometry()
    {
        var csv = new StringBuilder("format,native,ptSize,density,cellW,cellH,sizeScale,policy,boldSynthesis,lineHeight,baseline,capTop,advance,markerRows,scaleX,scaleY,pointSize,semiboldDiffers,detail\n");
        string monoPath = SdlFontLocator.ProbeFontPath()!;
        foreach (float density in Densities)
            foreach (int size in Sizes)
            {
                if (density != 1f && size != 20) continue;
                using var renderer = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions(), null, size);
                renderer.LoadFontForTesting(density);
                int cw = renderer.CellWidth, ch = renderer.CellHeight;
                float basePt = renderer.GlyphsForTesting!.UniformPointSize;
                foreach ((int w, int h, int b) in Natives)
                {
                    PixelFont font = PixelFontFixture.Of(w, h, b);
                    var fonts = new Dictionary<string, byte[]> { ["fixture.tvf"] = font.TvfBytes(), ["fixture.ttf"] = font.TtfBytes() };
                    foreach (float scale in new[] { 1f, 0.8f })
                        foreach (StyledPixelScaling policy in Enum.GetValues<StyledPixelScaling>())
                            foreach (StyledBoldSynthesis bold in Enum.GetValues<StyledBoldSynthesis>())
                                foreach (string file in new[] { "fixture.tvf", "fixture.ttf" })
                                {
                                    using var text = new SdlUiTextRasterizer(file, null, monoPath, basePt * scale, ch,
                                        [], StyledTextRendering.Crisp, null, StyledTitleWeight.Regular, themeFontCellWidth: cw,
                                        memoryFonts: fonts, sizeScale: scale, pixels: new SdlPixelPolicy(policy, w, h), boldSynthesis: bold);
                                    StyledTextRaster run = text.RasterizeText("0000000000", StyledFontWeight.Regular, 0, -1, 0)!;
                                    StyledTextRaster semi = text.RasterizeText("0000000000", StyledFontWeight.Semibold, 0, -1, 0)!;
                                    int advance = run.Width / 10;
                                    int markerRows = MarkerRows(run, w);
                                    // The fit's own factors in pixel mode; otherwise the marker's rows over its source rows.
                                    float sx = text.RegularPixelFit is { } fit ? fit.ScaleX : (float)advance / w;
                                    float sy = text.RegularPixelFit is { } fy ? fy.ScaleY : (float)markerRows / (w == 8 && h == 16 && b == 13 ? 10 : h - 2);
                                    csv.Append(CultureInfo.InvariantCulture,
                                        $"{(file.EndsWith(".tvf") ? "tvf" : "ttf")},{w}x{h},{size},{F(density)},{cw},{ch},{F(scale)},{policy},{bold},{text.TextLineHeight},{text.TextBaseline},{text.TextCapTop},{advance},{markerRows},{F(sx)},{F(sy)},{(text.RegularPixelFit is null ? F(text.PointSize) : "n/a")},{!run.Rgba.AsSpan().SequenceEqual(semi.Rgba)},{Q(text.Describe())}\n");
                                }
                }
            }
        File.WriteAllText(Path.Combine(Out, "ui-geometry.csv"), csv.ToString());
    }

    // The longest vertical run of ink in the first glyph's marker column (the rightmost inked column of the advance).
    private static int MarkerRows(StyledTextRaster run, int nativeWidth)
    {
        int advance = run.Width / 10, best = 0;
        for (int x = 0; x < advance; x++)
        {
            int current = 0;
            for (int y = 0; y < run.Height; y++)
            {
                if (run.Rgba[(y * run.Width + x) * 4 + 3] >= 128) best = Math.Max(best, ++current);
                else current = 0;
            }
        }
        return best;
    }
}
