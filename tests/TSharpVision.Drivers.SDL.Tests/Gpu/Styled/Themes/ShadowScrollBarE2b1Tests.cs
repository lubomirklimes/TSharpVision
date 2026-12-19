using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using static TSharpVision.Drivers.SDL.Gpu.Styled.StyledSceneProjection;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-2b-1 device-free checks. Shadows: the snapshot records, for every cell a caster's classic shadow dims in a lower
/// buffered window, that window's own attribute (the cell core would have shown without the shadow); a styled frame draws
/// a <c>Keep</c> cell there with it, the cell buffer keeps core's 0x08, an unbuffered view keeps it in styled mode too.
/// Scroll bars: the built-in Bevel fixture and Atari ST GEM horizontal bars fill their one-cell channel inside the frame,
/// join the vertical bar and the corner patch, keep the pointer behaviour, and external themes can still ask for thin bars.
/// </summary>
[Collection("SDL initialization")]
public sealed class ShadowScrollBarE2b1Tests
{
    private const int CellW = StyledClassicParityTests.CellW, CellH = StyledClassicParityTests.CellH;
    private static readonly float[] Densities = [1f, 2f];

    private static CellRect Global(TView v) { TPoint o = v.Origin(); return new CellRect(o.x, o.y, v.size.x, v.size.y); }

    private static uint Fill(in StyledShapeInstance i) => (uint)i.FillR << 24 | (uint)i.FillG << 16 | (uint)i.FillB << 8 | i.FillA;
    private static uint Stroke(in StyledShapeInstance i) => (uint)i.StrokeR << 24 | (uint)i.StrokeG << 16 | (uint)i.StrokeB << 8 | i.StrokeA;

    // ── Shadows ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The dialog's bottom shadow row over the editor's last text row (cells 50..54, row 21), as in the owner's report.</summary>
    private static IEnumerable<(int X, int Y)> EditorBand() => Enumerable.Range(50, 5).Select(x => (x, 21));

    [Fact]
    public void The_snapshot_lists_the_lower_windows_own_attribute_under_a_shadow_and_core_cells_keep_the_classic_shadow()
    {
        using var scene = new ChromeScene().Populate();
        scene.ActivateThemes();
        SemanticSnapshot s = scene.Capture();
        var under = s.ShadowUnder.ToArray().ToDictionary(c => (c.X, c.Y), c => c.Attr);
        byte editorAttr = (byte)scene.Screen.GetChar(49, 21).Attr;   // the same row, left of the shadow
        Assert.Equal(0x1E, editorAttr);
        foreach ((int x, int y) in EditorBand())
        {
            Assert.Equal(0x08, (byte)scene.Screen.GetChar((uint)x, (uint)y).Attr);  // TVWrite unchanged
            Assert.True(under.TryGetValue((x, y), out byte a), $"({x},{y}) not listed");
            Assert.Equal(editorAttr, a);
        }
        // Only cells of the casters' shadows are listed.
        foreach ((int x, int y) in under.Keys)
        {
            bool inShadow = false;
            foreach (SemanticNode n in s.Nodes)
                foreach (CellRect r in s.ShadowOf(n)) inShadow |= r.Contains(x, y);
            Assert.True(inShadow, $"({x},{y}) is not a shadow cell");
        }
        // Without a caster over the editor's text there is nothing for it.
        scene.Editor.Select();
        scene.App.Redraw();
        SemanticSnapshot top = scene.Capture();
        Assert.DoesNotContain(top.ShadowUnder.ToArray(), c => c.Y == 21 && c.X is >= 50 and <= 54);
    }

