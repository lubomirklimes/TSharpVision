using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-2b-2 device-free checks. (1) The file dialog's <see cref="THistory"/> arrow is a themed
/// <see cref="SemanticRole.DropDownButton"/>: <c>Replace</c> with and without the text path (no green cell, no second
/// arrow glyph), its states follow its <c>Draw</c>, and every shape stays in its cells. (2) The cells of a window's outer
/// ring that hide a lower <c>Keep</c> view carry the lower cell's attribute (<see cref="SemanticSnapshot.CoverUnder"/>),
/// and the projection fills exactly those cells with that background before the window's panel.
/// </summary>
[Collection("SDL initialization")]
public sealed class DropDownCoverE2b2Tests
{
    private const int CellW = 12, CellH = 27;

    private static IEnumerable<StyledTheme> AllThemes()
    {
        yield return PackagedThemes.Bevel;
        foreach (StyledTheme lined in PackagedThemes.LinedThemes) yield return lined;
        yield return StyledTheme.FromId("modern-light")!;
        yield return StyledTheme.FromId("modern-dark")!;
    }

    private static (int Node, SemanticSnapshot Snap) HistoryNode(ChromeScene scene)
    {
        SemanticSnapshot snap = scene.Capture();
        for (int n = 0; n < snap.Nodes.Length; n++)
            if (snap.Nodes[n].TypeName == nameof(THistory)) return (n, snap);
        throw new InvalidOperationException("no THistory node");
    }

    [Fact]
    public void History_arrow_is_a_replace_drop_down_whose_states_follow_its_draw()
    {
        (ChromeScene scene, TFileDialog dialog, THistory history) = FileDialogShadowE2b2NativeTests.FileDialogScene();
        using (scene)
        {
            (int n, SemanticSnapshot snap) = HistoryNode(scene);
            SemanticNode node = snap.Nodes[n];
            Assert.Equal(SemanticRole.DropDownButton, node.Role);
            Assert.Equal(CellTreatment.Replace, node.Treatment);
            SemanticPart part = Assert.Single(snap.PartsOf(node).ToArray());
            Assert.Equal(SemanticRole.DropDownButton, part.Role);
            Assert.Equal(node.Bounds, part.Bounds);
            // The name input has focus: Draw highlights the arrow.
            Assert.True(part.State.HasFlag(SemanticState.Enabled));
            Assert.True(part.State.HasFlag(SemanticState.Highlighted));
            Assert.Equal(history.Link!.Id(snap), node.Content!.Link);

            // Every cell of the arrow is Replace in both styled policies: no classic green and no second arrow glyph.
            int cols = snap.Columns;
            foreach (bool text in new[] { true, false })
            {
                var mask = new byte[cols * snap.Rows];
                CellTreatmentMask.BuildStyled(snap, mask, textAvailable: text);
                for (int x = node.Bounds.X; x < node.Bounds.Right; x++)
                    Assert.Equal(CellTreatmentMask.Replace, mask[node.Bounds.Y * cols + x]);
            }

            // Focus elsewhere: no highlight. Linked input disabled: disabled, exactly as Draw draws it.
            dialog.fileList!.Select();
            scene.App.Redraw();
            (n, snap) = HistoryNode(scene);
            SemanticPart idle = snap.PartsOf(snap.Nodes[n])[0];
            Assert.True(idle.State.HasFlag(SemanticState.Enabled));
            Assert.False(idle.State.HasFlag(SemanticState.Highlighted));
            history.Link!.SetState(Views.sfDisabled, true);
            scene.App.Redraw();
            (n, snap) = HistoryNode(scene);
            Assert.False(snap.PartsOf(snap.Nodes[n])[0].State.HasFlag(SemanticState.Enabled));
            history.Link.SetState(Views.sfDisabled, false);
        }
    }

