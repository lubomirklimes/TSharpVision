using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>A stable digest of one projection (instances, text quads, logo quads, glyph colours, caret regions).</summary>
internal static class ThemeProjectionDigest
{
    public static ulong Of(StyledInstanceBatch b, StyledProjectionInput i)
    {
        ulong h = 1469598103934665603UL;
        void Add(ReadOnlySpan<byte> bytes) { foreach (byte x in bytes) { h ^= x; h *= 1099511628211UL; } }
        Add(MemoryMarshal.AsBytes(b.Instances));
        Add(BitConverter.GetBytes(b.UnderlayCount));
        Add(MemoryMarshal.AsBytes(b.Text));
        Add(MemoryMarshal.AsBytes(b.Image));
        Add(MemoryMarshal.AsBytes(i.GlyphColors.AsSpan()));
        foreach (CellRect r in i.CaretRegions) Add(BitConverter.GetBytes(r.X * 31 + r.Y * 17 + r.Width * 7 + r.Height));
        return h;
    }
}

/// <summary>
/// TV20e-1, device-free: the projection consumes the theme's metrics and decorations with the modern presentation
/// unchanged (golden digests recorded from the pre-TV20e-1 projection), a second decoration family through data only,
/// the logo, theme pinning with the scene, and theme switches that never touch cells or UI state.
/// </summary>
[Collection("SDL initialization")]
public sealed class StyledThemeRenderingTests
{
    private const int CellW = StyledClassicParityTests.CellW, CellH = StyledClassicParityTests.CellH;

    internal static (StyledInstanceBatch Batch, StyledProjectionInput Input) Project(SemanticSnapshot s, StyledTheme theme,
        int hoverX = -1, int hoverY = -1, bool text = true, float density = 1f)
    {
        var input = new StyledProjectionInput
        {
            Text = text ? new StyledTextAtlas(new FakeTextRasterizer()) : null, HoverX = hoverX, HoverY = hoverY,
        };
        var owners = new int[s.Columns * s.Rows];
        CellTreatmentMask.BuildModel(s, new byte[owners.Length], owners);
        input.Owners = owners;
        var batch = new StyledInstanceBatch();
        StyledSceneProjection.Project(s, (int)(CellW * density), (int)(CellH * density), density, theme, input, batch);
        return (batch, input);
    }

    private static StyledTheme Fixture() => StyledTheme.Light with
    {
        Id = "square-bevel-test", Source = StyledThemeSource.External,
        Decoration = new StyledDecoration
        {
            Corners = StyledCornerStyle.Square, Buttons = StyledButtonStyle.Bevel, Shadows = StyledShadowStyle.Hard,
            WindowButtons = StyledWindowButtonStyle.Square, CheckMark = StyledCheckMarkStyle.Cross, TitleAlignment = StyledTitleAlignment.Left,
        },
    };

    // ── Modern parity ────────────────────────────────────────────────────────

