using System.Diagnostics;
using System.Globalization;
using System.Text;
using TSharpVision.Config;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>Runs only with <c>TSV_R1E3_MEASURE_DIR</c> set to a folder: the performance table of TV20-R1e.3.</summary>
public sealed class MeasureR1e3FactAttribute : FactAttribute
{
    public const string EnvironmentVariable = "TSV_R1E3_MEASURE_DIR";

    public MeasureR1e3FactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(EnvironmentVariable)))
            Skip = $"Measurement for the TV20-R1e.3 report: set {EnvironmentVariable} to an output folder.";
        else if (SdlFontLocator.ProbeFontPath() == null)
            Skip = "No monospace TrueType font is installed.";
    }
}

/// <summary>
/// TV20-R1e.3 measurements (not assertions): the cost of a font build for the TrueType and bitmap base fonts and for
/// a theme-owned grid, of a cached and an uncached grid resolution, and of rasterising the printable ASCII glyphs.
/// Median of repeated runs on the CPU side of the renderer (no GPU device), written as CSV for the verification report.
/// </summary>
[Collection("SDL initialization")]
public sealed class BaseFontR1e3Measurements
{
    private static double Median(List<double> v)
    {
        v.Sort();
        return v[v.Count / 2];
    }

    private static double Time(int runs, Action work)
    {
        work();
        var samples = new List<double>(runs);
        for (int i = 0; i < runs; i++)
        {
            long t0 = Stopwatch.GetTimestamp();
            work();
            samples.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        }
        return Median(samples);
    }

    [MeasureR1e3Fact]
    public void Font_builds_grid_resolution_and_glyph_rasterisation()
    {
        string dir = Path.Combine(Path.GetTempPath(), "tsv-r1e3-measure-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var rows = new StringBuilder("case,median_ms,runs\n");
        void Row(string name, double ms, int runs) =>
            rows.Append(CultureInfo.InvariantCulture, $"{name},{ms:0.###},{runs}\n");
        try
        {
            string Tvf(int w, int h, int b)
            {
                string path = Path.Combine(dir, $"base{w}x{h}.tvf");
                File.WriteAllBytes(path, PixelFontFixture.Of(w, h, b).TvfBytes());
                return path;
            }

            string[] ascii = Enumerable.Range(0x20, 0x5F).Select(c => ((char)c).ToString()).ToArray();
            foreach ((string name, string? font) in new[]
                     {
                         ("truetype-base", (string?)null), ("tvf-base-8x8", Tvf(8, 8, 7)),
                         ("tvf-base-8x10", Tvf(8, 10, 8)), ("tvf-base-8x16", Tvf(8, 16, 13)),
                     })
            {
                foreach (float density in new[] { 1f, 1.25f, 2f })
                {
                    using var r = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions(), new SdlBaseFontOptions(font, 20), FontFitMode.Condense);
                    Row($"{name} font build @{density}", Time(15, () => r.LoadFontForTesting(density)), 15);
                    Row($"{name} rasterise ASCII @{density}", Time(15, () =>
                    {
                        r.LoadFontForTesting(density);
                        foreach (string s in ascii) _ = r.GetAlpha(r.CreateKey(s[0], GlyphPhase.Zero));
                    }) - Time(15, () => r.LoadFontForTesting(density)), 15);
                }
            }

            using (var r = new SDLGpuRenderer(IntPtr.Zero, new SDLGpuOptions(), new SdlBaseFontOptions(null, 20), FontFitMode.Condense))
            {
                r.LoadFontForTesting(1f);
                (int bw, int bh) = r.BaseLogicalCell;
                SdlBitmapGrid grid = SdlBitmapGrid.Nearest(8, 10, 8, bw, bh, independent: false);
                Row("theme grid switch (font build, base -> 8x10 grid -> base)", Time(15, () =>
                {
                    r.LoadFontForTesting(1f, grid);
                    r.LoadFontForTesting(1f, null);
                }) / 2, 15);

                string cell = Tvf(8, 10, 8);
                StyledTheme theme = StyledTheme.Light with
                {
                    CellFace = new StyledCellFace(cell),
                    Typography = StyledTheme.Light.Typography with { CellGrid = StyledCellGrid.Font },
                };
                var cached = new SdlThemeGridResolver();
                Row("grid resolution, cached", Time(200, () => cached.Resolve(theme, bw, bh, (_, _, _) => (0, null))), 200);
                Row("grid resolution, uncached TVF read", Time(30, () =>
                    new SdlThemeGridResolver().Resolve(theme, bw, bh, (_, _, _) => (0, null))), 30);
            }

            string outDir = Environment.GetEnvironmentVariable(MeasureR1e3FactAttribute.EnvironmentVariable)!;
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "performance.csv"), rows.ToString());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