    [Fact]
    public void The_cells_under_a_shadow_follow_the_editor_without_making_the_scene_look_changed()
    {
        using var scene = new ChromeScene().Populate().KeepEditorCells();
        scene.ActivateThemes();
        var builder = SemanticCapture.BuilderFor(scene.App);
        SemanticSnapshot a = builder.Capture(scene.App, 1), b = builder.Capture(scene.App, 2);
        // Unchanged: the same scene arrays and the same pre-shadow array (no allocation per capture).
        Assert.True(b.SharesSceneWith(a));
        Assert.True(Unsafe.AreSame(ref MemoryMarshal.GetReference(a.ShadowUnder), ref MemoryMarshal.GetReference(b.ShadowUnder)));
        byte plain = a.ShadowUnder.ToArray().First(c => c.X == 50 && c.Y == 21).Attr;

        // Select all the editor's text: the cells under the dialog's shadow now hold the selection colour.
        TEditor editor = scene.Editor.editor!;
        editor.SetSelect(0, editor.bufLen, false);
        scene.App.Redraw();
        SemanticSnapshot c = builder.Capture(scene.App, 3);
        byte selected = (byte)scene.Screen.GetChar(49, 21).Attr;
        Assert.NotEqual(plain, selected);
        Assert.Equal(0x08, (byte)scene.Screen.GetChar(50, 21).Attr);
        Assert.All(c.ShadowUnder.ToArray().Where(x => x.Y == 21 && x.X is >= 50 and <= 54), x => Assert.Equal(selected, x.Attr));
        Assert.True(c.SharesSceneWith(b), "a colour change under a shadow is cell data, not a scene change");
    }

    /// <summary>A plain view drawn straight into the desktop (no group buffer of its own).</summary>
    private sealed class PlainText(TRect r) : TView(r)
    {
        public override void Draw()
        {
            var b = new TDrawBuffer();
            b.moveChar(0, 'x', 0x1E, size.x);
            WriteLine(0, 0, size.x, size.y, b);
        }
    }

    [Fact]
    public void Styled_frames_draw_keep_cells_under_a_shadow_with_the_window_attribute_and_leave_the_pinned_cells_alone()
    {
        using var scene = new ChromeScene().Populate().KeepEditorCells();
        // An unbuffered Keep view directly in the desktop under the dialog's bottom shadow row (global row 21).
        var plain = new PlainText(new TRect(60, 20, 70, 21));
        scene.App.DeskTop!.Insert(plain);
        scene.ActivateThemes();
        SemanticSnapshot s = scene.Capture();
        uint cols = scene.Screen.Width, rows = scene.Screen.Height;
        var pinned = new ScreenBuffer((ushort)cols, (ushort)rows);
        for (uint y = 0; y < rows; y++) for (uint x = 0; x < cols; x++) pinned.SetChar(x, y, scene.Screen.GetChar(x, y));
        TScreenChar[] before = pinned.Data.ToArray();

        foreach (StyledTheme theme in (StyledTheme[])[PackagedThemes.Bevel, .. PackagedThemes.LinedThemes, StyledTheme.Light])
        {
            var state = new TerminalGpuPipeline.StyledCpuState();
            Assert.True(TerminalGpuPipeline.PrepareStyledCpu(s, theme, pinned, cols, rows, CellW, CellH, 1f, -1, -1, 0, state));
            ScreenBuffer frame = Assert.IsType<ScreenBuffer>(state.FrameCells);
            Assert.NotSame(pinned, frame);
            Assert.True(pinned.Data.SequenceEqual(before), "the pinned cells were written");
            foreach ((int x, int y) in EditorBand())
            {
                Assert.Equal(CellTreatmentMask.Keep, state.FrameMask[y * (int)cols + x]);
                Assert.Equal(0x1E, (byte)frame.GetChar((uint)x, (uint)y).Attr);
                Assert.Equal(pinned.GetChar((uint)x, (uint)y).Character, frame.GetChar((uint)x, (uint)y).Character);
            }
            // The unbuffered view: no pre-shadow attribute exists, its cells keep core's shadow (documented residual).
            for (int x = 60; x < 70; x++)
            {
                Assert.Equal(0x08, (byte)pinned.GetChar((uint)x, 21).Attr);
                Assert.Equal(0x08, (byte)frame.GetChar((uint)x, 21).Attr);
            }
            // Every other cell is the pinned cell.
            int changed = 0;
            for (int i = 0; i < before.Length; i++) if (!before[i].Equals(frame.Data[i])) changed++;
            Assert.Equal(state.UnshadowedCells, changed);
            Assert.Equal(5, changed);
        }

        // No shadow over a Keep cell: no copy at all.
        scene.App.DeskTop!.Remove(plain);
        scene.Editor.Select();
        scene.App.Redraw();
        SemanticSnapshot top = scene.Capture();
        for (uint y = 0; y < rows; y++) for (uint x = 0; x < cols; x++) pinned.SetChar(x, y, scene.Screen.GetChar(x, y));
        var idle = new TerminalGpuPipeline.StyledCpuState();
        Assert.True(TerminalGpuPipeline.PrepareStyledCpu(top, PackagedThemes.Bevel, pinned, cols, rows, CellW, CellH, 1f, -1, -1, 0, idle));
        Assert.Null(idle.FrameCells);
        Assert.Equal(0, idle.UnshadowedCells);
    }

