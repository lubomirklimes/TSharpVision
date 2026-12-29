using System.Runtime.InteropServices;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using TSharpVision.Semantics;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled;

/// <summary>
/// TV20c-2 CP2, device-free: the driver's cell-treatment mask against the core model (<see cref="SemanticCellMap"/>) and
/// against the real cell writer's output; the styled policy; the vertex build under the mask (no suppressed glyph or
/// background, no half cluster); coverage (no holes); clipping; classic parity.
/// </summary>
[Collection("SDL initialization")]
public sealed unsafe class StyledMaskTests
{
    private const int CellW = StyledClassicParityTests.CellW, CellH = StyledClassicParityTests.CellH;

    private static (byte[] Bg, byte[] Glyph, int BgQuads, int GlyphQuads, TerminalGpuPipeline.BgVertex[] BgV,
        TerminalGpuPipeline.GlyphVertex[] GlyphV) Build(ScreenBuffer screen, uint cols, uint rows, ReadOnlySpan<byte> mask,
        int cx = -1, int cy = -1, ushort type = 0)
    {
        using var atlas = new TerminalAtlas(CellW, CellH);
        var bg = new TerminalGpuPipeline.BgVertex[(cols * rows + 1) * 6];
        var glyph = new TerminalGpuPipeline.GlyphVertex[cols * rows * 6];
        int bgCount, glyphCount;
        uint[] palette = GpuPhysicalPalette.Default.Argb.ToArray();
        fixed (TerminalGpuPipeline.BgVertex* pb = bg)
        fixed (TerminalGpuPipeline.GlyphVertex* pg = glyph)
            TerminalGpuPipeline.BuildVertices(pb, pg, screen, cols, rows, CellW, CellH, cx, cy, type,
                new StyledClassicParityTests.Glyphs(), atlas, out bgCount, out glyphCount, 3, palette, skipLeads: true, mask);
        return (MemoryMarshal.AsBytes(bg.AsSpan(0, bgCount)).ToArray(), MemoryMarshal.AsBytes(glyph.AsSpan(0, glyphCount)).ToArray(),
            bgCount / 6, glyphCount / 6, bg[..bgCount], glyph[..glyphCount]);
    }

    // Cell of a quad from its top-left clip-space vertex.
    private static (int Col, int Row) CellOf(float x, float y, uint cols, uint rows) =>
        ((int)MathF.Round((x + 1f) / 2f * cols), (int)MathF.Round((1f - y) / 2f * rows));

    [Fact]
    public void Model_mask_equals_SemanticCellMap_owner_and_treatment_for_every_cell()
    {
        using var scene = new StyledTestScene().Populate();
        SemanticSnapshot s = scene.Capture();
        var mask = new byte[s.Columns * s.Rows];
        var owners = new int[s.Columns * s.Rows];
        CellTreatmentMask.BuildModel(s, mask, owners);
        SemanticCellMap map = SemanticCellMap.Build(s);
        var seen = new HashSet<CellTreatment>();
        for (int y = 0; y < s.Rows; y++)
            for (int x = 0; x < s.Columns; x++)
            {
                Assert.Equal((byte)map.TreatmentAt(x, y), mask[y * s.Columns + x]);
                Assert.Equal(map.OwnerAt(x, y), owners[y * s.Columns + x]);
                seen.Add(map.TreatmentAt(x, y));
            }
        Assert.Equal(3, seen.Count); // the scene really mixes Keep, GlyphOnly and Replace
    }

    [Fact]
    public void Styled_policy_only_lowers_text_bearing_replace_and_never_changes_owners_or_keep()
    {
        using var scene = new StyledTestScene().Populate();
        SemanticSnapshot s = scene.Capture();
        int n = s.Columns * s.Rows;
        var model = new byte[n];
        var styled = new byte[n];
        var owners = new int[n];
        CellTreatmentMask.BuildModel(s, model, owners);
        CellTreatmentMask.BuildStyled(s, styled);
        SemanticCellMap map = SemanticCellMap.Build(s);
        int lowered = 0;
        for (int i = 0; i < n; i++)
        {
            Assert.True(styled[i] <= model[i], $"cell {i}: styled {styled[i]} > model {model[i]}");
            if (model[i] == CellTreatmentMask.Keep) Assert.Equal(CellTreatmentMask.Keep, styled[i]);
            if (styled[i] != model[i])
            {
                lowered++;
                int x = i % s.Columns, y = i / s.Columns;
                SemanticNode owner = s.Nodes[map.OwnerAt(x, y)];
                int part = map.PartAt(x, y);
                SemanticRole role = part >= 0 ? s.PartsOf(owner)[part].Role : owner.Role;
                Assert.Contains(role, new[] { SemanticRole.Label, SemanticRole.ButtonFace, SemanticRole.CheckBox,
                    SemanticRole.RadioButton, SemanticRole.MultiCheckBox, SemanticRole.MenuItem, SemanticRole.StatusItem });
                Assert.Equal(CellTreatmentMask.GlyphOnly, styled[i]);
            }
        }
        Assert.True(lowered > 0);

        // Unknown (custom) view cells stay classic.
        SemanticId id = SemanticCapture.BuilderFor(scene.App).Ids.TryGet(scene.Custom, out SemanticId cid) ? cid : default;
        SemanticNode custom = s.Nodes[s.IndexOf(id)];
        Assert.Equal(SemanticRole.Unknown, custom.Role);
        foreach (CellRect r in s.VisibleOf(custom))
            for (int y = r.Y; y < r.Bottom; y++)
                for (int x = r.X; x < r.Right; x++)
                    Assert.Equal(CellTreatmentMask.Keep, styled[y * s.Columns + x]);
    }

