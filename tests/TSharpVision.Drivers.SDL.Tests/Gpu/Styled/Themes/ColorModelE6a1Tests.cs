using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Rendering.GlyphComposition;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-6a-1, device-free: the theme cell palette (built-ins, JSON, inheritance, the physical fallback), the frame's cell
/// table, the explicit RGB channels in the vertex and cluster builds per treatment, the CPU fallback, and RGB-only
/// changes through the semantic capture.
/// </summary>
public sealed unsafe class ColorModelE6a1Tests
{
    private const int CellW = 8, CellH = 16;
    private static readonly TColorRGB Orange = new(0xFF8000), Teal = new(0x008080), Odd = new(0x1234AB);

    internal static readonly StyledTheme[] BuiltIns = PackagedThemes.All.ToArray();

    // ── Cell palettes of the built-in themes ─────────────────────────────────

    [Fact]
    public void Every_built_in_theme_has_its_own_complete_cell_palette()
    {
        Assert.Equal(6, BuiltIns.Length);
        foreach (StyledTheme t in BuiltIns)
        {
            Assert.Equal(StyledCellPalette.Count, t.CellPalette.ArgbSpan.Length);
            Assert.False(t.CellPalette.SameColors(StyledCellPalette.Vga), $"{t.Id} uses the VGA table");
            foreach (uint c in t.CellPalette.ArgbSpan) Assert.Equal(0xFF000000u, c & 0xFF000000u);   // opaque
        }
        for (int a = 0; a < BuiltIns.Length; a++)
            for (int b = a + 1; b < BuiltIns.Length; b++)
                Assert.False(BuiltIns[a].CellPalette.SameColors(BuiltIns[b].CellPalette), $"{BuiltIns[a].Id} = {BuiltIns[b].Id}");
    }

    private static double Distance(uint a, uint b)
    {
        int dr = (int)((a >> 16) & 0xFF) - (int)((b >> 16) & 0xFF);
        int dg = (int)((a >> 8) & 0xFF) - (int)((b >> 8) & 0xFF);
        int db = (int)(a & 0xFF) - (int)(b & 0xFF);
        return Math.Sqrt(dr * dr + dg * dg + db * db);
    }

    private static double Chroma(uint c)
    {
        int r = (int)((c >> 16) & 0xFF), g = (int)((c >> 8) & 0xFF), b = (int)(c & 0xFF);
        return Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
    }

    [Fact]
    public void Content_hues_stay_distinguishable_in_every_built_in_palette()
    {
        foreach (StyledTheme t in BuiltIns)
        {
            ReadOnlySpan<uint> p = t.CellPalette.ArgbSpan;
            for (int i = 0; i < 16; i++)
                for (int j = i + 1; j < 16; j++)
                    Assert.True(Distance(p[i], p[j]) >= 40, $"{t.Id}: index {i} and {j} are too close ({Distance(p[i], p[j]):F0})");
            // The chromatic indices (all but black, both greys and white) keep a visible hue: no collapse into greys.
            foreach (int i in new[] { 1, 2, 3, 4, 5, 6, 9, 10, 11, 12, 13, 14 })
                Assert.True(Chroma(p[i]) >= 60, $"{t.Id}: index {i} lost its hue ({p[i]:X8})");
        }
    }

    // ── JSON, inheritance, validation ─────────────────────────────────────────

    [Fact]
    public void An_external_theme_overrides_cell_colours_by_name_and_inherits_the_rest()
    {
        using var files = new ThemeTestFiles();
        var parent = StyledThemeLoader.Load(files.Theme("parent", ThemeTestFiles.Json("parent", "windows-31", extra: """
            "cellPalette": { "blue": "#102030", "yellow": "#FFEE00" }
            """)));
        var child = StyledThemeLoader.Load(files.Theme("child", ThemeTestFiles.Json("child", "parent", extra: """
            "cellPalette": { "yellow": "#ABCDEF" }
            """)));
        var plain = StyledThemeLoader.Load(files.Theme("plain", ThemeTestFiles.Json("plain", "macos-dark")));
        Assert.True(parent.IsValid, string.Join("; ", parent.Errors));
        Assert.True(child.IsValid, string.Join("; ", child.Errors));
        Assert.Equal(0x102030u, parent.Definition!.CellPalette[1]);

        StyledThemeCatalog c = StyledThemeCatalog.Build([parent, child, plain, .. PackagedThemes.Data], files.Root, []);
        StyledTheme p = c.Find("parent")!.Theme!, k = c.Find("child")!.Theme!, n = c.Find("plain")!.Theme!;
        Assert.Equal(0xFF102030u, p.CellPalette[1]);
        Assert.Equal(0xFFFFEE00u, p.CellPalette[14]);
        Assert.Equal(PackagedThemes.Windows31.CellPalette[4], p.CellPalette[4]);    // inherited from the built-in
        Assert.Equal(0xFF102030u, k.CellPalette[1]);                             // inherited from the parent
        Assert.Equal(0xFFABCDEFu, k.CellPalette[14]);
        // A theme without the section: the base's palette instance (TV20e-7: the base is the data theme of this build).
        Assert.Same(c.Find("macos-dark")!.Theme!.CellPalette, n.CellPalette);
        Assert.Equal(PackagedThemes.MacOSDark.CellPalette, n.CellPalette);
        Assert.Same(PackagedThemes.Windows31.CellPalette, PackagedThemes.Windows31.CellPalette);
    }

