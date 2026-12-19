using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.Tests;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R2c, device-free: the preview's own geometry, the report's findings and their deduplication, and the designer's
/// use of them (layout in the preview's cells, Ctrl+T, Validation entries that are no edit). The pixels are in <see
/// cref="PreviewGeometryR2cNativeTests"/>.
/// </summary>
[Collection("SDL initialization")]
public sealed class PreviewGeometryR2cTests
{
    private static SdlCellMetrics Cell(int w, int h) => SdlCellMetrics.ForDensity(w, h, 1f);

    // ── Geometry ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_host_cell_gives_the_hosts_layout()
    {
        PreviewGeometry g = PreviewGeometry.Compute(60, 30, Cell(10, 20), Cell(10, 20), null, null);
        Assert.Equal((600, 600, 60, 30, 0, 0), (g.Width, g.Height, g.Columns, g.Rows, g.MarginX, g.MarginY));
        Assert.True(g.SameCellAsHost);
        Assert.False(g.IsEmpty);
    }

    [Theory]
    [InlineData(16, 32, 37, 18, 8, 24)]   // larger: fewer whole cells, a margin right and below
    [InlineData(6, 12, 100, 50, 0, 0)]    // smaller: more cells
    [InlineData(7, 9, 85, 66, 5, 6)]      // odd sizes
    [InlineData(20, 40, 30, 15, 0, 0)]    // twice the host
    public void A_cell_of_its_own_lays_out_whole_cells_anchored_top_left(int pw, int ph, int columns, int rows, int mx, int my)
    {
        PreviewGeometry g = PreviewGeometry.Compute(60, 30, Cell(10, 20), Cell(pw, ph), null, null);
        Assert.Equal((600, 600), (g.Width, g.Height));
        Assert.Equal((columns, rows, mx, my), (g.Columns, g.Rows, g.MarginX, g.MarginY));
        Assert.Equal(g.Width, g.Columns * pw + g.MarginX);
        Assert.False(g.SameCellAsHost);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(0, 30)]
    [InlineData(-5, 30)]
    public void A_view_smaller_than_one_cell_is_empty_and_never_negative(int viewColumns, int viewRows)
    {
        PreviewGeometry g = PreviewGeometry.Compute(viewColumns, viewRows, Cell(10, 20), Cell(16, 32), null, null);
        Assert.True(g.IsEmpty);
        Assert.True(g.Width >= 0 && g.Height >= 0 && g.Columns >= 0 && g.Rows >= 0);
    }

    [Fact]
    public void A_huge_view_is_bounded()
    {
        PreviewGeometry g = PreviewGeometry.Compute(5000, 5000, Cell(10, 20), Cell(6, 6), null, null);
        Assert.Equal((PreviewGeometry.MaxSurfacePixels, PreviewGeometry.MaxSurfacePixels), (g.Width, g.Height));
        Assert.Equal((PreviewGeometry.MaxCells, PreviewGeometry.MaxCells), (g.Columns, g.Rows));
    }

    // ── Report findings ──────────────────────────────────────────────────────────────────────────────────────────

    private static readonly PreviewGeometry Host = PreviewGeometry.Compute(60, 30, Cell(10, 20), Cell(10, 20), null, null);

    [Fact]
    public void The_grid_decision_is_a_finding_of_its_own()
    {
        var refused = new PreviewGridDecision(null, PreviewGridState.Refused, "the TrueType cellFont 'x.ttf': not a pixel face", "base");
        var pending = new PreviewGridDecision(null, PreviewGridState.Pending, SdlThemeGridResolver.PendingProblem, "base");
        PreviewFinding warning = Assert.Single(PreviewTypographyReport.DecisionFindings(refused));
        Assert.Equal(("RW02", "typography.cellGrid", false), (warning.Rule, warning.Property, warning.IsNote));
        Assert.StartsWith("typography.cellGrid: ", warning.Text);
        Assert.True(Assert.Single(PreviewTypographyReport.DecisionFindings(pending)).IsNote);
        Assert.Empty(PreviewTypographyReport.DecisionFindings(PreviewGridDecision.Base));
    }