    [Fact]
    public void Masked_vertex_build_draws_no_background_or_glyph_where_the_mask_suppresses_them()
    {
        using var scene = new StyledTestScene().Populate();
        SemanticSnapshot s = scene.Capture();
        uint cols = (uint)s.Columns, rows = (uint)s.Rows;
        var mask = new byte[cols * rows];
        CellTreatmentMask.BuildStyled(s, mask);
        CellTreatmentMask.ApplyFrameRules(mask, scene.Screen, cols, rows, -1, -1, 0);

        // The screen really has box/shade glyphs in Replace cells (frame lines, button shadows, scroll bar, desktop).
        int boxInReplace = 0;
        for (int i = 0; i < mask.Length; i++)
            if (mask[i] == CellTreatmentMask.Replace
                && scene.Screen.GetChar((uint)(i % cols), (uint)(i / cols)).Character is >= '─' and <= '◿')
                boxInReplace++;
        Assert.True(boxInReplace > 50, $"only {boxInReplace} box/shade glyphs in Replace cells");

        var built = Build(scene.Screen, cols, rows, mask);
        var bgCells = new HashSet<(int, int)>();
        for (int q = 0; q < built.BgQuads; q++)
        {
            var c = CellOf(built.BgV[q * 6].X, built.BgV[q * 6].Y, cols, rows);
            Assert.True(mask[c.Row * cols + c.Col] == CellTreatmentMask.Keep, $"bg quad in {c} ({mask[c.Row * cols + c.Col]})");
            bgCells.Add(c);
        }
        for (int q = 0; q < built.GlyphQuads; q++)
        {
            var c = CellOf(built.GlyphV[q * 6].X, built.GlyphV[q * 6].Y, cols, rows);
            Assert.True(mask[c.Row * cols + c.Col] != CellTreatmentMask.Replace, $"glyph quad in Replace cell {c}");
        }
        // Every Keep cell still has its background; GlyphOnly glyphs are still drawn.
        Assert.Equal(mask.Count(t => t == CellTreatmentMask.Keep), bgCells.Count);
        var classic = Build(scene.Screen, cols, rows, ReadOnlySpan<byte>.Empty);
        int expectedGlyphs = 0;
        for (int q = 0; q < classic.GlyphQuads; q++)
        {
            var c = CellOf(classic.GlyphV[q * 6].X, classic.GlyphV[q * 6].Y, cols, rows);
            if (mask[c.Row * cols + c.Col] != CellTreatmentMask.Replace) expectedGlyphs++;
        }
        Assert.Equal(expectedGlyphs, built.GlyphQuads);
    }

    [Fact]
    public void An_all_keep_mask_and_an_empty_mask_build_the_classic_streams_byte_for_byte()
    {
        ScreenBuffer screen = StyledClassicParityTests.Screen();
        uint cols = StyledClassicParityTests.Cols, rows = StyledClassicParityTests.Rows;
        foreach (var (x, y, type) in StyledClassicParityTests.CursorCases)
        {
            var empty = Build(screen, cols, rows, ReadOnlySpan<byte>.Empty, x, y, type);
            var keep = Build(screen, cols, rows, new byte[cols * rows], x, y, type);
            Assert.Equal(empty.Bg, keep.Bg);
            Assert.Equal(empty.Glyph, keep.Glyph);
            var (bg, glyph, _) = StyledClassicParityTests.BuildClassic(screen, x, y, type, GpuPhysicalPalette.Default.Argb.ToArray());
            Assert.Equal(bg, empty.Bg);
            Assert.Equal(glyph, empty.Glyph);
        }
    }