    // ── Scroll bars ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Retro_built_ins_fill_the_horizontal_channel_and_external_themes_can_still_ask_for_thin_bars()
    {
        Assert.Null(PackagedThemes.Bevel.Metrics.HorizontalScrollBarThickness);
        Assert.All(PackagedThemes.LinedThemes, t => Assert.Null(t.Metrics.HorizontalScrollBarThickness));
        StyledThemeCatalog catalog = StyledThemeCatalog.Discover(PackagedThemes.Directory);
        StyledTheme teal = catalog.Find("fixture-bevel-child")!.Theme!;
        StyledTheme fixture = ChromeInteractionTests.Fixture();
        Assert.Null(teal.Metrics.HorizontalScrollBarThickness);     // inherits the full channel
        Assert.Equal(7f, fixture.Metrics.HorizontalScrollBarThickness);
        Assert.Equal(12f, fixture.Metrics.VerticalScrollBarThickness);

        using var scene = new ChromeScene().Populate();
        SemanticSnapshot s = scene.Capture();
        CellRect w = Global(scene.Editor), hb = Global(scene.Editor.editor!.hScrollBar!), vb = Global(scene.Editor.editor!.vScrollBar!);
        foreach (StyledTheme t in (StyledTheme[])[PackagedThemes.Bevel, .. PackagedThemes.LinedThemes, teal, fixture])
            foreach (float d in Densities)
            {
                int cw = (int)(CellW * d), ch = (int)(CellH * d);
                string at = $"{t.Id} @{d}x";
                StyledInstanceBatch b = StyledThemeRenderingTests.Project(s, t, density: d).Batch;
                float bw = t.Metrics.BorderWidth * d, dp = MathF.Max(1f, MathF.Round(d));
                float inward = (t.Decoration.WindowFrame == StyledWindowFrameStyle.Sizing ? bw + 2f * dp : bw) - bw;
                float bottom = w.Bottom * ch - inward;   // the frame's inner line: the channel's lower edge
                StyledShapeInstance[] row = b.Underlay.ToArray().Where(i => i.ClipY0 >= hb.Y * ch - 0.01f && i.ClipY1 <= hb.Bottom * ch + 0.01f
                    && i.X0 >= hb.X * cw - 0.01f && i.X1 <= hb.Right * cw + 0.01f && i.Border > 0).ToArray();
                StyledShapeInstance track = row.First(i => Fill(i) == t.Track && Stroke(i) == t.PanelBorder);
                float expected = t.Metrics.HorizontalScrollBarThickness is float th ? MathF.Round(Math.Min(th * d, ch)) : bottom - hb.Y * ch;
                Assert.Equal(bottom, track.Y1, 1);
                Assert.Equal(expected, track.Y1 - track.Y0, 1);
                // Arrow boxes and thumb share the track's top and bottom: one coherent strip, no orphaned box.
                StyledShapeInstance[] boxes = row.Where(i => Stroke(i) == t.ButtonBorder && Fill(i) != t.Track).ToArray();
                Assert.Equal(3, boxes.Length);
                Assert.All(boxes, i => { Assert.Equal(track.Y0, i.Y0, 1); Assert.Equal(track.Y1, i.Y1, 1); });
                if (t.Metrics.HorizontalScrollBarThickness == null)
                {
                    // Full channel: from the top of the bar's cells to the frame's inner line (the sizing frame's border kept).
                    Assert.Equal(hb.Y * ch, track.Y0, 1);
                    // Joined: the vertical bar's last box ends where the horizontal bar starts (the same row boundary) and
                    // the corner patch in the grow cells spans the same strip, sharing the bar's top stroke.
                    StyledShapeInstance vlast = b.Underlay.ToArray().Where(i => Stroke(i) == t.ButtonBorder && Fill(i) != t.Track && i.Border > 0 && i.X0 >= vb.X * cw - 0.01f
                        && i.X1 <= w.Right * cw + 0.01f && i.Y1 <= hb.Y * ch + 0.01f).OrderBy(i => i.Y1).Last();
                    Assert.Equal(hb.Y * ch, vlast.Y1, 1);
                    StyledShapeInstance patch = b.Underlay.ToArray().First(i => Fill(i) == t.Panel && Stroke(i) == t.PanelBorder
                        && i.X0 >= (w.Right - 1) * cw - 0.01f && Math.Abs(i.Y0 - ((w.Bottom - 1) * ch - bw)) < 0.01f);
                    Assert.Equal(track.Y1, patch.Y1, 1);
                    Assert.Equal(track.Y0 - bw, patch.Y0, 1);
                }
                // Nothing leaves the bar's cells: no pixel is drawn above the channel (no content covered).
                Assert.All(row, i => Assert.True(i.Y0 >= hb.Y * ch - bw - 0.01f, at));
            }
    }