    /// <summary>
    /// TV20e-2a changed the built-in modern decoration and title typography (full-row ink-centred title band, four-sided
    /// list frames); the TV20e-1 data (the record defaults <c>new StyledDecoration()</c> / <c>new StyledTypography()</c>)
    /// reproduced the TV20d pixels exactly. TV20e-5 (owner decision) changed one thing for every theme, old data
    /// included: hotkey runs are emphasised by colour, not underlined (<see cref="StyledHotkeyEmphasis.Color"/> is the
    /// record default). The digests are re-pinned below, and the test proves that this is the <b>only</b> change: with
    /// <see cref="StyledHotkeyEmphasis.Underline"/> the underlay, glyph colours, caret and text coverage are identical,
    /// and the overlay differs only by the hotkey underlines.
    /// </summary>
    [Fact]
    public void Built_in_modern_projection_matches_the_TV20e5_digests_and_only_hotkey_runs_differ_from_underline()
    {
        foreach ((StyledTheme builtIn, bool menu, ulong golden, ulong current) in new[]
        {
            (StyledTheme.Light, false, LegacyDataLight, Tv20e5Light), (StyledTheme.Light, true, LegacyDataLightMenu, Tv20e5LightMenu),
            (StyledTheme.Dark, false, LegacyDataDark, Tv20e5Dark), (StyledTheme.Dark, true, LegacyDataDarkMenu, Tv20e5DarkMenu),
        })
        {
            using var scene = new ModernDialogScene().Populate();
            if (menu) scene.OpenFileMenu();
            SemanticSnapshot s = scene.Capture();
            StyledTheme theme = builtIn with { Decoration = new StyledDecoration(), Typography = new StyledTypography() };
            var (b, i) = Project(s, theme);
            var (bc, ic) = Project(s, builtIn);
            Assert.Equal((golden, current), (ThemeProjectionDigest.Of(b, i), ThemeProjectionDigest.Of(bc, ic)));
            // TV20e-6b darkened only the accent and accent-hover tokens: with the TV20e-6a values the TV20e-6a digests
            // come back exactly (so nothing else in these projections changed).
            (ulong legacy6a, ulong current6a) = Tv20e6aDigests[(builtIn.Id, menu)];
            (uint accent, uint hover) = builtIn.IsDark ? (0x3070DCFFu, 0x3B7BE6FFu) : (0x2F6FE4FFu, 0x3D7BEBFFu);
            var (b6, i6) = Project(s, theme with { Accent = accent, AccentHover = hover });
            var (bc6, ic6) = Project(s, builtIn with { Accent = accent, AccentHover = hover });
            Assert.Equal((legacy6a, current6a), (ThemeProjectionDigest.Of(b6, i6), ThemeProjectionDigest.Of(bc6, ic6)));

            foreach (StyledTheme t in new[] { theme, builtIn })
            {
                var (colour, ci) = Project(s, t);
                var (under, ui) = Project(s, t with { Decoration = t.Decoration with { HotkeyEmphasis = StyledHotkeyEmphasis.Underline } });
                Assert.True(System.Runtime.InteropServices.MemoryMarshal.AsBytes(colour.Underlay)
                    .SequenceEqual(System.Runtime.InteropServices.MemoryMarshal.AsBytes(under.Underlay)), "underlay differs");
                Assert.Equal(ci.GlyphColors, ui.GlyphColors);
                Assert.Equal(ci.CaretRegions, ui.CaretRegions);
                // The same text pixels (a tinted run is split at its hotkey, so compare covered width per line and clip).
                static Dictionary<(float, float, float), float> Coverage(StyledInstanceBatch x) =>
                    x.Text.ToArray().GroupBy(q => (q.Y0, q.ClipX0, q.ClipY0)).ToDictionary(g => g.Key, g => g.Sum(q => q.X1 - q.X0));
                Assert.Equal(Coverage(under), Coverage(colour));
                Assert.Contains(colour.Text.ToArray(), q => q.Color == t.Hotkey || q.Color == t.BarHotkey);
                // Overlay: every colour-mode shape is in the underline projection; the extra ones are the hotkey lines.
                StyledShapeInstance[] co = colour.Overlay.ToArray(), uo = under.Overlay.ToArray();
                Assert.All(co, x => Assert.Contains(x, uo));
                StyledShapeInstance[] lines = uo.Where(x => !co.Contains(x)).ToArray();
                Assert.NotEmpty(lines);
                Assert.All(lines, x => Assert.Equal(1f, x.Y1 - x.Y0));
            }

            // An external theme that overrides nothing (and explicit default metrics/decoration) projects the same.
            var empty = new StyledThemeDefinition { Id = "same", Name = "Same", BaseTheme = theme.Id, FolderName = "same" };
            empty.Typography = null;
            StyledTheme resolved = StyledThemeCatalog.Apply(theme, empty) with { Metrics = new StyledMetrics(), Decoration = new StyledDecoration() };
            var (b2, i2) = Project(s, resolved);
            Assert.Equal(golden, ThemeProjectionDigest.Of(b2, i2));
        }
    }

