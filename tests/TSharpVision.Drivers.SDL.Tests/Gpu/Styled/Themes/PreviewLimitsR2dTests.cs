using System.Security.Cryptography;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Themes;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R2d, device-free: the surface size policy, the pixel of an event across a change of the host cell, which
/// renderer findings a static finding silences, and what an edit costs with large fonts. The renderer's side of the
/// limits is in <see cref="PreviewLimitsR2dNativeTests"/>.
/// </summary>
[Collection("SDL initialization")]
public sealed class PreviewLimitsR2dTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static SdlCellMetrics Cell(int w, int h) => SdlCellMetrics.ForDensity(w, h, 1f);

    private static PreviewGeometry View(int columns, int rows, int cw = 10, int ch = 20) =>
        PreviewGeometry.Compute(columns, rows, Cell(cw, ch), Cell(cw, ch), null, null);

    // ── Resource limits ──────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(768, 216, true)]    // 7680x4320: the whole of an 8K screen
    [InlineData(819, 216, true)]    // 8190x4320
    [InlineData(1638, 115, true)]   // 16380x2300: wide and low
    [InlineData(820, 231, false)]   // 8200x4620
    [InlineData(1638, 819, false)]  // both sides within the side limit: 1 GiB
    [InlineData(5000, 5000, false)] // clamped to 16384x16384 first
    [InlineData(1, 1, true)]
    [InlineData(0, 0, true)]
    public void The_surface_area_is_bounded_and_the_refusal_says_so(int columns, int rows, bool allowed)
    {
        PreviewGeometry g = View(columns, rows);
        Assert.Equal(allowed, (long)g.Width * g.Height <= PreviewGeometry.MaxSurfaceArea);
        if (allowed)
        {
            Assert.Null(g.SurfaceProblem);
            return;
        }
        Assert.Contains($"{g.Width}x{g.Height} px", g.SurfaceProblem);
        PreviewTypographyReport report = PreviewTypographyReport.Build(StyledTheme.Light, g, PreviewGridDecision.Base, "base", null, null, null, null);
        Assert.Contains(report.Lines, l => l.Contains("Surface: refused", StringComparison.Ordinal));
    }

    [Fact]
    public void The_limit_is_144_MiB_a_surface()
    {
        Assert.Equal(144L << 20, PreviewGeometry.MaxSurfaceArea * 4);
        Assert.True(PreviewGeometry.MaxSurfaceArea >= 7680L * 4320);
        // Exactly the limit is drawn, one row more is not.
        Assert.Null(View(8192, 4608, 1, 1).SurfaceProblem);
        Assert.NotNull(View(8192, 4609, 1, 1).SurfaceProblem);
    }

    // ── Findings: silenced only by the same cause ────────────────────────────────────────────────────────────────

    private const string Incomplete = "the pixel grid is incomplete (pixelGridWidth without pixelGridHeight)";

    private static StyledTheme Themed(Func<StyledTypography, StyledTypography> typography, string? cellFace) => StyledTheme.Light with
    {
        Typography = typography(StyledTheme.Light.Typography),
        CellFace = cellFace == null ? null : new StyledCellFace(cellFace),
    };

    private static List<PreviewFinding> Fallback(StyledTheme theme, string role, string why)
    {
        var findings = new List<PreviewFinding>();
        PreviewTypographyReport.AddPixelFallback(findings, StyledTypographyDiagnostics.Check(theme, "", _ => null), theme.Typography, role, "font", why);
        return findings;
    }

    [Fact]
    public void A_static_pixel_finding_silences_only_its_own_roles_and_cause()
    {
        // TW02 names cellFont only: the UI font is a .tvf.
        StyledTheme incomplete = Themed(y => y with { RegularPath = "C:/f/ui.tvf", PixelScaling = StyledPixelScaling.Uniform, PixelGridWidth = 8 }, "C:/f/cell.ttf");
        StyledTypographyDiagnostic tw02 = Assert.Single(StyledTypographyDiagnostics.Check(incomplete, "", _ => null), d => d.Rule == "TW02");
        Assert.Equal(["cellFont"], tw02.Roles);
        string policy = SdlPixelPolicy.Of(incomplete.Typography).TrueTypeProblem!;
        Assert.Empty(Fallback(incomplete, "cellFont", policy));
        Assert.Equal("RW01", Assert.Single(Fallback(incomplete, "uiFont", policy)).Rule);
        // What the check of the font itself found is another cause.
        Assert.Equal("RW01", Assert.Single(Fallback(incomplete, "cellFont", "the outlines are not on the declared grid")).Rule);

        // A complete grid has no static finding that explains anything.
        StyledTheme whole = Themed(y => y with { RegularPath = "C:/f/ui.ttf", PixelScaling = StyledPixelScaling.Uniform, PixelGridWidth = 8, PixelGridHeight = 16 }, "C:/f/cell.ttf");
        Assert.Contains("(uiFont)", Assert.Single(Fallback(whole, "uiFont", "the outlines are not on the declared grid")).Text);
        Assert.Contains("(cellFont)", Assert.Single(Fallback(whole, "cellFont", "the outlines are not on the declared grid")).Text);

        // RW05 is never silenced.
        Assert.Equal("RW05", Assert.Single(Fallback(incomplete, "cellFont", "the native 40x40 cell does not fit")).Rule);
    }

    [Fact]
    public void A_refused_grid_is_silenced_by_its_own_cause_before_and_after_the_first_picture()
    {
        PreviewGeometry host = View(60, 30);
        string policy = $"the TrueType cellFont 'cell.ttf' {SdlThemeGridResolver.NoPixelFaceDeclared}: set the pixel grid";
        var byPolicy = new PreviewGridDecision(null, PreviewGridState.Refused, policy, "base");
        var byFile = new PreviewGridDecision(null, PreviewGridState.Refused, "the cellFont 'cell.ttf' cannot be read", "base");
        var pending = new PreviewGridDecision(null, PreviewGridState.Pending, SdlThemeGridResolver.PendingProblem, "base");
        // TW06: a TrueType cell font without any pixel policy.
        StyledTheme theme = Themed(y => y with { CellGrid = StyledCellGrid.Font }, "C:/f/cell.ttf");
        Assert.Contains(StyledTypographyDiagnostics.Check(theme, "", _ => null), d => d.Rule == "TW06");

        foreach ((PreviewGridDecision decision, bool reported) in new[] { (byPolicy, false), (byFile, true), (pending, true) })
        {
            Assert.Equal(reported, PreviewTypographyReport.DecisionFindings(decision, theme).Any(f => f.Rule == "RW02"));
            Assert.Equal(reported, PreviewTypographyReport.Build(theme, host, decision, "base", null, null, null, null).Findings.Any(f => f.Rule == "RW02"));
        }

        // TW05, before the first picture.
        StyledTheme noFont = Themed(y => y with { CellGrid = StyledCellGrid.Font }, null);
        Assert.Empty(PreviewTypographyReport.DecisionFindings(new PreviewGridDecision(null, PreviewGridState.Refused, "no cellFont", "base"), noFont));
    }

    // ── What an edit costs ───────────────────────────────────────────────────────────────────────────────────────

    // A TrueType file with the required tables, padded: the loader checks the table directory only.
    private static byte[] LargeFont(int megabytes, byte seed)
    {
        byte[] small = PixelFontFixture.Default.TtfBytes();
        var bytes = new byte[megabytes << 20];
        small.CopyTo(bytes, 0);
        bytes.AsSpan(small.Length).Fill(seed);
        return bytes;
    }

    [Fact]
    public void An_edit_with_large_fonts_does_not_buffer_them_and_still_sees_a_replaced_file()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("brand", ThemeTestFiles.Json("brand",
            extra: """ "typography": { "uiFont": "ui.ttf", "cellFont": "cell.ttf" } """));
        string ui = Path.Combine(folder, "ui.ttf");
        File.WriteAllBytes(ui, LargeFont(8, 1));
        File.WriteAllBytes(Path.Combine(folder, "cell.ttf"), LargeFont(8, 2));
        var document = StyledThemeDocument.Open(Path.Combine(folder, "theme.json"));
        StyledThemeSnapshot first = document.CreateSnapshot();

        long allocated = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        const int edits = 20;
        for (int i = 0; i < edits; i++)
        {
            Assert.True(document.SetColor("colors.accent", $"#{i * 9:X2}4060"));
            long before = GC.GetAllocatedBytesForCurrentThread();
            StyledThemeSnapshot next = document.CreateSnapshot();
            allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(first.Theme.CellFace, next.Theme.CellFace); // the same content, the same fonts
            Assert.Equal(first.Theme.Typography, next.Theme.Typography);
        }
        output.WriteLine($"colour edit + snapshot, 2 fonts of 8 MiB: {clock.Elapsed.TotalMilliseconds / edits:0.0} ms, {allocated / edits / 1024} KiB allocated in the snapshot");
        Assert.True(allocated / edits < 2 << 20, $"{allocated / edits} B in one snapshot");

        // Replaced by a file of the same length and time.
        DateTime written = File.GetLastWriteTimeUtc(ui);
        byte[] other = LargeFont(8, 3);
        File.WriteAllBytes(ui, other);
        File.SetLastWriteTimeUtc(ui, written);
        StyledThemeSnapshot replaced = document.CreateSnapshot();
        Assert.NotEqual(first.Theme.Typography, replaced.Theme.Typography);
        Assert.Equal(SHA256.HashData(other), SHA256.HashData(replaced.Fonts[replaced.Theme.Typography.RegularPath!]));
    }

    [Fact]
    public void Fonts_that_were_only_tried_are_not_kept_for_ever()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("brand", ThemeTestFiles.Json("brand"));
        for (int i = 0; i < 8; i++) File.WriteAllBytes(Path.Combine(folder, $"f{i}.ttf"), LargeFont(8, (byte)(i + 1)));
        var document = StyledThemeDocument.Open(Path.Combine(folder, "theme.json"));
        for (int i = 0; i < 8; i++)
        {
            Assert.True(document.SetProperty("typography.uiFont", StyledThemeValue.FromFonts([$"f{i}.ttf"]), out string? error), error);
            StyledThemeSnapshot tried = document.CreateSnapshot();
            Assert.Equal((byte)(i + 1), tried.Fonts[tried.Theme.Typography.RegularPath!][^1]);
            Assert.True(document.HeldFontBytes <= 48L << 20, $"{document.HeldFontBytes >> 20} MiB held after {i + 1} fonts");
        }
        // One that was dropped comes back with the same identity.
        document.Undo();
        StyledThemeSnapshot back = document.CreateSnapshot();
        Assert.Equal(7, back.Fonts[back.Theme.Typography.RegularPath!][^1]);
    }
}