    [Fact]
    public void A_static_rule_on_the_same_cause_keeps_the_renderer_quiet()
    {
        var refused = new PreviewGridDecision(null, PreviewGridState.Refused, "no cellFont", "base");
        // TW05: cellGrid font without a cell font. The static rule says it; the renderer adds nothing.
        StyledTheme noCellFont = StyledTheme.Light with
        {
            Typography = StyledTheme.Light.Typography with { CellGrid = StyledCellGrid.Font },
        };
        PreviewTypographyReport report = PreviewTypographyReport.Build(noCellFont, Host, refused, "base", null, null, null, null);
        Assert.DoesNotContain(report.Findings, f => f.Rule == "RW02");
        Assert.Contains(report.Lines, l => l.Contains("cellGrid: refused", StringComparison.Ordinal));

        // A refusal no static rule explains is the renderer's to report.
        PreviewTypographyReport other = PreviewTypographyReport.Build(StyledTheme.Light, Host, refused, "base", null, null, null, null);
        Assert.Contains(other.Findings, f => f.Rule == "RW02" && !f.IsNote);
    }

    [Fact]
    public void A_font_that_failed_to_open_is_reported_on_its_property()
    {
        StyledTheme theme = StyledTheme.Light with { CellFace = new StyledCellFace("C:/missing/cell.tvf") };
        PreviewTypographyReport report = PreviewTypographyReport.Build(theme, Host, PreviewGridDecision.Base, "base",
            null, "theme cell font 'cell.tvf' could not be opened (gone)", null, "theme font 'ui.ttf' could not be opened (gone)");
        Assert.Contains(report.Findings, f => f.Rule == "RW04" && f.Property == "typography.cellFont");
        Assert.Contains(report.Findings, f => f.Rule == "RW04" && f.Property == "typography.uiFont");
        Assert.All(report.Findings, f => Assert.StartsWith(f.Property + ":", f.Text));
        Assert.Contains("Geometry", report.Lines);
        Assert.Contains("Renderer findings", report.Lines);
    }

    // ── The designer ─────────────────────────────────────────────────────────────────────────────────────────────

    private sealed class Rig : IDisposable
    {
        public readonly ThemeTestFiles Files = new();
        public readonly ThemesDirectoryScope Scope;
        public readonly SDLGpuDriver Driver;
        public readonly DesignerHarness H;

        public Rig()
        {
            Scope = new ThemesDirectoryScope(Path.Combine(Files.Root, "staging"));
            Driver = ThemeDesignerE8aTests.AttachedDriver();
            string file = Path.Combine(Files.Theme(Path.Combine("themes", "brand"), ThemeTestFiles.Json("brand")), "theme.json");
            H = new DesignerHarness(Files.Root, () => Driver, file, 120, 37, Driver);
            Driver.SetStyledInputForTesting(null, StyledTheme.Light);
        }

        public StyledThemePreviewView View => H.App.Live.Window!.View;

        public void Present() => PixelGraphicsSynchronization.BeforePresent(H.App);

        public void Dispose()
        {
            H.Dispose();
            Scope.Dispose();
            Files.Dispose();
        }
    }

    [Fact]
    public void A_preview_with_a_cell_of_its_own_composes_its_own_columns_and_rows()
    {
        using var r = new Rig();
        r.Driver.PreviewCellForTesting = _ => Cell(15, 30);
        r.H.Key(Keys.kbF9).Do(() =>
        {
            r.Present();
            StyledThemePreviewView view = r.View;
            PreviewGeometry g = view.GeometryForTesting!;
            Assert.Equal((view.size.x * 10, view.size.y * 20), (g.Width, g.Height));
            Assert.Equal((g.Width / 15, g.Height / 30), (g.Columns, g.Rows));
            Assert.Equal((g.Columns, g.Rows), (view.ContentForTesting!.size.x, view.ContentForTesting.size.y));
            GpuEmbeddedFrame frame = Assert.Single(r.Driver.EmbeddedFrames);
            Assert.Same(g, frame.Content.Geometry);
            Assert.Equal((g.Columns, g.Rows), (frame.Content.Columns, frame.Content.Rows));

            StyledThemePreviewDiagnostics d = view.Diagnostics!;
            Assert.Equal((15, 30, 10, 20), (d.CellWidth, d.CellHeight, d.HostCellWidth, d.HostCellHeight));
            Assert.False(d.Rendered);  // no renderer here: only the geometry is known
            Assert.False(d.IsCurrent);
            Assert.Contains(d.Details, l => l.Contains("Preview cell: 15x30", StringComparison.Ordinal));
        }).Alt('X').Run();
    }

