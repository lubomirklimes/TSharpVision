using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using static TSharpVision.Drivers.SDL.Gpu.Styled.StyledSceneProjection;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-6a device-free checks: (B) red-family hotkey tokens measured on every surface the projection draws them on, with
/// the accent exceptions listed explicitly; external overrides kept. (C) <see cref="TGroupBox"/>: border ring and caption
/// described from its own Draw, nothing a child paints reaches the ring, caption plate only in the title cells, no-text
/// fallback. (D) <see cref="TProgressBar"/>: track/fill cells are Core's, fill proportional, scene reuse while nothing
/// drawn changes. (E) <see cref="TFileInfoPane"/>: GlyphOnly, themed colours on every cell. (F) <see cref="THistoryWindow"/>:
/// popup with its close gadget drawn in the hit map's geometry and acting through the real SDL event path. (G)
/// <see cref="TIndicator"/>: the run's cells are Draw's, no plate below the panel. Custom Draw subclasses fall back.
/// </summary>
[Collection("SDL initialization")]
public sealed class ControlsE6aTests
{
    private const int CellW = StyledClassicParityTests.CellW, CellH = StyledClassicParityTests.CellH;

    private static IEnumerable<StyledTheme> BuiltIns() => PackagedThemes.All;

    private static int NodeOf(SemanticSnapshot s, TView v)
    {
        TPoint o = v.Origin();
        var b = new CellRect(o.x, o.y, v.size.x, v.size.y);
        string type = v.GetType().Name;
        for (int i = 0; i < s.Nodes.Length; i++)
            if (s.Nodes[i].Bounds == b && s.Nodes[i].TypeName == type) return i;
        return -1;
    }

    private static PxRect Px(CellRect r, float d) => StyledSceneProjection.Px(r, (int)(CellW * d), (int)(CellH * d));

    private static bool Inside(PxRect outer, float x0, float y0, float x1, float y1) =>
        x0 >= outer.X0 - 0.01f && x1 <= outer.X1 + 0.01f && y0 >= outer.Y0 - 0.01f && y1 <= outer.Y1 + 0.01f;

    private static bool Contains(CellRect outer, CellRect inner) =>
        inner.IsEmpty || (inner.X >= outer.X && inner.Y >= outer.Y && inner.Right <= outer.Right && inner.Bottom <= outer.Bottom);

    // ── (B) Hotkey colours ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The surfaces each hotkey token is really drawn on in <paramref name="t"/> (StyledSceneProjection call sites).</summary>
    internal static IEnumerable<(string Token, uint Color, string Surface, uint Background)> HotkeySurfaces(StyledTheme t)
    {
        StyledDecoration d = t.Decoration;
        yield return ("hotkey", t.Hotkey, "panel", t.Panel);                  // labels, check and radio items
        yield return ("hotkey", t.Hotkey, "menu", t.Menu);                    // menu-box items
        yield return ("hotkey", t.Hotkey, "barHover", t.BarHover);            // a hovered menu-box item
        yield return ("hotkey", t.Hotkey, "button", t.Button);
        yield return ("hotkey", t.Hotkey, "buttonHover", t.ButtonHover);
        if (d.Buttons != StyledButtonStyle.Outline) yield return ("hotkey", t.Hotkey, "buttonPressed", t.ButtonPressed);
        yield return ("barHotkey", t.BarHotkey, "menuBar", t.MenuBar);
        yield return ("barHotkey", t.BarHotkey, "statusBar", t.StatusBar);
        yield return ("barHotkey", t.BarHotkey, "barHover", t.BarHover);
        if (d.BarHighlight != StyledBarHighlightStyle.Inverse) yield return ("barHotkey", t.BarHotkey, "barOpen", t.BarOpen);
        yield return ("hotkeyOnAccent", t.HotkeyOnAccent, "accent", t.Accent);   // selected menu item, inverse bar title
        if (d.DefaultButton == StyledDefaultButtonStyle.Accent)
        {
            yield return ("hotkeyOnAccent", t.HotkeyOnAccent, "accentHover", t.AccentHover);
            yield return ("hotkeyOnAccent", t.HotkeyOnAccent, "accentPressed", t.AccentPressed);
        }
        if (d.Buttons == StyledButtonStyle.Outline) yield return ("hotkeyOnAccent", t.HotkeyOnAccent, "accentPressed", t.AccentPressed);
    }

    /// <summary>
    /// Enabled states below 4.5:1. TV20e-6a listed five blue-accent cases (Modern Light / Dark accent and accent hover,
    /// Lights dark fixture accent hover); TV20e-6b darkened those accent tokens (owner decision), so there are none: the yellow
    /// hotkey and the white on-accent text both reach 4.5:1 on every accent surface.
    /// </summary>
    internal static readonly (string Theme, string Surface)[] AccentExceptions = [];