    [Fact]
    public void History_arrow_draws_a_button_face_and_arrow_inside_its_cells_in_every_theme()
    {
        (ChromeScene scene, _, THistory history) = FileDialogShadowE2b2NativeTests.FileDialogScene();
        using (scene)
        {
            (int n, SemanticSnapshot snap) = HistoryNode(scene);
            CellRect cells = snap.Nodes[n].Bounds;
            float x0 = cells.X * CellW, y0 = cells.Y * CellH, x1 = cells.Right * CellW, y1 = cells.Bottom * CellH;
            foreach (StyledTheme theme in AllThemes())
                foreach (float density in new[] { 1f, 2f })
                {
                    int cw = (int)(CellW * density), ch = (int)(CellH * density);
                    var batch = new StyledInstanceBatch();
                    StyledSceneProjection.Project(snap, cw, ch, density, theme, batch);
                    int inside = 0, arrow = 0;
                    foreach (StyledShapeInstance i in batch.Instances)
                    {
                        bool within = i.X0 >= x0 * density && i.X1 <= x1 * density && i.Y0 >= y0 * density && i.Y1 <= y1 * density;
                        bool clipWithin = i.ClipX0 >= x0 * density - 0.01f && i.ClipX1 <= x1 * density + 0.01f
                            && i.ClipY0 >= y0 * density - 0.01f && i.ClipY1 <= y1 * density + 0.01f;
                        if (!within || !clipWithin) continue;
                        inside++;
                        if (i.FillRgba == theme.ButtonText || i.StrokeRgba == theme.ButtonText) arrow++;
                    }
                    // A face (fill + border) and an arrow (chevron or stepped triangle) in the button text colour.
                    Assert.True(inside >= 2, $"{theme.Id} {density}x: {inside} shapes in the arrow's cells");
                    Assert.True(arrow >= 1, $"{theme.Id} {density}x: no arrow in the button text colour");
                    // Nothing of the classic green: no shape in VGA green.
                    foreach (StyledShapeInstance i in batch.Instances)
                        Assert.NotEqual(0x00AA00FFu, i.FillRgba);
                }

            // Disabled: the arrow uses the theme's disabled text colour.
            history.Link!.SetState(Views.sfDisabled, true);
            scene.App.Redraw();
            (n, snap) = HistoryNode(scene);
            var disabled = new StyledInstanceBatch();
            StyledSceneProjection.Project(snap, CellW, CellH, 1f, PackagedThemes.Bevel, disabled);
            Assert.Contains(disabled.Overlay.ToArray(), i => i.FillRgba == PackagedThemes.Bevel.TextDisabled
                || i.StrokeRgba == PackagedThemes.Bevel.TextDisabled);
            history.Link.SetState(Views.sfDisabled, false);
        }
    }

    [Fact]
    public void Ring_cells_over_an_editor_carry_its_attribute_and_are_filled_with_its_background()
    {
        using ChromeScene scene = FileDialogShadowE2b2NativeTests.TvDemoThemeOverEditor(96, 33, zoomEditor: true).KeepEditorCells();
        SemanticSnapshot snap = scene.Capture();
        TPoint o = scene.Themes.Origin();
        var ring = new CellRect(o.x, o.y, scene.Themes.size.x, scene.Themes.size.y);
        Assert.False(snap.CoverUnder.IsEmpty);
        foreach (SemanticShadowCell c in snap.CoverUnder)
        {
            Assert.True(ring.Contains(c.X, c.Y));
            Assert.True(c.X == ring.X || c.X == ring.Right - 1 || c.Y == ring.Y || c.Y == ring.Bottom - 1, $"({c.X},{c.Y}) is not a ring cell");
        }
        // The dialog's left column over editor text (not the editor's frame row): the editor's 0x1E.
        var left = snap.CoverUnder.ToArray().Where(c => c.X == ring.X && c.Y > ring.Y && c.Y < ring.Bottom - 1).ToList();
        Assert.Equal(ring.Height - 2, left.Count);
        Assert.All(left, c => Assert.Equal(0x1E, c.Attr));

        // An unchanged capture reuses the array (also the renderer's cache key).
        SemanticSnapshot again = scene.Capture();
        Assert.Same(snap.CoverUnderArray, again.CoverUnderArray);

        // Projection: one cell rectangle in VGA blue (0x1E background) per ring cell over editor text, none without a table.
        uint blue = (GpuPhysicalPalette.Default.ArgbSpan[1] << 8) | 0xFF;
        foreach (StyledTheme theme in AllThemes())
        {
            var owners = new int[snap.Columns * snap.Rows];
            CellTreatmentMask.BuildModel(snap, new byte[owners.Length], owners);
            var input = new StyledProjectionInput { Owners = owners, CellPalette = StyledCellPalette.Vga };
            var batch = new StyledInstanceBatch();
            StyledSceneProjection.Project(snap, CellW, CellH, 1f, theme, input, batch);
            var fills = batch.Underlay.ToArray().Where(i => i.FillRgba == blue && i.X1 - i.X0 == CellW && i.Y1 - i.Y0 == CellH).ToList();
            var cellsFilled = fills.Select(i => ((int)(i.X0 / CellW), (int)(i.Y0 / CellH))).ToHashSet();
            foreach (SemanticShadowCell c in left) Assert.Contains((c.X, c.Y), cellsFilled);
            Assert.All(cellsFilled, c => Assert.True(ring.Contains(c.Item1, c.Item2)));

            var none = new StyledInstanceBatch();
            StyledSceneProjection.Project(snap, CellW, CellH, 1f, theme, new StyledProjectionInput { Owners = owners }, none);
            Assert.Equal(batch.Underlay.Length - fills.Count, none.Underlay.Length);
        }
    }