    [Fact]
    public void A_late_grid_answer_lays_the_preview_out_again()
    {
        using var r = new Rig();
        var grid = SdlBitmapGrid.Create(8, 16, 13, 2, 2);
        var decision = new PreviewGridDecision(null, PreviewGridState.Pending, SdlThemeGridResolver.PendingProblem, "base");
        r.Driver.PreviewGridForTesting = _ => decision;
        r.Driver.PreviewCellForTesting = d => d.Grid is { } g ? g.Metrics(1f) : null;
        GpuEmbeddedContent? before = null;
        r.H.Key(Keys.kbF9).Do(() =>
        {
            r.Present();
            before = Assert.Single(r.Driver.EmbeddedFrames).Content;
            Assert.True(before.Geometry.SameCellAsHost);
            Assert.Equal("pending", r.View.Diagnostics!.GridState);

            decision = new PreviewGridDecision(grid, PreviewGridState.Applied, null, "tvf 'cell.tvf'");
            r.Driver.GridAnsweredForTesting();
            r.Present();
            GpuEmbeddedContent after = Assert.Single(r.Driver.EmbeddedFrames).Content;
            Assert.NotSame(before, after);
            Assert.Equal((16, 32), (after.Geometry.CellWidth, after.Geometry.CellHeight));
            Assert.Equal(PreviewGridState.Applied, after.Grid.State);
            Assert.True(after.Generation > before.Generation);
            Assert.Equal((after.Columns, after.Rows), (r.View.ContentForTesting!.size.x, r.View.ContentForTesting.size.y));
            Assert.Equal("applied", r.View.Diagnostics!.GridState);
        }).Alt('X').Run();
    }

    [Fact]
    public void A_view_too_small_for_one_cell_publishes_nothing()
    {
        using var r = new Rig();
        r.Driver.PreviewCellForTesting = _ => Cell(5000, 5000);
        r.H.Key(Keys.kbF9).Do(() =>
        {
            r.Present();
            Assert.Empty(r.Driver.EmbeddedFrames);
            Assert.True(r.View.GeometryForTesting!.IsEmpty);
            Assert.Null(r.View.ContentForTesting);
            // Headless the missing renderer is said first; with one, the backdrop says the view is too small.
            Assert.Equal("the SDL GPU renderer is not running", r.View.BackdropText);
        }).Alt('X').Run();
    }

    [Fact]
    public void Ctrl_T_shows_the_typography_details_and_changes_nothing()
    {
        using var r = new Rig();
        int depth = -1;
        r.H.Key(Keys.kbCtrlT)
            .Do(() => Assert.Contains("Open the live", r.H.Screen()))
            .ClickButton("OK")
            .Key(Keys.kbF9)
            .Do(() =>
            {
                r.Present();
                depth = r.H.Editor.Session.Document.UndoDepth;
            })
            .Key(Keys.kbCtrlT)
            .Do(() =>
            {
                TypographyDialog dialog = Assert.IsType<TypographyDialog>(r.H.Modal());
                Assert.Contains(dialog.Rows, l => l.StartsWith("Geometry", StringComparison.Ordinal));
                Assert.Contains(dialog.Rows, l => l.Contains("cellGrid: base", StringComparison.Ordinal));
            })
            .Key(Keys.kbPgDn).Key(Keys.kbEnd).Key(Keys.kbHome)
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Null(r.H.Modal());
                Assert.False(r.H.Editor.Session.IsDirty);
                Assert.Equal(depth, r.H.Editor.Session.Document.UndoDepth);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void Renderer_findings_join_Validation_without_being_an_edit()
    {
        using var r = new Rig();
        r.H.Do(() =>
        {
            EditSession session = r.H.Editor.Session;
            int before = session.Problems.Count, depth = session.Document.UndoDepth;
            var findings = new[]
            {
                new StyledThemePreviewFinding("RW02", "typography.cellGrid", false, "typography.cellGrid: font is not applied: x; fix: y"),
                new StyledThemePreviewFinding("RW03", "typography.graphicGlyphs", true, "typography.graphicGlyphs: fontOnly: 3 missing"),
            };
            Assert.True(session.SetPreviewFindings(findings));
            Assert.False(session.SetPreviewFindings(findings)); // the same list is no change
            Assert.Equal(before + 2, session.Problems.Count);
            Problem warning = session.Problems.Single(p => p.Text.StartsWith(EditSession.PreviewPrefix + "typography.cellGrid", StringComparison.Ordinal));
            Assert.True(warning.IsWarning);
            Assert.Equal("typography.cellGrid", warning.Key);
            Assert.True(session.Problems.Single(p => p.Key == "typography.graphicGlyphs" && p.Text.StartsWith(EditSession.PreviewPrefix, StringComparison.Ordinal)).IsNote);
            Assert.False(session.HasErrors);
            Assert.False(session.IsDirty);
            Assert.Equal(depth, session.Document.UndoDepth);
            r.H.Editor.RefreshProblems();

            Assert.True(session.SetPreviewFindings([]));
            Assert.Equal(before, session.Problems.Count);
            r.H.Editor.RefreshProblems();
        }).Alt('X').Run();
    }
}