    [Fact]
    public void Clusters_are_never_half_drawn_at_treatment_boundaries_and_the_caret_cell_stays_classic()
    {
        ScreenBuffer screen = Blank(10, 1);
        PutCluster(screen, 0, 0, Kan, 2, 0x1F);       // 0-1: lead Replace, trail GlyphOnly → whole cluster Keep
        PutCluster(screen, 2, 0, Grinning, 2, 0x1F);  // 2-3: both Replace → suppressed whole
        PutCluster(screen, 4, 0, Ji, 2, 0x1F);        // 4-5: both GlyphOnly → glyph, no bg
        PutCluster(screen, 6, 0, Kan, 2, 0x1F);       // 6-7: both Replace, caret on the trail → whole cluster Keep
        PutCluster(screen, 8, 0, Ji, 2, 0x1F, trails: 0); // 8: cut cluster (span 1), Replace
        byte R = CellTreatmentMask.Replace, G = CellTreatmentMask.GlyphOnly, K = CellTreatmentMask.Keep;
        byte[] mask = [R, G, R, R, G, G, R, R, R, K];
        int forced = CellTreatmentMask.ApplyFrameRules(mask, screen, 10, 1, cursorX: 7, cursorY: 0, cursorType: 100);
        Assert.Equal(new byte[] { K, K, R, R, G, G, K, K, R, K }, mask);
        Assert.Equal(2, forced);

        // Cluster quads: drawn for the Keep and GlyphOnly clusters, not for the Replace ones.
        var v = new TerminalGpuPipeline.GlyphVertex[10 * 6];
        int n;
        fixed (TerminalGpuPipeline.GlyphVertex* p = v)
            n = TerminalGpuPipeline.BuildClusterVertices(p, v.Length, screen, 10, 1, CellW, CellH, 7, 0, 100,
                new StyledClassicParityTests.Clusters(), new ClusterAtlas(CellW, CellH), GpuPhysicalPalette.Default.Argb.ToArray(), mask);
        var leads = Enumerable.Range(0, n / 6).Select(q => CellOf(v[q * 6].X, v[q * 6].Y, 10, 1).Col).ToArray();
        Assert.Equal(new[] { 0, 4, 6 }, leads);
        // And the bg pass: no background for GlyphOnly (4-5) and Replace (2-3, 8) cells.
        var built = Build(screen, 10, 1, mask, 7, 0, 100);
        var bgCols = Enumerable.Range(0, built.BgQuads).Select(q => CellOf(built.BgV[q * 6].X, built.BgV[q * 6].Y, 10, 1).Col).ToArray();
        Assert.Equal(new[] { 0, 1, 6, 7, 9 }, bgCols);
    }

    [Fact]
    public void Every_suppressed_cell_is_painted_by_an_opaque_surface_of_its_owner_and_clips_stay_inside_visible_regions()
    {
        using var scene = new StyledTestScene().Populate();
        SemanticSnapshot s = scene.Capture();
        var mask = new byte[s.Columns * s.Rows];
        var owners = new int[s.Columns * s.Rows];
        CellTreatmentMask.BuildModel(s, new byte[mask.Length], owners);
        CellTreatmentMask.BuildStyled(s, mask);
        var batch = new StyledInstanceBatch();
        StyledSceneProjection.Project(s, CellW, CellH, 1f, StyledTheme.Light, batch);
        Assert.True(batch.UnderlayCount > 20);
        Assert.True(batch.OverlayCount >= 2); // close icon (back + cross) at least

        // Opaque flat fills (the surfaces), per pixel rectangle.
        var surfaces = batch.Underlay.ToArray().Where(i => i.ShapeKind == StyledShapeKind.RoundedRect && i.Radius == 0 && i.FillA == 255).ToArray();
        for (int y = 0; y < s.Rows; y++)
            for (int x = 0; x < s.Columns; x++)
            {
                if (mask[y * s.Columns + x] == CellTreatmentMask.Keep) continue;
                float px0 = x * CellW, py0 = y * CellH, px1 = px0 + CellW, py1 = py0 + CellH;
                Assert.True(surfaces.Any(i => i.ClipX0 <= px0 && i.ClipY0 <= py0 && i.ClipX1 >= px1 && i.ClipY1 >= py1
                                              && i.X0 <= px0 && i.Y0 <= py0 && i.X1 >= px1 && i.Y1 >= py1),
                    $"suppressed cell {x},{y} ({s.Nodes[owners[y * s.Columns + x]].Role}) has no opaque surface");
            }

        // Every clip is an integer device rectangle inside one visible (or shadow) rectangle of some node.
        var regions = new List<CellRect>();
        foreach (SemanticNode node in s.Nodes)
        {
            regions.AddRange(s.VisibleOf(node).ToArray());
            regions.AddRange(s.ShadowOf(node).ToArray());
        }
        foreach (StyledShapeInstance i in batch.Instances)
        {
            Assert.Equal(MathF.Floor(i.ClipX0), i.ClipX0);
            Assert.Equal(MathF.Floor(i.ClipY1), i.ClipY1);
            Assert.Contains(regions, r => r.X * CellW <= i.ClipX0 && r.Y * CellH <= i.ClipY0
                                          && r.Right * CellW >= i.ClipX1 && r.Bottom * CellH >= i.ClipY1);
            Assert.False(i.IsClippedAway);
        }
    }