    [Fact]
    public void The_full_height_bar_keeps_every_pointer_route_owner_and_cursor_of_the_thin_bar()
    {
        using var scene = new ChromeScene().Populate();
        SemanticSnapshot s = scene.Capture();
        CellRect hb = Global(scene.Editor.editor!.hScrollBar!), w = Global(scene.Editor);
        foreach (StyledTheme full in (StyledTheme[])[PackagedThemes.Bevel, .. PackagedThemes.LinedThemes])
        {
            StyledTheme thin = full with { Metrics = full.Metrics with { HorizontalScrollBarThickness = 16f } };
            foreach (float d in Densities)
            {
                int cw = (int)(CellW * d), ch = (int)(CellH * d);
                var a = new StyledChromeHitMap();
                var b = new StyledChromeHitMap();
                a.Update(s, full, cw, ch, d);
                b.Update(s, thin, cw, ch, d);
                // Every device pixel of the editor's bottom row (bar, grow corner, frame) and the row above it.
                for (int y = (hb.Y - 1) * ch; y < hb.Bottom * ch; y++)
                    for (int x = w.X * cw; x < w.Right * cw; x++)
                    {
                        var cell = new TPoint(x / cw, y / ch);
                        Assert.Equal(b.OwnerAt(cell), a.OwnerAt(cell));
                        Assert.Equal(b.Route(x, y, cell), a.Route(x, y, cell));
                        Assert.Equal(b.CursorAt(x, y, cell), a.CursorAt(x, y, cell));
                        // A press on the bar (arrow, track or thumb: a thumb drag starts here) reaches its own cell.
                        if (hb.Contains(cell.x, cell.y)) Assert.Equal(cell, a.Route(x, y, cell));
                    }
            }
        }
    }
}