    // History: the pre-TV20e-1 goldens (TV20d-1 oracle, 80 configurations identical) were 0x0E032D447FDC26E2 /
    // 0x3286D5C5F15D0030 (light, menu) and 0xAE308E123A2B1B7E / 0x319C3D4840A4B0AB (dark, menu); the TV20e-2a built-ins
    // 0x140AA3EFBBCC08A8 / 0xAF933A512136D032 and 0xD62F8110DE1670E4 / 0x2CFB0FAA49364F0D. TV20e-5 re-pinned both sets
    // after the hotkey change; the test above shows the change is confined to hotkey runs. TV20e-5 values: legacy data
    // 0x126A477E3D8E067F / 0xF2F884F2E598F245 / 0xA3DEE5E7F8B24A3D / 0x82C529740EFD9D79, built-ins 0xCA18DA1A9F4BC42D /
    // 0xB0525C5380A8AB13 / 0x6BFA796E095E152F / 0x5C52A62339CF59BB. TV20e-6a re-pinned both sets after the red-family
    // hotkey tokens (hotkey / barHotkey / hotkeyOnAccent values only; the same proof above still holds).
    // TV20e-6b re-pinned both sets after darkening accent / accentHover (Modern Light, Modern Dark); the TV20e-6a values
    // are kept below and reproduced by the test with the old accent tokens.
    private const ulong LegacyDataLight = 0xFBAD3984A98972F5, LegacyDataLightMenu = 0x69337DFA20CD8965,
        LegacyDataDark = 0x92E5BB04D1CED6BB, LegacyDataDarkMenu = 0xC8DA1710BBCAFEDD;

    private const ulong Tv20e5Light = 0x7288C5C5533F32C7, Tv20e5LightMenu = 0xEB16502F625D9907,
        Tv20e5Dark = 0x54D55DEFF1C1DC41, Tv20e5DarkMenu = 0xC6F0602B2109787F;

    private static readonly Dictionary<(string, bool), (ulong Legacy, ulong BuiltIn)> Tv20e6aDigests = new()
    {
        [("modern-light", false)] = (0xD894FDA9406622FD, 0xC4094B9D87C3CA0B),
        [("modern-light", true)] = (0xC088C9994FAE31A1, 0xEF16364D667D4DEF),
        [("modern-dark", false)] = (0x9BB54B4925EDDCD5, 0xD39F61854CF44D8B),
        [("modern-dark", true)] = (0x0F427176FF864BE9, 0xC8C119922DBFE0D3),
    };

    // ── A second decoration family through data only ──────────────────────

    [Fact]
    public void Square_bevel_decoration_changes_only_geometry_never_the_cells_mask_hit_regions_or_text()
    {
        using var scene = new ModernDialogScene().Populate();
        SemanticSnapshot s = scene.Capture();
        var (modern, mi) = Project(s, StyledTheme.Light);
        var (square, si) = Project(s, Fixture());

        Assert.NotEqual(ThemeProjectionDigest.Of(modern, mi), ThemeProjectionDigest.Of(square, si));

        // Rounded vs square: modern has rounded shapes and soft shadows; the fixture has neither (radio dots excepted).
        StyledShapeInstance[] sq = square.Instances.ToArray(), mo = modern.Instances.ToArray();
        Assert.Contains(mo, x => x.Kind == (float)StyledShapeKind.Shadow);
        Assert.DoesNotContain(sq, x => x.Kind == (float)StyledShapeKind.Shadow);
        Assert.Contains(mo, x => x.Kind == (float)StyledShapeKind.RoundedRect && x.Radius > 3f && x.X1 - x.X0 > 4 * CellW);
        Assert.DoesNotContain(sq, x => x.Kind == (float)StyledShapeKind.RoundedRect && x.Radius > 0f && x.X1 - x.X0 > 2 * CellW);

        // Bevel: lit and shaded edge strips in the bevel colours; the check mark is a cross; no check-mark polyline.
        Assert.Contains(sq, x => Fill(x) == StyledTheme.Light.BevelLight && x.Kind == (float)StyledShapeKind.RoundedRect);
        Assert.Contains(sq, x => Fill(x) == StyledTheme.Light.BevelDark && x.Kind == (float)StyledShapeKind.RoundedRect);
        Assert.Contains(mo, x => x.Kind == (float)StyledShapeKind.Check);
        Assert.DoesNotContain(sq, x => x.Kind == (float)StyledShapeKind.Check);

        // The semantic side is theme-independent: same mask, same text runs (same strings), same caret cells, same hover targets.
        var maskA = new byte[s.Columns * s.Rows];
        var maskB = new byte[s.Columns * s.Rows];
        CellTreatmentMask.BuildStyled(s, maskA, textAvailable: true);
        CellTreatmentMask.BuildStyled(s, maskB, textAvailable: true);
        Assert.Equal(maskA, maskB);
        Assert.Equal(modern.TextCount, square.TextCount);
        Assert.Equal(mi.CaretRegions, si.CaretRegions);
        // Hover targets (SDLGpuDriver.FindStyledHoverTarget) and event hit testing take no theme at all: cells only.

        // Every instance and text quad stays inside the grid; text stays inside visible cells (the clip is a cell rectangle).
        float gw = s.Columns * CellW, gh = s.Rows * CellH;
        foreach (StyledShapeInstance x in sq) Assert.True(x.ClipX0 >= 0 && x.ClipY0 >= 0 && x.ClipX1 <= gw && x.ClipY1 <= gh);
        foreach (StyledTextQuad q in square.Text)
            Assert.True(q.ClipX0 % CellW == 0 && q.ClipY0 % CellH == 0 && q.ClipX1 % CellW == 0 && q.ClipY1 % CellH == 0);
    }