    [Theory]
    [InlineData(""" "cellPalette": { "purple": "#102030" } """, "cellPalette.purple: unknown cell color")]
    [InlineData(""" "cellPalette": { "blue": "#10203040" } """, "cellPalette.blue: expected \"#RRGGBB\"")]
    [InlineData(""" "cellPalette": { "blue": "102030" } """, "cellPalette.blue: expected \"#RRGGBB\"")]
    [InlineData(""" "cellPalette": { "blue": 5 } """, "cellPalette.blue: expected \"#RRGGBB\"")]
    [InlineData(""" "cellPalette": [] """, "cellPalette")]
    public void Invalid_cell_palettes_make_the_theme_invalid(string extra, string error)
    {
        using var files = new ThemeTestFiles();
        StyledThemeLoadResult r = StyledThemeLoader.Load(files.Theme("bad", ThemeTestFiles.Json("bad", extra: extra)));
        Assert.False(r.IsValid);
        Assert.Contains(r.Errors, e => e.Contains(error, StringComparison.Ordinal));
    }

    [Fact]
    public void The_schema_lists_the_sixteen_cell_colours()
    {
        string schema = File.ReadAllText(Path.Combine(StyledThemeEngineTests.RepositoryRoot(), "themes", "theme.schema.json"));
        using var doc = System.Text.Json.JsonDocument.Parse(schema);
        var props = doc.RootElement.GetProperty("properties").GetProperty("cellPalette").GetProperty("properties");
        Assert.Equal(StyledCellPalette.Names.Order(), props.EnumerateObject().Select(p => p.Name).Order());
    }

    // ── Frame tables and the physical palette ────────────────────────────────

    [Fact]
    public void Classic_frames_keep_their_table_and_styled_frames_use_the_theme_palette()
    {
        GpuPhysicalPalette amber = GpuPhysicalPalette.All.First(p => !p.IsIdentity);
        StyledCellPalette theme = StyledTheme.Dark.CellPalette;
        Assert.True(TerminalGpuPipeline.FrameCellTable(false, theme, GpuPhysicalPalette.Default, false).SequenceEqual(GpuPhysicalPalette.Default.ArgbSpan));
        Assert.True(TerminalGpuPipeline.FrameCellTable(false, theme, amber, true).SequenceEqual(GpuPhysicalPalette.Default.ArgbSpan));
        Assert.True(TerminalGpuPipeline.FrameCellTable(false, theme, amber, false).SequenceEqual(amber.ArgbSpan));
        Assert.True(TerminalGpuPipeline.FrameCellTable(true, theme, amber, true).SequenceEqual(theme.ArgbSpan));

        // Final-frame pass: the cell pass uses the theme table untouched (the pass transforms the whole frame once).
        Assert.Same(theme, theme.ForCellPass(amber, finalFrame: true));
        Assert.Same(theme, theme.ForCellPass(GpuPhysicalPalette.Default, finalFrame: false));
        // Cell-table fallback: the theme table under the physical palette, cached per pair.
        StyledCellPalette fallback = theme.ForCellPass(amber, finalFrame: false);
        Assert.Same(fallback, theme.ForCellPass(amber, finalFrame: false));
        for (int i = 0; i < 16; i++) Assert.Equal(amber.TransformArgb(theme[i]), fallback[i]);

        Assert.Null(TerminalGpuPipeline.ExplicitRgbTransform(GpuPhysicalPalette.Default, false));
        Assert.Null(TerminalGpuPipeline.ExplicitRgbTransform(amber, true));
        Assert.Same(amber, TerminalGpuPipeline.ExplicitRgbTransform(amber, false));
    }

    // ── Vertex build per treatment ────────────────────────────────────────────

    private sealed class Glyphs : IGpuGlyphSource
    {
        public GlyphPhase PhaseForCell(int column, int row, int cellWidth, int cellHeight) => default;
        public GpuGlyphKey CreateKey(char ch, GlyphPhase phase) => GpuGlyphKey.PhaseIndependent(ch);
        public byte[] GetAlpha(GpuGlyphKey key) => Enumerable.Repeat((byte)200, CellW * CellH).ToArray();
    }