    [Fact]
    public void Overlap_moves_ownership_and_the_mask_follows_the_writer_after_a_window_moves_over_the_dialog()
    {
        using var scene = new StyledTestScene().Populate();
        SemanticSnapshot before = scene.Capture();
        scene.Window.MoveTo(20, 5);   // now over the dialog's list and buttons
        scene.App.Redraw();
        SemanticSnapshot after = scene.Capture();
        Assert.False(after.SharesSceneWith(before));
        var mask = new byte[after.Columns * after.Rows];
        var owners = new int[mask.Length];
        CellTreatmentMask.BuildModel(after, mask, owners);
        SemanticCellMap map = SemanticCellMap.Build(after);
        int windowIndex = after.IndexOf(SemanticCapture.BuilderFor(scene.App).Ids.TryGet(scene.Window, out SemanticId wid) ? wid : default);
        int windowCells = 0;
        for (int y = 0; y < after.Rows; y++)
            for (int x = 0; x < after.Columns; x++)
            {
                Assert.Equal(map.OwnerAt(x, y), owners[y * after.Columns + x]);
                int o = owners[y * after.Columns + x];
                for (int p = o; p >= 0; p = after.Nodes[p].Parent)
                    if (p == windowIndex) { windowCells++; break; }
                // A cell inside the window's bounds is never owned by a dialog descendant (no bleed of obscured cells).
                if (after.Nodes[windowIndex].Bounds.Contains(x, y))
                    Assert.True(IsUnder(after, o, windowIndex), $"cell {x},{y} owned by #{o} {after.Nodes[o].Role}");
            }
        Assert.Equal(after.Nodes[windowIndex].Bounds.Area, windowCells);
    }

    private static bool IsUnder(SemanticSnapshot s, int node, int ancestor)
    {
        for (int p = node; p >= 0; p = s.Nodes[p].Parent) if (p == ancestor) return true;
        return false;
    }

    [Fact]
    public void Resize_theme_and_metric_changes_rebuild_the_projection_and_a_shared_scene_reuses_it()
    {
        using var scene = new StyledTestScene().Populate();
        SemanticSnapshot s1 = scene.Capture();
        SemanticSnapshot s2 = scene.Capture();          // nothing changed: same scene data
        Assert.True(s2.SharesSceneWith(s1));
        var state = new TerminalGpuPipeline.StyledCpuState();
        uint cols = (uint)s1.Columns, rows = (uint)s1.Rows;
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(s1, StyledTheme.Light, scene.Screen, cols, rows, CellW, CellH, 1f, -1, -1, 0, state));
        Assert.Equal(1, state.Projections);
        StyledShapeInstance[] first = state.Batch.Instances.ToArray();
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(s2, StyledTheme.Light, scene.Screen, cols, rows, CellW, CellH, 1f, -1, -1, 0, state));
        Assert.Equal(1, state.Projections);              // reused
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(s2, StyledTheme.Dark, scene.Screen, cols, rows, CellW, CellH, 1f, -1, -1, 0, state));
        Assert.Equal(2, state.Projections);              // theme change
        Assert.NotEqual(first[0].FillRgba, state.Batch.Instances[0].FillRgba);
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(s2, StyledTheme.Dark, scene.Screen, cols, rows, 2 * CellW, 2 * CellH, 2f, -1, -1, 0, state));
        Assert.Equal(3, state.Projections);              // HiDPI metrics change
        Assert.Equal(first[0].X1 * 2, state.Batch.Instances[0].X1);
        // A scene of another grid size is refused: the frame is classic.
        Assert.False(TerminalGpuPipeline.PrepareStyledCpu(s2, StyledTheme.Dark, Blank(100, 30), 100, 30, CellW, CellH, 1f, -1, -1, 0, state));
    }
}