    [Fact]
    public void Metrics_scale_with_density_and_border_width_reaches_panels_and_controls()
    {
        using var scene = new ModernDialogScene().Populate();
        SemanticSnapshot s = scene.Capture();
        StyledTheme thick = StyledTheme.Light with { Metrics = new StyledMetrics { BorderWidth = 3f, ControlRadius = 2f, WindowRadius = 7f } };
        var (b1, _) = Project(s, thick);
        var (b2, _) = Project(s, thick, density: 2f);
        Assert.Contains(b1.Instances.ToArray(), x => x.Border == 3f && x.Radius == 7f);         // window panel
        Assert.Contains(b2.Instances.ToArray(), x => x.Border == 6f && x.Radius == 14f);
        Assert.Contains(b1.Instances.ToArray(), x => x.Border == 3f && x.Radius == 2f);         // buttons, fields
    }

    // ── Logo ─────────────────────────────────────────────────────────────────

    [Fact]
    public void The_logo_is_placed_inside_the_visible_desktop_cells_only_and_needs_the_text_path()
    {
        using var scene = new ModernDialogScene().Populate();
        SemanticSnapshot s = scene.Capture();
        var image = new StyledThemeImage(200, 60, new byte[200 * 60 * 4]);
        StyledTheme withLogo = StyledTheme.Light with
        {
            Logo = new StyledLogo { Image = image, Placement = StyledLogoPlacement.BottomRight, MaxWidthCells = 10, MaxHeightCells = 2, Opacity = 0.5f },
        };
        var (b, _) = Project(s, withLogo);
        Assert.True(b.ImageCount > 0);

        int bg = s.Nodes.ToArray().ToList().FindIndex(n => n.Role == SemanticRole.Background);
        var visible = s.VisibleOf(s.Nodes[bg]).ToArray().Select(r => (r.X * CellW, r.Y * CellH, r.Right * CellW, r.Bottom * CellH)).ToHashSet();
        foreach (StyledTextQuad q in b.Image)
        {
            Assert.Contains(((int)q.ClipX0, (int)q.ClipY0, (int)q.ClipX1, (int)q.ClipY1), visible);
            Assert.Equal(0x80u, q.Color & 0xFF);                                  // opacity 0.5
            Assert.True(q.X1 - q.X0 <= 10 * CellW && q.Y1 - q.Y0 <= 2 * CellH);   // fits its cell box, never upscaled
        }
        StyledTextQuad first = b.Image[0];
        float scale = Math.Min(1f, Math.Min(10f * CellW / 200f, 2f * CellH / 60f));   // natural size, scaled down to fit
        Assert.Equal(MathF.Round(60f * scale), first.Y1 - first.Y0);
        Assert.Equal(MathF.Round(200f * scale), first.X1 - first.X0);

        var (noText, _) = Project(s, withLogo, text: false);
        Assert.Equal(0, noText.ImageCount);
        var (none, _) = Project(s, StyledTheme.Light);
        Assert.Equal(0, none.ImageCount);
    }