    private static (List<(byte, byte, byte)> Bg, List<(byte, byte, byte)> Glyph) Build(ScreenBuffer s, ReadOnlySpan<uint> table,
        byte[]? mask = null, uint[]? glyphColors = null, GpuPhysicalPalette? transform = null, int cx = -1, int cy = -1, ushort cursor = 0)
    {
        using var atlas = new TerminalAtlas(CellW, CellH);
        var bg = new TerminalGpuPipeline.BgVertex[(s.Width * s.Height + 1) * 12];
        var glyph = new TerminalGpuPipeline.GlyphVertex[s.Width * s.Height * 6];
        int nb, ng;
        fixed (TerminalGpuPipeline.BgVertex* pb = bg)
        fixed (TerminalGpuPipeline.GlyphVertex* pg = glyph)
            TerminalGpuPipeline.BuildVertices(pb, pg, s, s.Width, s.Height, CellW, CellH, cx, cy, cursor, new Glyphs(), atlas,
                out nb, out ng, 2, table, false, mask ?? ReadOnlySpan<byte>.Empty, glyphColors ?? default, transform);
        return (bg.Take(nb).Where((_, i) => i % 6 == 0).Select(v => (v.R, v.G, v.B)).ToList(),
                glyph.Take(ng).Where((_, i) => i % 6 == 0).Select(v => (v.R, v.G, v.B)).ToList());
    }