    [Fact]
    public void Ring_over_the_desktop_or_styled_controls_gets_no_fill_and_typing_under_the_ring_reprojects()
    {
        // 80x25 TVDemo layout: the dialog's bottom row lies over the editor's frame row (Replace) and the desktop.
        using ChromeScene scene = FileDialogShadowE2b2NativeTests.TvDemoThemeOverEditor(80, 25);
        SemanticSnapshot snap = scene.Capture();
        int cols = snap.Columns, rows = snap.Rows;
        var owners = new int[cols * rows];
        CellTreatmentMask.BuildModel(snap, new byte[owners.Length], owners);
        var input = new StyledProjectionInput { Owners = owners, CellPalette = StyledCellPalette.Vga };
        var batch = new StyledInstanceBatch();
        StyledSceneProjection.Project(snap, CellW, CellH, 1f, PackagedThemes.Bevel, input, batch);
        TPoint o = scene.Themes.Origin();
        int bottom = o.y + scene.Themes.size.y - 1;
        foreach (StyledShapeInstance i in batch.Underlay)
            if (i.X1 - i.X0 == CellW && i.Y1 - i.Y0 == CellH && (int)(i.Y0 / CellH) == bottom)
                Assert.NotEqual((GpuPhysicalPalette.Default.ArgbSpan[1] << 8) | 0xFF, i.FillRgba);

        // The renderer cache: identical frames reuse the projection; editor text changing under the ring re-projects.
        uint ucols = (uint)cols, urows = (uint)rows;
        var pinned = new ScreenBuffer((ushort)cols, (ushort)rows);
        var state = new TerminalGpuPipeline.StyledCpuState { CellPalette = StyledCellPalette.Vga };
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(snap, PackagedThemes.Bevel, pinned, ucols, urows, CellW, CellH, 1f, -1, -1, 0, state));
        long p = state.Projections;
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(scene.Capture(), PackagedThemes.Bevel, pinned, ucols, urows, CellW, CellH, 1f, -1, -1, 0, state));
        Assert.Equal(p, state.Projections);
        // Select all editor text: the hidden cells under the ring change colour (selection attribute).
        scene.Editor.editor!.SetSelect(0u, scene.Editor.editor.bufLen, true);
        scene.App.Redraw();
        SemanticSnapshot selected = scene.Capture();
        Assert.NotSame(snap.CoverUnderArray, selected.CoverUnderArray);
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(selected, PackagedThemes.Bevel, pinned, ucols, urows, CellW, CellH, 1f, -1, -1, 0, state));
        Assert.Equal(p + 1, state.Projections);
        // A different cell table re-projects too.
        state.CellPalette = StyledCellPalette.Vga.ForCellPass(GpuPhysicalPalette.TryFind("Amber", out GpuPhysicalPalette amber) ? amber : GpuPhysicalPalette.Default, finalFrame: false);
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(selected, PackagedThemes.Bevel, pinned, ucols, urows, CellW, CellH, 1f, -1, -1, 0, state));
        if (!ReferenceEquals(state.CellPalette, StyledCellPalette.Vga)) Assert.Equal(p + 2, state.Projections);
    }
}

internal static class SemanticTestIds
{
    public static SemanticId Id(this TView view, SemanticSnapshot snap)
    {
        foreach (SemanticNode n in snap.Nodes) if (n.TypeName == view.GetType().Name && n.Bounds.X == view.Origin().x && n.Bounds.Y == view.Origin().y) return n.Id;
        return SemanticId.None;
    }
}