    // ── Frame coherence: the theme is pinned with the scene ─────────────────

    [Fact]
    public void The_theme_is_pinned_with_each_submitted_frame_and_a_later_switch_never_reaches_an_earlier_frame()
    {
        using SDLGpuRenderer renderer = new(IntPtr.Zero, SDLGpuOptions.FromEnvironment());
        renderer.StyledEnabled = true;
        const uint cols = 6, rows = 2;
        StyledTheme[] themes = [StyledTheme.Light, StyledTheme.Dark, Fixture()];
        var consumed = new ConcurrentQueue<(int Frame, string ThemeId)>();
        renderer.FrameConsumedForTesting = (buf, _) => consumed.Enqueue((buf.GetChar(0, 0).Character, renderer.FrameThemeForTesting.Id));
        renderer.StartRenderThread();

        var expected = new Dictionary<int, string>();
        for (int f = 1; f <= 300; f++)
        {
            StyledTheme t = themes[f % 3];
            renderer.StyledTheme = t;
            var cells = new ScreenBuffer((ushort)cols, (ushort)rows);
            cells.SetChar(0, 0, new TScreenChar((char)f, (TColorAttr)0x07));
            renderer.Render(cells, 0, 0, cols, rows);
            Assert.Same(t, renderer.PinnedThemeForTesting);
            expected[f] = t.Id;
            renderer.StyledTheme = themes[(f + 1) % 3];                     // switch right after the submit
            Assert.Same(t, renderer.PinnedThemeForTesting);                 // the pin does not change
        }
        SpinWait.SpinUntil(() => consumed.Any(c => c.Frame == 300), TimeSpan.FromSeconds(10));
        Assert.NotEmpty(consumed);
        foreach ((int frame, string id) in consumed) Assert.Equal(expected[frame], id);
    }

    // ── Theme switches never touch cells or UI state ────────────────────────

    [Fact]
    public void Switching_themes_through_the_renderer_changes_no_cell_focus_selection_value_scroll_or_z_order()
    {
        using var scene = new ModernDialogScene().Populate();
        SemanticSnapshot before = scene.Capture();
        ScreenBuffer cells = scene.Screen;
        TScreenChar[] cellsBefore = Cells(cells);
        TView? focused = scene.Dialog.current;
        int listFocus = scene.Fonts.focused, listTop = scene.Fonts.topItem;
        string? name = scene.Name.Data;
        uint options = scene.Options.value;
        TView?[] order = ZOrder(scene);

        using SDLGpuRenderer renderer = new(IntPtr.Zero, SDLGpuOptions.FromEnvironment());
        renderer.StyledEnabled = true;
        renderer.SceneFrame = before;
        foreach (StyledTheme t in new[] { StyledTheme.Light, StyledTheme.Dark, Fixture(), StyledTheme.Light })
        {
            renderer.StyledTheme = t;
            renderer.Render(cells, 0, 0, cells.Width, cells.Height);
            Project(before, t);
        }

        Assert.Equal(cellsBefore, Cells(cells));
        Assert.Same(focused, scene.Dialog.current);
        Assert.Equal((listFocus, listTop), (scene.Fonts.focused, scene.Fonts.topItem));
        Assert.Equal(name, scene.Name.Data);
        Assert.Equal(options, scene.Options.value);
        Assert.Equal(order, ZOrder(scene));
        Assert.True(scene.Capture().SharesSceneWith(before));
    }

    private static TView?[] ZOrder(ModernDialogScene scene)
    {
        var list = new List<TView?>();
        scene.App.DeskTop!.ForEachView(v => list.Add(v));
        return list.ToArray();
    }

    private static TScreenChar[] Cells(ScreenBuffer b)
    {
        var a = new TScreenChar[b.Width * b.Height];
        for (uint y = 0; y < b.Height; y++)
            for (uint x = 0; x < b.Width; x++) a[y * b.Width + x] = b.GetChar(x, y);
        return a;
    }

    private static uint Fill(StyledShapeInstance x) => (uint)x.FillR << 24 | (uint)x.FillG << 16 | (uint)x.FillB << 8 | x.FillA;
}