    private static (byte, byte, byte) C(uint argb) => ((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    private static (byte, byte, byte) C(TColorRGB c) => (c.R, c.G, c.B);

    private static ScreenBuffer FourCells()
    {
        var s = new ScreenBuffer(4, 1);
        s.SetChar(0, 0, new TScreenChar('A', (TColorAttr)0x1E));                         // palette / palette
        s.SetChar(1, 0, new TScreenChar('B', (TColorAttr)0x1E, Orange, Teal));           // rgb / rgb
        s.SetChar(2, 0, new TScreenChar('C', (TColorAttr)0x1E, Orange, null));           // rgb fg / palette bg
        s.SetChar(3, 0, new TScreenChar('D', (TColorAttr)0x1E, null, new TColorRGB(0))); // palette fg / rgb black bg
        return s;
    }

    [Fact]
    public void Keep_cells_draw_palette_channels_from_the_table_and_explicit_channels_exactly()
    {
        foreach (StyledTheme theme in BuiltIns)
        {
            ReadOnlySpan<uint> t = theme.CellPalette.ArgbSpan;
            var (bg, glyph) = Build(FourCells(), t, mask: new byte[4]);
            Assert.Equal([C(t[1]), C(Teal), C(t[1]), (0, 0, 0)], bg);
            Assert.Equal([C(t[14]), C(Orange), C(Orange), C(t[14])], glyph);
        }
        // Classic (empty mask, VGA): palette cells are the 1.2 colours, explicit cells the same exact colours.
        ReadOnlySpan<uint> vga = GpuPhysicalPalette.Default.ArgbSpan;
        var (cb, cg) = Build(FourCells(), vga);
        Assert.Equal([C(vga[1]), C(Teal), C(vga[1]), (0, 0, 0)], cb);
        Assert.Equal([C(vga[14]), C(Orange), C(Orange), C(vga[14])], cg);
    }

    [Fact]
    public void GlyphOnly_keeps_an_explicit_foreground_over_the_theme_glyph_colour_and_Replace_draws_nothing()
    {
        ReadOnlySpan<uint> t = StyledTheme.Light.CellPalette.ArgbSpan;
        uint themeInk = 0x11223344;
        var (bg, glyph) = Build(FourCells(), t, mask: [1, 1, 1, 1], glyphColors: [themeInk, themeInk, themeInk, themeInk]);
        Assert.Empty(bg);                                                                  // GlyphOnly: no cell backgrounds
        Assert.Equal([(0x11, 0x22, 0x33), C(Orange), C(Orange), (0x11, 0x22, 0x33)], glyph);

        var (rb, rg) = Build(FourCells(), t, mask: [2, 2, 2, 2]);
        Assert.Empty(rb);
        Assert.Empty(rg);
    }

    [Fact]
    public void A_block_cursor_inverts_the_resolved_channels()
    {
        ReadOnlySpan<uint> t = StyledTheme.Dark.CellPalette.ArgbSpan;
        var (bg, glyph) = Build(FourCells(), t, mask: new byte[4], cx: 2, cy: 0, cursor: 100);
        Assert.Equal(C(Orange), bg[2]);     // explicit fg becomes the cell background
        Assert.Equal(C(t[1]), glyph[2]);    // palette bg (theme table) becomes the ink
    }

    [Fact]
    public void Only_the_physical_fallback_transforms_explicit_channels()
    {
        GpuPhysicalPalette amber = GpuPhysicalPalette.All.First(p => !p.IsIdentity);
        ReadOnlySpan<uint> table = StyledTheme.Light.CellPalette.ForCellPass(amber, finalFrame: false).ArgbSpan;
        var (bg, glyph) = Build(FourCells(), table, mask: new byte[4], transform: amber);
        Assert.Equal(C(table[1]), bg[0]);
        Assert.Equal(C(amber.TransformArgb(0xFF000000u | Teal.Rgb)), bg[1]);
        Assert.Equal(C(amber.TransformArgb(0xFF000000u | Orange.Rgb)), glyph[1]);
        Assert.Equal(C(amber.TransformArgb(0xFF000000u)), bg[3]);
    }

    // ── Clusters ─────────────────────────────────────────────────────────────

    private sealed class MonoClusters : IGpuClusterSource
    {
        public SdlClusterGlyph? GetCluster(ReadOnlySpan<char> cluster, int cells) =>
            new(Enumerable.Repeat((byte)255, cells * CellW * CellH * 4).ToArray(), cells * CellW, CellH, cells, false,
                SdlClusterCoverage.Full, SdlFallbackFontRole.Base, null, false);
    }

    [Fact]
    public void Cluster_ink_is_the_lead_explicit_foreground_and_not_remapped()
    {
        var s = new ScreenBuffer(6, 1);
        var row = new TDrawBuffer(s.Data);
        row.moveChar(0, ' ', 0x1E, 6);
        row.moveStr(0, "漢", 0x1E, Odd, Teal);
        row.moveStr(2, "字", 0x1E);
        using var atlas = new ClusterAtlas(CellW, CellH);
        var v = new TerminalGpuPipeline.GlyphVertex[36];
        int n;
        ReadOnlySpan<uint> t = PackagedThemes.MacOSLight.CellPalette.ArgbSpan;
        fixed (TerminalGpuPipeline.GlyphVertex* p = v)
            n = TerminalGpuPipeline.BuildClusterVertices(p, v.Length, s, 6, 1, CellW, CellH, -1, -1, 0, new MonoClusters(), atlas,
                t, new byte[6], default);
        Assert.Equal(12, n);
        Assert.Equal(C(Odd), (v[0].R, v[0].G, v[0].B));
        Assert.Equal(C(t[14]), (v[6].R, v[6].G, v[6].B));
        fixed (TerminalGpuPipeline.GlyphVertex* p = v)
            n = TerminalGpuPipeline.BuildClusterVertices(p, v.Length, s, 6, 1, CellW, CellH, 0, 0, 100, new MonoClusters(), atlas,
                t, new byte[6], default);
        Assert.Equal(C(Teal), (v[0].R, v[0].G, v[0].B));   // block cursor on the lead: its explicit background
    }

    // ── Semantic capture: RGB under shadows and rings ─────────────────────────

    [Fact]
    public void Shadow_and_cover_cells_carry_the_lower_cells_rgb_and_an_rgb_only_change_is_a_new_capture()
    {
        var a = new SemanticShadowCell(1, 2, 0x1E);
        var b = new SemanticShadowCell(1, 2, 0x1E, 0, TScreenChar.Pack(Teal));
        Assert.NotEqual(a, b);
        Assert.Equal(TScreenChar.RgbPresent | Teal.Rgb, b.BackgroundRgb);

        // UnshadowKeepCells: the Keep cell under a classic shadow gets its lower cell's attribute and RGB back.
        var screen = new ScreenBuffer(4, 1);
        screen.SetChar(1, 0, new TScreenChar('x', (TColorAttr)0x08));
        var snap = new SemanticSnapshot(1, 1, new SemanticSceneData(4, 1, [], [], []),
            [new SemanticShadowCell(1, 0, 0x1E, TScreenChar.Pack(Orange), TScreenChar.Pack(Teal))]);
        var state = new TerminalGpuPipeline.StyledCpuState { FrameMask = new byte[4] };
        ScreenBuffer? copy = TerminalGpuPipeline.UnshadowKeepCells(snap, screen, 4, 1, state);
        Assert.NotNull(copy);
        TScreenChar cell = copy!.GetChar(1, 0);
        Assert.Equal((TColorAttr)0x1E, cell.Attr);
        Assert.Equal(Orange, cell.ForegroundRgb);
        Assert.Equal(Teal, cell.BackgroundRgb);
        Assert.False(screen.GetChar(1, 0).HasRgbColors);   // the pinned cells are never written
    }
}