    private static int Chroma(uint c)
    {
        int r = (int)(c >> 24 & 0xFF), g = (int)(c >> 16 & 0xFF), b = (int)(c >> 8 & 0xFF);
        return Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
    }

    [Fact]
    public void Hotkeys_are_red_family_readable_on_every_drawn_surface_and_the_accent_exceptions_are_explicit()
    {
        var failing = new List<(string, string)>();
        foreach (StyledTheme t in BuiltIns())
        {
            foreach (uint red in new[] { t.Hotkey, t.BarHotkey })
            {
                int r = (int)(red >> 24 & 0xFF), g = (int)(red >> 16 & 0xFF), b = (int)(red >> 8 & 0xFF);
                Assert.True(r >= g + 0x30 && r >= b + 0x30 && Math.Abs(g - b) <= 0x10, $"{t.Id}: {red:X8} is not a red");
                // Distinct from the neutral body text by hue, not only by lightness.
                Assert.True(Chroma(red) >= 0x40 && Chroma(t.Text) < 0x20, $"{t.Id}: {red:X8} vs text {t.Text:X8}");
            }
            // On the accent: a yellow (or GEM's pale red on black), never the plain on-accent white.
            Assert.True(Chroma(t.HotkeyOnAccent) >= 0x60, $"{t.Id}: hotkeyOnAccent {t.HotkeyOnAccent:X8} is not a hue");
            Assert.NotEqual(t.OnAccent, t.HotkeyOnAccent);
            foreach ((string token, uint color, string surface, uint bg) in HotkeySurfaces(t))
            {
                double ratio = ModernUiPolishTests.Contrast(color, bg);
                if (ratio >= 4.5) continue;
                failing.Add((t.Id, surface));
                Assert.Equal("hotkeyOnAccent", token);
                // A documented exception still reads like the theme's own on-accent text there.
                Assert.True(ratio >= ModernUiPolishTests.Contrast(t.OnAccent, bg) - 0.3, $"{t.Id}: {token} on {surface} {ratio:F2}");
                Assert.True(ModernUiPolishTests.Contrast(t.OnAccent, bg) < 4.75, $"{t.Id}: {surface} would allow a passing hue");
            }
        }
        Assert.Equal(AccentExceptions.OrderBy(x => x).ToArray(), failing.Distinct().OrderBy(x => x).ToArray());
    }

    [Fact]
    public void Built_in_hotkey_values_are_the_TV20e_6a_reds()
    {
        (string Id, uint Hotkey, uint Bar, uint Accent)[] expected =
        [
            ("modern-light", 0xB01C1CFF, 0xB01C1CFF, 0xFFFF80FF), ("modern-dark", 0xFFA8A8FF, 0xFFA8A8FF, 0xFFFF80FF),
            ("fixture-bevel", 0x961410FF, 0x961410FF, 0xFFE45CFF), ("fixture-lined", 0x8E1420FF, 0x8E1420FF, 0xFFA894FF),
            ("fixture-lights", 0xA8231CFF, 0xA8231CFF, 0xFFFF80FF), ("fixture-lights-dark", 0xFFBEB8FF, 0xFFA69EFF, 0xFFFF80FF),
        ];
        if (AtariAssets.Present("atari-st-gem")) expected = [.. expected, ("atari-st-gem", 0x9E0000FF, 0x9E0000FF, 0xFF9C9CFF)];
        foreach ((string id, uint hotkey, uint bar, uint accent) in expected)
        {
            StyledTheme t = PackagedThemes.Get(id);
            Assert.Equal((hotkey, bar, accent), (t.Hotkey, t.BarHotkey, t.HotkeyOnAccent));
            Assert.Equal(StyledHotkeyEmphasis.Color, t.Decoration.HotkeyEmphasis);
        }
    }

    [Fact]
    public void External_themes_keep_their_hotkey_overrides_and_inherit_the_new_reds()
    {
        StyledThemeCatalog catalog = StyledThemeCatalog.Discover(PackagedThemes.Directory);
        foreach ((string id, uint bar) in new[] { ("fixture-brand", 0x4F7FC4FFu), ("square-bevel-fixture", 0x000080FFu), ("fixture-bevel-child", 0x4F5A10FFu) })
        {
            StyledTheme t = catalog.Find(id)!.Theme!;
            StyledTheme b = StyledTheme.FromId(t.BaseId!) ?? catalog.Find(t.BaseId!)!.Theme!;
            Assert.Equal(bar, t.BarHotkey);                  // explicit override kept
            Assert.Equal(b.Hotkey, t.Hotkey);                // not overridden: inherited from the base
            Assert.Equal(b.HotkeyOnAccent, t.HotkeyOnAccent);
        }
        using var files = new ThemeTestFiles();
        StyledThemeLoadResult r = StyledThemeLoader.Load(files.Theme("red-override", ThemeTestFiles.Json("red-override", "fixture-bevel",
            """ "colors": { "hotkey": "#7A0000", "barHotkey": "#7A0000", "hotkeyOnAccent": "#FFD700" } """)));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        StyledTheme o = StyledThemeCatalog.Build([r, .. PackagedThemes.Data], files.Root, []).Find("red-override")!.Theme!;
        Assert.Equal((0x7A0000FFu, 0x7A0000FFu, 0xFFD700FFu), (o.Hotkey, o.BarHotkey, o.HotkeyOnAccent));
    }

    // ── (C) Group box ───────────────────────────────────────────────────────────────────────────────────────────────

    private sealed class CustomGroupBox(TRect r, string title) : TGroupBox(r, title)
    {
        public override void Draw() => base.Draw();
    }

    [Fact]
    public void Group_box_ring_and_caption_come_from_its_own_draw_and_leave_no_keep_cell()
    {
        using var scene = new ControlsE6aScene().ShowGroupBoxes();
        SemanticSnapshot s = scene.Capture();
        var owners = new int[s.Columns * s.Rows];
        CellTreatmentMask.BuildModel(s, new byte[owners.Length], owners);
        foreach (TGroupBox g in scene.Groups)
        {
            int n = NodeOf(s, g);
            Assert.True(n >= 0, g.Title);
            SemanticNode node = s.Nodes[n];
            Assert.Equal(SemanticRole.GroupBox, node.Role);
            Assert.Equal(g.Title, node.Content!.Text);   // plain presentation text
            Assert.Equal(-1, node.Content.HotkeyOffset);
            // The cells the group owns in the cell writer's model (its children and fill child own the rest).
            TPoint o = g.Origin();
            var own = new List<(int X, int Y)>();
            for (int y = o.y; y < o.y + g.size.y; y++)
                for (int x = o.x; x < o.x + g.size.x; x++)
                    if (owners[y * s.Columns + x] == n) own.Add((x, y));
            if (!g.ShowBorder) { Assert.Empty(own); continue; }
            Assert.Equal(CellTreatment.Replace, node.Treatment);
            // Exactly its border ring.
            Assert.Equal(2 * g.size.x + 2 * (g.size.y - 2), own.Count);
            Assert.All(own, c => Assert.True(c.X == o.x || c.Y == o.y || c.X == o.x + g.size.x - 1 || c.Y == o.y + g.size.y - 1, $"{g.Title}: own cell {c} inside"));
            SemanticPart[] captions = s.PartsOf(node).ToArray().Where(p => p.Role == SemanticRole.Label).ToArray();
            if (g.TryGetTitleBlock(out int start, out int block, out int length, out _))
            {
                SemanticPart c = Assert.Single(captions);
                Assert.Equal(new CellRect(o.x + start, o.y, block, 1), c.Bounds);
                Assert.Equal(g.Title[..length], c.Text);
                Assert.Equal((int)g.TitleAlignment, c.Value);
                Assert.Equal(g.GetState(Views.sfDisabled) ? SemanticState.None : SemanticState.Enabled, c.State & SemanticState.Enabled);
            }
            else Assert.Empty(captions);
            // Its fill child is Replace (blank cells): no classic grey anywhere in the group.
            for (int i = n + 1; i < s.Nodes.Length && s.Nodes[i].Depth > node.Depth; i++)
                if (s.Nodes[i].Parent == n && s.Nodes[i].TypeName == "Background")
                    Assert.Equal((SemanticRole.Group, CellTreatment.Replace), (s.Nodes[i].Role, s.Nodes[i].Treatment));
        }
        // No Keep cell is left in any group box's rectangle (styled mask).
        var mask = new byte[s.Columns * s.Rows];
        CellTreatmentMask.BuildStyled(s, mask, textAvailable: true);
        foreach (TGroupBox g in scene.Groups)
        {
            TPoint o = g.Origin();
            for (int y = o.y; y < o.y + g.size.y; y++)
                for (int x = o.x; x < o.x + g.size.x; x++)
                    Assert.NotEqual(CellTreatmentMask.Keep, mask[y * s.Columns + x]);
        }
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void Group_box_children_never_paint_its_ring_and_the_caption_plate_stays_in_the_title_cells(float d)
    {
        using var scene = new ControlsE6aScene().ShowGroupBoxes();
        SemanticSnapshot s = scene.Capture();
        foreach (StyledTheme t in BuiltIns())
        {
            (StyledInstanceBatch batch, StyledProjectionInput input) = StyledThemeRenderingTests.Project(s, t, density: d);
            foreach (TGroupBox g in scene.Groups.Where(g => g.ShowBorder))
            {
                int n = NodeOf(s, g);
                CellRect inner = new(s.Nodes[n].Bounds.X + 1, s.Nodes[n].Bounds.Y + 1, s.Nodes[n].Bounds.Width - 2, s.Nodes[n].Bounds.Height - 2);
                for (int i = n + 1; i < s.Nodes.Length && s.Nodes[i].Depth > s.Nodes[n].Depth; i++)
                    Assert.True(Contains(inner, input.PainterClips[i]), $"{t.Id} {g.Title}: child {s.Nodes[i].TypeName} paints {input.PainterClips[i]}");
                // Caption plates (the group surface over the title cells) never leave the title block.
                foreach (SemanticPart c in s.PartsOf(s.Nodes[n]).ToArray().Where(p => p.Role == SemanticRole.Label))
                {
                    PxRect block = Px(c.Bounds, d);
                    Assert.Contains(batch.Underlay.ToArray(), i => i.FillRgba == t.Panel && Inside(block, i.X0, i.Y0, i.X1, i.Y1)
                        && Inside(block, i.ClipX0, i.ClipY0, i.ClipX1, i.ClipY1));
                    // The caption is drawn once, as UI text, in the title block.
                    Assert.Contains(batch.Text.ToArray(), q => Inside(block, q.ClipX0, q.ClipY0, q.ClipX1, q.ClipY1)
                        && q.Color == ((s.Nodes[n].State & SemanticState.Enabled) != 0 ? t.Text : t.TextDisabled));
                }
            }
        }
    }

    [Fact]
    public void Group_box_caption_keeps_its_cell_glyphs_without_the_text_path_and_a_custom_draw_falls_back()
    {
        using var scene = new ControlsE6aScene().ShowGroupBoxes();
        SemanticSnapshot s = scene.Capture();
        TGroupBox disks = scene.Groups[0];
        SemanticPart caption = s.PartsOf(s.Nodes[NodeOf(s, disks)]).ToArray().Single(p => p.Role == SemanticRole.Label);
        var mask = new byte[s.Columns * s.Rows];
        CellTreatmentMask.BuildStyled(s, mask, textAvailable: false);
        for (int x = caption.Bounds.X; x < caption.Bounds.Right; x++)
            Assert.Equal(CellTreatmentMask.GlyphOnly, mask[caption.Bounds.Y * s.Columns + x]);
        (_, StyledProjectionInput input) = StyledThemeRenderingTests.Project(s, StyledTheme.Light, text: false);
        for (int x = caption.Bounds.X; x < caption.Bounds.Right; x++)
            Assert.Equal(StyledTheme.Light.Text, input.GlyphColors[caption.Bounds.Y * s.Columns + x]);

        var custom = new CustomGroupBox(new TRect(40, 20, 60, 24), "Custom");
        scene.Dialog!.Insert(custom);
        scene.App.Redraw();
        SemanticSnapshot c = scene.Capture();
        SemanticNode cn = c.Nodes[NodeOf(c, custom)];
        Assert.Equal((SemanticRole.Unknown, CellTreatment.Keep), (cn.Role, cn.Treatment));
        Assert.True((cn.State & SemanticState.Fallback) != 0);
    }

    // ── (D) Progress bar ────────────────────────────────────────────────────────────────────────────────────────────

    private sealed class CustomProgress(TRect r) : TProgressBar(r)
    {
        public override void Draw() => base.Draw();
    }

    [Fact]
    public void Progress_parts_are_the_cells_its_draw_fills_and_the_fill_is_proportional()
    {
        using var scene = new ControlsE6aScene();
        foreach ((long percent, int steps) in new (long, int)[] { (0, 0), (40, 5), (99, 17), (100, 60) })
        {
            scene.ShowProgress(percent, steps);
            SemanticSnapshot s = scene.Capture();
            foreach (TProgressBar bar in scene.Bars)
            {
                SemanticNode node = s.Nodes[NodeOf(s, bar)];
                Assert.Equal((SemanticRole.ProgressBar, CellTreatment.Replace), (node.Role, node.Treatment));
                Assert.Equal(bar.IsIndeterminate, (node.State & SemanticState.Indeterminate) != 0);
                Assert.Equal(bar.IsIndeterminate ? 0 : bar.Percent, node.Content!.RangeValue);
                SemanticPart[] parts = s.PartsOf(node).ToArray();
                TPoint o = bar.Origin();
                SemanticPart track = parts.Single(p => p.Role == SemanticRole.ProgressBar && p.Index == 0);
                Assert.Equal(new CellRect(o.x, o.y, bar.BarWidth, 1), track.Bounds);
                (int start, int length) = bar.IsIndeterminate ? bar.GetActivityCells() : (0, bar.FilledCells);
                SemanticPart[] fill = parts.Where(p => p.Role == SemanticRole.ProgressBar && p.Index == 1).ToArray();
                if (length == 0) Assert.Empty(fill);
                else Assert.Equal(new CellRect(o.x + start, o.y, length, 1), Assert.Single(fill).Bounds);
                // The percentage column keeps its glyphs (drawn once, by the cells), exactly where Draw writes it.
                bool column = bar.ShowPercentage && bar.size.x > TProgressBar.PercentageWidth;
                SemanticPart[] pct = parts.Where(p => p.Role == SemanticRole.StaticText).ToArray();
                Assert.Equal(column ? 1 : 0, pct.Length);
                if (column) Assert.Equal((new CellRect(o.x + bar.BarWidth, o.y, TProgressBar.PercentageWidth, 1), CellTreatment.GlyphOnly), (pct[0].Bounds, pct[0].Treatment));

                foreach (float d in new[] { 1f, 2f })
                    foreach (StyledTheme t in BuiltIns())
                    {
                        (StyledInstanceBatch b, _) = StyledThemeRenderingTests.Project(s, t, density: d);
                        bool enabled = !bar.GetState(Views.sfDisabled);
                        PxRect cells = Px(track.Bounds, d);
                        StyledShapeInstance[] fills = b.Underlay.ToArray().Where(i => i.FillRgba == (enabled ? t.Accent : t.TextDisabled)
                            && i.Y0 >= cells.Y0 && i.Y1 <= cells.Y1 && i.X0 >= cells.X0 - 0.01f && i.X1 <= cells.X1 + 0.01f && i.Border == 0
                            && i.Y1 - i.Y0 > 3f * MathF.Max(1f, MathF.Round(d)) && i.X1 - i.X0 > 3f * MathF.Max(1f, MathF.Round(d))).ToArray();   // not a 1-unit bevel edge
                        if (length == 0) { Assert.Empty(fills); continue; }
                        StyledShapeInstance f = Assert.Single(fills);
                        // Proportional to the filled cells (to a device pixel: square themes snap).
                        float inner = cells.Width - 0.4f * CellW * d;   // the track box's width (0.2 cell in at each side)
                        float edge = t.Decoration.Fields == StyledFieldStyle.Sunken ? 6f * MathF.Max(1f, MathF.Round(d))
                            : t.Decoration.Corners == StyledCornerStyle.Square ? 4f * MathF.Max(1f, MathF.Round(d)) : 0f;
                        float expected = (inner - edge) * length / track.Bounds.Width;
                        Assert.InRange(f.X1 - f.X0, expected - 2f, expected + 2f);
                    }
            }
        }
    }

    [Fact]
    public void Progress_value_changes_that_change_nothing_drawn_reuse_the_scene_and_a_custom_draw_falls_back()
    {
        using var scene = new ControlsE6aScene().ShowProgress(40, 5);
        TProgressBar bar = scene.Bars[0];
        SemanticSnapshot a = scene.Capture();
        bar.Value += 1;   // 1 byte of 250 MiB: same cells, same percentage
        SemanticSnapshot b = scene.Capture();
        Assert.True(b.SharesSceneWith(a));
        bar.Value = bar.Maximum / 2;
        SemanticSnapshot c = scene.Capture();
        Assert.False(c.SharesSceneWith(b));
        Assert.Equal(50, c.Nodes[NodeOf(c, bar)].Content!.RangeValue);
        // Theme switch while the value changes: each projection reads only its snapshot.
        (StyledInstanceBatch l, _) = StyledThemeRenderingTests.Project(c, StyledTheme.Light);
        (StyledInstanceBatch w, _) = StyledThemeRenderingTests.Project(c, PackagedThemes.Bevel);
        Assert.Contains(l.Underlay.ToArray(), i => i.FillRgba == StyledTheme.Light.Accent);
        Assert.Contains(w.Underlay.ToArray(), i => i.FillRgba == PackagedThemes.Bevel.Accent);

        var custom = new CustomProgress(new TRect(2, 13, 20, 14)) { Value = 30 };
        scene.Dialog!.Insert(custom);
        scene.App.Redraw();
        SemanticSnapshot f = scene.Capture();
        SemanticNode cn = f.Nodes[NodeOf(f, custom)];
        Assert.Equal((SemanticRole.Unknown, CellTreatment.Keep), (cn.Role, cn.Treatment));
        Assert.True((cn.State & SemanticState.Fallback) != 0);
    }

    // ── (E) File information pane ───────────────────────────────────────────────────────────────────────────────────

    private sealed class CustomInfoPane(TRect r) : TFileInfoPane(r)
    {
        public override void Draw() => base.Draw();
    }

    [Fact]
    public void Info_pane_is_glyph_only_with_theme_text_colours_on_every_cell()
    {
        using var scene = new ControlsE6aScene().ShowFileDialog(focus: 1);
        SemanticSnapshot s = scene.Capture();
        TFileInfoPane pane = scene.InfoPane!;
        SemanticNode node = s.Nodes[NodeOf(s, pane)];
        Assert.Equal((SemanticRole.InfoPane, CellTreatment.GlyphOnly), (node.Role, node.Treatment));
        Assert.Equal(pane.FileBlock.name, node.Content!.Text);
        foreach (StyledTheme t in BuiltIns())
        {
            (StyledInstanceBatch b, StyledProjectionInput input) = StyledThemeRenderingTests.Project(s, t);
            foreach (CellRect v in s.VisibleOf(node))
                for (int y = v.Y; y < v.Bottom; y++)
                    for (int x = v.X; x < v.Right; x++)
                        Assert.Equal(y - node.Bounds.Y == 1 ? t.ListText : t.TextSecondary, input.GlyphColors[y * s.Columns + x]);
            Assert.True(ModernUiPolishTests.Contrast(t.ListText, t.List) >= 4.5 && ModernUiPolishTests.Contrast(t.TextSecondary, t.List) >= 4.5, t.Id);
            // A list-style well inside the pane's cells (no fake affordance: no hover / accent fill there).
            PxRect cells = Px(node.Bounds, 1f);
            Assert.Contains(b.Underlay.ToArray(), i => i.FillRgba == t.List && Inside(cells, i.X0, i.Y0, i.X1, i.Y1));
            Assert.DoesNotContain(b.Underlay.ToArray(), i => (i.FillRgba == t.Accent || i.FillRgba == t.ListHover) && Inside(cells, i.X0, i.Y0, i.X1, i.Y1));
        }
        // Selection change: the next focused file updates the content (the pane redraws on cmFileFocused).
        scene.Files!.fileList!.FocusItem(4);
        scene.App.Redraw();
        SemanticSnapshot s2 = scene.Capture();
        Assert.Equal(pane.FileBlock.name, s2.Nodes[NodeOf(s2, pane)].Content!.Text);

        var custom = new CustomInfoPane(new TRect(1, 1, 20, 4));
        scene.Files.Insert(custom);
        scene.App.Redraw();
        SemanticSnapshot c = scene.Capture();
        Assert.Equal(SemanticRole.Unknown, c.Nodes[NodeOf(c, custom)].Role);
    }

    // ── (F) History popup ───────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void History_popup_is_a_popup_panel_whose_close_gadget_is_drawn_where_the_hit_map_clicks(float d)
    {
        using var scene = new ControlsE6aScene().ShowFileDialog(focus: 1, history: true);
        SemanticSnapshot s = scene.Capture();
        int w = NodeOf(s, scene.HistoryWindow!);
        Assert.True((s.Nodes[w].State & SemanticState.Popup) != 0);
        int f = Enumerable.Range(w + 1, s.Nodes.Length - w - 1).First(i => s.Nodes[i].Parent == w && s.Nodes[i].Role == SemanticRole.Frame);
        SemanticPart close = s.PartsOf(s.Nodes[f]).ToArray().Single(p => p.Role == SemanticRole.CloseButton);
        int cw = (int)(CellW * d), ch = (int)(CellH * d);
        foreach (StyledTheme t in BuiltIns())
        {
            (StyledInstanceBatch b, _) = StyledThemeRenderingTests.Project(s, t, density: d);
            // No title band: nothing in the title surfaces over the popup's top row.
            PxRect top = Px(new CellRect(s.Nodes[w].Bounds.X, s.Nodes[w].Bounds.Y, s.Nodes[w].Bounds.Width, 1), d);
            Assert.DoesNotContain(b.Underlay.ToArray(), i => (i.FillRgba == t.TitleActive || i.FillRgba == t.TitleInactive)
                && i.X1 - i.X0 > (s.Nodes[w].Bounds.Width - 2) * cw && Inside(top, i.ClipX0, i.ClipY0, i.ClipX1, i.ClipY1));
            // The gadget is drawn in the box the shared geometry (and so the hit map) gives.
            var g = new StyledChromeGeometry(t, cw, ch, d);
            Assert.True(g.GadgetBox(s, f, close, out PxRect box, out _));
            bool drawn = b.Overlay.ToArray().Any(i => Inside(box, i.X0, i.Y0, i.X1, i.Y1) && i.FillA > 0)
                || b.Underlay.ToArray().Any(i => Math.Abs(i.X0 - box.X0) < 0.6f && Math.Abs(i.Y0 - box.Y0) < 0.6f);
            Assert.True(drawn, $"{t.Id} @{d}x: no close gadget drawn at {box}");
            // The list inside has no frame of its own (popup surface) and the scroll bars are styled.
            int list = NodeOf(s, scene.HistoryWindow!.Viewer!);
            Assert.Equal(SemanticRole.ListBox, s.Nodes[list].Role);
        }
    }

    private sealed class CountingHistoryWindow(TRect r, ushort id) : THistoryWindow(r, id)
    {
        public int Closes;
        public override void HandleEvent(ref TEvent ev)
        {
            if (ev.What == Events.evCommand && ev.message.command == Views.cmClose
                && (ev.message.infoPtr == null || ReferenceEquals(ev.message.infoPtr, this)))
            {
                Closes++;
                ClearEvent(ref ev);
                return;
            }
            base.HandleEvent(ref ev);
        }
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void A_press_on_the_drawn_history_close_gadget_acts_exactly_once_through_the_real_SDL_event_path(float d)
    {
        foreach (StyledTheme theme in (StyledTheme[])[PackagedThemes.Bevel, .. PackagedThemes.LinedThemes, PackagedThemes.Lights, StyledTheme.Light])
        {
            using var scene = new ControlsE6aScene().ShowFileDialog(focus: 1);
            var commands = new TCommandSet();
            TView.GetCommands(commands);
            var driver = new SDLGpuDriver();
            try
            {
                THistory h = scene.History!;
                TRect r = h.Link!.GetBounds();
                r.a.x--; r.b.x++; r.b.y += 7; r.a.y--;
                TRect p = h.owner!.GetExtent();
                r.Intersect(p);
                r.b.y--;
                var popup = new CountingHistoryWindow(r, ControlsE6aScene.HistoryId);
                h.owner.Insert(popup);
                popup.Select();
                TView.EnableCommand(Views.cmClose);
                scene.App.Redraw();
                ushort cols = (ushort)scene.Screen.Width, rows = (ushort)scene.Screen.Height;
                SdlDisplayScale scale = d == 1f ? SdlDisplayScale.Identity
                    : SdlDisplayScale.Create(cols * CellW, rows * CellH, (int)(cols * CellW * d), (int)(rows * CellH * d), d);
                driver.AttachForTest(SdlCellMetrics.ForDensity(CellW, CellH, d), scale, cols, rows);
                TDisplay.driver = scene.Driver;
                SemanticSnapshot s = scene.Capture();
                driver.SetStyledInputForTesting(s, theme);
                int f = Enumerable.Range(0, s.Nodes.Length).First(i => s.Nodes[i].Role == SemanticRole.Frame && s.Nodes[i].Parent == NodeOf(s, popup));
                SemanticPart close = s.PartsOf(s.Nodes[f]).ToArray().Single(q => q.Role == SemanticRole.CloseButton);
                int cw = (int)(CellW * d), ch = (int)(CellH * d);
                Assert.True(new StyledChromeGeometry(theme, cw, ch, d).GadgetBox(s, f, close, out PxRect box, out PxRect hit));
                float x = (hit.X0 + hit.X1) * 0.5f, y = (hit.Y0 + hit.Y1) * 0.5f;
                Gesture(driver, scene, d, (x, y, 'd'), (x, y, 'u'));
                Assert.Equal(1, popup.Closes);
                Assert.Same(popup, popup.owner!.current);   // nothing else happened (no drag, focus kept)
            }
            finally
            {
                driver.SetStyledInputForTesting(null, null);
                TView.SetCommands(commands);
            }
        }
    }

    private static void Gesture(SDLGpuDriver driver, ControlsE6aScene scene, float d, params (float Px, float Py, char Kind)[] steps)
    {
        foreach ((float px, float py, char kind) in steps)
        {
            float x = (px + 0.5f) / d, y = (py + 0.5f) / d;
            SDL3.SDL.Event e = default;
            bool down = kind == 'd';
            SDL3.SDL.EventType type = down ? SDL3.SDL.EventType.MouseButtonDown : SDL3.SDL.EventType.MouseButtonUp;
            e.Button = new SDL3.SDL.MouseButtonEvent { Type = type, Button = 1, Down = down, Clicks = 1, X = x, Y = y };
            e.Type = (uint)type;
            driver.DrainForTesting([e]);
        }
        TDisplay.driver = scene.Driver;
        for (int i = 0; i < 256; i++)
        {
            TEvent ev = default;
            scene.App.GetEvent(ref ev);
            if (ev.What == Events.evNothing) { if (!TEventQueue.HasPendingWork) break; continue; }
            scene.App.HandleEvent(ref ev);
        }
    }

    // ── (G) Indicator ───────────────────────────────────────────────────────────────────────────────────────────────

    private sealed class CustomIndicator(TRect r) : TIndicator(r)
    {
        public override void Draw() => base.Draw();
    }

    [Theory]
    [InlineData(12, 5, true)]
    [InlineData(1, 1, false)]
    [InlineData(123456, 76, true)]
    public void Indicator_run_is_exactly_the_cells_its_draw_writes_and_the_line_fill_is_not_kept(int line, int column, bool modified)
    {
        using var scene = new ControlsE6aScene().ShowEditor(12, 5, modified: true);
        TIndicator ind = scene.Indicator!;
        ind.SetValue(new TPoint(column - 1, line - 1), modified);
        scene.App.Redraw();
        SemanticSnapshot s = scene.Capture();
        SemanticNode node = s.Nodes[NodeOf(s, ind)];
        Assert.Equal((SemanticRole.Indicator, CellTreatment.Replace), (node.Role, node.Treatment));
        Assert.Equal($"{line}:{column}", node.Content!.Text);
        SemanticPart[] parts = s.PartsOf(node).ToArray();
        SemanticPart run = parts.Single(p => p.Index == 0);
        Assert.Equal(CellTreatment.GlyphOnly, run.Treatment);
        string text = "";
        for (int x = run.Bounds.X; x < run.Bounds.Right; x++) text += scene.Screen.GetChar((uint)x, (uint)run.Bounds.Y).Character;
        Assert.Equal($" {line}:{column} ", text);
        Assert.Equal(':', scene.Screen.GetChar((uint)(node.Bounds.X + 8), (uint)node.Bounds.Y).Character);
        Assert.Equal(modified, parts.Any(p => p.Index == 1 && p.Bounds == new CellRect(node.Bounds.X, node.Bounds.Y, 1, 1)));
        // Every other cell of the indicator (the frame-line fill) is Replace: the glyphs '═' are not drawn.
        var mask = new byte[s.Columns * s.Rows];
        CellTreatmentMask.BuildStyled(s, mask, textAvailable: true);
        for (int x = node.Bounds.X; x < node.Bounds.Right; x++)
        {
            bool kept = run.Bounds.Contains(x, node.Bounds.Y) || (modified && x == node.Bounds.X);
            Assert.Equal(kept ? CellTreatmentMask.GlyphOnly : CellTreatmentMask.Replace, mask[node.Bounds.Y * s.Columns + x]);
        }
        foreach (float d in new[] { 1f, 2f })
            foreach (StyledTheme t in BuiltIns())
            {
                (StyledInstanceBatch b, StyledProjectionInput input) = StyledThemeRenderingTests.Project(s, t, density: d);
                Assert.Equal(t.TextSecondary, input.GlyphColors[run.Bounds.Y * s.Columns + run.Bounds.X + 1]);
                // On the docked bottom edge of TEditWindow the plates stop at the frame's inner line: nothing of the
                // indicator covers the frame lines below its row or leaves the window's cells.
                PxRect row = Px(new CellRect(node.Bounds.X, node.Bounds.Y, node.Bounds.Width, 1), d);
                CellRect wb = s.Nodes[node.Parent].Bounds;
                var g = new StyledChromeGeometry(t, (int)(CellW * d), (int)(CellH * d), d);
                PxRect panel = g.Panel(wb, (s.Nodes[node.Parent].State & SemanticState.DockedRight) != 0, (s.Nodes[node.Parent].State & SemanticState.DockedBottom) != 0);
                float inside = panel.Y1 - g.FrameInset(panel);
                foreach (StyledShapeInstance i in b.Underlay)
                    if (i.FillRgba == t.Panel && i.Border == 0 && Inside(row, i.X0, i.Y0, i.X1, i.Y1) && i.Y0 >= row.Y0 - 0.01f)
                        Assert.True(i.Y1 <= inside + 0.01f, $"{t.Id} @{d}x: a plate reaches {i.Y1} below the frame's inside {inside}");
            }
    }

    [Fact]
    public void Inactive_editor_hides_its_indicator_and_a_custom_indicator_falls_back()
    {
        using var scene = new ControlsE6aScene().ShowEditor(3, 1, modified: true, inactive: true);
        SemanticSnapshot s = scene.Capture();
        Assert.DoesNotContain(s.Nodes.ToArray(), n => n.Role == SemanticRole.Indicator);
        var custom = new CustomIndicator(new TRect(30, 0, 44, 1));
        scene.Other!.Insert(custom);
        scene.App.Redraw();
        SemanticSnapshot c = scene.Capture();
        int i = NodeOf(c, custom);
        Assert.Equal((SemanticRole.Unknown, CellTreatment.Keep), (c.Nodes[i].Role, c.Nodes[i].Treatment));
        Assert.True((c.Nodes[i].State & SemanticState.Fallback) != 0);
    }

    // ── Shared invariants ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Captures_are_immutable_and_reused_while_nothing_changes_and_projection_never_mutates_core_cells()
    {
        using var scene = new ControlsE6aScene();
        foreach (Action show in new Action[] { () => scene.ShowGroupBoxes(), () => scene.ShowProgress(), () => scene.ShowFileDialog(1, true), () => scene.ShowEditor() })
        {
            show();
            SemanticSnapshot a = scene.Capture(), b = scene.Capture();
            Assert.True(b.SharesSceneWith(a));
            var before = new TScreenChar[scene.Screen.Width * scene.Screen.Height];
            for (uint y = 0; y < scene.Screen.Height; y++)
                for (uint x = 0; x < scene.Screen.Width; x++) before[y * scene.Screen.Width + x] = scene.Screen.GetChar(x, y);
            foreach (StyledTheme t in BuiltIns()) StyledThemeRenderingTests.Project(a, t);
            for (uint y = 0; y < scene.Screen.Height; y++)
                for (uint x = 0; x < scene.Screen.Width; x++) Assert.Equal(before[y * scene.Screen.Width + x], scene.Screen.GetChar(x, y));
        }
    }
}
